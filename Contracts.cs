using System;

internal interface IRemoteAudioSource
{
    CapturedAudio CaptureOnce(string deviceId, int timeoutSeconds);
}
internal interface ISpeechRecognizer : IDisposable
{
    string Recognize(string wavPath);
}
internal interface ITextOutput
{
    void Write(string text, IntPtr expectedForeground);
}
internal sealed class CapturedAudio
{
    public string Directory;
    public IntPtr ForegroundWindow;
    public string WavPath { get { return System.IO.Path.Combine(Directory, "test.wav"); } }
}
internal sealed class AtvvAudioSource : IRemoteAudioSource
{
    public CapturedAudio CaptureOnce(string deviceId, int timeoutSeconds)
    {
        int code = Capture.Run(deviceId, timeoutSeconds);
        if (code != 0) throw new InvalidOperationException("Capture did not produce accepted audio. Exit code=" + code);
        return new CapturedAudio { Directory = Capture.LastDirectory, ForegroundWindow = Capture.ForegroundWindow };
    }
}
