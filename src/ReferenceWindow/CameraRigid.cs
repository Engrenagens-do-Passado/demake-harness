#if LONGPLAY
using static helengine.demake.unreal3.ReferenceWindow.CameraFlow;

namespace helengine.demake.unreal3.ReferenceWindow;

// Rigid scene fit for one *observed* frame interval. Translation is observable
// up to scale. A forward unit direction is not a player speed or a W command.
internal static class CameraRigid
{
    const double Degrees=180/Math.PI;
    internal readonly record struct Solution(double Yaw,double Pitch,double Roll,double Right,double Down,
        double Forward,double Parallax,double Error,double Support);
    readonly record struct Ray(double X,double Y,double Z)
    {
        public Ray Unit()
        {
            double length=Math.Sqrt(X*X+Y*Y+Z*Z);
            return length>1e-12?new(X/length,Y/length,Z/length):new(0,0,1);
        }
    }

    // Eliminate one unknown inverse depth per feature. A point behind the
    // observer cannot explain the flow. At the depth boundary use both axes.
    static Solution Solve(ReadOnlySpan<Sample> points,ReadOnlySpan<int> counts,double focal,Fit rotation,Ray axis)
    {
        Span<double> a=stackalloc double[30];
        Span<double> j=stackalloc double[5];
        Span<double> step=stackalloc double[5];
        Span<double> displacement=stackalloc double[points.Length];
        double yaw=rotation.Yaw*focal/Degrees,pitch=rotation.Pitch*focal/Degrees,roll=rotation.Roll*focal/Degrees;
        const int last=7;
        for(int pass=0;pass<=last;pass++)
        {
            a.Clear();
            int valid=0;
            double error=0,support=0,mass=0;
            var h=Math.Abs(axis.Y)<.97?new Ray(axis.Z,0,-axis.X).Unit():new Ray(1,-axis.X/axis.Y,0).Unit();
            var v=new Ray(axis.Y*h.Z-axis.Z*h.Y,axis.Z*h.X-axis.X*h.Z,axis.X*h.Y-axis.Y*h.X);
            double radius=pass switch {0=>2.4,1=>1.2,2=>.65,_=>.36};
            foreach(var pt in points)
            {
                double x=pt.X,y=pt.Y;
                double u=pt.U-yaw*(1+x*x)-pitch*x*y-roll*y;
                double w=pt.V-pitch*(1+y*y)-yaw*x*y+roll*x;
                double dx=x*axis.Z-axis.X,dy=y*axis.Z-axis.Y;
                double scale=Math.Max(0,(dx*u+dy*w)/Math.Max(.0001,dx*dx+dy*dy));
                double ex=u-scale*dx,ey=w-scale*dy;
                double dist=Math.Sqrt(ex*ex+ey*ey);
                double baseWeight=1/Math.Sqrt(counts[pt.Cell]);
                if(pass==last)
                {
                    mass+=baseWeight;
                    error+=Math.Min(5,dist)*baseWeight;
                    if(dist<=1.05)
                    {
                        support+=baseWeight;
                        displacement[valid++]=Math.Min(100,scale);
                    }
                    continue;
                }
                double factor=baseWeight*radius/Math.Max(dist,radius);
                if(pass>=2)factor*=Math.Min(1,4/Math.Max(4,dist));
                int dimensions=scale>0?1:2;
                for(int k=0;k<dimensions;k++)
                {
                    double nx,ny;
                    if(dimensions==1)
                    {
                        double inverseLength=1/Math.Sqrt(Math.Max(.0001,dx*dx+dy*dy));
                        nx=-dy*inverseLength;ny=dx*inverseLength;
                    }
                    else {nx=1-k;ny=k;}
                    double cross=nx*x+ny*y;
                    j[0]=nx+cross*x;
                    j[1]=ny+cross*y;
                    j[2]=nx*y-ny*x;
                    j[3]=scale*(cross*h.Z-nx*h.X);
                    j[4]=scale*(cross*v.Z-nx*v.X);
                    double target=nx*ex+ny*ey;
                    for(int i=0;i<5;i++)
                    {
                        double z=j[i]*factor;
                        for(int l=0;l<=i;l++)a[6*i+l]+=j[l]*z;
                        a[6*i+5]+=target*z;
                    }
                }
            }
            if(pass==last)
            {
                displacement[..valid].Sort();
                double parallax=valid==0?0:displacement[valid/2];
                return new(yaw*Degrees/focal,pitch*Degrees/focal,roll*Degrees/focal,axis.X,axis.Y,
                    axis.Z,parallax,error/mass,support/mass);
            }
            for(int i=0;i<5;i++)
            {
                a[i*7]+=i<3?.03:.8;
                for(int k=0;k<i;k++)a[k*6+i]=a[i*6+k];
            }
            for(int i=0;i<5;i++)
                for(int k=i+1;k<5;k++)
                {
                    double pivot=a[k*6+i]/a[i*7];
                    for(int l=i+1;l<6;l++)a[k*6+l]-=pivot*a[i*6+l];
                }
            for(int i=4;i>=0;i--)
            {
                double s=a[6*i+5];
                for(int k=i+1;k<5;k++)s-=a[i*6+k]*step[k];
                step[i]=s/a[7*i];
            }
            double damp=Math.Max(1,Math.Max(Math.Abs(step[3]),Math.Abs(step[4]))*1.5);
            yaw+=step[0]/damp;pitch+=step[1]/damp;roll+=step[2]/damp;
            double horizontal=step[3]/damp,vertical=step[4]/damp;
            axis=new Ray(axis.X+h.X*horizontal+v.X*vertical,axis.Y+h.Y*horizontal+v.Y*vertical,
                axis.Z+h.Z*horizontal+v.Z*vertical).Unit();
            if(pass>1 && Math.Abs(step[0])+Math.Abs(step[1])+Math.Abs(step[2])<.003 &&
               Math.Abs(horizontal)+Math.Abs(vertical)<.001)pass=last-1;
        }
        throw new InvalidOperationException();
    }

    internal static Solution Estimate(ReadOnlySpan<Sample> points,ReadOnlySpan<int> counts,double focal,Pair pair)
    {
        if(pair.Count<6||pair.Coverage<3)return default;
        var pin=pair.Pinned;
        var free=pair.Free;
        var rotation=new Solution(pin.Yaw,pin.Pitch,pin.Roll,0,0,0,0,pin.Error,pin.Share);
        if(pair.Count<16 || pair.Coverage<6 || pin.Error<.115 || pair.Stationary>.91)return rotation;
        var direction=new Ray(-free.Slip,-free.Rise,free.Radial*focal).Unit();
        var result=Solve(points,counts,focal,free,direction);
        if(result.Error>.32 || result.Parallax<.25 || result.Support<.81)
        {
            var seed=new Ray(0,0,Math.CopySign(1,pin.Radial));
            var other=Solve(points,counts,focal,pin,seed);
            if(other.Error-.18*other.Support<result.Error-.18*result.Support)result=other;
        }
        if(result.Error>pin.Error || (pin.Error<.42 && result.Parallax<.32) ||
           (pin.Error<.25 && result.Parallax>1.3))return rotation;
        return result;
    }
}
#endif
