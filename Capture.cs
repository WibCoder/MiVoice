using System;
using System.IO;
using System.Linq;
using System.Collections.Concurrent;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

internal static class Capture
{
    sealed class Packet { public Guid Uuid; public byte[] Data; public DateTimeOffset Time; public long Sequence; }
    static readonly Guid ServiceId = new Guid("AB5E0001-5A21-4F05-BC7D-AF01F617B664");
    static readonly Guid TxId = new Guid("AB5E0002-5A21-4F05-BC7D-AF01F617B664");
    static readonly Guid AudioId = new Guid("AB5E0003-5A21-4F05-BC7D-AF01F617B664");
    static readonly Guid ControlId = new Guid("AB5E0004-5A21-4F05-BC7D-AF01F617B664");
    static readonly ConcurrentQueue<Packet> queue = new ConcurrentQueue<Packet>();
    static readonly object gate = new object();
    static long sequence;
    internal static string LastDirectory;
    internal static IntPtr ForegroundWindow;
    static void Received(GattCharacteristic sender, GattValueChangedEventArgs e)
    {
        lock (gate)
        {
            using (var reader = DataReader.FromBuffer(e.CharacteristicValue))
            {
                var bytes = new byte[reader.UnconsumedBufferLength]; reader.ReadBytes(bytes);
                if (sender.Uuid == ControlId && bytes.Length >= 4 && bytes[0] == 4) ForegroundWindow = UnicodeTextOutput.GetForegroundWindow();
                queue.Enqueue(new Packet { Uuid = sender.Uuid, Data = bytes, Time = e.Timestamp, Sequence = ++sequence });
            }
        }
    }
    static void Write(GattCharacteristic tx, byte[] bytes)
    {
        Program.Log("ATVV TX " + BitConverter.ToString(bytes));
        using (var writer = new DataWriter())
        {
            writer.WriteBytes(bytes);
            var status = Program.Wait(tx.WriteValueAsync(writer.DetachBuffer(), GattWriteOption.WriteWithoutResponse), "GattCharacteristic.WriteValueAsync(TX, WriteWithoutResponse)");
            Program.Log("ATVV TX GATT=" + status);
            if (status != GattCommunicationStatus.Success) throw new IOException("ATVV TX GATT=" + status);
        }
    }
    internal static int Run(string id, int seconds)
    {
        string directory = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "captures", DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")));
        Directory.CreateDirectory(directory);
        LastDirectory = directory;
        ForegroundWindow = IntPtr.Zero;
        lock(gate) {Packet old; while(queue.TryDequeue(out old)) {} sequence=0;}
        using (var device = Program.Wait(BluetoothLEDevice.FromIdAsync(id), "BluetoothLEDevice.FromIdAsync(capture)"))
        {
            if (device == null) throw new IOException("FromIdAsync returned null");
            var services = Program.Wait(device.GetGattServicesForUuidAsync(ServiceId, BluetoothCacheMode.Uncached), "GetGattServicesForUuidAsync(ATVV)");
            Program.Log("Capture service GATT=" + services.Status + " ProtocolError=" + services.ProtocolError);
            if (services.Status != GattCommunicationStatus.Success || services.Services.Count != 1) throw new IOException("ATVV service unavailable or ambiguous");
            using (var service = services.Services[0])
            {
                Program.Log("Capture service access=" + Program.Wait(service.RequestAccessAsync(), "ATVV.RequestAccessAsync"));
                var cs = Program.Wait(service.GetCharacteristicsAsync(BluetoothCacheMode.Uncached), "ATVV.GetCharacteristicsAsync");
                Program.Log("Capture characteristics GATT=" + cs.Status + " ProtocolError=" + cs.ProtocolError);
                if (cs.Status != GattCommunicationStatus.Success) throw new IOException("ATVV characteristic discovery failed");
                var tx = cs.Characteristics.Single(c => c.Uuid == TxId);
                var audio = cs.Characteristics.Single(c => c.Uuid == AudioId);
                var control = cs.Characteristics.Single(c => c.Uuid == ControlId);
                var subscribed = new System.Collections.Generic.List<GattCharacteristic>();
                try
                {
                    foreach (var c in new [] { control, audio })
                    {
                        if (!c.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Notify)) throw new IOException("Notify not supported: " + c.Uuid);
                        c.ValueChanged += Received;
                        subscribed.Add(c);
                        var status = Program.Wait(c.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.Notify), "WriteCCCD(Notify, " + c.Uuid + ")");
                        Program.Log("Notification subscription " + c.Uuid + " GATT=" + status);
                        if (status != GattCommunicationStatus.Success) throw new IOException("CCCD failed: " + status);
                    }
                    Write(tx, new byte[] { 0x0a, 0x01, 0x00, 0x00, 0x03, 0x03 });
                    Program.Log("Listening " + seconds + " seconds; raw capture directory=" + directory);
                    long packets = 0, bytes = 0;
                    bool negotiated = false, started = false, stopped = false;
                    int streamId = -1;
                    DateTime lastPacket = DateTime.UtcNow;
                    DateTime? orphanSince = null;
                    using (var raw = new FileStream(Path.Combine(directory, "raw_audio.bin"), FileMode.CreateNew))
                    using (var events = new StreamWriter(Path.Combine(directory, "packets.tsv"), false) { AutoFlush = true })
                    {
                        events.WriteLine("sequence\ttimestamp\tuuid\tlength\tfull_hex");
                        var timer = System.Diagnostics.Stopwatch.StartNew();
                        while (timer.Elapsed.TotalSeconds < seconds && !Program.StopRequested)
                        {
                            Packet packet;
                            int drained = 0;
                            while (drained++ < 256 && !Program.StopRequested && queue.TryDequeue(out packet))
                            {
                                events.WriteLine(packet.Sequence + "\t" + packet.Time.ToString("o") + "\t" + packet.Uuid + "\t" + packet.Data.Length + "\t" + BitConverter.ToString(packet.Data));
                                Program.Log((packet.Uuid == AudioId ? "AUDIO" : "CONTROL") + " sequence=" + packet.Sequence + " timestamp=" + packet.Time.ToString("o") + " length=" + packet.Data.Length + " prefix=" + BitConverter.ToString(packet.Data.Take(24).ToArray()));
                                if (packet.Uuid == AudioId) { raw.Write(packet.Data, 0, packet.Data.Length); packets++; bytes += packet.Data.Length; if(!started && !orphanSince.HasValue) orphanSince=DateTime.UtcNow; }
                                else if (packet.Data.Length > 0)
                                {
                                    byte[] b = packet.Data;
                                    if (b[0] == 0x0b && b.Length >= 9)
                                    {
                                        negotiated = b[1] == 1 && b[2] == 0;
                                        Program.Log("CAPS version=" + b[1] + "." + b[2] + " codecMask=" + b[3] + " interactionModel=" + b[4] + " frameBytes=" + (b[5] * 256 + b[6]));
                                        if (b[3] == 0) Program.Log("WARNING capability codec mask is zero; no byte-swapping guess. AUDIO_START must confirm codec.");
                                        if (seconds > 8 && negotiated) Program.Status("READY — 已就绪。请点击目标文本框，再按住麦克风键说话并松开；不会自动发送。Ctrl+C 退出。");
                                    }
                                    else if (b[0] == 4 && b.Length >= 4) { started = true; streamId = b[3]; Program.Status("正在录音……说完请松开麦克风键。"); Program.Log("LIVE AUDIO_START reason=" + b[1] + " codec=" + b[2] + " stream=" + streamId); }
                                    else if (b[0] == 0 && started) { stopped = true; streamId = -1; }
                                    else if (b[0] == 8 && negotiated && seconds > 8 && !started) Write(tx, new byte[] { 0x0c, 0x01 });
                                }
                                lastPacket = DateTime.UtcNow;
                            }
                            if (!started && orphanSince.HasValue && (DateTime.UtcNow-orphanSince.Value).TotalSeconds > 2)
                                throw new IOException("收到音频但缺少 AUDIO_START，已保留原始数据并撤销订阅；本轮不识别、不输入");
                            if (stopped && (DateTime.UtcNow - lastPacket).TotalSeconds > 1) break;
                            if (started && !stopped && (DateTime.UtcNow - lastPacket).TotalSeconds > 5)
                            {
                                Program.Log("Audio inactivity timeout; closing matching stream and retaining evidence");
                                Write(tx, new byte[] { 0x0d, (byte)streamId });
                                break;
                            }
                            if (!negotiated && timer.Elapsed.TotalSeconds > 8) { Program.Log("No supported CAPS response; capture stopped"); break; }
                            System.Threading.Thread.Sleep(15);
                        }
                    }
                    Program.Log("Capture ended audio packets=" + packets + " bytes=" + bytes + " sample rate=UNCONFIRMED PCM samples=0 WAV duration=N/A");
                    if (streamId >= 0) Write(tx, new byte[] { 0x0d, (byte)streamId });
                    if (Program.StopRequested) throw new OperationCanceledException("Capture stopped by Ctrl+C; raw retained");
                    // No publishing user's device identity; fallback is explicitly opt-in per process.
                    bool assumeZero = string.Equals(Environment.GetEnvironmentVariable("MIVOICE_ASSUME_ZERO_IMA"), "1", StringComparison.Ordinal);
                    if (seconds > 8 && assumeZero) Program.Log("PROFILE: user opted in to zero IMA initialization when AUDIO_SYNC is absent");
                    if (seconds > 8) return Replay.Decode(directory, assumeZero);
                }
                finally
                {
                    foreach (var c in subscribed)
                    {
                        try { Program.Log("Unsubscribe " + c.Uuid + " GATT=" + Program.Wait(c.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.None), "WriteCCCD(None)")); }
                        catch (Exception e) { Program.Error("Unsubscribe " + c.Uuid, e); }
                        c.ValueChanged -= Received;
                    }
                }
            }
        }
        return 0;
    }
}
