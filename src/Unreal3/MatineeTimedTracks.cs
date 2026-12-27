namespace helengine.demake.unreal3;

/// <summary>One authored event or sound key. Null fields are absent, never synthesized playback defaults.</summary>
public sealed record MatineeTimedKey(int Index,int Offset,int End,string Sha256,float? Time,int? TimeBits,int? TimeOffset,
    NativeName? EventName,NativeObjectReference? Sound,float? Volume,float? Pitch,string[] Uninterpreted) {
    /// <summary>Authored object references in a verified Ak event track. These are never numeric sound bank identifiers.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public MatineeAkKey? Ak {get;init;}
    /// <summary>Explicit per-key boolean tags, including unknown lifecycle flags. No omitted flag is supplied.</summary>
    public IReadOnlyDictionary<string,bool> Flags {get;init;}=new Dictionary<string,bool>();
}

/// <summary>Exact ordered keys and declared flags. This does not schedule events, resolve cues, mix audio or invoke callbacks.</summary>
public sealed record MatineeTimedTrack(int ExportId,string Kind,string Path,int Offset,int End,string Sha256,
    NativeObjectReference ClassReference,NativeObjectReference? DeclaredClassSuper,
    MatineeTimedKey[]? Keys,IReadOnlyDictionary<string,bool> Flags,string[] Uninterpreted);

/// <summary>Read the confirmed tagged EventTrack, Sounds and AkEvents arrays without duplicating the shared struct-row parser.</summary>
public static class MatineeTimedTrackReader {
    /// <summary>Read supported event and sound exports at a consumer-proven property offset. Derived/other classes reject.</summary>
    public static MatineeTimedTrack Read(PropertyPackage package,int exportId,int taggedOffset) {
        ArgumentNullException.ThrowIfNull(package);MatineeCurveReader.RequireVersion(package.Version);
        if(exportId<=0||exportId>package.Table.Exports.Length)throw new InvalidDataException("Timed track export out of range.");
        var export=package.Table.Exports[exportId-1];
        bool ak=export.Kind=="InterpTrackAkEvent";
        if(ak && (package.Version!=new PackageVersion(801,30,false)||taggedOffset!=4))
            throw new NotSupportedException("Unverified AkEvents layout.");
        if(export.Kind is not ("InterpTrackEvent" or "InterpTrackSound" or "InterpTrackAkEvent"))throw new InvalidDataException("Unverified timed track class "+export.Kind);
        var fields=package.ReadTagged(exportId,taggedOffset);
        if(!fields.NativeTail.IsEmpty)throw new InvalidDataException("Timed track has an uninterpreted native tail.");
        string arrayName=ak?"AkEvents":export.Kind=="InterpTrackEvent"?"EventTrack":"Sounds";
        var array=Single(fields,arrayName,"ArrayProperty");
        TaggedProperties[]? rows=array==null?null:TaggedPropertyValueReader.ReadTaggedStructArray(package,exportId,array,TaggedStructInterpretation.ConfirmedTaggedProperties);
        var keys=rows==null?null:rows.Select((row,index)=>DecodeKey(package.ExpandedData.Span,row,index,export.Kind)).ToArray();
        if(ak) {
            if(keys==null)throw new InvalidDataException("Absent AkEvents array.");
            for(int i=0;i<keys.Length;i++)
                keys[i]=keys[i] with { Ak=keys[i].Ak!.Resolve(package,exportId,taggedOffset) };
        }
        var flags=fields.Items.Where(t=>t.Type.Text=="BoolProperty").ToArray();
        if(flags.Any(t=>t.Name.Number!=0||t.ArrayIndex!=0)||flags.Select(t=>t.Name.Text).Distinct(StringComparer.Ordinal).Count()!=flags.Length)
            throw new InvalidDataException("Ambiguous timed-track flags.");
        NativeObjectReference? super=export.Class>0?new(package.Table.Exports[export.Class-1].Super):null;
        return new(exportId,export.Kind,package.Table.ObjectPath(exportId),fields.Start,fields.End,
            PackageTable.Hash(package.ExpandedData.Span.Slice(fields.Start,fields.End-fields.Start)),new(export.Class),super,keys,
            flags.ToDictionary(t=>t.Name.Text,t=>(bool)t.Value!,StringComparer.Ordinal),
            fields.Items.Where(t=>t.Name.Text!=arrayName&&t.Type.Text!="BoolProperty").Select(t=>t.Name.Text).ToArray());
    }

    static PropertyTag? Single(TaggedProperties fields,string name,string type) {
        var matches=fields.Items.Where(t=>t.Name.Text==name).ToArray();if(matches.Length==0)return null;
        if(matches.Length!=1||matches[0].Name.Number!=0||matches[0].ArrayIndex!=0||matches[0].Type.Text!=type)
            throw new InvalidDataException("Ambiguous or mistyped "+name+" at "+fields.Start);
        return matches[0];
    }

    static float? Number(TaggedProperties fields,string name) {
        var tag=Single(fields,name,"FloatProperty");if(tag==null)return null;
        if(tag.Value is not float value||!float.IsFinite(value))throw new InvalidDataException("Invalid timed-key "+name);
        return value;
    }

    internal static MatineeTimedKey DecodeKey(ReadOnlySpan<byte> buffer,TaggedProperties row,int index,string kind) {
        if(kind is not ("InterpTrackEvent" or "InterpTrackSound" or "InterpTrackAkEvent")||row.Start<0||row.End<row.Start||row.End>buffer.Length||!row.NativeTail.IsEmpty)
            throw new InvalidDataException("Unverified timed-key kind or extent.");
        var timeTag=Single(row,"Time","FloatProperty");float? time=Number(row,"Time");NativeName? eventName=null;NativeObjectReference? sound=null;
        float? volume=null,pitch=null;string[] known;
        MatineeAkKey? ak=null;
        if(kind=="InterpTrackEvent") {
            var tag=Single(row,"EventName","NameProperty");
            if(tag!=null)eventName=tag.Value as NativeName??throw new InvalidDataException("Invalid event FName.");
            known=["Time","EventName"];
        } else if(kind=="InterpTrackAkEvent") {
            if(!time.HasValue || time<0)throw new InvalidDataException("Missing or negative Ak event time.");
            int Reference(string field)=>Single(row,field,"ObjectProperty")?.Value is NativeObjectReference {Index:>0} value
                ? value.Index : throw new InvalidDataException("Missing local Ak event "+field+" export.");
            ak=new MatineeAkKey(Reference("Event"),Reference("Properties"));
            if(ak.EventId==ak.KeyPropertiesId)throw new InvalidDataException("Ak key points both fields at the same object.");
            known=["Time","Event","Properties"];
        } else {
            var tag=Single(row,"Sound","ObjectProperty");
            if(tag!=null)sound=tag.Value as NativeObjectReference??throw new InvalidDataException("Invalid sound object reference.");
            volume=Number(row,"Volume");pitch=Number(row,"Pitch");known=["Time","Sound","Volume","Pitch"];
        }
        var flags=row.Items.Where(t=>t.Type.Text=="BoolProperty").ToArray();
        if(flags.Any(t=>t.Name.Number!=0||t.ArrayIndex!=0)||flags.Select(t=>t.Name.Text).Distinct(StringComparer.Ordinal).Count()!=flags.Length)
            throw new InvalidDataException("Ambiguous timed-key flags.");
        return new(index,row.Start,row.End,PackageTable.Hash(buffer.Slice(row.Start,row.End-row.Start)),time,
            time.HasValue?BitConverter.SingleToInt32Bits(time.Value):null,timeTag?.ValueOffset,eventName,sound,volume,pitch,
            row.Items.Where(t=>!known.Contains(t.Name.Text,StringComparer.Ordinal)&&t.Type.Text!="BoolProperty").Select(t=>t.Name.Text).ToArray()) {
                Ak=ak,Flags=flags.ToDictionary(t=>t.Name.Text,t=>(bool)t.Value!,StringComparer.Ordinal)
            };
    }
}
