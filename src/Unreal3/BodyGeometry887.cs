namespace helengine.demake.unreal3;

/// <summary>Cooked PC 887/41 body and blocking brush shapes. Source units, before placement.</summary>
public static class BodyGeometry887
{
    public static BodyGeometry Read(PropertyPackage package,int exportId)
    {
        ArgumentNullException.ThrowIfNull(package);
        if(package.Version is not (887,41,false)||exportId<1||exportId>package.Table.Exports.Length)
            throw new InvalidDataException("Expected a PC 887/41 body or brush.");
        var (offset,field)=package.Table.Exports[exportId-1].Kind switch
        {
            "RB_BodySetup"=>(4,"AggGeom"),
            "BrushComponent"=>(8,"BrushAggGeom"),
            _=>throw new InvalidDataException("Expected RB_BodySetup or BrushComponent.")
        };
        var matches=package.ReadTagged(exportId,offset).Items.Where(t=>t.Name.Text==field).ToArray();
        return matches switch {
            []=>new([],[],[]),
            [{ArrayIndex:0,Name.Number:0} agg]=>BodyGeometry.ReadFields(package,exportId,agg),
            _=>throw new InvalidDataException("Ambiguous "+field)
        };
    }
}
