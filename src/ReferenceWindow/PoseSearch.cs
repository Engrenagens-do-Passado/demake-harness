#if LONGPLAY
using System.Diagnostics;
using System.Globalization;

namespace helengine.demake.unreal3.ReferenceWindow;

// Coarse-to-fine relocalisation for an incomplete frame. The search space is
// explicit: every hypothesis comes from a candidate in the measurement file.
// Return competing local optima so ambiguous silhouettes can be rejected.
internal static class PoseSearch
{
    static void Reduce(byte[] source,byte[] result)
    {
        int w=source.Length==512*288?512:256,h=source.Length/w;
        int j=0;
        for(int y=0;y<h;y+=2)
        for(int x=0;x<w;x+=2)
        {
            int i=y*w+x;
            result[j++]=(byte)((source[i]+source[i+1]+source[i+w]+source[i+w+1]+2)>>2);
        }
    }

    static double Rank(SceneRegistration.Match m,int level)
    {
        // A tiny patch of a single repeated texture is not a reliable view.
        double mass=m.Inliers*(1<<level)*(1<<level);
        return m.Score*Math.Clamp(Math.Sqrt(mass/1700),.25,1);
    }

    static IEnumerable<CameraPose> Distinct(IEnumerable<SceneRegistration.Match> results,int level,int count)
    {
        var best=new List<CameraPose>();
        foreach(var entry in results.OrderByDescending(m=>Rank(m,level)))
        {
            var p=entry.Pose;
            if(best.Any(b=>Math.Abs(p.X-b.X)+Math.Abs(p.Y-b.Y)+Math.Abs(p.Z-b.Z)<5*level+2 &&
               Math.Abs(Math.IEEERemainder(p.Yaw-b.Yaw,360))+Math.Abs(p.Pitch-b.Pitch)<level*2+.6))continue;
            best.Add(p);
            yield return p;
            if(best.Count==count)yield break;
        }
    }

    internal static void Search(string mesh,string group,string raw,string seeds,string result,string hint)
    {
        var ic=CultureInfo.InvariantCulture;
        var clock=Stopwatch.StartNew();
        var levels=Enumerable.Range(0,3).Select(i=>new SurfaceProjection(mesh,group,512>>i,288>>i,double.Parse(hint,ic)/(1<<i))).ToArray();
        var solvers=levels.Select(m=>new SceneRegistration(m)).ToArray();
        var frame=levels.Select(m=>new byte[m.Values.Length]).ToArray();
        using var input=File.OpenRead(raw);
        using var output=new StreamWriter(File.Open(result,FileMode.CreateNew,FileAccess.Write));
        output.WriteLine("frame,x,y,z,yaw,pitch,score,features,inliers,rms");
        var candidates=new List<CameraPose>();
        int current=-1,locks=0,rows=0,frames=0;
        void Estimate()
        {
            if(candidates.Count==0)return;
            input.Position=(long)current*frame[0].Length;
            input.ReadExactly(frame[0]);
            for(int k=0;k<=2;k++)
            {
                if(k>0)Reduce(frame[k-1],frame[k]);
                solvers[k].Frame(frame[k]);
            }
            var coarse=candidates.Select(p=>solvers[2].Align(p,3,0,locks));
            var medium=Distinct(coarse,2,18).Select(p=>solvers[1].Align(p,10,9,locks));
            var fine=Distinct(medium,1,5).Select(p=>solvers[0].Align(p,12,13,locks));
            foreach(var m in fine.OrderByDescending(r=>Rank(r,0)))
            {
                var d=m.Pose;
                output.WriteLine(FormattableString.Invariant($"{current},{d.X:F4},{d.Y:F4},{d.Z:F4},{d.Yaw:F4},{d.Pitch:F4},{m.Score:F5},{m.Candidates},{m.Inliers},{m.Error:F4}"));
            }
            output.Flush();
            candidates.Clear();
            frames++;
            if(frames%20==0)Console.WriteLine($"SEARCH frames={frames} candidates={rows}");
        }
        foreach(string row in File.ReadLines(seeds))
        {
            if(row.StartsWith('#')||string.IsNullOrWhiteSpace(row))continue;
            var p=row.Split(',').Select(x=>double.Parse(x,ic)).ToArray();
            if(p.Length!=7||p.Any(x=>!double.IsFinite(x))||p[0]<0||p[0]%1!=0||p[6] is <0 or >31||p[6]%1!=0)
                throw new InvalidDataException("Use frame,x,y,z,yaw,pitch,locks in frame groups");
            int n=checked((int)p[0]);
            if(current!=n)
            {
                Estimate();
                current=n;
                locks=(int)p[6];
            }
            if(p[6]!=locks)throw new InvalidDataException("Mixed constraints for the same frame");
            if(candidates.Count>100000)throw new InvalidDataException("Excessive search space");
            candidates.Add(new(p[1],p[2],p[3],p[4],p[5]));
            rows++;
        }
        Estimate();
        Console.WriteLine(FormattableString.Invariant($"SEARCH_OK frames={frames} candidates={rows} time={clock.Elapsed.TotalSeconds:F2}s scene={levels[0].Revision}"));
    }
}
#endif
