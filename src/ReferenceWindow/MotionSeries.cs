#if LONGPLAY
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace helengine.demake.unreal3.ReferenceWindow;

// Summarize image motion independently of the annotated buttons. These units
// are estimates in camera space. In particular, magnitude is not a key press.
internal static partial class MotionSeries
{
    sealed record SpanLabel(double Start,double End,string Mode);
    const int Hz=10;

    sealed class Window
    {
        public int Frames,Valid;
        public double Support,H,P,F,R,M;
        public bool Active=true;
        public void Add(Motion sample,string mode)
        {
            Frames++;
            if(mode!="gameplay")Active=false;
            if(sample.Support<.14 || mode is "loading" or "menu")return;
            Valid++;Support+=sample.Support;
            H+=sample.Horizontal;P+=sample.Vertical;
            F+=sample.Forward*sample.Move;R+=sample.Right*sample.Move;M+=sample.Move;
        }
        public int[] Summary()
        {
            int grade=Valid*2<Frames || Support<.14*Frames || Valid==0 ?0:Support<.55*Frames?1:2;
            bool movement=Active && grade>0 && M>.26*Frames;
            int Axis(double v)=>movement&&Math.Abs(v)>.42*M?Math.Sign(v):0;
            int Angle(double v)=>grade>0?(int)Math.Round(v*10):0;
            return [grade,Angle(H),Angle(P),Axis(F),Axis(R)];
        }
    }

    public static void Convert(string input,string source,string output)
    {
        string infoPath=Path.Combine(input,"flow.json"),matches=Path.Combine(input,"flow.csv");
        string labelsPath=Path.Combine(source,"entradas-visiveis.json");
        using var manifest=JsonDocument.Parse(File.ReadAllBytes(infoPath));
        using var movie=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(source,"referencia.json")));
        using var labels=JsonDocument.Parse(File.ReadAllBytes(labelsPath));
        var m=manifest.RootElement;var cut=movie.RootElement;
        string game=cut.GetProperty("game").GetString()!;
        string digest=cut.GetProperty("sha256").GetString()!;
        int n=m.GetProperty("frames").GetInt32(),num=m.GetProperty("rateNumerator").GetInt32(),den=m.GetProperty("rateDenominator").GetInt32();
        double fps=(double)num/den;
        if(m.GetProperty("schema").GetInt32()!=2 || m.GetProperty("sourceSha256").GetString()!=digest ||
           n!=cut.GetProperty("frames").GetInt32() || num<=0 || den<=0 || (long)n*den!=3600L*num ||
           Program.Hash(matches)!=m.GetProperty("hash").GetString() ||
           labels.RootElement.GetProperty("game").GetString()!=game || labels.RootElement.GetProperty("source").GetString()!="referencia.mp4" ||
           string.IsNullOrEmpty(game)||!game.All(c=>char.IsAsciiLetterOrDigit(c)||c=='-')||Path.Exists(output))
            throw new InvalidDataException("Incompatible motion, annotations, reference or destination");
        double focal=m.GetProperty("focalPixels").GetDouble();
        int lenses=m.GetProperty("lensSamples").GetInt32();
        double spread=m.GetProperty("interquartileRange").GetDouble();
        double lensQuality=lenses<15?0:Math.Clamp(1-spread*1.8/focal,.2,1);
        var spans=labels.RootElement.GetProperty("spans").Deserialize<SpanLabel[]>(Program.Json)!;
        double prior=0;
        foreach(var span in spans)
        {
            if(span.Start<prior || span.End<=span.Start || span.End>3600 ||
               span.Mode is not ("gameplay" or "vehicle" or "loading" or "menu" or "dialogue" or "cinematic" or "unknown"))
                throw new InvalidDataException("Unexpected or overlapping observation span");
            prior=span.End;
        }
        var windows=Enumerable.Range(0,3600*Hz).Select(_=>new Window()).ToArray();
        Directory.CreateDirectory(output);
        string csv=Path.Combine(output,"movimento.csv"),js=Path.Combine(output,"movimento.js");
        int cursor=0,frames=0,measured=0;
        using(var w=new StreamWriter(File.Open(csv,FileMode.CreateNew,FileAccess.Write)))
        using(var reader=File.OpenText(matches))
        {
            if(reader.ReadLine()?.Split(',').Length!=29)throw new InvalidDataException("Unexpected flow schema");
            w.WriteLine("frame,seconds,mode,points,cells,support,yawLeftDeg,pitchUpDeg,movementSupport,forwardDirection,rightDirection");
            while(reader.ReadLine() is string line)
            {
                var raw=line.Split(',').Select(x=>double.Parse(x,CultureInfo.InvariantCulture)).ToArray();
                if(frames>=n || raw[0]!=frames || Math.Abs(frames/fps-raw[1])>.000001)
                    throw new InvalidDataException("Frame sequence mismatch");
                double at=frames*den/(double)num;
                while(cursor<spans.Length&&spans[cursor].End<=at+1e-6)cursor++;
                var mode=cursor<spans.Length&&spans[cursor].Start<=at+1e-6?spans[cursor].Mode:"unknown";
                var a=Interpret(raw,focal,fps,lensQuality);
                int index=(int)((long)frames*den*Hz/num);
                windows[index].Add(a,mode);
                if(mode is "menu" or "loading")a=default;
                w.Write(FormattableString.Invariant($"{frames},{at:F7},{mode},{raw[2]},{raw[3]},{a.Support:F4},"));
                if(a.Support<.14)w.WriteLine(",,0,,");
                else
                {
                    measured++;
                    w.Write(FormattableString.Invariant($"{a.Horizontal:F5},{a.Vertical:F5},"));
                    if(mode!="gameplay"||a.Move<=.1)w.WriteLine("0,,");
                    else w.WriteLine(FormattableString.Invariant($"{a.Move:F4},{a.Forward:F4},{a.Right:F4}"));
                }
                frames++;
            }
        }
        if(frames!=n)throw new InvalidDataException("Incomplete flow series");
        var samples=windows.Select(v=>v.Summary()).ToArray();
        var payload=JsonSerializer.Serialize(new {id="motion-"+game,hz=Hz,samples});
        File.WriteAllText(js,"window.locadoraLeitura("+payload+");\n",new UTF8Encoding(false));
        int supported=samples.Count(x=>x[0]>0),reliable=samples.Count(x=>x[0]==2),direction=samples.Count(x=>x[3]!=0||x[4]!=0);
        var report=new {schema=1,game,sourceSha256=digest,annotationsSha256=Program.Hash(labelsPath),flowSha256=Program.Hash(matches),
            frames,fps,measured,analysisWidth=m.GetProperty("width").GetInt32(),focalPixels=focal,
            lensSamples=lenses,lensIqr=spread,lensQuality,summaryHz=Hz,windows=windows.Length,supported,reliable,direction,
            csvSha256=Program.Hash(csv),hash=Program.Hash(js)};
        File.WriteAllText(Path.Combine(output,"movimento.json"),JsonSerializer.Serialize(report,Program.Json));
        Console.WriteLine($"MOTION_OK {game} frames={frames} measured={measured} windows={supported} directions={direction}");
    }
}
#endif
