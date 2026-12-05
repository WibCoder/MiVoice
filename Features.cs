using System;
using System.IO;

// Small independent log-mel frontend matching the published SenseVoice feature contract.
internal static class Features
{
    internal static short[] ReadMono16k(string path)
    {
        using (var r = new BinaryReader(File.OpenRead(path)))
        {
            if (new string(r.ReadChars(4)) != "RIFF") throw new InvalidDataException("Not RIFF WAV");
            r.ReadUInt32(); if (new string(r.ReadChars(4)) != "WAVE") throw new InvalidDataException("Not WAVE");
            bool format=false;
            while (r.BaseStream.Position + 8 <= r.BaseStream.Length)
            {
                string chunk = new string(r.ReadChars(4)); uint length=r.ReadUInt32(); long end=r.BaseStream.Position + length;
                if (end > r.BaseStream.Length) throw new InvalidDataException("Truncated WAV chunk");
                if (chunk == "fmt ")
                {
                    if (length < 16) throw new InvalidDataException("Invalid WAV fmt");
                    ushort codec=r.ReadUInt16(), channels=r.ReadUInt16(); int rate=r.ReadInt32();
                    r.ReadInt32(); r.ReadUInt16(); ushort bits=r.ReadUInt16();
                    format=codec==1 && channels==1 && rate==16000 && bits==16;
                    if (!format) throw new InvalidDataException("SenseVoice requires mono PCM16 16k WAV");
                }
                else if (chunk == "data")
                {
                    if (!format || length%2!=0 || length > 16000*2*120) throw new InvalidDataException("Invalid or over-120-second WAV");
                    var pcm=new short[length/2]; for(int i=0;i<pcm.Length;i++) pcm[i]=r.ReadInt16(); return pcm;
                }
                r.BaseStream.Position=end + (length%2);
            }
            throw new InvalidDataException("Missing WAV data");
        }
    }
    internal static float[] Extract(short[] pcm, int stack, int stride, float[] negMean, float[] invStd)
    {
        const int window=400, hop=160, fft=512, bins=80;
        if(pcm.Length < window) throw new InvalidDataException("Audio shorter than one 25ms frame");
        int count=1+(pcm.Length-window)/hop;
        var fbank=new float[count*bins];
        var weights=new double[bins,fft/2+1];
        double low=Mel(20), high=Mel(8000), step=(high-low)/(bins+1);
        for(int m=0;m<bins;m++) for(int k=0;k<=fft/2;k++)
        {
            double x=(Mel(k*16000.0/fft)-(low+(m+1)*step))/step;
            weights[m,k]=Math.Max(0,1-Math.Abs(x));
        }
        var hamming=new double[window]; for(int i=0;i<window;i++) hamming[i]=0.54-0.46*Math.Cos(2*Math.PI*i/(window-1));
        for(int frame=0;frame<count;frame++)
        {
            var re=new double[fft]; var im=new double[fft];
            double mean=0; for(int i=0;i<window;i++) mean+=pcm[frame*hop+i]; mean/=window;
            for(int i=0;i<window;i++) re[i]=pcm[frame*hop+i]-mean;
            for(int i=window-1;i>0;i--) re[i]-=0.97*re[i-1]; re[0]*=0.03;
            for(int i=0;i<window;i++) re[i]*=hamming[i];
            Transform(re,im);
            for(int m=0;m<bins;m++)
            {
                double energy=0; for(int k=0;k<=fft/2;k++) energy+=weights[m,k]*(re[k]*re[k]+im[k]*im[k]);
                fbank[frame*bins+m]=(float)Math.Log(Math.Max(1.1920928955078125e-7,energy));
            }
        }
        int outputFrames=(count+stride-1)/stride, dim=bins*stack;
        if(negMean.Length!=dim || invStd.Length!=dim) throw new InvalidDataException("Model CMVN dimension mismatch");
        var result=new float[outputFrames*dim];
        for(int t=0;t<outputFrames;t++) for(int j=0;j<stack;j++)
        {
            int source=Math.Max(0,Math.Min(count-1,t*stride-(stack-1)/2+j));
            for(int m=0;m<bins;m++) {int d=j*bins+m; result[t*dim+d]=(fbank[source*bins+m]+negMean[d])*invStd[d];}
        }
        return result;
    }
    static double Mel(double frequency) {return 1127*Math.Log(1+frequency/700);}
    internal static void Transform(double[] re,double[] im)
    {
        int n=re.Length;
        for(int i=1,j=0;i<n;i++)
        {
            int bit=n>>1; for(; (j&bit)!=0; bit>>=1) j^=bit; j^=bit;
            if(i<j) {double tmp=re[i]; re[i]=re[j]; re[j]=tmp; tmp=im[i]; im[i]=im[j]; im[j]=tmp;}
        }
        for(int size=2;size<=n;size<<=1)
        {
            double angle=-2*Math.PI/size, stepRe=Math.Cos(angle),stepIm=Math.Sin(angle);
            for(int start=0;start<n;start+=size)
            {
                double wr=1,wi=0;
                for(int j=0;j<size/2;j++)
                {
                    int a=start+j,b=a+size/2; double tr=wr*re[b]-wi*im[b],ti=wr*im[b]+wi*re[b];
                    re[b]=re[a]-tr; im[b]=im[a]-ti; re[a]+=tr; im[a]+=ti;
                    double next=wr*stepRe-wi*stepIm; wi=wr*stepIm+wi*stepRe; wr=next;
                }
            }
        }
    }
}
