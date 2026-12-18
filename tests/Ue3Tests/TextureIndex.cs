using System.Text.Json;
using System.Text.Json.Nodes;
using helengine.demake.unreal3;
using helengine.demake.unreal3.Harness;

internal static partial class Program {
    static void TextureIndex(string root) {
        string source=Path.Combine(root,"texture-index-source"),index=Path.Combine(root,"texture-index");
        string report=Path.Combine(root,"decoded.json"),broken=Path.Combine(root,"broken-texture.json");
        Directory.CreateDirectory(source);
        byte[] first=TextureFixture(576,false,false),second=TextureFixture(490,false,false,false,true);
        int directory=System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(first.AsSpan(37));
        var numbered=new PropertyPackage("numbered.pkg",Change(first,directory+16,15));
        var name=numbered.ExportName(1);
        Require(name.Number==15 && name.Text=="Surface_14" && numbered.Names[name.Index]=="Surface","Lossless export FName and base value");
        Reject(()=>numbered.ExportName(0),"Export name invalid ID");
        File.WriteAllBytes(Path.Combine(source,"one.pkg"),first);
        File.WriteAllBytes(Path.Combine(source,"two.pkg"),second);
        string[] probe=["palavras","--raiz",source,"--arquivo","one.pkg","--id","1"];
        Check(1,probe);
        string words=Check(0,[..probe,"--expandir","auto","--bytes","4"]);
        Require(words.Contains("Texture2D one.Surface") && words.Contains("\"word\":0") && words.Contains("exportSha256"),"Export-relative range with provenance");
        Check(0,[..probe,"--expandir","auto"]);
        Check(1,[..probe,"--expandir","auto","--inicio","10000"]);
        Check(1,[..probe,"--expandir","auto","--bytes","4096"]);
        Check(1,[..probe[..^1],"0","--expandir","auto"]);
        Check(1,[..probe[..^1],"999","--expandir","auto"]);
        Check(0,"indice","--raiz",source,"--arquivo","*.pkg","--destino",index);
        string[] args=["textura","--raiz",source,"--indice",index,"--nome","Sur*"];
        Require(Check(0,[..args,"--saida",report,"--limite","1"]).Contains("encontrados=2 exibidos=1"),"Lookup via verified texture index");
        using var doc=JsonDocument.Parse(File.ReadAllBytes(report));
        var rows=doc.RootElement.GetProperty("matches");
        Require(rows.GetArrayLength()==2 && rows.EnumerateArray().All(row=>row.GetProperty("verifiedAgainstIndex").GetBoolean()
            && row.GetProperty("rgbaSha256").GetString()==PackageTable.Hash([10,20,30,40])),"All matching packages decoded, same data");
        string summary=Check(0,"resumo","--relatorio",report);
        Require(summary.Contains("\"uniqueImages\":1") && summary.Contains("\"decoded\":2") &&
            summary.Contains("\"PF_A8R8G8B8\":2"),"Counts references and deduplicated pixels separately");
        void Invalid(Action<JsonNode> mutate) {
            var node=JsonNode.Parse(File.ReadAllBytes(report));
            mutate(node);
            File.WriteAllText(broken,node.ToJsonString());
            Check(1,"resumo","--relatorio",broken);
        }
        Invalid(n=>n["count"]=3);
        Invalid(n=>n["examined"]=0);
        Invalid(n=>n["matches"][1]=n["matches"][0].DeepClone());
        Invalid(n=>n["matches"][0]["rgbaBytes"]=1);
        Invalid(n=>n["matches"][0]["bulkSha256"]=new string('f',64));
        Invalid(n=>n["matches"][0]["rgbaSha256"]="abc");
        Invalid(n=>n["matches"][0]["selectedMip"]=-1);
        Check(1,[..args,"--id","1"]);
        Check(1,[..args,"--mip","-1"]);
        Check(1,[..args,"--id","0"]);
        Check(1,"textura","--raiz",source);
        Check(0,[..args,"--arquivo","one.pkg","--id","1","--mip","0"]);
        Check(2,[..args,"--arquivo","two.pkg","--mip","0"]);
        string empty=Path.Combine(root,"empty-query.json");
        Check(3,"textura","--raiz",source,"--indice",index,"--nome","absent","--saida",empty);
        Check(3,"resumo","--relatorio",empty);
        File.WriteAllBytes(Path.Combine(source,"one.pkg"),Change(first,4,21<<16|576).Append((byte)1).ToArray());
        string partial=Path.Combine(root,"partial-decoding.json");
        Check(2,[..args,"--saida",partial]);
        Require(Check(2,"resumo","--relatorio",partial).Contains("\"indexMismatch\":1"),"Partial receipt groups index mismatches");
        Require(TextureSummary.Category("Default__Texture2D: Missing texture pixel format.")=="missingFormat" &&
            TextureSummary.Category("Example: Texture2D has no properties or native payload.")=="emptyExport" &&
            TextureSummary.Category("Example: No available texture mip.")=="noAvailableMip","No synthetic pixel for an empty export");
        Check(0,[..args,"--arquivo","two.pkg"]);
        File.AppendAllText(Path.Combine(index,UnrealIndex.Key("Texture2D")+".jsonl"),"tamper");
        Check(1,args);
    }
}
