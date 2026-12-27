using System.Globalization;
using System.Text.RegularExpressions;
using System.Text.Json;

namespace helengine.demake.unreal3.ReferenceWindow;

internal static class RecentCaptures {
    internal static bool Video(string name)=>Path.GetExtension(name).ToLowerInvariant() is ".mkv" or ".mp4" or ".mov" or ".ts" or ".flv";
    internal static DateTimeOffset? LocalStart(string name) {
        if(!Video(name))return null;
        if(!DateTime.TryParseExact(Path.GetFileNameWithoutExtension(name),"yyyy-MM-dd HH-mm-ss",
            CultureInfo.InvariantCulture,DateTimeStyles.None,out var t))return null;
        if(TimeZoneInfo.Local.IsInvalidTime(t)||TimeZoneInfo.Local.IsAmbiguousTime(t))return null;
        return new DateTimeOffset(t,TimeZoneInfo.Local.GetUtcOffset(t)).ToUniversalTime();
    }
    internal static int List(string game,string since,string input,string[] roots) {
        if(!Regex.IsMatch(game,"^[a-z0-9-]+$")||roots.Length==0||!DateTimeOffset.TryParseExact(since,"yyyy-MM-dd'T'HH:mm:ss'Z'",
           CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out var start))
            throw new ArgumentException("Use a game id and a UTC timestamp with seconds.");
        int missing=0;
        foreach(string path in new[]{input}.Concat(roots).Distinct(StringComparer.OrdinalIgnoreCase)) {
            bool csv=path.Equals(input,StringComparison.OrdinalIgnoreCase);
            if(!Path.IsPathFullyQualified(path)||path.StartsWith(@"\\",StringComparison.Ordinal))throw new ArgumentException("Local paths required.");
            if(!Directory.Exists(path)){Console.WriteLine($"UNAVAILABLE {path}");missing++;continue;}
            var files=new DirectoryInfo(path).EnumerateFiles("*",new EnumerationOptions{
                IgnoreInaccessible=false,RecurseSubdirectories=false,AttributesToSkip=FileAttributes.ReparsePoint})
                .Where(f=>csv?InputClock.FilenameUtc(f.Name,game)!=null:Video(f.Name))
                .Where(f=>f.LastWriteTimeUtc>=start.UtcDateTime||f.CreationTimeUtc>=start.UtcDateTime)
                .OrderByDescending(f=>f.LastWriteTimeUtc).ToArray();
            Console.WriteLine($"{(csv?"INPUT":"VIDEO")} candidates={files.Length} directory={path}");
            foreach(var file in files.Take(20)){
                DateTimeOffset? named=csv?InputClock.FilenameUtc(file.Name,game):LocalStart(file.Name);
                Console.WriteLine(JsonSerializer.Serialize(new{file.Name,file.Length,file.CreationTimeUtc,file.LastWriteTimeUtc,named}));
            }
        }
        return missing==roots.Length+1?2:0;
    }
    internal static int Tests() {
        if(LocalStart("2026-12-19 15-01-35.mkv")==null||LocalStart("2026-12-32 10-38-33.mp4")!=null||
            Video("demo.txt")||LocalStart("2026-12-19 15-01-35.exe")!=null||!Video("test.MP4")||
            InputClock.FilenameUtc("20261219-1501350000000Z-foo.csv","bar")!=null)throw new InvalidDataException("Wrong candidate");
        ClockPair.Tests();
        ReviewedWindow.Tests();
        PadMotion.Tests();
        Console.WriteLine($"RECENT_TESTS_OK clock={InputClockTests.Run()}");return 0;
    }
}
