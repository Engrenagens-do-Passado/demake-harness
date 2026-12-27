using System.Text.Json;
using helengine.demake.unreal3;

/// @brief Exercise both subtitle array layouts through typed reads and the public CLI with synthetic packages.
internal static partial class Program {
    /// @brief Keep the shared package fixture's first five table slots, with a wave class at index three.
    private static readonly string[] WaveNames = ["None", "Core", "Class", "SoundNodeWave", "Voice",
        "Subtitles", "ArrayProperty", "Text", "StrProperty", "Time", "FloatProperty", "Duration",
        "LocalizedSubtitles", "LanguageExt", "bSuppressSubtitles", "BoolProperty"];

    /// @brief Build a named tag with the native zero length for inline booleans.
    private static byte[] WaveField(int name, int type, byte[] value) {
        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream);
        writer.Write(name);
        writer.Write(0);
        writer.Write(type);
        writer.Write(0);
        writer.Write(type == 15 ? 0 : value.Length);
        writer.Write(0);
        writer.Write(value);
        return stream.ToArray();
    }

    /// @brief Construct an export with the same four-byte prefix in early and later test packages.
    private static byte[] WaveFixture(int version, int licensee, byte[] fields) {
        return ValuePackage(version, licensee, [.. new byte[4], .. fields, .. new byte[8]], WaveNames);
    }

    /// @brief Use an early package to test rejection of malformed direct cues with valid enclosing tables.
    private static WaveSubtitles ReadFixture(byte[] fields) {
        PropertyPackage package = new("wave.upk", WaveFixture(536, 43, fields));
        return WaveSubtitleReader.Read(package, 1, 4);
    }

    /// @brief Check missing values, nested languages, suppression, malformed arrays and CLI failure propagation.
    private static void WaveSubtitleTests(string root) {
        byte[] end = new byte[8];
        byte[] text = WaveField(7, 8, FString("Saída 水", true));
        byte[] time = WaveField(9, 10, BitConverter.GetBytes(4.25f));
        byte[] cues = WaveField(5, 6, [2,0,0,0, .. text, .. time, .. end, .. WaveField(7, 8, FString("", false)), .. end]);
        WaveSubtitles wave = ReadFixture([.. WaveField(11, 10, BitConverter.GetBytes(1f)),
            .. WaveField(14, 15, [1,0,0,0]), .. cues]);
        Require(wave.DurationSeconds == 1 && wave.SuppressSubtitles == true && wave.LocalizedSubtitles == null &&
            wave.Subtitles is [{Text: "Saída 水", TimeSeconds: 4.25}, {Text: "", TimeSeconds: null}],
            "Preserve suppressed cues beyond audio duration and missing time");
        Require(ReadFixture([]).Subtitles == null && ReadFixture(WaveField(5, 6, new byte[4])).Subtitles.Length == 0,
            "Missing and explicitly empty subtitle lists differ");
        byte[] language = WaveField(13, 8, FString("PTB", false));
        byte[] variants = WaveField(12, 6, [2,0,0,0, .. language, .. cues, .. end, .. end]);
        byte[] source = WaveFixture(887, 41, [.. cues, .. variants]);
        PropertyPackage package = new("wave.upk", source);
        WaveSubtitles both = WaveSubtitleReader.Read(package, 1, 4);
        Require(both.Subtitles.Length == 2 && both.SuppressSubtitles == null &&
            both.LocalizedSubtitles is [{LanguageExt: "PTB", Subtitles.Length: 2}, {LanguageExt: null, Subtitles: null}],
            "Keep direct and language arrays separate without assigning missing languages");
        Reject(() => WaveSubtitleReader.Read(package, 2, 4), "Wrong export");
        Reject(() => ReadFixture([.. cues, .. cues]), "Duplicate list");
        Reject(() => ReadFixture(WaveField(5, 6, [1,0,0,0, .. text])), "Missing terminator");
        Reject(() => ReadFixture(WaveField(5, 6, [1,0,0,0, .. WaveField(9, 8, FString("4", false)), .. end])), "Wrong time type");
        Reject(() => ReadFixture(WaveField(11, 10, BitConverter.GetBytes(float.NaN))), "Invalid duration");
        string folder = Directory.CreateDirectory(Path.Combine(root, "subtitles")).FullName;
        string report = Path.Combine(folder, "tracks.json");
        File.WriteAllBytes(Path.Combine(folder, "wave.upk"), source);
        string log = Check(0, "legendas", "--raiz", folder, "--arquivo", "wave.upk", "--inicio", "4", "--saida", report);
        JsonElement hit = JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(report)).GetProperty("matches")[0];
        Require(!log.Contains("Saída") && hit.GetProperty("sourceSha256").GetString() == PackageTable.Hash(source) &&
            hit.GetProperty("data").GetProperty("localizedSubtitles")[0].GetProperty("subtitles")[0]
                .GetProperty("text").GetString() == "Saída 水", "Private text only in requested JSON");
        Check(1, "legendas", "--raiz", folder, "--arquivo", "wave.upk", "--inicio", "4", "--saida", report);
        Check(1, "legendas", "--raiz", folder, "--arquivo", "wave.upk");
        File.WriteAllBytes(Path.Combine(folder, "bad.upk"), WaveFixture(536, 43, WaveField(5, 6, [1,0,0,0])));
        Check(2, "legendas", "--raiz", folder, "--arquivo", "bad.upk", "--inicio", "4");
        File.WriteAllBytes(Path.Combine(folder, "other.upk"), ValuePackage(536, 43, new byte[12]));
        Check(3, "legendas", "--raiz", folder, "--arquivo", "other.upk", "--inicio", "4");
    }
}
