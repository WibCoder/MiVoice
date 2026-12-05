using System;
using System.IO;
using System.Linq;

// Independently implemented standard IMA/DVI recurrence. ATVV packs high nibble first.
internal sealed class ImaDecoder
{
    static readonly int[] Steps = { 7,8,9,10,11,12,13,14,16,17,19,21,23,25,28,31,34,37,41,45,50,55,60,66,73,80,88,97,107,118,130,143,157,173,190,209,230,253,279,307,337,371,408,449,494,544,598,658,724,796,876,963,1060,1166,1282,1411,1552,1707,1878,2066,2272,2499,2749,3024,3327,3660,4026,4428,4871,5358,5894,6484,7132,7845,8630,9493,10442,11487,12635,13899,15289,16818,18500,20350,22385,24623,27086,29794,32767 };
    static readonly int[] Adjustment = { -1,-1,-1,-1,2,4,6,8 };
    int predictor, index;
    public void Reset(int value, int stepIndex)
    {
        if (value < short.MinValue || value > short.MaxValue || stepIndex < 0 || stepIndex > 88) throw new InvalidDataException("Invalid IMA predictor/index");
        predictor = value; index = stepIndex;
    }
    public short Nibble(int code)
    {
        if (code < 0 || code > 15) throw new ArgumentOutOfRangeException("code");
        int step = Steps[index];
        int delta = step >> 3;
        if ((code & 1) != 0) delta += step >> 2;
        if ((code & 2) != 0) delta += step >> 1;
        if ((code & 4) != 0) delta += step;
        predictor = Math.Max(short.MinValue, Math.Min(short.MaxValue, predictor + ((code & 8) != 0 ? -delta : delta)));
        index = Math.Max(0, Math.Min(88, index + Adjustment[code & 7]));
        return (short)predictor;
    }
    public void Decode(byte[] data, BinaryWriter output)
    {
        foreach (byte b in data) { output.Write(Nibble(b >> 4)); output.Write(Nibble(b & 15)); }
    }
}

internal static class Wav
{
    internal static void Write(string path, byte[] pcm, int rate)
    {
        if (rate != 8000 && rate != 16000) throw new InvalidDataException("Unverified sample rate");
        if (pcm.Length % 2 != 0) throw new InvalidDataException("PCM16 must have an even byte count");
        using (var w = new BinaryWriter(new FileStream(path, FileMode.CreateNew)))
        {
            w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); w.Write(checked(36 + pcm.Length));
            w.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16);
            w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2);
            w.Write((short)2); w.Write((short)16);
            w.Write(System.Text.Encoding.ASCII.GetBytes("data")); w.Write(pcm.Length); w.Write(pcm);
        }
    }
}

internal static class Replay
{
    static int Be16(byte[] b, int n) { return b[n] * 256 + b[n + 1]; }
    internal static int Decode(string directory, bool zeroInitialState = false)
    {
        var decoder = new ImaDecoder();
        bool active = false, synchronized = false, completed = false, bad = false;
        int version = 0, rate = 0, frameSize = 0, stream = -1;
        long audioBytes = 0, skippedBytes = 0, packets = 0;
        using (var pcm = new MemoryStream())
        using (var writer = new BinaryWriter(pcm))
        {
            // WinRT callbacks for different characteristics can arrive out of order.
            // Preserve original TSV/raw, replay by Windows notification timestamp with sequence tie-break.
            var records = File.ReadLines(Path.Combine(directory, "packets.tsv")).Skip(1)
                .Select(line => line.Split('\t')).ToList();
            if (records.Any(f => f.Length != 5)) throw new InvalidDataException("Malformed packet record");
            var ordered = records.OrderBy(f => DateTimeOffset.Parse(f[1], System.Globalization.CultureInfo.InvariantCulture)).ThenBy(f => long.Parse(f[0])).ToList();
            Program.Log("Replay reordered callback records=" + records.Where((f, i) => f != ordered[i]).Count() + " using notification timestamps; originals unchanged");
            foreach (var f in ordered)
            {
                byte[] b = f[4].Length == 0 ? new byte[0] : f[4].Split('-').Select(v => Convert.ToByte(v, 16)).ToArray();
                if (b.Length != int.Parse(f[3])) throw new InvalidDataException("Packet length mismatch");
                if (f[2].StartsWith("ab5e0004", StringComparison.OrdinalIgnoreCase) && b.Length > 0)
                {
                    if (b[0] == 0x0b && b.Length >= 9) { version = Be16(b, 1); frameSize = Be16(b, 5); }
                    else if (b[0] == 4 && b.Length >= 4)
                    {
                        if (version != 0x100 || active || completed) { Program.Log("Unsupported version or multiple streams; preserving raw data only"); bad = true; break; }
                        rate = b[2] == 2 ? 16000 : b[2] == 1 ? 8000 : 0;
                        stream = b[3]; active = true; synchronized = zeroInitialState;
                        decoder.Reset(0, 0);
                        Program.Log("AUDIO_START reason=" + b[1] + " codec=" + b[2] + " confirmed rate=" + rate + " stream=" + stream);
                        Program.Log(zeroInitialState ? "INITIALIZATION: predictor=0 index=0 enabled by explicit diagnostic option or accepted device profile; AUDIO_SYNC overrides it if present" : "Waiting AUDIO_SYNC; initial state not assumed");
                    }
                    else if (b[0] == 0x0a && b.Length >= 7 && active)
                    {
                        int syncRate = b[1] == 2 ? 16000 : b[1] == 1 ? 8000 : 0;
                        if (syncRate == 0 || syncRate != rate) { Program.Log("Codec change/unknown codec: raw retained; WAV withheld to avoid incorrect speed"); bad = true; break; }
                        int frame = Be16(b, 2); int pred = unchecked((short)Be16(b, 4));
                        Program.Log("AUDIO_SYNC frame=" + frame + " predictor=" + pred + " index=" + b[6] + " receivedEncodedBytes=" + audioBytes);
                        if (frameSize > 0 && (audioBytes % frameSize != 0 || (audioBytes / frameSize & 65535) != frame)) Program.Log("WARNING AUDIO_SYNC frame discontinuity; decoded timeline may omit lost audio");
                        decoder.Reset(pred, b[6]); synchronized = true;
                    }
                    else if (b[0] == 0 && active) { active = false; completed = true; Program.Log("AUDIO_STOP reason=" + (b.Length > 1 ? b[1].ToString() : "missing")); }
                }
                else if (f[2].StartsWith("ab5e0003", StringComparison.OrdinalIgnoreCase))
                {
                    packets++; audioBytes += b.Length;
                    if (active && synchronized && rate > 0) decoder.Decode(b, writer);
                    else skippedBytes += b.Length;
                }
            }
            writer.Flush();
            Program.Log("Decode packets=" + packets + " audioBytes=" + audioBytes + " skippedUnsynchronizedBytes=" + skippedBytes + " PCM samples=" + pcm.Length / 2 + " sample rate=" + rate + " completed=" + completed);
            if (bad || pcm.Length == 0 || rate == 0 || !completed) { Program.Log("No verified complete decodable stream; WAV not generated. Raw data retained."); return 4; }
            byte[] data = pcm.ToArray();
            using (var file = new FileStream(Path.Combine(directory, "decoded_audio.pcm"), FileMode.CreateNew)) file.Write(data, 0, data.Length);
            Wav.Write(Path.Combine(directory, "test.wav"), data, rate);
            Program.Log("WAV=" + Path.Combine(directory, "test.wav") + " duration=" + (data.Length / 2.0 / rate).ToString("F3") + " seconds mono PCM16LE; listening acceptance pending");
            return 0;
        }
    }
}
