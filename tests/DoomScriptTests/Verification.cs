using System.Text;
using System.Text.Json;
using helengine.demake.doomscript;

namespace DoomScriptTests;

internal static partial class Program
{
    static void Verification()
    {
        Dictionary<string, byte[]> files = new();
        VerificationItem Add(string label, string source, string function)
        {
            var item = new VerificationItem(label + ".script", label + ".json", label + ".g.cs", label + ".report.json");
            var p = Profile(function);
            var input = files[item.Source] = Bytes(source);
            var profile = files[item.Profile] = JsonSerializer.SerializeToUtf8Bytes(p, JsonSerializerOptions.Web);
            var tx = DoomScriptCompiler.Compile(input, p);
            files[item.Code] = Encoding.UTF8.GetBytes(tx.Code);
            files[item.Report] = Encoding.UTF8.GetBytes(DoomScriptVerification.Receipt(profile, tx));
            return item;
        }
        const string module = "void first(){second();} void second(){} void last(){} void skipped(){}";
        var a = Add("one", module, "first");
        var b = Add("two", module, "last");
        var c = Add("other", "void first(){}", "first");
        byte[] plan = JsonSerializer.SerializeToUtf8Bytes(new VerificationPlan(1, [a,b,c,a]), JsonSerializerOptions.Web);
        VerifiedSet Verify(byte[] data) => DoomScriptVerification.VerifySet(data, name => files[name]);
        var set = Verify(plan);
        Check(set.Items.Length==4 && set.Sources.Length==2 && set.Definitions==5 && set.Converted==4,
            "merge only identical source bytes and count reachable names once");
        var larger = set.Sources.Single(g=>g.Definitions==4);
        Check(larger.Converted.SequenceEqual(["first","last","second"]) && larger.Unselected.SequenceEqual(["skipped"]),
            "qualified definition union and remaining gap");
        Check(set.Items[0].CodeSha256==set.Items[3].CodeSha256 && set.Items[1].ReportSha256.Length==64,
            "keep duplicate profile proofs");
        var code = files[a.Code];
        files[a.Code]=[..code,10];
        Reject(()=>Verify(plan),"source mismatch");
        files[a.Code]=code;
        files[b.Report]=files[a.Report];
        Reject(()=>Verify(plan),"report mismatch");
        Reject(()=>Verify(Bytes("""{"version":1,"items":[]}""")),"verification plan");
        Reject(()=>Verify(Bytes("""{"version":1,"items":[],"items":[]}""")),"Duplicate");
        Reject(()=>Verify(Bytes("""{"version":1,"items":[{}]}""")),"Each item");
    }
}
