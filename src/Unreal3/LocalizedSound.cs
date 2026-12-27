namespace helengine.demake.unreal3;

/// <summary>Explicit, hash-pinned localization sidecar. No filesystem or culture fallback.</summary>
public sealed class LocalizedSound {
    readonly PropertyPackage source;
    public PropertyPackage Package {get;}
    public string Language {get;}
    public int PropertyOffset {get;}
    public LocalizedSound(PropertyPackage source,PropertyPackage localized,string hash,string language,int propertyOffset) {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(localized);
        if(source.Version!=localized.Version||localized.Table.Sha256!=hash||propertyOffset<0)
            throw new InvalidDataException("Localized package version, hash or framing mismatch.");
        Prefix(source.Table,localized.Table,language);
        this.source=source;Package=localized;Language=language;PropertyOffset=propertyOffset;
    }
    static string Prefix(PackageTable from,PackageTable to,string language) {
        if(language.Length!=3||language.Any(x=>x is <'A' or >'Z'))
            throw new InvalidDataException("Select one three-letter localization suffix.");
        string name=Path.GetFileNameWithoutExtension(from.File)+"_LOC_"+language;
        if(Path.GetFileNameWithoutExtension(to.File)!=name)throw new InvalidDataException("Wrong localization package.");
        return name+".";
    }
    // Require the exact import chain, class and root package, including the virtual
    // package export inside the localization container. A matching leaf is insufficient.
    internal static int? Find(PackageTable from,PackageTable to,string language,int reference) {
        string prefix=Prefix(from,to,language);
        if(reference>=0||reference< -from.Imports.Length)throw new InvalidDataException("Expected an external import.");
        var row=from.Imports[-reference-1];
        if(row.Kind!="SoundNodeWave"||row.ClassPackage!="Engine")return null;
        string path=from.ObjectPath(reference);
        if(row.Parent>=0||from.Imports[-row.Parent-1].Kind!="Package"||from.Imports[-row.Parent-1].Parent!=0)return null;
        var candidates=to.Exports.Where(e=>e.Kind==row.Kind&&e.Name==row.Name&&e.Parent>0&&
            to.ObjectPath(e.Id)==prefix+path&&to.Exports[e.Parent-1].Kind=="Package"&&to.Exports[e.Parent-1].Parent==0&&
            e.Class<0&&to.ObjectPath(e.Class)=="Engine.SoundNodeWave").Select(e=>e.Id).ToArray();
        if(candidates.Length>1)throw new InvalidDataException("Ambiguous localized wave "+path);
        return candidates.Length==0?null:candidates[0];
    }
    public ResolvedSoundGraphObject? Resolve(SoundGraphImport import){
        if(!ReferenceEquals(import.Package,source))return null;
        var id=Find(source.Table,Package.Table,Language,import.Reference);
        return id==null?null:new(Package,id.Value,PropertyOffset){Localization=Language};
    }
}
