using System.Globalization;
using System.IO.Enumeration;
using System.Text;
using System.Text.Json;

namespace helengine.demake.unreal3.Harness;

public sealed class Options {
    readonly Dictionary<string, string> Values = new(StringComparer.Ordinal);
    public Options(string[] args, params string[] accepted) {
        for (int i = 1; i < args.Length; i += 2) {
            var key = args[i];
            if (!accepted.Contains(key) || i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i+1]) ||
                !Values.TryAdd(key, args[i+1])) throw new ArgumentException("Parâmetro inválido, repetido ou sem valor " + key);
        }
    }
    public string Need(string key) => Get(key) ?? throw new ArgumentException("Informe " + key);
    public string Get(string key, string fallback = null) => Values.GetValueOrDefault(key, fallback);
    public int Limit {
        get {
            if (!int.TryParse(Get("--limite", "10"), NumberStyles.None, CultureInfo.InvariantCulture, out int value) ||
                value < 1 || value > 1000) throw new ArgumentException("--limite deve estar entre 1 e 1000.");
            return value;
        }
    }
    public static bool Matches(string pattern, string value) =>
        pattern == null || FileSystemName.MatchesSimpleExpression(pattern, value, ignoreCase:true);
}

/// <summary>Only a small page goes to stdout. Optional local JSON retains all hits without buffering them in memory.</summary>
public sealed class Results : IDisposable {
    readonly int Limit;
    readonly string PathOut;
    readonly Utf8JsonWriter Writer;
    readonly FileStream FileOut;
    public long Count { get; private set; }
    public int Errors { get; private set; }
    int Printed;
    readonly List<string> Diagnostics = new();
    bool Finished;
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public Results(Options options, string kind) {
        Limit = options.Limit;
        if (options.Get("--saida") is not string output) return;
        PathOut = Path.GetFullPath(output);
        Directory.CreateDirectory(Path.GetDirectoryName(PathOut));
        FileOut = new FileStream(PathOut, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        Writer = new Utf8JsonWriter(FileOut);
        Writer.WriteStartObject();
        Writer.WriteString("query",kind);
        Writer.WriteStartArray("matches");
    }
    public bool IsOutput(string file) => string.Equals(file,PathOut,StringComparison.OrdinalIgnoreCase);
    public void Hit<T>(T hit, string line) {
        Count++;
        if (Printed < Limit) {
            Console.WriteLine(Safe(line));
            Printed++;
        }
        if (Writer != null) {
            JsonSerializer.Serialize(Writer, hit, Json);
            if (Writer.BytesPending>=131072) Writer.Flush();
        }
    }
    public void Failed(string detail) {
        if (Writer != null) Diagnostics.Add(detail);
        if (++Errors <= Limit) Console.Error.WriteLine(Safe(detail));
    }
    public int Complete(int examined, string provenance) {
        Writer?.WriteEndArray();
        Writer?.WriteNumber("count", Count);
        Writer?.WriteNumber("examined", examined);
        Writer?.WriteNumber("errors", Errors);
        Writer?.WriteString("provenance",provenance);
        if (Writer != null) {
            Writer.WritePropertyName("diagnostics");
            JsonSerializer.Serialize(Writer,Diagnostics,Json);
            Writer.WriteBoolean("complete",Errors == 0);
            Writer.WriteEndObject();
        }
        Finished = true;
        Writer?.Flush();
        Console.WriteLine($"BUSCA examinados={examined} encontrados={Count} exibidos={Printed} erros={Errors} fonte={provenance}" +
            (PathOut == null ? "" : " arquivo=" + PathOut));
        return Errors != 0 ? 2 : Count == 0 ? 3 : 0;
    }
    static string Safe(string value) => string.Concat(value.Select(c => char.IsControl(c) ? ' ' : c));
    public void Dispose() {
        if (!Finished && Writer != null && Writer.CurrentDepth == 2) {
            Writer.WriteEndArray();
            Writer.WriteBoolean("complete",false);
            Writer.WriteEndObject();
        }
        Writer?.Dispose();
        FileOut?.Dispose();
    }
}
