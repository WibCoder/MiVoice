using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Speech.Recognition;
using System.Threading;

internal sealed class WindowsSpeechRecognizer : ISpeechRecognizer
{
    readonly SpeechRecognitionEngine engine;
    internal static void List()
    {
        foreach (var info in SpeechRecognitionEngine.InstalledRecognizers()) Program.Log("RECOGNIZER id=" + info.Id + " culture=" + info.Culture.Name + " description=" + info.Description);
    }
    internal WindowsSpeechRecognizer()
    {
        List();
        var info = SpeechRecognitionEngine.InstalledRecognizers().FirstOrDefault(r => r.Culture.Name == "zh-CN");
        if (info == null) throw new InvalidOperationException("No installed zh-CN System.Speech recognizer; no online fallback performed");
        engine = new SpeechRecognitionEngine(info);
        engine.LoadGrammar(new DictationGrammar());
        Program.Log("ASR ready: local Microsoft System.Speech dictation, id=" + info.Id + "; audio source=WAV file, no system microphone");
    }
    public string Recognize(string wavPath)
    {
        var parts = new List<string>();
        Exception failure = null;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        using (var completed = new ManualResetEvent(false))
        {
            EventHandler<SpeechRecognizedEventArgs> recognized = (sender, e) =>
            {
                lock (parts) parts.Add(e.Result.Text);
                Program.Log("ASR phrase=" + e.Result.Text + " confidence=" + e.Result.Confidence.ToString("F3") + " audioStart=" + e.Result.Audio.AudioPosition + " duration=" + e.Result.Audio.Duration);
            };
            EventHandler<SpeechRecognitionRejectedEventArgs> rejected = (sender, e) => Program.Log("ASR rejected phrase; no text inserted for rejected audio");
            EventHandler<RecognizeCompletedEventArgs> finished = (sender, e) => { failure = e.Error; Program.Log("ASR completed cancelled=" + e.Cancelled + " streamEnded=" + e.InputStreamEnded); completed.Set(); };
            engine.SpeechRecognized += recognized; engine.SpeechRecognitionRejected += rejected; engine.RecognizeCompleted += finished;
            try
            {
                engine.SetInputToWaveFile(Path.GetFullPath(wavPath));
                engine.RecognizeAsync(RecognizeMode.Multiple);
                if (!completed.WaitOne(TimeSpan.FromSeconds(60)))
                {
                    engine.RecognizeAsyncCancel();
                    completed.WaitOne(TimeSpan.FromSeconds(5));
                    throw new TimeoutException("System.Speech.RecognizeAsync exceeded 60 seconds");
                }
                if (failure != null) throw failure;
                string result;
                lock (parts) result = string.Concat(parts).Trim();
                Program.Log("ASR result=" + result + " elapsedMs=" + timer.ElapsedMilliseconds);
                return result;
            }
            finally
            {
                engine.SpeechRecognized -= recognized; engine.SpeechRecognitionRejected -= rejected; engine.RecognizeCompleted -= finished;
                engine.SetInputToNull();
            }
        }
    }
    public void Dispose() { engine.Dispose(); }
}
