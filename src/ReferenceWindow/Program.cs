using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace helengine.demake.unreal3.ReferenceWindow;

internal sealed record Settings(string Input, string FfmpegDirectory, string? YouTubeId = null,
    string? Title = null, decimal? DeclaredDurationSeconds = null,
    bool MetadataOnly = true, decimal DurationSeconds = 600, int TimeoutSeconds = 7200, string SourceKind = "youtube");
internal sealed record Command(string Executable, string[] Arguments, int? ExitCode, bool TimedOut,
    double ElapsedSeconds, string StandardOutput, string StandardError, bool OutputTruncated);
internal sealed record FileIdentity(string Path, long Bytes, string Sha256, DateTime LastWriteTimeUtc);
internal sealed record Track(int Index, string Type, string? Codec, string? TimeBase, decimal? StartSeconds,
    decimal? DurationSeconds, string? AverageFrameRate, string? NominalFrameRate, string? FrameCount,
    string? SampleRate, int? Channels);
internal sealed record Media(decimal? StartSeconds, decimal? DurationSeconds, string? Format, Track[] Tracks, JsonElement Raw);
internal sealed class FrameBoundary {
    public int StreamIndex { get; init; }
    public long DecodedFrames { get; set; }
    public long MissingTimestamps { get; set; }
    public long MissingDurations { get; set; }
    public decimal? FirstPts { get; set; }
    public decimal? LastPts { get; set; }
    public decimal? LastFrameEnd { get; set; }
    public long FramesAtOrAfterLimit { get; set; }
    public long FramesCrossingLimit { get; set; }
}

internal static class Program {
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, PropertyNameCaseInsensitive = true };
    internal static string Hash(string path) { using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, FileOptions.SequentialScan); return Convert.ToHexStringLower(SHA256.HashData(file)); }
    internal static FileIdentity Identity(string path) { var file = new FileInfo(path); return new(path, file.Length, Hash(path), file.LastWriteTimeUtc); }
    internal static void WriteNew(string path, object value) { using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None); JsonSerializer.Serialize(file, value, Json); }
    internal static decimal? Number(string? value) => decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null;
    internal static string? Text(JsonElement item, string field) => item.TryGetProperty(field, out var v) ? v.ToString() : null;
    internal static Media Parse(string json) {
        var root = JsonSerializer.Deserialize<JsonElement>(json);
        var format = root.GetProperty("format");
        var tracks = root.GetProperty("streams").EnumerateArray().Select(s => new Track(s.GetProperty("index").GetInt32(),
            Text(s,"codec_type")!,Text(s,"codec_name"),Text(s,"time_base"),Number(Text(s,"start_time")),Number(Text(s,"duration")),
            Text(s,"avg_frame_rate"),Text(s,"r_frame_rate"),Text(s,"nb_frames"),Text(s,"sample_rate"),
            s.TryGetProperty("channels",out var channels) ? channels.GetInt32() : null)).ToArray();
        return new(Number(Text(format,"start_time")),Number(Text(format,"duration")),Text(format,"format_name"),tracks,root);
    }
    internal static async Task<Command> Run(string executable, string[] arguments, int timeout, Action<string>? line = null) {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach(var arg in arguments) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new IOException("Failed to start: " + executable);
        var clock = Stopwatch.StartNew();
        bool truncated = false;
        Exception? callbackFailure = null;
        async Task<string> Drain(StreamReader reader, bool callback) {
            var result = new StringBuilder();
            while(await reader.ReadLineAsync() is { } value) {
                if(callback && line != null) {
                    try { if(callbackFailure == null) line(value); } catch(Exception error) { callbackFailure = error; }
                    continue;
                }
                if(result.Length + value.Length < 4 * 1024 * 1024) result.AppendLine(value); else truncated = true;
            }
            return result.ToString();
        }
        var output = Drain(process.StandardOutput,true); var error = Drain(process.StandardError,false);
        bool timedOut = false;
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(timeout));
        try { await process.WaitForExitAsync(cancellation.Token); }
        catch(OperationCanceledException) { timedOut = true; process.Kill(true); await process.WaitForExitAsync(); }
        var stdout = await output; var stderr = await error;
        if(callbackFailure != null) stderr += "\nFrame reader failure: " + callbackFailure.Message;
        return new(executable,arguments,callbackFailure == null ? process.ExitCode : -1,timedOut,clock.Elapsed.TotalSeconds,stdout,stderr,truncated);
    }
    internal static void Require(bool condition, string detail) { if(!condition) throw new InvalidDataException(detail); }
    internal static void Successful(Command command) => Require(command.ExitCode == 0 && !command.TimedOut && !command.OutputTruncated,
        "External tool failed, timed out, or exceeded its output limit: " + command.Executable);
    internal static void Validate(Settings config) {
        Require(Path.IsPathFullyQualified(config.Input) && !config.Input.StartsWith("\\\\") && File.Exists(config.Input),"Input must be an existing local absolute file");
        Require(config.SourceKind is "youtube" or "user-recording","Unknown source kind");
        if(config.SourceKind == "youtube")
            Require(Regex.IsMatch(config.YouTubeId ?? "", @"\A[A-Za-z0-9_-]{11}\z", RegexOptions.CultureInvariant),"Use an 11-character YouTube ID, never a URL");
        else Require(config.YouTubeId == null,"A private recording must not have a YouTube ID");
        Require(config.Title == null || config.Title.Length <= 1000,"Title exceeds 1000 characters");
        Require(config.DeclaredDurationSeconds == null || config.DeclaredDurationSeconds > 0,"Invalid declared duration");
        Require(config.DurationSeconds > 0 && config.DurationSeconds <= 3600 && config.TimeoutSeconds is >= 1 and <= 86400,"Invalid window/timeout");
        Require(Path.IsPathFullyQualified(config.FfmpegDirectory),"FFmpeg directory must be absolute");
        foreach(var name in new[] { "ffmpeg.exe", "ffprobe.exe" }) Require(File.Exists(Path.Combine(config.FfmpegDirectory,name)),"Missing executable: " + name);
    }
    internal static void Frame(string value, Dictionary<int,FrameBoundary> frames, decimal limit) {
        var fields = new Dictionary<string,string>();
        foreach(var pair in value.Split('|').Select(x => x.Split('=',2)).Where(x => x.Length == 2)) fields[pair[0]] = pair[1];
        if(!fields.TryGetValue("stream_index",out var index)) return;
        int id = int.Parse(index,CultureInfo.InvariantCulture);
        if(!frames.TryGetValue(id,out var row)) frames.Add(id,row = new() { StreamIndex = id });
        row.DecodedFrames++;
        decimal? pts = fields.TryGetValue("best_effort_timestamp_time",out var time) ? Number(time) : null;
        decimal? duration = fields.TryGetValue("duration_time",out var length) ? Number(length) : null;
        if(pts == null) { row.MissingTimestamps++; return; }
        if(duration == null) row.MissingDurations++;
        row.FirstPts = row.FirstPts == null ? pts : Math.Min(row.FirstPts.Value,pts.Value);
        row.LastPts = row.LastPts == null ? pts : Math.Max(row.LastPts.Value,pts.Value);
        if(duration != null) row.LastFrameEnd = Math.Max(row.LastFrameEnd ?? decimal.MinValue,pts.Value + duration.Value);
        if(pts >= limit) row.FramesAtOrAfterLimit++;
        if(pts < limit && pts + duration > limit) row.FramesCrossingLimit++;
    }
    internal static async Task<int> Audit(Settings config, string output, string? configPath = null) {
        Validate(config);
        output = Path.GetFullPath(output);
        Require(!Directory.Exists(output) && !File.Exists(output),"Choose a fresh output directory");
        Directory.CreateDirectory(output);
        var commands = new List<Command>(); var gaps = new List<string>();
        FileIdentity? source = null, window = null; Media? sourceMedia = null, windowMedia = null;
        var tools = new Dictionary<string,FileIdentity>(); var boundaries = new Dictionary<int,FrameBoundary>();
        string? failure = null; bool decodePassed = false;
        int status = 1;
        async Task<Command> Execute(string name,string[] args,Action<string>? callback = null) {
            var command = await Run(Path.Combine(config.FfmpegDirectory,name),args,config.TimeoutSeconds,callback);
            commands.Add(command); Successful(command); return command;
        }
        try {
            source = Identity(config.Input);
            foreach(var name in new[] { "ffprobe.exe", "ffmpeg.exe" }) {
                tools.Add(name,Identity(Path.Combine(config.FfmpegDirectory,name)));
                await Execute(name,["-version"]);
            }
            sourceMedia = Parse((await Execute("ffprobe.exe",["-v","error","-protocol_whitelist","file","-show_format","-show_streams","-of","json",config.Input])).StandardOutput);
            Require(sourceMedia.Tracks.Any(t => t.Type == "video"),"No video track");
            if(!sourceMedia.Tracks.Any(t => t.Type == "audio")) gaps.Add("No audio track was found.");
            if(sourceMedia.DurationSeconds == null) gaps.Add("Container duration is unavailable; duration coverage is unknown.");
            else if(sourceMedia.DurationSeconds < config.DurationSeconds) gaps.Add("Source is shorter than the requested initial window.");
            if(config.DeclaredDurationSeconds != null && sourceMedia.DurationSeconds != null && Math.Abs(config.DeclaredDurationSeconds.Value-sourceMedia.DurationSeconds.Value) > 1)
                gaps.Add("Declared and observed container duration differ by more than one second; neither value is silently substituted.");
            if(!config.MetadataOnly) {
                string target = Path.Combine(output,"initial-window.mkv");
                // Copy timestamps relative to the container origin, preserving A/V offsets. No codec fallback.
                await Execute("ffmpeg.exe",["-nostdin","-n","-v","error","-threads","1","-protocol_whitelist","file","-copyts","-start_at_zero","-i",config.Input,
                    "-t",config.DurationSeconds.ToString(CultureInfo.InvariantCulture),"-map","0:v?","-map","0:a?","-c","copy",
                    "-map_metadata","-1","-map_chapters","-1","-avoid_negative_ts","disabled",target]);
                window = Identity(target);
                windowMedia = Parse((await Execute("ffprobe.exe",["-v","error","-protocol_whitelist","file","-show_format","-show_streams","-of","json",target])).StandardOutput);
                Require(sourceMedia.Tracks.Count(t => t.Type is "video" or "audio") == windowMedia.Tracks.Count(t => t.Type is "video" or "audio"),"Remux omitted a selected track");
                foreach(var kind in new[] { "video", "audio" }) Require(sourceMedia.Tracks.Where(t => t.Type == kind).Select(t => t.Codec).SequenceEqual(windowMedia.Tracks.Where(t => t.Type == kind).Select(t => t.Codec)),"Remux changed codec or track order within a media type");
                await Execute("ffprobe.exe",["-v","error","-threads","1","-protocol_whitelist","file","-show_frames","-show_entries","frame=stream_index,best_effort_timestamp_time,duration_time","-of","compact=p=0:nk=0",target],line => Frame(line,boundaries,config.DurationSeconds));
                await Execute("ffmpeg.exe",["-nostdin","-n","-v","error","-xerror","-err_detect","explode","-threads","1","-protocol_whitelist","file","-i",target,
                    "-map","0:v?","-map","0:a?","-threads","1","-f","null","NUL"]);
                decodePassed = true;
                if(boundaries.Count == 0 || boundaries.Values.Any(b => b.MissingTimestamps > 0 || b.MissingDurations > 0)) gaps.Add("Decoded frame timestamps or durations are incomplete; exact boundary coverage is unknown.");
                if(boundaries.Values.Any(b => b.FramesAtOrAfterLimit > 0 || b.FramesCrossingLimit > 0)) gaps.Add("Remux includes frames starting at or crossing the requested boundary; inspect per-track frame summaries.");
                if(windowMedia.DurationSeconds != null && Math.Abs(windowMedia.DurationSeconds.Value - config.DurationSeconds) > .1m) gaps.Add("Observed remux container duration differs from the requested duration by more than 100 ms.");
            } else gaps.Add("Metadata-only mode: no window was created or decoded.");
            Require(source == Identity(config.Input),"Source changed during measurement");
            if(window != null) Require(window == Identity(window.Path),"Window changed during measurement");
            status = gaps.Count == 0 ? 0 : 2;
        } catch(Exception error) { failure = error.GetType().Name + ": " + error.Message; status = 1; }
        WriteNew(Path.Combine(output,"receipt.json"),new {
            schema = 1, createdUtc = DateTime.UtcNow, status, config, configuration = configPath == null ? null : Identity(configPath),
            measurementTool = Identity(typeof(Program).Assembly.Location),
            source, sourceMedia, window, windowMedia, tools, commands, frameBoundaries = boundaries.Values,
            declaredDurationSeconds = config.DeclaredDurationSeconds,
            observedContainerDurationSeconds = sourceMedia?.DurationSeconds,
            windowOrigin = "Initial file timeline relative to container start; no gameplay or narrative ordering is inferred",
            requestedWindowSeconds = config.DurationSeconds, decodePassed, recoded = false,
            metadataOnly = config.MetadataOnly, gaps, failure,
            limits = new[] { "Stream copy may include reordered video frames and audio packets across the nominal cut.",
                "Container, per-stream and decoded-frame clocks are separate; declared FPS is not gameplay speed.",
                config.SourceKind == "youtube" ? "ID, title and declared duration are supplied provenance." : "Private user recording. The filename and filesystem creation time are only clock estimates.",
                "No network, GPU, game or desktop session was used. External FFmpeg/FFprobe codecs were invoked explicitly." }
        });
        Console.WriteLine($"REFERENCE_WINDOW status={status} sourceSeconds={sourceMedia?.DurationSeconds} tracks={sourceMedia?.Tracks.Length} decode={decodePassed} receipt={Path.Combine(output,"receipt.json")}");
        return status;
    }
    static async Task<int> Main(string[] args) {
        try {
#if SCENE_READER
            if(args is ["--surface-cache",var content,var cache, .. var maps]) {
                SceneFeatures.Export(content,cache,maps);
                return 0;
            }
#endif
#if LONGPLAY
            if(args is ["--locate-groups",var descriptors,var pixelsFile,var frameList,var solvedPoses]) {
                LandmarkBank.Survey(descriptors,pixelsFile,frameList,solvedPoses,true);
                return 0;
            }
            if(args is ["--search-scene",var cachePath,var groups,var film,var probes,var ranked,var lensFit]) {
                PoseSearch.Search(cachePath,groups,film,probes,ranked,lensFit);
                return 0;
            }
            if(args is ["--propagate-poses",var geometry,var selectedGroups,var trackRoot,var spansFile,var motionFile,var focalLength]) {
                LocalPoseTracker.Propagate(geometry,selectedGroups,trackRoot,spansFile,motionFile,focalLength);
                return 0;
            }
            if(args is ["--summarize-motion",var analysis,var hour,var summaryFolder]) {
                MotionSeries.Convert(analysis,hour,summaryFolder);
                return 0;
            }
            if(args is ["--locate-frames",var bank,var rawFile,var selection,var positions]) {
                LandmarkBank.Survey(bank,rawFile,selection,positions);
                return 0;
            }
            if(args is ["--visibility-atlas",var meshCache,var brush,var centers,var atlas,var focalHint]) {
                SceneRegistration.Atlas(meshCache,brush,centers,atlas,focalHint);
                return 0;
            }
            if(args is ["--register-scene",var features,var group,var framesPath,var seeds,var fitPath,var lens]) {
                SceneRegistration.Fit(features,group,framesPath,seeds,fitPath,lens);
                return 0;
            }
            if(args is ["--camera-flow",var trackSource,var flowDestination,var focal]) {
                CameraFlow.Measure(trackSource,flowDestination,double.Parse(focal,CultureInfo.InvariantCulture));
                return 0;
            }
            if(args is ["--track-video",var moviePath,var trackDirectory,var frameLimit]) {
                VideoTracks.Extract(moviePath,trackDirectory,int.Parse(frameLimit,CultureInfo.InvariantCulture));
                return 0;
            }
#endif
            if(args is ["--help"]) {
                Console.WriteLine("""
ReferenceWindow <selection.json> <fresh-directory>
--inventory <ffmpeg-dir> <fresh-report.json> <root-or-file> [root-or-file ...]
--machines <apps.json> <new-report.json>
--opening <plan.json> <ffmpeg-dir> <helvideo.py> <psxavenc.exe> <python.exe> <new-lease-directory>
--history <private-batch.json>    Local evidence only
--archive-recordings <private-batch.json>    Replicate reviewed emulator MP4s to configured destinations
--gallery <films.json> default <ffmpeg.exe> <new-directory>
--pair <pair.json> <ffmpeg-dir> <new-report.json>
--recent-captures <game-id> <since-utc> <game-input-directory> <video-directory> [video-directory ...]
--recent-tests
--clock-pair <game-id> <video> <csv> <ffmpeg-dir> <new-report.json>
--align-window <clock-pair.json> <reviewed-markers.json> <new-report.json>
--compare-motion <clock-pair.json> <csv> <motion-series.json> <ranges.json> <new-report.json>
--menu-study <selection.json> default <ffmpeg-dir> <new-private-directory>
--test <new-directory> <ffmpeg-dir>
--pair-tests <new-directory> <ffmpeg-dir>
--opening-tests <new-directory>
Optional HelenUI builds also support --vision, --vision-test and
--event-review <private-menu-study-directory> <ffmpeg-dir> <new-private-directory>
--event-tests <new-directory> <ffmpeg-dir>
""");
                return 0;
            }
            if(args is ["--inventory",var inventoryTools,var inventoryReport,.. var inventoryRoots])
                return await ReferenceInventory.Run(inventoryTools,inventoryReport,inventoryRoots);
            if(args is ["--menu-study",var study,var template,var ffDirectory,var results])
                return await MenuStudy.Run(study,template,ffDirectory,results);
            if(args is ["--pair",var pairing,var kit,var evidence])return await CapturePairs.Measure(pairing,kit,evidence);
            if(args is ["--recent-tests"])return RecentCaptures.Tests();
            if(args is ["--align-window",var pairPath,var planPath,var aligned])
                return ReviewedWindow.Run(pairPath,planPath,aligned);
            if(args is ["--compare-motion",var clockData,var samples,var series,var ranges,var moutput])
                return PadMotion.Run(clockData,samples,series,ranges,moutput);
            if(args is ["--clock-pair",var pairGame,var video,var csv,var bin,var reportFile])
                return await ClockPair.Run(pairGame,video,csv,bin,reportFile);
            if(args is ["--recent-captures",var game,var start,var csvDir,.. var videoRoots])
                return RecentCaptures.List(game,start,csvDir,videoRoots);
            if(args is ["--pair-tests",var scratchDir,var kitDir])return await CapturePairs.Test(scratchDir,kitDir);
            if(args is ["--machines",var machineList,var machineReport])return CapturePairs.Inspect(machineList,machineReport);
            if(args is ["--gallery",var catalog,var layout,var ffExe,var destination])
                return await Gallery.Run(catalog,layout,ffExe,destination);
            if(args is ["--history",var history])return await History.Run(history,false);
            if(args is ["--archive-recordings",var archive])return await History.Run(archive,true);
            if(args is ["--opening-tests",var testFolder])return OpeningTests.Run(testFolder);
            if(args is ["--opening",var plan,var dir,var script,var encoder,var python,var result])
                return await Opening.Run(plan,dir,script,encoder,python,result);
            if(args is ["--test",var folder,var tools]) return await Tests.Run(folder,tools);
#if HELENUI
#if HELEN_PROFILES
            if(args is ["--helen-hour",.. var options])return HelenHour.Run(options);
#endif
            if(args is ["--event-review",var original,var toolsDir,var review])return await EventReview.Run(original,toolsDir,review);
            if(args is ["--event-tests",var isolated,var eventKit])return await EventTests.Run(isolated,eventKit);
            if(args is ["--vision-test",var scratch,var ffmpeg]) return await VisionTests.Run(scratch,ffmpeg);
            if(args is ["--vision",var visionSelection,var receipt,var work,var cache,var report])
                return await WindowVision.Run(visionSelection,receipt,work,cache,report);
#endif
            if(args is not [var config,var output]) throw new ArgumentException("ReferenceWindow <config.json> <fresh-output-directory> | --test <fresh-directory> <ffmpeg-directory>");
            var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllBytes(config),Json) ?? throw new InvalidDataException("Null settings");
            return await Audit(settings,output,Path.GetFullPath(config));
        } catch(Exception error) { Console.Error.WriteLine("ReferenceWindow: " + error.Message); return 1; }
    }
}
