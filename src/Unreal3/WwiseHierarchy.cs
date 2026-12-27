using System.Buffers.Binary;
namespace helengine.demake.unreal3;

public sealed record WwiseEvent(uint Id,IReadOnlyList<uint> ActionIds);
/// <summary>Raw action codes and target. Parameters are retained; timing, gain and dispatch are not evaluated.</summary>
public sealed record WwiseTargetAction(uint Id,byte Scope,byte Kind,uint TargetId,ReadOnlyMemory<byte> Parameters);
/// <summary>Confirmed source prefixes. Kind0 carries a bank-addressed extent; kind2 embedded data can be a prefetch.</summary>
public sealed record WwiseSource(uint SoundId,uint PluginId,uint StreamKind,uint SourceId,uint MediaId,ReadOnlyMemory<byte> RemainingBody,
    uint? EmbeddedBankId=null,uint? EmbeddedOffset=null,uint? EmbeddedBytes=null);
public sealed record WwiseExternalMedia(uint Id,uint LanguageId,string Location,ReadOnlyMemory<byte> Data);
public sealed record WwiseDirectMediaLink(uint EventId,uint ActionId,uint? SoundId,WwiseSource? Source,
    WwiseMedia? Embedded,IReadOnlyList<WwiseExternalMedia> External,string Status);

/// <summary>Only prefixes verified in BKHD62/65. Does not flatten containers or infer names/IDs from hashes.</summary>
public static class WwiseHierarchyReader {
    static uint U(ReadOnlyMemory<byte> bytes,int offset)=>BinaryPrimitives.ReadUInt32LittleEndian(bytes.Span[offset..]);
    static void Revision(WwiseBank bank){if(bank.Version is not (62 or 65))throw new NotSupportedException("Unverified hierarchy revision.");}
    public static WwiseEvent ReadEvent(WwiseBank bank,WwiseHircObject node){
        Revision(bank);if(node.Type!=4)throw new InvalidDataException("HIRC object is not an Event.");
        if(node.Body.Length<4)throw new InvalidDataException("Short Event vector.");uint count=U(node.Body,0);
        if(node.Body.Length!=4+4L*count)throw new InvalidDataException("Unverified Event vector extent.");
        var actions=new List<uint>();for(int i=0;i<count;i++)actions.Add(U(node.Body,4+4*i));return new(node.Id,actions.AsReadOnly());
    }
    public static WwiseTargetAction? ReadTargetAction(WwiseBank bank,WwiseHircObject node){
        Revision(bank);if(node.Type!=3)throw new InvalidDataException("HIRC object is not an Action.");
        // 03/04 is the observed direct playback-target prefix. Other action codes stay opaque.
        if(node.Body.Length<2||node.Body.Span[0]!=3||node.Body.Span[1]!=4)return null;
        if(node.Body.Length<6)throw new InvalidDataException("Truncated target action.");
        return new(node.Id,3,4,U(node.Body,2),node.Body[6..]);
    }
    public static WwiseSource? ReadSource(WwiseBank bank,WwiseHircObject node){
        Revision(bank);if(node.Type!=2)throw new InvalidDataException("HIRC object is not a Sound.");
        if(node.Body.Length<8)return null;uint plugin=U(node.Body,0),stream=U(node.Body,4);
        if(stream==0&&plugin is 0x00040001 or 0x00020001){
            if(node.Body.Length<24)throw new InvalidDataException("Truncated bank-addressed source prefix.");
            uint id=U(node.Body,8),bankId=U(node.Body,12),offset=U(node.Body,16),length=U(node.Body,20);
            var indexed=bank.Media.SingleOrDefault(m=>m.Id==id);var data=bank.Chunks.SingleOrDefault(c=>c.Tag=="DATA");
            if(bankId!=bank.Id||indexed==null||data==null||offset!=(long)data.HeaderOffset+8+indexed.RelativeOffset||length!=indexed.DeclaredBytes)
                throw new NotSupportedException("Unverified bank-addressed source extent.");
            return new(node.Id,plugin,stream,id,id,node.Body[24..],bankId,offset,length);
        }
        if(plugin!=0x00040001||stream is not (1 or 2))return null;
        if(node.Body.Length<16)throw new InvalidDataException("Truncated source prefix.");uint source=U(node.Body,8),media=U(node.Body,12);
        if(source!=media)throw new NotSupportedException("Unverified source/media ID variant.");
        return new(node.Id,plugin,stream,source,media,node.Body[16..]);
    }
    public static IReadOnlyList<WwiseDirectMediaLink> ResolveDirect(WwiseBank bank,IReadOnlyList<WwiseExternalMedia>? external=null){
        Revision(bank);external??=Array.Empty<WwiseExternalMedia>();var nodes=bank.Objects.ToDictionary(n=>n.Id);var result=new List<WwiseDirectMediaLink>();
        foreach(var evt in bank.Objects.Where(n=>n.Type==4).Select(n=>ReadEvent(bank,n)))foreach(uint id in evt.ActionIds){
            void Missing(string status,uint? sound=null)=>result.Add(new(evt.Id,id,sound,null,null,Array.Empty<WwiseExternalMedia>(),status));
            if(!nodes.TryGetValue(id,out var action)||action.Type!=3){Missing("missing-action");continue;}
            var target=ReadTargetAction(bank,action);if(target==null){Missing("unverified-action-kind");continue;}
            if(!nodes.TryGetValue(target.TargetId,out var sound)){Missing("missing-target",target.TargetId);continue;}
            if(sound.Type!=2){Missing("target-is-container-or-other-object",sound.Id);continue;}
            var source=ReadSource(bank,sound);if(source==null){Missing("unverified-source-prefix",sound.Id);continue;}
            var embedded=bank.Media.SingleOrDefault(m=>m.Id==source.MediaId);var matches=source.StreamKind==0?Array.Empty<WwiseExternalMedia>():external.Where(m=>m.Id==source.MediaId).ToArray();
            string status=matches.Length>1?"ambiguous-external-language-or-location":matches.Length==1?"external-media-resolved":embedded!=null?(source.StreamKind==0?"embedded-media-resolved":"embedded-prefix-only"):"external-media-not-supplied";
            result.Add(new(evt.Id,id,sound.Id,source,embedded,Array.AsReadOnly(matches),status));
        }return result.AsReadOnly();
    }
}
