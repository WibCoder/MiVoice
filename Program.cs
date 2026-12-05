using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Foundation;

internal static class Program
{
    static StreamWriter log;
    internal static volatile bool StopRequested;
    internal static bool Quiet;
    internal static void Status(string message) { Console.WriteLine("\n" + message); Log("STATUS " + message); }
    static readonly Guid Atvv = new Guid("AB5E0001-5A21-4F05-BC7D-AF01F617B664");
    internal static void Log(string message) { lock (log) { string line = DateTimeOffset.Now.ToString("o") + " " + message; if(!Quiet) Console.WriteLine(line); log.WriteLine(line); } }
    internal static void Error(string api, Exception e) { Log(api + " EXCEPTION HRESULT=0x" + e.HResult.ToString("X8") + " " + e); }
    internal static T Wait<T>(IAsyncOperation<T> op, string api)
    {
        Log("CALL " + api);
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (op.Status == AsyncStatus.Started)
        {
            if (timer.Elapsed.TotalSeconds > 25) { op.Cancel(); throw new TimeoutException(api + " exceeded 25 seconds; OS connection may still be pending"); }
            System.Threading.Thread.Sleep(25);
        }
        if (op.Status == AsyncStatus.Error) throw op.ErrorCode;
        return op.GetResults();
    }
    static int Rank(string name)
    {
        name = (name ?? "").ToUpperInvariant();
        if (name.Contains("RC003")) return 3;
        if (name.Contains("XIAOMI") || name.Contains("小米")) return 2;
        return name.Contains("MI") ? 1 : 0;
    }
    [MTAThread]
    static int Main(string[] args)
    {
        Console.OutputEncoding=System.Text.Encoding.UTF8;
        Quiet = args.Any(a => a == "--listen" || a == "--dictate-once" || a == "--transcribe-once");
        Console.CancelKeyPress += (sender,e) => {e.Cancel=true; StopRequested=true;};
        string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".."));
        // Journal management does not rotate the live voice log or contact Bluetooth/ASR.
        if(args.Length==1 && args[0].StartsWith("--journal-",StringComparison.Ordinal))
        {
            try {
                var journal=new InputJournal(root);
                switch(args[0]) {
                    case "--journal-status": Console.WriteLine("Input journal: "+(journal.IsPaused?"paused":"enabled")+"; "+journal.DirectoryPath);return 0;
                    case "--journal-pause": journal.SetPaused(true);Console.WriteLine("Input journal paused (legacy capture/log files are unchanged).");return 0;
                    case "--journal-resume": journal.SetPaused(false);Console.WriteLine("Input journal enabled.");return 0;
                    case "--journal-import-history": var imported=journal.ImportHistory();Console.WriteLine("History import: imported="+imported.imported+" skipped="+imported.skipped+" failed="+imported.failed+" warning="+(imported.warning??"none"));return imported.failed>0?1:0;
                    case "--journal-rebuild": Console.WriteLine("Markdown rebuilt days="+journal.RebuildAll());return 0;
                    default: Console.WriteLine("Unknown journal option");return 3;
                }
            } catch(Exception e) {Console.WriteLine("Journal management failed: "+e.GetType().Name);return 1;}
        }
        Directory.CreateDirectory(Path.Combine(root, "logs"));
        string latest = Path.Combine(root, "logs", "latest.log");
        if (File.Exists(latest)) File.Copy(latest, Path.Combine(root, "logs", "probe-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".log"));
        using (log = new StreamWriter(latest, false, System.Text.Encoding.UTF8) { AutoFlush = true })
        {
            Log("XiaomiRemoteVoice official WinRT probe; OS=" + Environment.OSVersion + " CLR=" + Environment.Version);
            try
            {
                if (args.Length == 2 && args[0] == "--decode") return Replay.Decode(Path.GetFullPath(args[1]));
                if (args.Length == 2 && args[0] == "--decode-zero-initial-state") return Replay.Decode(Path.GetFullPath(args[1]), true);
                if (args.Length == 1 && args[0] == "--self-test") return SelfTest.Run();
                if (args.Length == 1 && args[0] == "--test-input") return InputVerification.Run();
                if (args.Length == 1 && args[0] == "--list-recognizers") { WindowsSpeechRecognizer.List(); return 0; }
                if (args.Length == 2 && (args[0] == "--recognize" || args[0] == "--recognize-sapi"))
                {
                    using (ISpeechRecognizer recognizer = args[0] == "--recognize-sapi" ? (ISpeechRecognizer)new WindowsSpeechRecognizer() : new SenseVoiceRecognizer(Path.Combine(root,"models","sensevoice")))
                    {
                        string result = recognizer.Recognize(args[1]);
                        string output = Path.Combine(root, "logs", "transcript-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".txt");
                        try {File.WriteAllText(output, result, System.Text.Encoding.UTF8);}catch(Exception e){Error("Offline transcript file",e);}
                        var recorded=new InputJournal(root).RecordTranscript(result,output,"transcribe_only",null);
                        if(recorded.warning!=null)Status("输入日记保存提示："+recorded.warning);
                        Log("Transcript saved=" + output + "; text output disabled for offline recognition command");
                        return string.IsNullOrWhiteSpace(result) ? 5 : 0;
                    }
                }
                if (args.Length > 0 && !(args.Length == 1 && new[]{"--capture","--negotiate","--dictate-once","--listen","--transcribe-once"}.Contains(args[0]))) { Log("Usage: XiaomiRemoteVoice.exe [--negotiate | --capture | --dictate-once | --listen | --transcribe-once | --recognize <wav> | --recognize-sapi <wav> | --decode <directory> | --decode-zero-initial-state <directory> | --self-test | --test-input | --list-recognizers]"); return 3; }
                return Probe(args);
            }
            catch (Exception e) { Error("Main", e); if(Quiet) Status("程序已停止："+e.Message+"。详细信息见 logs/latest.log。"); return 1; }
        }
    }
    static int Probe(string[] args)
    {
        string selector = BluetoothLEDevice.GetDeviceSelectorFromPairingState(true);
        Log("Paired BLE selector=" + selector);
        var devices = Wait(DeviceInformation.FindAllAsync(selector, new [] { "System.Devices.Aep.DeviceAddress", "System.Devices.Aep.IsConnected" }, DeviceInformationKind.AssociationEndpoint), "DeviceInformation.FindAllAsync(paired BLE)");
        Log("Paired BLE count=" + devices.Count);
        foreach (var info in devices)
        {
            Log("DEVICE name=" + info.Name + " rank=" + Rank(info.Name) + " paired=" + info.Pairing.IsPaired + " DeviceId=" + info.Id);
            foreach (var p in info.Properties) Log("  PROPERTY " + p.Key + "=" + p.Value);
        }
        var candidates = devices.Where(d => Rank(d.Name) > 0).OrderByDescending(d => Rank(d.Name)).ToList();
        Log("Candidates=" + candidates.Count);
        foreach (var d in candidates) Log("CANDIDATE " + d.Name + " " + d.Id);
        if (candidates.Count == 0) { Log("No matching paired BLE device. No GATT access attempted."); return 2; }
        if (args.Contains("--negotiate") || args.Contains("--capture") || args.Contains("--dictate-once") || args.Contains("--listen") || args.Contains("--transcribe-once"))
        {
            if (candidates.Count != 1) { Log("Capture requires exactly one candidate; ambiguous devices: refusing to write."); return 3; }
            if(args.Contains("--dictate-once") || args.Contains("--listen") || args.Contains("--transcribe-once")) return Pipeline.Run(candidates[0].Id,args.Contains("--listen"),!args.Contains("--transcribe-once"));
            return Capture.Run(candidates[0].Id, args.Contains("--capture") ? 300 : 8);
        }
        foreach (var info in candidates)
        {
            try
            {
                Log("DeviceAccessInformation.CurrentStatus=" + DeviceAccessInformation.CreateFromId(info.Id).CurrentStatus);
                using (var device = Wait(BluetoothLEDevice.FromIdAsync(info.Id), "BluetoothLEDevice.FromIdAsync"))
                {
                    if (device == null) { Log("FromIdAsync returned NULL (no HRESULT returned by API)"); continue; }
                    Log("DEVICE OPEN name=" + device.Name + " BluetoothAddress=" + device.BluetoothAddress.ToString("X12") + " ConnectionStatus=" + device.ConnectionStatus);
                    foreach (BluetoothCacheMode mode in new [] { BluetoothCacheMode.Cached, BluetoothCacheMode.Uncached })
                    {
                        try
                        {
                            var result = Wait(device.GetGattServicesAsync(mode), "GetGattServicesAsync(" + mode + ")");
                            Log("GetGattServicesAsync(" + mode + ") GATT=" + result.Status + " ProtocolError=" + result.ProtocolError + " services=" + result.Services.Count);
                            foreach (var service in result.Services) using (service) Inspect(service, mode);
                        }
                        catch (Exception e) { Error("GetGattServicesAsync(" + mode + ")", e); }
                    }
                    try
                    {
                        var result = Wait(device.GetGattServicesForUuidAsync(Atvv, BluetoothCacheMode.Uncached), "GetGattServicesForUuidAsync(ATVV, Uncached)");
                        Log("ATVV targeted GATT=" + result.Status + " ProtocolError=" + result.ProtocolError + " services=" + result.Services.Count);
                        foreach (var service in result.Services) using (service) Inspect(service, BluetoothCacheMode.Uncached);
                    }
                    catch (Exception e) { Error("ATVV targeted discovery", e); }
                }
            }
            catch (Exception e) { Error("Candidate " + info.Name, e); }
        }
        Log("Probe finished. Audio packets=0 bytes=0; sample rate=UNCONFIRMED; PCM samples=0; WAV duration=N/A. No microphone commands sent.");
        return 0;
    }
    static void Inspect(GattDeviceService service, BluetoothCacheMode mode)
    {
        Log("SERVICE " + service.Uuid + " handle=" + service.AttributeHandle + " DeviceId=" + service.DeviceId);
        try
        {
            Log("SERVICE RequestAccessAsync=" + Wait(service.RequestAccessAsync(), "GattDeviceService.RequestAccessAsync(" + service.Uuid + ")"));
            var result = Wait(service.GetCharacteristicsAsync(mode), "GetCharacteristicsAsync(" + service.Uuid + ", " + mode + ")");
            Log("Characteristics GATT=" + result.Status + " ProtocolError=" + result.ProtocolError + " count=" + result.Characteristics.Count);
            foreach (var c in result.Characteristics) Log("  CHARACTERISTIC " + c.Uuid + " properties=" + c.CharacteristicProperties + " handle=" + c.AttributeHandle + " protection=" + c.ProtectionLevel);
        }
        catch (Exception e) { Error("Inspect service " + service.Uuid, e); }
    }
}
