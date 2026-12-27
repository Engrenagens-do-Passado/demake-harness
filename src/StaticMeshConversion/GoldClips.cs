using System.Security.Cryptography;
using helengine.animation;
using helengine.animation.runtime;
using helengine.files;
using helengine.skinning.runtime;

namespace helengine.demake.windows;

/// <summary>Converts Studio animation samples to native HierarchyAnimationClipAsset files.</summary>
public static class GoldClips
{
    public sealed record Group(int Index, string Source, string AuthoredName, string Sha256);
    public sealed record AssetFile(string Id, string Sha256, int StorageBits, int ArithmeticBits);
    public sealed record BlendAxis(int Type, float Start, float End);
    public sealed record Controller(int Joint, int Type, float Start, float End, int Rest, int Index);
    /// <summary>One authored marker, with the source frame and the time at the clip's nominal rate.</summary>
    public sealed record SequenceEvent(int Frame, int Code, int Type, string Options, double Seconds);
    public sealed record Clip(int Sequence, string Label, int Group, int Blend, int Blends, BlendAxis[] BlendAxes,
        int Activity, int Weight, int Flags, bool Loop, int Frames, float Fps, double Duration,
        int MotionFlags, int MotionBone, float[] LinearMovementMetres, int Tracks, int PositionKeys,
        int RotationKeys, AssetFile Asset)
    {
        /// <summary>Events follow descriptor order, including coincident markers. Older metadata omitted the array.</summary>
        public SequenceEvent[] Events { get; init; } = [];
    }
    public sealed record Library(Group[] Groups, Controller[] Controllers, Clip[] Clips);

    static GoldClips() =>
        EditorAssetPayloadSerializerRegistry.Register(new HierarchyAnimationClipPayloadSerializer());

    /// <summary>The caller supplies the exact IDST bytes and the corresponding skin hierarchy in bone order.</summary>
    public static Library Convert(string mdlPath, string outputDirectory, BindJoint[] joints, byte[] model, string prefix)
    {
        if (!Path.IsPathFullyQualified(outputDirectory) || !Path.IsPathFullyQualified(mdlPath))
            throw new InvalidDataException("Expected absolute Studio input and output paths.");
        if (!prefix.EndsWith('/') || prefix.Contains('\\') || prefix.Contains(':') ||
            prefix[..^1].Split('/').Any(part=>part is "" or "." or ".."))
            throw new InvalidDataException("Expected a relative asset prefix ending in /.");
        var source = new GoldClipsReader(mdlPath, model, joints);
        var entries = new List<Clip>();
        foreach (var sequence in source.Sequences)
        {
            for (int blend = 0; blend < sequence.Blends; blend++)
            {
                using var animation = source.Sample(sequence, blend);
                // Numeric paths disambiguate repeated labels. Model data never supplies an output path.
                string path = FormattableString.Invariant($"{prefix}hanimclip/{sequence.Index:D4}-{blend}.hanimclip");
                animation.Id = CanonicalPackagedAssetPath.ValidateCanonical(path);
                var asset = WriteVerified(outputDirectory, path, animation);
                entries.Add(new(sequence.Index, sequence.Label, sequence.Group, blend, sequence.Blends,
                    sequence.BlendAxes, sequence.Activity, sequence.Weight, sequence.Flags, (sequence.Flags & 1) != 0,
                    sequence.Frames, sequence.Fps, animation.Duration, sequence.MotionFlags, sequence.MotionBone,
                    sequence.LinearMovementMetres, animation.Tracks.Length, animation.Tracks.Sum(t=>t.PositionTimes.Length),
                    animation.Tracks.Sum(t=>t.RotationTimes.Length), asset) { Events = sequence.Events.ToArray() });
            }
        }
        return new(source.Groups, source.Controllers, entries.ToArray());
    }

    static AssetFile WriteVerified(string output, string id, HierarchyAnimationClipAsset clip)
    {
        using var stream = new MemoryStream();
        EditorAssetBinarySerializer.Serialize(stream, clip);
        stream.Position = 0;
        using var check = HierarchyAnimationClipReader.Deserialize(stream);
        if (stream.Position != stream.Length || check.Duration != clip.Duration || check.Tracks.Length != clip.Tracks.Length)
            throw new InvalidDataException("HELE clip header or size mismatch.");
        for (int i = 0; i < clip.Tracks.Length; i++)
        {
            var expected = clip.Tracks[i];
            var actual = check.Tracks[i];
            if (actual.TargetPath != expected.TargetPath || actual.Interpolation != expected.Interpolation ||
                !actual.PositionTimes.AsSpan().SequenceEqual(expected.PositionTimes) ||
                !actual.RotationTimes.AsSpan().SequenceEqual(expected.RotationTimes) ||
                !actual.PositionValues.AsSpan().SequenceEqual(expected.PositionValues) ||
                !actual.RotationValues.AsSpan().SequenceEqual(expected.RotationValues) ||
                actual.ScaleTimes.Length != 0 || actual.ScaleValues.Length != 0)
                throw new InvalidDataException($"HELE pose mismatch in {id}, track {i}.");
        }
        stream.Position = 0;
        string hash = System.Convert.ToHexString(SHA256.HashData(stream));
        string path = Path.Combine(output, id);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = File.Open(path, FileMode.CreateNew, FileAccess.Write);
        stream.WriteTo(file);
        return new(id, hash, RealRepresentation.Policy.StorageBits, RealRepresentation.Policy.ArithmeticBits);
    }
}
