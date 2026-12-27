using System.Text.Json;
using helengine.demake.unreal3;

/// @brief Exercise the timing sidecar parser separately from audio packages or installed games.
internal static partial class Program {
    /// @brief Cover both header forms, ordered overlaps, literal key suffixes, bad intervals and partial reports.
    private static void MovieSubtitleTests(string root) {
        MovieSubtitleTrack track = MovieSubtitleTrack.Read("\uFEFF1000,0\r\n0,0\r\n10, 20, Scene[0_0]\r\n15,21,B\n10,20,A_BEEP"u8);
        Require(track.HasZeroMarker && track.Scale == 1000 && track.Intervals is [
            {Line: 3, Start: 10, End: 20, Key: "Scene[0_0]"}, {Start: 15}, {Start: 10, Key: "A_BEEP"}],
            "Timing rows retain physical order and variants");
        Require(!MovieSubtitleTrack.Read("1000,0\n0,1,Start"u8).HasZeroMarker, "Extended header without marker");
        Require(MovieSubtitleTrack.Read("30\n0,32,Start\n32,33,Start"u8).Intervals[1].Start == 32, "No rounding or deduplication");
        Reject(() => MovieSubtitleTrack.Read("1000 15000\n0,0,Tip"u8), "Loading header");
        Reject(() => MovieSubtitleTrack.Read("1\n0,0,Tip"u8), "Untimed tip");
        Reject(() => MovieSubtitleTrack.Read("0\n1,2,Key"u8), "Zero scale");
        Reject(() => MovieSubtitleTrack.Read("30\n3,2,Key"u8), "Reversed interval");
        Reject(() => MovieSubtitleTrack.Read("30\n1,2, "u8), "Missing key");
        Reject(() => MovieSubtitleTrack.Read("1000,0\n0,0"u8), "Empty track");
        Reject(() => MovieSubtitleTrack.Read("1\n1,2,A,B"u8), "Ambiguous key");
        string directory = Directory.CreateDirectory(Path.Combine(root, "movie-tracks")).FullName;
        File.WriteAllText(Path.Combine(directory, "video.txt"), "1\n1,4,A\n");
        File.WriteAllText(Path.Combine(directory, "tips.txt"), "1\n0,0,Tip");
        string report = Path.Combine(directory, "partial.json");
        Check(0, "legendas-filmes", "--raiz", directory, "--arquivo", "video.txt");
        Check(3, "legendas-filmes", "--raiz", directory, "--arquivo", "*.absent");
        Check(2, "legendas-filmes", "--raiz", directory, "--arquivo", "*.txt", "--saida", report);
        JsonElement result = JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(report));
        Require(!result.GetProperty("complete").GetBoolean() && result.GetProperty("errors").GetInt32() == 1 &&
            result.GetProperty("matches")[0].GetProperty("track").GetProperty("scale").GetInt32() == 1,
            "A failed track cannot turn a partial batch into a successful report");
    }
}
