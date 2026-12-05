using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

internal sealed class SenseVoiceRecognizer : ISpeechRecognizer
{
    readonly InferenceSession session;
    readonly string[] tokens;
    readonly int stack,stride,language,itn;
    readonly float[] negMean, invStd;
    internal SenseVoiceRecognizer(string directory)
    {
        var timer=System.Diagnostics.Stopwatch.StartNew();
        // Microsoft ORT has telemetry disabled before constructing a session.
        OrtEnv.Instance().DisableTelemetryEvents();
        using(var options=new SessionOptions())
        {
            options.IntraOpNumThreads=Math.Min(4,Environment.ProcessorCount); options.InterOpNumThreads=1;
            options.GraphOptimizationLevel=GraphOptimizationLevel.ORT_ENABLE_ALL;
            session=new InferenceSession(Path.Combine(directory,"model.int8.onnx"), options);
        }
        var meta=session.ModelMetadata.CustomMetadataMap;
        if(meta["model_type"]!="sense_voice_ctc" || meta["normalize_samples"]!="0") throw new InvalidDataException("Unsupported model feature contract");
        stack=int.Parse(meta["lfr_window_size"]); stride=int.Parse(meta["lfr_window_shift"]);
        language=int.Parse(meta["lang_zh"]); itn=int.Parse(meta["with_itn"]);
        negMean=meta["neg_mean"].Split(',').Select(s=>float.Parse(s,CultureInfo.InvariantCulture)).ToArray();
        invStd=meta["inv_stddev"].Split(',').Select(s=>float.Parse(s,CultureInfo.InvariantCulture)).ToArray();
        tokens=new string[int.Parse(meta["vocab_size"])];
        foreach(string line in File.ReadLines(Path.Combine(directory,"tokens.txt")))
        {
            int space=line.LastIndexOf(' '); if(space<0) throw new InvalidDataException("Invalid token table");
            int id=int.Parse(line.Substring(space+1)); if(id<0 || id>=tokens.Length) throw new InvalidDataException("Token id outside vocab"); tokens[id]=line.Substring(0,space);
        }
        Program.Log("SenseVoice local CPU ready loadMs=" + timer.ElapsedMilliseconds + " vocab=" + tokens.Length + " stack="+stack+" stride="+stride+" language="+language+" itn="+itn);
        foreach(var input in session.InputMetadata) Program.Log("ONNX input " + input.Key + " shape=" + string.Join(",",input.Value.Dimensions) + " type="+input.Value.ElementType);
    }
    public string Recognize(string wavPath)
    {
        var timer=System.Diagnostics.Stopwatch.StartNew();
        short[] pcm=Features.ReadMono16k(wavPath);
        double rms=Math.Sqrt(pcm.Sum(s=>(double)s*s)/Math.Max(1,pcm.Length));
        if(rms<8) {Program.Log("ASR skipped near-silent audio RMS="+rms); return "";}
        float[] features=Features.Extract(pcm,stack,stride,negMean,invStd);
        int frames=features.Length/(80*stack);
        Program.Log("ASR features frames="+frames+" dimension="+(80*stack)+" featureMs="+timer.ElapsedMilliseconds);
        var input=new List<NamedOnnxValue> {
            NamedOnnxValue.CreateFromTensor("x",new DenseTensor<float>(features,new int[]{1,frames,80*stack})),
            NamedOnnxValue.CreateFromTensor("x_length",new DenseTensor<int>(new int[]{frames},new int[]{1})),
            NamedOnnxValue.CreateFromTensor("language",new DenseTensor<int>(new int[]{language},new int[]{1})),
            NamedOnnxValue.CreateFromTensor("text_norm",new DenseTensor<int>(new int[]{itn},new int[]{1}))
        };
        using(var output=session.Run(input))
        {
            var tensor=output.First(v=>v.Name=="logits").AsTensor<float>();
            int vocab=tokens.Length; float[] logits=tensor.ToArray();
            var ids=new List<int>(); int previous=-1;
            for(int frame=0;frame<logits.Length/vocab;frame++)
            {
                int best=0,offset=frame*vocab; for(int j=1;j<vocab;j++) if(logits[offset+j]>logits[offset+best]) best=j;
                if(best!=previous && best!=0) ids.Add(best); previous=best;
            }
            var text=new StringBuilder();
            foreach(int id in ids)
            {
                string token=tokens[id];
                if(string.IsNullOrEmpty(token) || (token.StartsWith("<") && token.EndsWith(">"))) continue;
                text.Append(token.Replace('▁',' '));
            }
            string result=text.ToString().Trim();
            Program.Log("SenseVoice result="+result+" elapsedMs="+timer.ElapsedMilliseconds);
            return result;
        }
    }
    public void Dispose(){session.Dispose();}
}
