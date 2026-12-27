#if HELEN_PROFILES && HELENUI && LONGPLAY && HELEN_CAMERA
namespace helengine.demake.unreal3.ReferenceWindow;

// Midpoint optical flow for a moving pinhole camera. The fitted disparity
// is affine in the *current pair's* grey levels. Magnitude and the disparity
// offset are nuisance variables, never a metric camera or character speed.
internal static class DepthFlow
{
    internal readonly record struct Feature(double X,double Y,double U,double V,double Near,int Cell);
    internal readonly record struct Fit(double Yaw,double Pitch,double Roll,
        double Right,double Down,double Forward,double Support,double Move,double Error,double Shift);

    // Solve the symmetric normal equations in place. Only the lower triangle
    // and last column are stored. Ill-conditioned systems give no observation.
    static bool Solve(Span<double> a,Span<double> b,int n)
    {
        for(int i=0;i<n;i++)
        {
            int r=8*i;
            for(int k=0;k<=i;k++)
            {
                double d=a[r+k];
                for(int j=0;j<k;j++)d-=a[r+j]*a[8*k+j];
                if(k<i)a[r+k]=d/a[9*k];
                else if(d>1e-8)a[r+k]=Math.Sqrt(d);
                else return false;
            }
            double v=a[r+7];
            for(int k=0;k<i;k++)v-=a[r+k]*b[k];
            b[i]=v/a[r+i];
        }
        for(int i=n-1;i>=0;i--)
        {
            for(int k=i+1;k<n;k++)b[i]-=a[8*k+i]*b[k];
            b[i]/=a[9*i];
            if(!double.IsFinite(b[i]))return false;
        }
        return true;
    }

    internal static Fit Estimate(ReadOnlySpan<Feature> pts,double focal)
    {
        if(pts.Length<24 || !(focal>0) || !double.IsFinite(focal))return default;
        Span<int> counts=stackalloc int[24];
        Span<double> cell=stackalloc double[24];
        counts.Clear();
        int occupied=0;
        double depth=0,square=0;
        foreach(var p in pts)
        {
            if(counts[p.Cell]++==0)occupied++;
            depth+=p.Near;square+=p.Near*p.Near;
        }
        double mean=depth/pts.Length;
        double sigma=Math.Sqrt(Math.Max(0,square/pts.Length-mean*mean));
        if(occupied<7 || !(sigma>=.042))return default;
        for(int i=0;i<24;i++)cell[i]=1/Math.Sqrt(Math.Max(1,counts[i]));

        Span<double> matrix=stackalloc double[56];
        Span<double> du=stackalloc double[7];
        Span<double> dv=stackalloc double[7];
        Span<double> delta=stackalloc double[7];
        double h=0,v=0,roll=0,tx=0,ty=0,tz=0,shift=.18;
        const int last=7;
        for(int pass=0;pass<=last;pass++)
        {
            // Hold the depth offset fixed during initialisation. Once there is
            // visible parallax, jointly refine the common offset and motion.
            double power=tx*tx+ty*ty+tz*tz;
            int n=pass>=3 && power>.25 ? 7:6;
            double cap=pass switch {0=>1e8,1=>2,2=>1.2,_=>.65};
            double mass=0,good=0,err=0,low=0,high=0;
            matrix.Clear();
            foreach(var p in pts)
            {
                double x=p.X,y=p.Y,d=p.Near+shift;
                double ex=x*tz-tx,ey=y*tz-ty;
                double cross=h*x+v*y;
                double u=p.U-(h+x*cross+y*roll+d*ex);
                double w=p.V-(v+y*cross-x*roll+d*ey);
                double e=u*u+w*w;
                double weight=cell[p.Cell];
                if(pass==last)
                {
                    mass+=weight;
                    err+=weight*Math.Min(Math.Sqrt(e),4);
                    if(e<=1.44)
                    {
                        good+=weight;
                        if(p.Near<=mean-.45*sigma)low+=weight;
                        if(p.Near>=mean+.45*sigma)high+=weight;
                    }
                    continue;
                }
                // Cauchy reweighting limits independent actors and residual HUD.
                weight/=1+e/(cap*cap);
                du[0]=1+x*x;du[1]=x*y;du[2]=y;du[3]=-d;du[4]=0;du[5]=x*d;du[6]=ex;
                dv[0]=x*y;dv[1]=1+y*y;dv[2]=-x;dv[3]=0;dv[4]=-d;dv[5]=y*d;dv[6]=ey;
                for(int i=0;i<n;i++)
                {
                    double wu=du[i]*weight,wv=dv[i]*weight;
                    for(int j=0;j<=i;j++)matrix[i*8+j]+=wu*du[j]+wv*dv[j];
                    matrix[i*8+7]+=wu*u+wv*w;
                }
            }
            if(pass==last)
            {
                double degrees=180/Math.PI/focal;
                double strength=good/mass;
                double coverage=Math.Min(1,occupied/14d)*Math.Min(1,pts.Length/56d);
                double spread=Math.Min(1,Math.Min(low,high)/(.13*mass))*Math.Min(1,sigma/.11);
                double error=err/mass;
                double support=strength*spread*coverage*Math.Clamp(1.2-error*.44,0,1);
                if(support<.12 || !double.IsFinite(support) ||
                   degrees*Math.Sqrt(h*h+v*v+roll*roll)>24)return default;
                double length=Math.Sqrt(power);
                double move=support*Math.Clamp((length*sigma-.12)/.6,0,1);
                return new(h*degrees,v*degrees,roll*degrees,
                    move>0?tx/length:0,move>0?ty/length:0,move>0?tz/length:0,support,move,error,shift);
            }
            if(n==7)matrix[54]+=.35;
            if(!Solve(matrix,delta,n))return default;
            h+=delta[0];v+=delta[1];roll+=delta[2];
            tx+=delta[3];ty+=delta[4];tz+=delta[5];
            if(n==7)shift=Math.Clamp(shift+Math.Clamp(delta[6],-.35,.35),0,1.25);
        }
        return default;
    }
}
#endif
