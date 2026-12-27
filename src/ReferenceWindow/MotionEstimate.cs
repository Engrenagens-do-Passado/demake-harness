#if LONGPLAY
using System;
using System.IO;
using System.Linq;

namespace helengine.demake.unreal3.ReferenceWindow;

// Summarize image motion independently of the annotated buttons. These units
// are estimates in camera space. In particular, magnitude is not a key press.
internal static partial class MotionSeries
{
    internal readonly record struct Motion(double Support,double Horizontal,double Vertical,double Forward,double Right,double Move);

    internal static Motion Interpret(double[] row,double focal,double fps,double lensQuality)
    {
        if(row.Length!=29 || row.Any(x=>!double.IsFinite(x)) || !double.IsFinite(focal)||focal<10||
           !double.IsFinite(fps)||fps<=0 || lensQuality is <0 or >1 || !double.IsFinite(lensQuality))
            throw new InvalidDataException("Malformed motion interval");
        // No features in either a repeated or a blank frame. Missing evidence
        // cannot distinguish waiting from a cut or a loading screen.
        if(row[0]==0 || row[2]<12 || row[3]<5 || row[4]<.01)return default;
        double points=Math.Min(1,row[2]/55),coverage=Math.Min(1,row[3]/12);
        double support=Math.Sqrt(points*coverage)*Math.Clamp((row[28]-.34)/.58,0,1)/(1+Math.Max(0,row[27]-.2)*.65);
        double h=row[20],p=row[21],roll=row[22],depth=row[26];
        if(row[5]>.8 && row[4]<4)return new(support,0,0,0,0,0);
        if(support<.16)return default;
        double planar=Math.Abs(h-row[6])+Math.Abs(p-row[7]);
        bool nearStatic=depth*fps/focal<.06;
        if(row[10]<.27 && (nearStatic || planar>.55) || Math.Abs(roll)>Math.Abs(h)*1.4+.8 && row[10]<.85)
        {
            h=row[6];p=row[7];roll=row[8];depth=0;
        }
        if(Math.Abs(h*fps)>850 || Math.Abs(p*fps)>660 || Math.Abs(roll*fps)>540 ||
           Math.Abs(h-row[6])*fps>400 || Math.Abs(p-row[7])*fps>300)return default;
        if(Math.Abs(roll)<Math.Abs(h)*.8 && Math.Abs(h)>.18)
            h=Math.CopySign(Math.Sqrt(h*h+roll*roll),h);
        double angular=support*(.60+.40*lensQuality);
        if(planar*fps>175 || row[28]<.64 || (row[5]>.35&&row[4]>4))angular*=.55;
        // A direction at infinity is unobservable. Require parallax across
        // multiple cells, a physical expansion sign and coherent local motion.
        double parallax=depth*fps/focal;
        double move=angular*Math.Clamp((parallax-.075)/.34,0,1)*Math.Clamp((row[28]-.5)/.36,0,1);
        if(Math.Abs(row[24])>.86 || row[5]>.48 || parallax>7 || row[3]<8)move=0;
        if(Math.Abs(row[25])>.65 && row[25]*row[15]<-.0008)move*=.25;
        if(Math.Abs(row[23])>.65 && row[23]*row[16]>.4)move*=.25;
        return new(angular,Math.Abs(h*fps)<1.2?0:h,Math.Abs(p*fps)<1.2?0:p,
            move==0?0:row[25],move==0?0:row[23],move);
    }

}
#endif
