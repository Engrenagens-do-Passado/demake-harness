#if LONGPLAY
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using OpenCvSharp;
using OpenCvSharp.Features2D;

namespace helengine.demake.unreal3.ReferenceWindow;

// The atlas provides scale and visibility but no ordering or route. Each video
// frame must independently establish correspondences with the packaged scene.
internal sealed class LandmarkBank:IDisposable
{
    const int W=512,H=288,Length=128;
    readonly SIFT detector=SIFT.Create(550,3,.016,12,1.35);
    readonly CLAHE contrast=Cv2.CreateCLAHE(3,new Size(8,6));
    readonly Mat source=new(H,W,MatType.CV_8UC1);
    readonly Mat equalized=new();
    readonly DescriptorIndex tree;
    readonly Point3f[] world;
    readonly int[] views;
    readonly double[,] lens;
    readonly double focal;
    readonly record struct Pair(int Point,Point2f Screen,double Quality);
    internal readonly record struct Result(CameraPose Pose,double Roll,int Features,int Matches,int Inliers,int Cells,double Error,int View);

    void Extract(byte[] pixels,out KeyPoint[] keys,Mat features)
    {
        Marshal.Copy(pixels,0,source.Data,pixels.Length);
        contrast.Apply(source,equalized);
        detector.DetectAndCompute(equalized,null,out keys,features);
        if(keys.Length==0)return;
        var data=new float[Length*keys.Length];
        Marshal.Copy(features.Data,data,0,data.Length);
        // RootSIFT reduces the influence of strong specular edges.
        for(int offset=0;offset<data.Length;offset+=Length)
        {
            float total=0;
            for(int i=offset;i<offset+Length;i++)total+=data[i];
            float reciprocal=1/MathF.Max(1,total);
            for(int i=offset;i<offset+Length;i++)data[i]=MathF.Sqrt(data[i]*reciprocal);
        }
        Marshal.Copy(data,0,features.Data,data.Length);
    }

    public LandmarkBank(string atlas)
    {
        using var r=new BinaryReader(File.OpenRead(atlas));
        if(!r.ReadBytes(4).SequenceEqual("HVA1"u8.ToArray()) || r.ReadInt32()!=W || r.ReadInt32()!=H)
            throw new InvalidDataException("Bad probe format");
        focal=r.ReadDouble();
        if(!double.IsFinite(focal)||focal<10)throw new InvalidDataException("Invalid focal length");
        lens=new[,] {{focal,0,255.5},{0,focal,143.5},{0,0,1}};
        var descriptors=new List<float[]>();
        var positions=new List<Point3f>();
        var ids=new List<int>();
        byte[] pixels=new byte[W*H];
        float[] depths=new float[W*H];
        while(r.BaseStream.Position<r.BaseStream.Length)
        {
            var pose=new CameraPose(r.ReadDouble(),r.ReadDouble(),r.ReadDouble(),r.ReadDouble(),r.ReadDouble());
            var (right,down,front)=pose.Basis();
            r.BaseStream.ReadExactly(pixels);
            r.BaseStream.ReadExactly(MemoryMarshal.AsBytes(depths.AsSpan()));
            using var desc=new Mat();
            Extract(pixels,out var keys,desc);
            var batch=new float[Length*keys.Length];
            int count=0;
            for(int i=0;i<keys.Length;i++)
            {
                var q=keys[i].Pt;
                float scale=depths[(int)MathF.Round(q.Y)*W+(int)MathF.Round(q.X)];
                if(scale<=0)continue;
                var p=pose.Center+(front+right*((q.X-255.5f)/(float)focal)+down*((q.Y-143.5f)/(float)focal))/scale;
                positions.Add(new(p.X,p.Y,p.Z));
                ids.Add(descriptors.Count);
                Marshal.Copy(desc.Ptr(i),batch,count*Length,Length);
                count++;
            }
            descriptors.Add(batch[..(count*Length)]);
        }
        if(positions.Count<12)throw new InvalidDataException("Insufficient landmarks");
        world=positions.ToArray();views=ids.ToArray();
        tree=new DescriptorIndex(descriptors.SelectMany(d=>d).ToArray());
        Console.WriteLine($"LANDMARKS views={descriptors.Count} points={world.Length}");
    }

    static double Sq(Point3f a,Point3f b)
    {
        double dx=a.X-b.X,dy=a.Y-b.Y,dz=a.Z-b.Z;
        return dx*dx+dy*dy+dz*dz;
    }

    public Result Locate(byte[] pixels,bool clusters=false)
    {
        using var desc=new Mat();
        Extract(pixels,out var keys,desc);
        if(keys.Length<8)return new(default,0,keys.Length,0,0,0,0,-1);
        int k=clusters?14:6;
        int[] nearest=new int[keys.Length*k];float[] distances=new float[nearest.Length];
        var data=new float[keys.Length*Length];
        Marshal.Copy(desc.Data,data,0,data.Length);
        for(int i=0;i<keys.Length;i++)
            tree.Find(data,i*Length,nearest.AsSpan(i*k,k),distances.AsSpan(i*k,k));
        var pairs=new List<Pair>();
        for(int i=0;i<keys.Length;i++)
        {
            int b=i*k;
            int best=nearest[b];
            double d=distances[b];
            if(d>.36)continue;
            int alt=1;
            while(alt<k && Sq(world[best],world[nearest[b+alt]])<10)alt++;
            double second=alt<k?distances[b+alt]:.55;
            double ratio=d/Math.Max(.001,second);
            if(ratio>.83)continue;
            pairs.Add(new(best,keys[i].Pt,ratio+.7*d));
        }
        if(!clusters)return Solve(keys.Length,pairs,160,false);
        // Votes for different depths of a repeated wall are inconsistent
        // globally. First establish a consensus in the *same* viewpoint.
        var bestPose=Solve(keys.Length,pairs,680,true);
        var bags=new Dictionary<int,List<Pair>>();
        var totals=new Dictionary<int,double>();
        if(Grade(bestPose)<220)
        {
            Span<int> seen=stackalloc int[k];
            for(int i=0;i<keys.Length;i++)
            {
                var pt=keys[i].Pt;
                if(pt.Y>H*.91 || (pt.Y>H*.66 && pt.X>W*.48))continue;
                int count=0;
                for(int j=0;j<k;j++)
                {
                    int idx=i*k+j;
                    if(distances[idx]>.45)break;
                    int id=nearest[idx],group=views[id];
                    if(seen[..count].Contains(group))continue;
                    seen[count++]=group;
                    if(!bags.TryGetValue(group,out var bag))bags[group]=bag=[];
                    double d=distances[idx],ratio=d/Math.Max(.02,distances[i*k+k-1]);
                    double vote=Math.Exp(-7.5*d)/Math.Sqrt(j+1)*(1.1-Math.Clamp(ratio-.52,0,.8));
                    totals[group]=totals.GetValueOrDefault(group)+vote;
                    bag.Add(new(id,pt,d+ratio*.15+.006*j));
                }
            }
            foreach(var candidate in totals.OrderByDescending(x=>x.Value).Take(5))
            {
                var matches=bags[candidate.Key];
                if(matches.Count<7)continue;
                var estimate=Solve(keys.Length,matches,300,true,34);
                if(Grade(estimate)>Grade(bestPose))bestPose=estimate;
                if(Grade(bestPose)>240)break;
            }
        }
        if(Grade(bestPose)==0)return bestPose;
        return Verify(bestPose,keys,nearest,distances,k);
    }

    static double Grade(Result r)=>Math.Abs(r.Roll)<6 && Math.Abs(r.Pose.Pitch)<88 && r.Cells>=3 &&
        r.Error<3.6?r.Inliers*Math.Sqrt(r.Cells)/(1+.3*r.Error):0;

    Result Verify(Result initial,KeyPoint[] keys,int[] nearest,float[] distances,int k)
    {
        var answer=initial;
        foreach(float radius in new float[]{7,4})
        {
            var p=answer.Pose;
            var (right,down,front)=p.Basis();
            var pairs=new List<Pair>();
            var center=p.Center;
            for(int i=0;i<keys.Length;i++)
            {
                var pt=keys[i].Pt;
                if(pt.Y>H*.93)continue;
                int best=-1;
                double cost=100;
                for(int j=0;j<k;j++)
                {
                    int n=i*k+j;
                    if(distances[n]>.42)break;
                    int id=nearest[n];
                    var v=world[id];
                    var rel=new Vector3(v.X,v.Y,v.Z)-center;
                    float z=Vector3.Dot(front,rel);
                    if(z<4)continue;
                    double dx=255.5+focal*Vector3.Dot(right,rel)/z-pt.X;
                    double dy=143.5+focal*Vector3.Dot(down,rel)/z-pt.Y;
                    double r2=dx*dx+dy*dy;
                    if(r2>radius*radius)continue;
                    double score=distances[n]+.02*r2;
                    if(score<cost){best=id;cost=score;}
                }
                if(best>=0)pairs.Add(new(best,pt,cost));
            }
            var fit=Solve(keys.Length,pairs,135,true,240);
            if(Grade(fit)>Grade(answer))answer=fit;
        }
        return answer;
    }

    Result Solve(int features,List<Pair> pairs,int iterations,bool minimal,int max=90)
    {
        int count=pairs.Count;
        var none=new Result(default,0,features,count,0,0,0,-1);
        if(count<7)return none;
        var used=new HashSet<(int,int)>();
        var compact=pairs.OrderBy(x=>x.Quality).Where(x=>used.Add(((int)x.Screen.X/2,(int)x.Screen.Y/2)))
            .Take(max).ToArray();
        if(compact.Length<7)return none;
        var points=compact.Select(x=>world[x.Point]).ToArray();
        var uvs=compact.Select(x=>x.Screen).ToArray();
        using var objectPoints=Mat.FromArray(points);
        using var imagePoints=Mat.FromArray(uvs);
        using var camera=Mat.FromArray(lens);
        using var distortion=new Mat();
        using var angles=new Mat();
        using var shift=new Mat();
        using var found=new Mat();
        Cv2.SolvePnPRansac(objectPoints,imagePoints,camera,distortion,angles,shift,false,iterations,4.5f,.998,found,minimal?SolvePnPMethod.AP3P:SolvePnPMethod.EPNP);
        if(found.Empty() || !found.GetArray<int>(out var keep) || keep.Length<6)return none;
        var pts=keep.Select(i=>points[i]).ToArray();
        var uv=keep.Select(i=>uvs[i]).ToArray();
        using var subset=Mat.FromArray(pts);
        using var obs=Mat.FromArray(uv);
        Cv2.SolvePnP(subset,obs,camera,distortion,angles,shift,true,SolvePnPMethod.Iterative);
        using var transform=new Mat();
        Cv2.Rodrigues(angles,transform);
        if(!shift.GetArray<double>(out var translation) || translation.Length!=3 || transform.Rows!=3 || transform.Cols!=3)return none;
        var matrix=new double[3,3];
        for(int i=0;i<3;i++)for(int j=0;j<3;j++)matrix[i,j]=transform.At<double>(i,j);
        double Camera(int k)=>-(matrix[0,k]*translation[0]+matrix[1,k]*translation[1]+matrix[2,k]*translation[2]);
        const double deg=180/Math.PI;
        var pose=new CameraPose(Camera(0),Camera(1),Camera(2),deg*Math.Atan2(matrix[2,1],matrix[2,0]),
            deg*Math.Asin(Math.Clamp(matrix[2,2],-1,1)));
        double roll=deg*Math.Atan2(matrix[0,2],-matrix[1,2]);
        int cells=uv.Select(v=>((int)v.X/64,(int)v.Y/48)).Distinct().Count();
        int vote=keep.GroupBy(j=>views[compact[j].Point]).OrderByDescending(g=>g.Count()).First().Key;
        double square=0;
        for(int i=0;i<pts.Length;i++)
        {
            var p=pts[i];
            double Axis(int j)=>matrix[j,0]*p.X+matrix[j,1]*p.Y+matrix[j,2]*p.Z+translation[j];
            double z=Axis(2);
            if(z<=0)return none;
            double dx=Axis(0)*focal/z+255.5-uv[i].X,dy=Axis(1)*focal/z+143.5-uv[i].Y;
            square+=dx*dx+dy*dy;
        }
        if(!double.IsFinite(square))return none;
        return new(pose,roll,features,count,keep.Length,cells,Math.Sqrt(square/pts.Length),vote);
    }

    public void Dispose()
    {
        contrast.Dispose();detector.Dispose();equalized.Dispose();source.Dispose();
    }

    public static void Survey(string atlas,string input,string selected,string destination,bool clusters=false)
    {
        Cv2.SetNumThreads(1);
        var clock=Stopwatch.StartNew();
        using var bank=new LandmarkBank(atlas);
        using var stream=File.OpenRead(input);
        using var output=new StreamWriter(File.Open(destination,FileMode.CreateNew,FileAccess.Write));
        output.WriteLine("frame,x,y,z,yaw,pitch,roll,features,matches,inliers,cells,rms,view");
        int count=0,valid=0;
        var pixels=new byte[W*H];
        foreach(string line in File.ReadLines(selected))
        {
            if(string.IsNullOrWhiteSpace(line)||line.StartsWith('#'))continue;
            int frame=int.Parse(line,CultureInfo.InvariantCulture);
            stream.Position=checked(frame*(long)pixels.Length);
            stream.ReadExactly(pixels);
            var m=bank.Locate(pixels,clusters);
            var p=m.Pose;
            output.WriteLine(FormattableString.Invariant($"{frame},{p.X:F4},{p.Y:F4},{p.Z:F4},{p.Yaw:F4},{p.Pitch:F4},{m.Roll:F4},{m.Features},{m.Matches},{m.Inliers},{m.Cells},{m.Error:F4},{m.View}"));
            count++;
            if(m.Inliers>=9 && m.Cells>=4 && Math.Abs(m.Roll)<8)valid++;
            if(count%500==0)
            {
                output.Flush();
                Console.WriteLine($"SURVEY samples={count} supported={valid}");
            }
        }
        Console.WriteLine(FormattableString.Invariant($"SURVEY_OK samples={count} supported={valid} elapsed={clock.Elapsed.TotalSeconds:F2}s"));
    }
}
#endif
