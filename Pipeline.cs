using System;
using System.IO;
using System.Text;

internal static class Pipeline
{
    internal static int Run(string deviceId, bool repeat, bool insert)
    {
        string root=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,".."));
        IRemoteAudioSource source=new AtvvAudioSource();
        ITextOutput output=new UnicodeTextOutput();
        var journal=new InputJournal(root);
        Program.Status("输入日记："+(journal.IsPaused?"已暂停":"已启用，仅记录 MiVoice 转写")+"。资料目录："+journal.DirectoryPath);
        Program.Status("正在加载本地识别模型，请稍候……");
        using(ISpeechRecognizer recognizer=new SenseVoiceRecognizer(Path.Combine(root,"models","sensevoice")))
        {
            do
            {
                CapturedAudio audio;
                Program.Status("正在连接遥控器。若长时间未连接，请按方向键唤醒；看到 READY 后再按麦克风键。");
                try {audio=source.CaptureOnce(deviceId,300);}
                catch(OperationCanceledException) {return 0;}
                catch(Exception e)
                {
                    Program.Error("Audio capture",e);
                    Program.Status("本轮未取得完整录音：" + e.Message + "。请松开麦克风键，等待重新连接。");
                    if(!repeat || Program.StopRequested) return Program.StopRequested?0:4;
                    Program.Log("No completed audio; next capture window starts after 2 seconds");
                    System.Threading.Thread.Sleep(2000); continue;
                }
                if(Program.StopRequested) return 0;
                var timer=System.Diagnostics.Stopwatch.StartNew();
                Program.Status("录音完成，正在本地识别……");
                string text=recognizer.Recognize(audio.WavPath);
                string transcript=Path.Combine(audio.Directory,"transcript.txt");
                try { using(var writer=new StreamWriter(new FileStream(transcript,FileMode.CreateNew),Encoding.UTF8)) writer.Write(text); }
                catch(Exception e) { Program.Error("Transcript file",e); }
                Program.Log("TRANSCRIPT="+text+" file="+transcript);
                Program.Status("识别结果："+text);
                string outputStatus=!insert?"transcribe_only":string.IsNullOrWhiteSpace(text)?"empty":Program.StopRequested?"cancelled":"sendinput_accepted";
                string outputErrorType=null;
                bool outputFailed=false;
                if(insert && !string.IsNullOrWhiteSpace(text) && !Program.StopRequested)
                {
                    try {output.Write(text,audio.ForegroundWindow);}
                    catch(Exception e) {outputFailed=true;outputStatus="output_failed";outputErrorType=e.GetType().Name;Program.Error("Text output",e); Program.Status("文字输入失败："+e.Message+"；请查看转写与输入日记。");}
                }
                var journalResult=journal.RecordTranscript(text,transcript,outputStatus,outputErrorType);
                Program.Log("JOURNAL written="+journalResult.written+" paused="+journalResult.paused+" status="+outputStatus);
                if(journalResult.warning!=null)Program.Status("输入日记保存提示："+journalResult.warning+"；语音输入继续运行。");
                Program.Log("PIPELINE recognition+outputMs="+timer.ElapsedMilliseconds+" autoEnter=False");
                if(outputFailed && !repeat)return 6;
                if(!repeat) return string.IsNullOrWhiteSpace(text)?5:0;
            } while(!Program.StopRequested);
        }
        return 0;
    }
}
