using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace helengine.demake.play;

public sealed record VisibleAction(double At, string Action, float Confidence, double Uncertainty, string Evidence);

/// <summary>Angular displacements during one tick in degrees, directional evidence and event onsets.
/// Axes are dimensionless. Speed, gameplay mode gating and button mapping belong to the consumer.</summary>
public readonly record struct ControlSample(double Seconds, float YawLeftDeg, float PitchUpDeg,
    float Forward, float Right, float LookSupport, float MoveSupport, string Mode, VisibleAction[] Actions);

/// <summary>Resamples measured video intervals, preserving their duration and total angular displacement.</summary>
public sealed class Controls
{
    readonly record struct Frame(float Yaw, float Pitch, float Forward, float Right, float Look, float Move, string Mode);
    readonly Frame[] frames;
    readonly VisibleAction[] actions;
    readonly int numerator, denominator;
    public string SourceSha256 { get; }
    public double Duration => (double)frames.Length * denominator / numerator;
    public double FramesPerSecond => (double)numerator / denominator;
    public IReadOnlyList<VisibleAction> Actions => actions;

    public Controls(string folder)
    {
        string guide = Path.Combine(folder, "helenui", "guia");
        using var manifest = JsonDocument.Parse(File.ReadAllText(guide + ".json"));
        using var flow = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "movimento.json")));
        using var visible = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "entradas-visiveis.json")));
        var data = manifest.RootElement;
        SourceSha256 = data.GetProperty("sourceSha256").GetString() ?? throw new InvalidDataException("Guide identity");
        numerator = data.GetProperty("numerator").GetInt32();
        denominator = data.GetProperty("denominator").GetInt32();
        int count = data.GetProperty("frames").GetInt32();
        if (data.GetProperty("schema").GetString() != "helenui-guide-v1" || numerator <= 0 || denominator <= 0 ||
            count <= 0 || count != flow.RootElement.GetProperty("frames").GetInt32() ||
            SourceSha256 != flow.RootElement.GetProperty("sourceSha256").GetString() ||
            data.GetProperty("game").GetString() != visible.RootElement.GetProperty("game").GetString())
            throw new InvalidDataException("Incompatible guide, flow and visible actions");
        using (var stream = File.OpenRead(guide + ".csv"))
            if (!Convert.ToHexString(SHA256.HashData(stream)).Equals(data.GetProperty("csvSha256").GetString(),
                    StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Guide checksum");
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        actions = visible.RootElement.GetProperty("actions").EnumerateArray()
            .Select(a => a.Deserialize<VisibleAction>(json) ?? throw new InvalidDataException("Missing action"))
            .OrderBy(a => a.At).ToArray();
        using var primary = File.OpenText(guide + ".csv");
        using var alternate = File.OpenText(Path.Combine(folder, "movimento.csv"));
        if (primary.ReadLine() != "frame,features,focal640,support,yawLeftDeg,pitchUpDeg,rollDeg,movementSupport,forward,right,down,errorPx,offset" ||
            alternate.ReadLine() != "frame,seconds,mode,points,cells,support,yawLeftDeg,pitchUpDeg,movementSupport,forwardDirection,rightDirection")
            throw new InvalidDataException("Unrecognized video measurement columns");
        frames = new Frame[count];
        for (int i = 0; i < count; i++)
        {
            var g = Row(primary, i, 13);
            var f = Row(alternate, i, 11);
            if (Math.Abs(Number(f[1]) - i / FramesPerSecond) > 0.001)
                throw new InvalidDataException($"Flow timestamp at frame {i}");
            // The two estimates share pixels. Use the independent flow pass only for missing channels.
            float look = Number(g[3]), move = Number(g[7]);
            bool guided = look > 0, moving = move > 0;
            if (!guided) look = f[6].Length > 0 && f[7].Length > 0 ? Number(f[5]) : 0;
            if (!moving) move = f[9].Length > 0 && f[10].Length > 0 ? Number(f[8]) : 0;
            frames[i] = new Frame(
                look <= 0 ? 0 : Number(guided ? g[4] : f[6]), look <= 0 ? 0 : Number(guided ? g[5] : f[7]),
                move <= 0 ? 0 : Number(moving ? g[8] : f[9]), move <= 0 ? 0 : Number(moving ? g[9] : f[10]),
                look, move, string.Intern(f[2]));
        }
        if (primary.ReadLine() != null || alternate.ReadLine() != null)
            throw new InvalidDataException("Trailing video measurements");
    }

    static string[] Row(StreamReader reader, int index, int columns)
    {
        var row = reader.ReadLine()?.Split(',');
        if (row == null || row.Length != columns || !int.TryParse(row[0], out int actual) || actual != index)
            throw new InvalidDataException($"Expected frame {index}");
        return row;
    }

    static float Number(string value)
    {
        return float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float result) && float.IsFinite(result)
            ? result : throw new InvalidDataException("Invalid video measurement " + value);
    }

    int LowerBound(double seconds)
    {
        int lo = 0, hi = actions.Length;
        while (lo < hi)
        {
            int middle = lo + (hi - lo) / 2;
            if (actions[middle].At < seconds) lo = middle + 1;
            else hi = middle;
        }
        return lo;
    }

    public ControlSample Sample(int tick, int frequency)
    {
        if (frequency <= 0) throw new ArgumentOutOfRangeException(nameof(frequency));
        long stride = (long)denominator * frequency, start = (long)tick * numerator;
        if (tick < 0 || start >= frames.Length * stride) throw new ArgumentOutOfRangeException(nameof(tick));
        long end = Math.Min(start + numerator, frames.Length * stride);
        float yaw = 0, pitch = 0, forward = 0, right = 0, look = 0, move = 0;
        for (long time = start; time < end;)
        {
            int frame = (int)(time / stride);
            long next = Math.Min(end, (frame + 1L) * stride);
            // Measurement i compares images i-1 and i. The last displayed frame has no next image.
            if (frame + 1 < frames.Length && frames[frame].Mode == frames[frame + 1].Mode)
            {
                var m = frames[frame + 1];
                float fraction = (float)(next - time) / stride;
                float weight = (float)(next - time) / (end - start);
                yaw += m.Yaw * fraction;
                pitch += m.Pitch * fraction;
                forward += m.Forward * weight;
                right += m.Right * weight;
                look += m.Look * weight;
                move += m.Move * weight;
            }
            time = next;
        }
        double seconds = (double)tick / frequency;
        int first = LowerBound(seconds), after = LowerBound(Math.Min(Duration, (tick + 1d) / frequency));
        return new ControlSample(seconds, yaw, pitch, forward, right, look, move, frames[start / stride].Mode,
            after == first ? [] : actions[first..after]);
    }
}
