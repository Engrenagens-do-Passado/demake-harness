namespace helengine.demake.unreal3;

/// <summary>
/// Offline sampler for tagged float and vector keys. Select the method only from the curve or its matching
/// ScriptStruct declaration. Pass null to reject intervals whose result would depend on a missing method.
/// This class evaluates the stored curve only. It cannot infer an actor pose, playback or camera projection.
/// </summary>
public sealed class MatineeSampler {
    readonly MatineeCurveKey[] keys;
    readonly float[] times;
    readonly int dimensions;
    readonly string? method;
    readonly string?[] modes;
    public int Components=>dimensions;
    public double FirstTime=>times[0];
    public double LastTime=>times[^1];
    public string? Method=>method;

    static void Valid(float[]? array,int n,string channel){
        if(array==null||array.Length!=n||array.Any(v=>!float.IsFinite(v)))
            throw new InvalidDataException("Missing or invalid "+channel);
    }

    public MatineeSampler(MatineeCurve curve,string? declaredMethod=null):this(curve,declaredMethod,null) { }

    /// <summary>
    /// Select only defaults established from the matching curve and point ScriptStruct declarations.
    /// Authored values win. Defaults are evaluation metadata, never fabricated serialized FName indices.
    /// Null preserves the existing rejection when an interval depends on an absent value.
    /// </summary>
    public MatineeSampler(MatineeCurve curve,string? declaredMethod,string? declaredPointMode) {
        ArgumentNullException.ThrowIfNull(curve);
        if(declaredPointMode is not (null or "CIM_Constant" or "CIM_Linear" or "CIM_CurveAuto" or "CIM_CurveUser" or "CIM_CurveBreak" or "CIM_CurveAutoClamped"))
            throw new InvalidDataException("Unsupported declared point mode "+declaredPointMode);
        method=curve.InterpMethod?.Text??declaredMethod;
        if(method is not (null or "IMT_UseBrokenTangentEval" or "IMT_UseFixedTangentEval" or "IMT_UseFixedTangentEvalAndNewAutoTangents"))
            throw new InvalidDataException("Unsupported tangent method "+method);
        dimensions=curve.StructType switch{"InterpCurveVector"=>3,"InterpCurveFloat"=>1,_=>throw new InvalidDataException("Unsupported curve type.")};
        if(curve.Uninterpreted.Length!=0||curve.Points is not {Length:>0})throw new InvalidDataException("Incomplete or extended curve.");
        keys=new MatineeCurveKey[curve.Points.Length];
        times=new float[keys.Length];
        modes=new string?[keys.Length];
        for(int i=0;i<keys.Length;i++){
            var k=curve.Points[i];
            if(k.Index!=i||k.InVal is not float t||!float.IsFinite(t)||i!=0&&t<=times[i-1]||k.Uninterpreted.Length!=0)
                throw new InvalidDataException("Key time/ordering or coverage at "+i);
            if(k.InterpMode is {Number:not 0})throw new InvalidDataException("Noncanonical point mode at "+i);
            Valid(k.OutVal,dimensions,"OutVal");
            if(k.LeaveTangent!=null)Valid(k.LeaveTangent,dimensions,"LeaveTangent");
            if(k.ArriveTangent!=null)Valid(k.ArriveTangent,dimensions,"ArriveTangent");
            keys[i]=k with {OutVal=k.OutVal!.ToArray(),LeaveTangent=k.LeaveTangent?.ToArray(),ArriveTangent=k.ArriveTangent?.ToArray()};
            times[i]=t;
            modes[i]=k.InterpMode?.Text??declaredPointMode;
        }
    }

    /// <summary>Explicit endpoint hold outside the key range. Never extrapolates or assumes a looping clock.</summary>
    public double[] EvaluateClamped(double seconds) {
        if(!double.IsFinite(seconds))throw new ArgumentOutOfRangeException(nameof(seconds));
        int lo=0,hi=keys.Length;
        while(lo<hi){int mid=lo+(hi-lo)/2;if(times[mid]<=seconds)lo=mid+1;else hi=mid;}
        if(lo==0||lo==keys.Length||seconds==times[lo-1])return Array.ConvertAll(keys[Math.Max(0,lo-1)].OutVal!,v=>(double)v);
        var a=keys[lo-1];var b=keys[lo];
        double dt=(double)times[lo]-times[lo-1],u=(seconds-times[lo-1])/dt;
        var value=new double[dimensions];
        for(int axis=0;axis<dimensions;axis++){
            double left=a.OutVal![axis],right=b.OutVal![axis];
            switch(modes[lo-1]){
                case "CIM_Constant": value[axis]=left; break;
                case "CIM_Linear": value[axis]=left+(right-left)*u; break;
                case "CIM_CurveAuto":case "CIM_CurveUser":case "CIM_CurveBreak":case "CIM_CurveAutoClamped":
                    if(a.LeaveTangent==null||b.ArriveTangent==null)throw new InvalidDataException("Missing interval tangent.");
                    double m=a.LeaveTangent[axis],n=b.ArriveTangent[axis];
                    if(method==null&&dt!=1&&(m!=0||n!=0))
                        throw new InvalidDataException("Unresolved InterpMethod changes interval "+(lo-1));
                    double scale=method=="IMT_UseBrokenTangentEval"?1:dt;
                    value[axis]=left+(right-left)*u*u*(3-2*u)+u*(1-u)*scale*((1-u)*m-u*n);
                    break;
                default:throw new InvalidDataException("Missing or unsupported interval mode at "+(lo-1));
            }
            if(!double.IsFinite(value[axis]))throw new InvalidDataException("Nonfinite interpolation.");
        }
        return value;
    }
}
