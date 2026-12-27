namespace helengine.demake.unreal3;

public sealed record SoundGraphAddress(string PackageSha256,int ExportId);
public sealed record SoundGraphImport(PropertyPackage Package,int Reference,string Path,string Kind);
public sealed record ResolvedSoundGraphObject(PropertyPackage Package,int ExportId,int PropertyStartOffset) {
    public string? Localization {get; init;}
}
public sealed record SoundGraphProperty(string Name,string Type,NativeName NameIdentity,NativeName TypeIdentity,NativeName? StructType,NativeName? EnumType,int ArrayIndex,int Offset,int ValueOffset,int DeclaredSize,
    string TagSha256,string ValueHex,object? Value,string? ReferencePath);
public sealed record SoundGraphLink(SoundGraphAddress From,string Property,int? Ordinal,int Offset,int Reference,
    string? Path,SoundGraphAddress? Target,string Status);
public sealed record SoundGraphWave(int Channels,int SampleRate,int? SampleDataSize,float DeclaredDuration,
    int RawFlags,int RawOffset,int PcFlags,int DeclaredOffset,int InlineOffset,int TrailingBytes,int OggBytes,string OggSha256,OggInfo Stream);
public sealed record SoundGraphNode(SoundGraphAddress Address,string Package,string PackageSha256,string ExpandedSha256,
    PackageVersion Version,string Path,string Kind,string ClassPath,string ExportSha256,int ExportOffset,int ExportBytes,
    int PropertyStartOffset,int PropertyEndOffset,SoundGraphProperty[] Properties,int NativeTailBytes,string NativeTailSha256,
    SoundGraphWave? Wave,string WaveStatus,string Evaluation);
public sealed record SoundGraphDiagnostic(SoundGraphAddress Address,string Code,string Message);
public sealed record SoundGraphClassStep(string ClassPath,string Package,string PackageSha256,string ExpandedSha256,PackageVersion Version,int ExportId,int Super,string? SuperPath);
public sealed record SoundGraph(SoundGraphAddress Root,SoundGraphNode[] Nodes,SoundGraphLink[] Links,
    SoundGraphDiagnostic[] Diagnostics,bool Complete,SoundGraphClassStep[] ClassEvidence,bool DefaultsApplied=false,bool BranchSelectionExecuted=false,bool PlaybackExecuted=false);

/// <summary>Read native audio object topology and exact serialized parameters. No random/state branch, clock, gain or omitted default is evaluated.</summary>
public sealed class SoundGraphReader
{
    static readonly HashSet<string> NativeNodeClasses=new(new[]{"SoundNode","SoundNodeAttenuation","SoundNodeAmbient","SoundNodeAmbientNonLoop","SoundNodeAmbientNonLoopToggle","SoundNodeConcatenator","SoundNodeDelay","SoundNodeDistanceCrossFade","SoundNodeDoppler","SoundNodeEnveloper","SoundNodeLooping","SoundNodeLoopingFirst","SoundNodeMixer","SoundNodeModulator","SoundNodeModulatorContinuous","SoundNodeOscillator","SoundNodeRandom","SoundNodeSwitch","SoundNodeWave","SoundNodeWaveParam"}.Select(n=>"Engine."+n),StringComparer.Ordinal);
    readonly PropertyPackage Root;
    readonly Func<SoundGraphImport,ResolvedSoundGraphObject?>? ResolveImport;
    public SoundGraphReader(PropertyPackage package,Func<SoundGraphImport,ResolvedSoundGraphObject?>? resolveImport=null)
    {Root=package;ResolveImport=resolveImport;}

    /// <summary>Offsets are mandatory export-relative schema inputs. ChildNodes requires the existing explicit object-array interpretation.</summary>
    public SoundGraph Read(int exportId,int rootPropertyStartOffset,int soundNodePropertyStartOffset,
        ObjectReferenceArrayInterpretation childNodesInterpretation,int maximumNodes=4096)
    {
        if(maximumNodes<1)throw new ArgumentOutOfRangeException(nameof(maximumNodes));
        var nodes=new List<SoundGraphNode>();var links=new List<SoundGraphLink>();var diagnostics=new List<SoundGraphDiagnostic>();
        var visited=new HashSet<SoundGraphAddress>();var active=new HashSet<SoundGraphAddress>();var classEvidence=new List<SoundGraphClassStep>();
        SoundGraphAddress Address(PropertyPackage p,int id)=>new(p.Table.Sha256,id);
        void Problem(SoundGraphAddress address,string code,string message)=>diagnostics.Add(new(address,code,message));
        ResolvedSoundGraphObject? Resolve(PropertyPackage package,int reference)
        {
            if(reference>=0)throw new InvalidDataException("Expected imported object.");var item=package.Table.Imports[-1-reference];string path=package.Table.ObjectPath(reference);
            var resolved=ResolveImport?.Invoke(new(package,reference,path,item.Kind));
            if(resolved?.Localization is string language){
                if(package.Version!=resolved.Package.Version||LocalizedSound.Find(package.Table,resolved.Package.Table,language,reference)!=resolved.ExportId)
                    throw new InvalidDataException("The localized wave is not an exact match.");
                return resolved;
            }
            if(resolved!=null && (resolved.ExportId<=0||resolved.ExportId>resolved.Package.Table.Exports.Length||resolved.Package.Table.ObjectPath(resolved.ExportId)!=path||resolved.Package.Table.Exports[resolved.ExportId-1].Kind!=item.Kind))throw new InvalidDataException("Resolved sound import does not match its original full object path and class.");return resolved;
        }
        bool IsDerivedNode(PropertyPackage package,int reference,HashSet<string> seen)
        {
            if(reference==0)return false;string path=package.Table.ObjectPath(reference);if(path=="Engine.SoundNode")return true;
            if(!seen.Add(package.Table.Sha256+"/"+reference))throw new InvalidDataException("Cyclic sound class ancestry.");
            if(reference<0){var resolved=Resolve(package,reference);return resolved!=null&&IsDerivedNode(resolved.Package,resolved.ExportId,seen);}
            var definition=package.Table.Exports[reference-1];if(definition.Kind!="Class")throw new InvalidDataException("Sound class ancestry references a non-Class export.");
            classEvidence.Add(new(path,package.Table.File,package.Table.Sha256,package.Table.ExpandedSha256,package.Version,reference,definition.Super,definition.Super==0?null:package.Table.ObjectPath(definition.Super)));return IsDerivedNode(package,definition.Super,seen);
        }
        void Visit(PropertyPackage package,int id,int start)
        {
            if(id<1||id>package.Table.Exports.Length)throw new InvalidDataException("Sound graph export out of range.");
            var address=Address(package,id);if(!visited.Add(address))return;
            if(visited.Count>maximumNodes)throw new InvalidDataException("Sound graph node limit exceeded.");active.Add(address);
            var export=package.Table.Exports[id-1];string kind=export.Kind;
            string classPath=export.Class==0?"None":package.Table.ObjectPath(export.Class);
            bool cue=kind=="SoundCue"&&classPath=="Engine.SoundCue",component=kind=="AudioComponent"&&classPath=="Engine.AudioComponent",node=!cue&&!component&&(NativeNodeClasses.Contains(classPath)||IsDerivedNode(package,export.Class,[]));
            if(!cue&&!component&&!node){if(nodes.Count==0)throw new InvalidDataException("Expected native SoundCue, AudioComponent or proven SoundNode class, got "+kind);Problem(address,"class-schema-unresolved","Cannot prove SoundNode ancestry for "+kind+"; parameters retained, children not interpreted.");}
            var tagged=package.ReadTagged(id,start);var properties=tagged.Items.Select(tag=>Property(package,id,tag)).ToArray();
            string waveStatus=kind=="SoundNodeWave"?"payload-layout-unverified":"not-a-wave";SoundGraphWave? wave=null;
            if(kind=="SoundNodeWave"){
                try{
                    var source=new SoundPackage(package).Read(id);wave=new(source.Channels,source.SampleRate,source.SampleDataSize,source.DeclaredDuration,
                        source.RawFlags,source.RawOffset,source.PcFlags,source.DeclaredOffset,source.InlineOffset,source.TrailingBytes,source.Ogg.Length,PackageTable.Hash(source.Ogg.Span),source.Stream);waveStatus="validated-vorbis-payload";
                }catch(InvalidDataException error){Problem(address,"wave-payload-unread",error.Message);}
            }
            nodes.Add(new(address,package.Table.File,package.Table.Sha256,package.Table.ExpandedSha256,package.Version,package.Table.ObjectPath(id),kind,
                export.Class==0?"None":package.Table.ObjectPath(export.Class),export.Sha256,export.Offset,export.Bytes,start,tagged.End-export.Offset,
                properties,tagged.NativeTail.Length,PackageTable.Hash(tagged.NativeTail.Span),wave,waveStatus,
                component?"Serialized component state; activation and omitted defaults unobserved":cue?"Serialized cue parameters; no playback request inferred":
                kind=="SoundNodeWave"?"Leaf payload only; no playback inferred":"All child alternatives and original parameter tags retained; native selection/state/timing unexecuted"));
            void Follow(string property,int? ordinal,int offset,int reference)
            {
                string? path=reference==0?null:package.Table.ObjectPath(reference);ResolvedSoundGraphObject? resolved=null;
                if(reference>0)resolved=new(package,reference,soundNodePropertyStartOffset);
                else if(reference<0)resolved=Resolve(package,reference);
                var target=resolved==null?null:Address(resolved.Package,resolved.ExportId);string status=reference==0?"null":resolved==null?"import-unresolved":active.Contains(target!)?"cycle":visited.Contains(target!)?"shared":"resolved";
                links.Add(new(address,property,ordinal,offset,reference,path,target,status));
                if(status=="import-unresolved")Problem(address,"import-unresolved",property+" refers to "+path);
                else if(status=="cycle")Problem(address,"cycle-unexecuted",property+" retains an original cycle to "+path);
                else if(resolved!=null)Visit(resolved.Package,resolved.ExportId,resolved.PropertyStartOffset);
            }
            string? single=cue?"FirstNode":component?"SoundCue":null;
            if(single!=null){
                var fields=tagged.Items.Where(t=>t.Name.Text==single).ToArray();
                if(fields.Length>1)throw new InvalidDataException("Ambiguous native sound reference "+single);
                if(fields.Length==0)Problem(address,"reference-not-serialized",single+" absent; no class/archetype default is supplied.");
                else {var tag=fields[0];if(tag.ArrayIndex!=0||tag.Value is not NativeObjectReference reference)throw new InvalidDataException("Invalid native sound reference "+single);Follow(single,null,tag.ValueOffset,reference.Index);}
            }
            if(node){
                var fields=tagged.Items.Where(t=>t.Name.Text=="ChildNodes").ToArray();if(fields.Length>1)throw new InvalidDataException("Ambiguous ChildNodes.");
                if(fields.Length==1){
                    var tag=fields[0];if(tag.ArrayIndex!=0)throw new InvalidDataException("Unexpected static index on ChildNodes.");
                    var array=ObjectReferenceArrayReader.Read(package,id,tag,childNodesInterpretation);
                    foreach(var item in array.Items)Follow("ChildNodes",item.Index,item.Offset,item.Reference.Index);
                }
                // A missing ChildNodes tag stays absent. It is neither a synthesized empty array nor evidence of a default-free leaf.
            }
            active.Remove(address);
        }
        Visit(Root,exportId,rootPropertyStartOffset);return new(Address(Root,exportId),nodes.ToArray(),links.ToArray(),diagnostics.ToArray(),diagnostics.Count==0,classEvidence.Distinct().ToArray());
    }
    static SoundGraphProperty Property(PropertyPackage package,int id,PropertyTag tag)
    {
        object? value=tag.Value is float number&&!float.IsFinite(number)?number.ToString("R",System.Globalization.CultureInfo.InvariantCulture):tag.Value;
        if(tag.Type.Text=="StrProperty")value=TaggedPropertyValueReader.ReadString(package,id,tag);
        string? path=tag.Value is NativeObjectReference {Index:not 0} reference?package.Table.ObjectPath(reference.Index):null;
        return new(tag.Name.Text,tag.Type.Text,tag.Name,tag.Type,tag.StructType,tag.EnumType,tag.ArrayIndex,tag.Offset,tag.ValueOffset,tag.DeclaredSize,PackageTable.Hash(tag.RawTag.Span),Convert.ToHexString(tag.RawValue.Span),value,path);
    }
}
