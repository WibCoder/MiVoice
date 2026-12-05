using System;
using System.IO;
using System.Linq;

internal static class SelfTest
{
    static void Check(bool ok, string name) { if (!ok) throw new Exception("Self-test failed: " + name); Program.Log("PASS " + name); }
    internal static int Run()
    {
        var d = new ImaDecoder(); d.Reset(0, 0);
        Check(d.Nibble(7) == 11 && d.Nibble(7) == 41 && d.Nibble(15) == -22, "IMA hand-calculated vector 7,7,F => 11,41,-22");
        d.Reset(32760, 88); Check(d.Nibble(7) == 32767, "positive saturation");
        d.Reset(-32760, 88); Check(d.Nibble(15) == -32768, "negative saturation");
        bool rejected = false; try { d.Reset(0, 89); } catch (InvalidDataException) { rejected = true; }
        Check(rejected, "invalid sync index rejected");
        d.Reset(0, 0);
        using (var ms = new MemoryStream()) using (var w = new BinaryWriter(ms))
        {
            d.Decode(new byte[] { 0x70 }, w);
            Check(ms.ToArray().SequenceEqual(new byte[] {11,0,13,0}), "high nibble first and PCM16LE");
        }
        string directory = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "logs", "self-test-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")));
        Directory.CreateDirectory(directory);
        string wav = Path.Combine(directory, "synthetic.wav");
        Wav.Write(wav, new byte[32000], 16000);
        using (var r = new BinaryReader(File.OpenRead(wav)))
        {
            Check(new string(r.ReadChars(4)) == "RIFF" && r.ReadInt32() == 32036 && new string(r.ReadChars(8)) == "WAVEfmt ", "RIFF signature and length");
            Check(r.ReadInt32() == 16 && r.ReadInt16() == 1 && r.ReadInt16() == 1 && r.ReadInt32() == 16000 && r.ReadInt32() == 32000 && r.ReadInt16() == 2 && r.ReadInt16() == 16, "mono PCM16 16k WAV format");
            Check(new string(r.ReadChars(4)) == "data" && r.ReadInt32() == 32000 && r.BaseStream.Length == 32044, "one-second data length");
        }
        string trace = Path.Combine(directory, "replay"); Directory.CreateDirectory(trace);
        string ctl = "ab5e0004-5a21-4f05-bc7d-af01f617b664", audio = "ab5e0003-5a21-4f05-bc7d-af01f617b664";
        string[] lines = {
            "sequence\ttimestamp\tuuid\tlength\tfull_hex",
            "1\t2026-09-09T00:00:00Z\t" + ctl + "\t9\t0B-01-00-02-03-00-78-00-00",
            "2\t2026-09-09T00:00:00Z\t" + ctl + "\t4\t04-03-02-01",
            "3\t2026-09-09T00:00:00Z\t" + ctl + "\t7\t0A-02-00-00-00-00-00",
            "4\t2026-09-09T00:00:00Z\t" + audio + "\t1\t70",
            "5\t2026-09-09T00:00:00Z\t" + ctl + "\t2\t00-02"
        };
        File.WriteAllLines(Path.Combine(trace, "packets.tsv"), lines);
        Check(Replay.Decode(trace) == 0 && File.ReadAllBytes(Path.Combine(trace, "decoded_audio.pcm")).SequenceEqual(new byte[] {11,0,13,0}), "CAPS/START/SYNC/audio/STOP trace produces expected PCM");
        string noSync = Path.Combine(directory, "no-sync"); Directory.CreateDirectory(noSync);
        File.WriteAllLines(Path.Combine(noSync, "packets.tsv"), lines.Where((s, i) => i != 3));
        Check(Replay.Decode(noSync) == 4 && !File.Exists(Path.Combine(noSync, "test.wav")), "missing sync refuses WAV");
        Check(Replay.Decode(noSync, true) == 0 && File.ReadAllBytes(Path.Combine(noSync, "decoded_audio.pcm")).SequenceEqual(new byte[] {11,0,13,0}), "explicit initial-zero diagnostic yields expected PCM");
        string reordered = Path.Combine(directory, "out-of-order"); Directory.CreateDirectory(reordered);
        var delayed = (string[])lines.Clone();
        delayed[4] = delayed[4].Replace("00:00:00Z", "00:00:01Z");
        delayed[5] = delayed[5].Replace("00:00:00Z", "00:00:02Z");
        string swap = delayed[4]; delayed[4] = delayed[5]; delayed[5] = swap;
        File.WriteAllLines(Path.Combine(reordered, "packets.tsv"), delayed);
        Check(Replay.Decode(reordered) == 0 && File.ReadAllBytes(Path.Combine(reordered, "decoded_audio.pcm")).Length == 4, "audio callback delivered after STOP is retained using timestamps");
        string changed = Path.Combine(directory, "codec-change"); Directory.CreateDirectory(changed);
        File.WriteAllLines(Path.Combine(changed, "packets.tsv"), lines.Select(s => s.Replace("0A-02-00-00-00-00-00", "0A-01-00-00-00-00-00")));
        Check(Replay.Decode(changed) == 4 && !File.Exists(Path.Combine(changed, "test.wav")), "sample-rate change refuses incorrectly timed WAV");
        Program.Log("Synthetic validation only; does not establish remote audio acceptance. " + directory);
        return 0;
    }
}
