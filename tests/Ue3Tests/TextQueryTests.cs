using System.Text;
using System.Text.Json;
using helengine.demake.unreal3;

internal static partial class Program {
    static void TextQueryTests(string root) {
        string logs = Path.Combine(root,"logs");
        Directory.CreateDirectory(logs);
        string file = Path.Combine(logs,"ação.log");
        File.WriteAllText(file,"Ação em C#\r\nponto 2 ação\nlinha sem termo\n",Encoding.Unicode);
        File.WriteAllText(Path.Combine(logs,"outra.cs"), "aÇãO em outra fonte");
        string all = Path.Combine(logs,"hits.json");
        string output = Check(0,"texto","--raiz",logs,"--arquivo","*.log","--termo","AÇÃO","--limite","1","--saida",all);
        Require(output.Contains(file + "(1,1)") && output.Contains("encontrados=2 exibidos=1") &&
            !output.Contains("ponto 2 ação"),"Bounded literal search");
        var matches = JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(all)).GetProperty("matches");
        Require(matches.GetArrayLength()==2 && matches[1].GetProperty("line").GetInt32()==2 &&
            matches[0].GetProperty("sha256").GetString()==PackageTable.Hash(File.ReadAllBytes(file)),"Text provenance");
        Check(1,"texto","--raiz",logs,"--termo","ação","--saida",all);
        Check(3,"texto","--raiz",file,"--termo","desconhecida");
        Check(1,"texto","--raiz",file,"--termo","abc","--termo","def");
        Check(1,"texto","--raiz",file,"--termo","abc","--limite","0");
        File.WriteAllBytes(Path.Combine(logs,"bad.cs"), [0xff,0x7e,0xff]);
        Check(2,"texto","--raiz",logs,"--termo","Ação","--arquivo","*.cs");
        string ini=Path.Combine(logs,"settings.ini");
        File.WriteAllBytes(ini,[(byte)'D',0x92,(byte)'a',0xe9]);
        Check(2,"texto","--raiz",ini,"--termo","D");
        Check(1,"texto","--raiz",ini,"--termo","D","--encoding","auto");
        string cp=Path.Combine(root,"cp1252.json");
        Check(0,"texto","--raiz",ini,"--termo","D’aé","--encoding","windows-1252","--saida",cp);
        var result=JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(cp)).GetProperty("matches")[0];
        Require(result.GetProperty("encoding").GetString()=="windows-1252" && result.GetProperty("sha256").GetString()==PackageTable.Hash(File.ReadAllBytes(ini)),
            "Explicit code page with original bytes");
        Check(3,"texto","--raiz",ini,"--termo","D’aé","--encoding","latin1");
        Check(0,"texto","--raiz",ini,"--termo","aé","--encoding","iso-8859-1");
        string bom=Path.Combine(root,"bom.json");
        Check(0,"texto","--raiz",file,"--termo","Ação","--encoding","cp1252","--saida",bom);
        Require(JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(bom)).GetProperty("matches")[0].GetProperty("encoding").GetString()=="utf-16",
            "BOM overrides an explicit fallback");
    }
}
