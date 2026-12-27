using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace helengine.demake.unreal3.ReferenceWindow;

internal sealed partial record InputClockResult {
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CaptureTiming? Timing {get;init;}
}

internal static partial class InputClock {
    static partial void AttachTiming(string inputCsv,byte[] bytes,ref InputClockResult result) {
        result=result with {Timing=CaptureTimingReader.Read(inputCsv,bytes)};
    }
}

internal sealed record PollStats(long Count, double? P50Ms, double? P95Ms, double? MaxMs);
internal sealed record CaptureTiming(string Status, string? Digest=null, PollStats? Collection=null,
    PollStats? SonyCache=null, long? RepeatedSonyReports=null, double? UtcBracketMaxMs=null,
    double? MaxUtcDriftMs=null, double? OriginWidthMs=null);

// Join timing information only to the validated sample/mark sequence. Never shift video or input clocks.
internal static class CaptureTimingReader {
    static void Require(bool ok) {
        if(!ok)throw new InvalidDataException("timing_contract");
    }
    internal static CaptureTiming? Read(string input, byte[] snapshot) {
        try {
            string path=input+".clock.jsonl";
            if(File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))return new("invalid");
            using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            Require(file.Length<=snapshot.LongLength*4+1024);
            string digest=Convert.ToHexStringLower(SHA256.HashData(file));
            file.Position=0;
            using var timing=new StreamReader(file,new UTF8Encoding(false,true));
            using var csv=new StreamReader(new MemoryStream(snapshot,false));
            return Inspect(csv,timing) with {Digest=digest};
        }
        catch(FileNotFoundException){return null;}
        catch(Exception ex) when(ex is InvalidDataException or JsonException or FormatException or InvalidOperationException
            or ArgumentException or KeyNotFoundException or OverflowException or IOException or UnauthorizedAccessException) {
            return new("invalid");
        }
    }
    static PollStats Stats(List<long> ticks,long hz) {
        if(ticks.Count==0)return new(0,null,null,null);
        ticks.Sort();
        double Ms(long n)=>Math.Round(n*1000.0/hz,4);
        double Quantile(double p)=>Ms(ticks[(int)Math.Ceiling(ticks.Count*p)-1]);
        return new(ticks.Count,Quantile(.5),Quantile(.95),Ms(ticks[^1]));
    }

    // Caller supplies the same snapshot accepted by InputClock. Source and timestamps stay private.
    internal static CaptureTiming Inspect(TextReader csv, TextReader timing) {
        Require(csv.ReadLine()==InputClock.PadHeader);
        int sourceColumn=Array.IndexOf(InputClock.PadHeader.Split(','),"pad_source");
        List<long> collection=[],ages=[];
        long hz=0,last=0,origin=0,repeated=0;
        long? previousSony=null;
        DateTimeOffset utc=default;
        double drift=0,widest=0,low=double.NegativeInfinity,high=double.PositiveInfinity;
        bool stopped=false;
        while(csv.ReadLine() is string row) {
            string line=timing.ReadLine()??throw new InvalidDataException();
            Require(line.Length<=512 && !stopped);
            using var doc=JsonDocument.Parse(line);
            var data=doc.RootElement;
            var fields=row.Split(',',sourceColumn+2);
            string kind=fields[1];
            if(kind is "mark" or "sample") {
                Require(hz>0 && data.GetArrayLength()==6 && data[0].GetInt64()==collection.Count+1);
                long ms=data[1].GetInt64(),start=data[2].GetInt64(),pad=data[3].GetInt64(),end=data[4].GetInt64();
                Require(ms==long.Parse(fields[0],CultureInfo.InvariantCulture)&&start>=last&&start<=pad&&pad<=end);
                // The original stopwatch was sampled between these QPC values, rounded down to ms.
                low=Math.Max(low,(start-origin)*1000.0/hz-ms-1);
                high=Math.Min(high,(pad-origin)*1000.0/hz-ms);
                Require(low<=high+1000.0/hz);
                collection.Add(end-start);
                long? received=null;
                if(data[5].ValueKind!=JsonValueKind.Null){
                    long age=data[5].GetInt64();
                    Require(fields[sourceColumn] is "2" or "3" or "4" && age>=0 && age<=pad-origin);
                    received=pad-age;
                    Require(previousSony==null || received>=previousSony);
                    if(previousSony==received)repeated++;
                    ages.Add(age);
                }
                previousSony=received;
                last=end;
                continue;
            }
            Require(data.GetProperty("action").GetString()==kind && data.GetProperty("count").GetInt32()==collection.Count &&
                data.GetProperty("version").GetInt32()==1 && data.EnumerateObject().Count()==7);
            long before=data.GetProperty("before").GetInt64(),after=data.GetProperty("after").GetInt64();
            long frequency=data.GetProperty("hz").GetInt64();
            var anchor=data.GetProperty("utc").GetDateTimeOffset();
            Require(before>=last&&after>=before&&frequency>0&&anchor.Offset==TimeSpan.Zero);
            if(kind=="start"){origin=before;utc=anchor;hz=frequency;}
            Require(hz==frequency && kind is "start" or "pause" or "resume" or "stop");
            widest=Math.Max(widest,(after-before)*1000.0/hz);
            drift=Math.Max(drift,Math.Abs((anchor-utc).TotalMilliseconds-(before-origin)*1000.0/hz));
            stopped=kind=="stop";
            last=after;
            previousSony=null;
        }
        Require(stopped && collection.Count>0 && timing.ReadLine()==null);
        return new("verified",null,Stats(collection,hz),Stats(ages,hz),repeated,
            Math.Round(widest,4),Math.Round(drift,4),Math.Round(Math.Max(0,high-low),4));
    }
}
