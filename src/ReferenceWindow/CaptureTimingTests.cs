using System.Text.Json;

namespace helengine.demake.unreal3.ReferenceWindow;

internal static class CaptureTimingTests {
    internal static int Run(string test) {
        var root=Path.Combine(test,"clock");
        Directory.CreateDirectory(root);
        string source=Path.Join(root,"20261218-0100000000000Z-synthetic.csv");
        var header=InputClock.PadHeader.Split(',');
        string Row(int ms,string kind,bool pad=false) {
            string[] fields=Enumerable.Repeat("0",header.Length).ToArray();
            fields[0]=ms.ToString(System.Globalization.CultureInfo.InvariantCulture);
            fields[1]=kind;
            if(pad){
                fields[Array.IndexOf(header,"pad_source")]="3";
                fields[Array.IndexOf(header,"pad_slot")]="1";
            }
            return string.Join(',',fields);
        }
        var utc=new DateTimeOffset(2026,12,18,1,0,0,TimeSpan.Zero);
        string Anchor(string action,int count,int time)=>JsonSerializer.Serialize(new {
            version=1,action,count,utc=utc.AddMilliseconds(time).UtcDateTime,before=1000+time,after=1000+time,hz=1000});
        var samples=new[]{Anchor("start",0,0),"[1,10,1010,1011,1012,3]","[2,15,1015,1015,1015,7]",
            Anchor("pause",2,20),Anchor("resume",2,110),"[3,110,1110,1112,1113,null]",Anchor("stop",3,160)};
        using(var create=new StreamWriter(new FileStream(source,FileMode.CreateNew,FileAccess.Write))){
            foreach(string s in new[]{InputClock.PadHeader,Row(0,"start"),Row(10,"sample",true),Row(15,"mark",true),
                Row(20,"pause"),Row(110,"resume"),Row(110,"sample"),Row(160,"stop")})create.WriteLine(s);
        }
        string path=source+".clock.jsonl";
        InputClockResult Read()=>InputClock.Measure(source,"synthetic",utc,30);
        int count=0;
        void Check(bool ok){Program.Require(ok,"Capture timing test "+count);count++;}
        var original=Read();
        Check(original.StructurallyValid&&original.Timing==null&&!JsonSerializer.Serialize(original).Contains("Timing"));
        string all=string.Join('\n',samples);
        using(var first=new StreamWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write)))first.WriteLine(all);
        var ok=Read();
        Check(ok.Timing is {Status:"verified",Collection:{Count:3,P95Ms:3},SonyCache:{Count:2,P50Ms:3,MaxMs:7},
            RepeatedSonyReports:1,MaxUtcDriftMs:0,OriginWidthMs:1}&&ok.Sha256==original.Sha256);
        foreach(string invalid in new[]{
            all.Replace("1011,1012","1011,1009"),all.Replace("1,10,1010","2,10,1010"),
            all.Replace("1,10,1010","1,11,1010"),all.Replace("1012,3","1012,-1"),
            all.Replace("1012,3","1012,99"),all.Replace("1113,null","1113,5"),
            all.Replace("1110,1112,1113","1119,1120,1121"),all.Replace("resume","pause"),
            all.Replace("\"hz\":1000","\"hz\":0"),all.Replace("1015,7","1015,9"),
            string.Join('\n',samples[..^1]),all+"\n[]","null","{}","truncated"
        }) {
            File.WriteAllText(path,invalid);
            var bad=Read();
            Check(bad.Timing is {Status:"invalid",Collection:null} && bad.StructurallyValid &&
                bad.InputStartOffsetVideoSeconds==original.InputStartOffsetVideoSeconds && bad.Sha256==original.Sha256);
        }
        return count;
    }
}
