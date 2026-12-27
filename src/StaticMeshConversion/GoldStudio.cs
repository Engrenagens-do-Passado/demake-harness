using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using helengine.files;
using helengine.skinning.runtime;

namespace helengine.demake.windows;

public sealed partial class WindowsLibrary
{
    const int StudioHeaderSize = 244;

    /// <summary>Imports a little-endian Studio v10 body with all its selectable body parts and skin families.</summary>
    public static string ConvertStudio(string mdlPath, string outputDirectory, bool includeClips = true)
    {
        Check(BitConverter.IsLittleEndian && Path.IsPathFullyQualified(mdlPath) &&
              Path.IsPathFullyQualified(outputDirectory) && !Path.Exists(outputDirectory),
              "Use an absolute MDL file and a new absolute package directory on a little-endian host");
        return ImportStudio(mdlPath,outputDirectory,includeClips);
    }

    static string StudioStem(string file)
    {
        string stem = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
        Check(stem.Length is > 0 and <= 128 && stem.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '(' or ')') &&
              Path.GetExtension(file).Equals(".mdl",StringComparison.OrdinalIgnoreCase) &&
              Path.GetFileName(file) == file, "Unsupported Studio .mdl filename");
        return stem;
    }

    static string ImportStudio(string mdlPath, string outputDirectory, bool includeClips)
    {
        string stem = StudioStem(Path.GetFileName(mdlPath));
        string prefix = CanonicalPackagedAssetPath.Normalize($"studio/{stem}") + "/";
        var library = new WindowsLibrary(outputDirectory);
        byte[] model = library.ReadStudioSource(mdlPath);
        var joints = StudioJoints(model);
        var hitboxes = StudioHitboxes(model,joints.Length);
        byte[] pixels = model;
        if (I(model,180) == 0)
        {
            // Only the sibling derived from the supplied filename may supply external texture data.
            string directory = Path.GetDirectoryName(mdlPath)!;
            string file = stem + "t.mdl";
            string[] matches = Directory.EnumerateFiles(directory)
                .Where(path => Path.GetFileName(path).Equals(file,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            Check(matches.Length == 1 && (File.GetAttributes(matches[0]) & FileAttributes.ReparsePoint) == 0,
                  $"Expected a single local Studio texture companion named {file}");
            pixels = library.ReadStudioSource(matches[0]);
            Check(I(pixels,140) == 0 && I(pixels,204) == 0, "Expected a texture-only Studio companion");
        }

        Directory.CreateDirectory(Path.Combine(outputDirectory,prefix,"hmodel"));
        Directory.CreateDirectory(Path.Combine(outputDirectory,prefix,"hmat"));
        var textures = library.StudioTextures(pixels,prefix,out int[][] families);
        var models = library.StudioModels(model,prefix,joints,textures,families,out int triangles);
        var clips = includeClips ? GoldClips.Convert(mdlPath,outputDirectory,joints,model,prefix) : null;
        string metadata = prefix + "studio.htext";
        var summary = new {
            format = "IDST", version = 10, manifest = prefix + "studio.json", metadata,
            metresPerUnit = GoldStudioSpace.MetresPerUnit,
            joints = joints.Length, hitboxes = hitboxes.Length, bodyParts = I(model,204), variants = models.Count, triangles,
            textures = textures.Length, skinFamilies = families.Length, clips = clips?.Clips.Length
        };
        StudioReport(outputDirectory,metadata,new {summary,library.inputs,models,textures,families,clips,hitboxes,library.records});
        return JsonSerializer.Serialize(summary);
    }

    /// <summary>The runtime reads the native TextAsset. Its UTF-8 JSON twin is an offline conversion report.</summary>
    static void StudioReport(string directory, string metadata, object report, bool complete = true)
    {
        string text = JsonSerializer.Serialize(report,new JsonSerializerOptions {WriteIndented = true});
        string id = CanonicalPackagedAssetPath.ValidateCanonical(metadata);
        if (complete)
        {
            var asset = new TextAsset {Id=id,Text=text};
            using var file = File.Open(Path.Combine(directory,id),FileMode.CreateNew,FileAccess.ReadWrite);
            EditorAssetBinarySerializer.Serialize(file,asset);
            file.Position = 0;
            Check(PackagedAssetBinarySerializer.Deserialize(file) is TextAsset decoded && decoded.Id == id &&
                  decoded.RuntimeAssetId == asset.RuntimeAssetId && decoded.RuntimeAssetId != 0 &&
                  decoded.Text == text && file.Position == file.Length, "Studio metadata roundtrip mismatch");
        }
        using var output = File.Open(Path.Combine(directory,Path.ChangeExtension(id,".json")),FileMode.CreateNew,FileAccess.Write);
        output.Write(Encoding.UTF8.GetBytes(text));
    }

    byte[] ReadStudioSource(string path)
    {
        using var source = File.OpenRead(path);
        Check(source.Length is >= StudioHeaderSize and <= 67_108_864, "Invalid Studio file size");
        byte[] b = new byte[source.Length];
        source.ReadExactly(b);
        Check(b.AsSpan().StartsWith("IDST"u8) && I(b,4) == 10 && I(b,72) == b.Length,
              "Expected a complete little-endian IDST version 10 file");
        inputs.Add(Path.GetFileName(path),Convert.ToHexString(SHA256.HashData(b)));
        return b;
    }

    static int StudioTable(byte[] b, int offset, int count, int stride, int limit)
    {
        Check(offset >= StudioHeaderSize && count > 0 && count <= limit &&
              (long)offset + (long)count * stride <= b.Length, "Invalid Studio table extent");
        return offset;
    }

    static string StudioName(byte[] b, int p, int size)
    {
        int end = Array.IndexOf(b,(byte)0,p,size);
        Check(end > p && !b.AsSpan(p,end - p).ContainsAnyInRange((byte)0,(byte)31), "Invalid Studio name");
        return Encoding.Latin1.GetString(b,p,end - p);
    }

    /// <summary>Keep every box in source order and in joint-local metres, independent of body or texture selection.</summary>
    static object[] StudioHitboxes(byte[] b, int joints)
    {
        int count = I(b,156);
        if (count == 0) return [];
        int at = StudioTable(b,I(b,160),count,32,4096);
        int skeleton = I(b,144);
        Check((at & 3)==0 && (at >= skeleton + 112*joints || at + 32*count <= skeleton),
            "Invalid Studio hitbox table location");
        var result = new object[count];
        for (int i=0;i<count;i++,at+=32)
        {
            int joint = I(b,at), group = I(b,at+4);
            // Reversing the source Y axis reverses the two bounds along the target Z axis.
            var min = GoldStudioSpace.Position(F(b,at+8),F(b,at+24),F(b,at+16));
            var max = GoldStudioSpace.Position(F(b,at+20),F(b,at+12),F(b,at+28));
            Check((uint)joint < joints && group >= 0 && min.X < max.X && min.Y < max.Y && min.Z < max.Z &&
                float.IsFinite((float)min.LengthSquared()) && float.IsFinite((float)max.LengthSquared()),
                $"Invalid Studio hitbox {i}");
            result[i] = new { joint, group,
                min = new[] { (float)min.X, (float)min.Y, (float)min.Z },
                max = new[] { (float)max.X, (float)max.Y, (float)max.Z } };
        }
        return result;
    }

    static BindJoint[] StudioJoints(byte[] b)
    {
        int count = I(b,140);
        int at = StudioTable(b,I(b,144),count,112,256);
        var joints = new BindJoint[count];
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < count; i++, at += 112)
        {
            string path = GoldStudioSpace.JointSegment(b[at] == 0 ? "" : StudioName(b,at,32),i);
            int parent = I(b,at + 32);
            Check(parent >= -1 && parent < i, "Studio parents must precede their children");
            var bind = new BonePose(
                GoldStudioSpace.Position(F(b,at+64),F(b,at+68),F(b,at+72)),
                GoldStudioSpace.Rotation(F(b,at+76),F(b,at+80),F(b,at+84)));
            if (parent >= 0)
            {
                path = joints[parent].Path + "/" + path;
                bind = joints[parent].Bind.Compose(bind);
            }
            Check(names.Add(path) && float.IsFinite((float)bind.Translation.LengthSquared()),
                  "Duplicate Studio joint or invalid bind transform");
            bind.Rotation.Normalize();
            joints[i] = new BindJoint(path,parent,bind);
        }
        // Model-space bind transforms on disk use the single-precision HSKN contract.
        for (int i = 0; i < count; i++)
        {
            var bpose = joints[i].Bind;
            var q = bpose.Rotation;
            joints[i] = joints[i] with { Bind = new BonePose(Stored(bpose.Translation),
                new float4((float)q.X,(float)q.Y,(float)q.Z,(float)q.W)) };
        }
        return joints;
    }
}
