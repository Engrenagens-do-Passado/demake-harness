#if HELENGINE_SCENE_COOK
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using helengine.files;

namespace helengine.demake.windows;

public sealed partial class WindowsLibrary
{
    const string SpriteSetId = "sprites/sprite-set.htext";
    static readonly string[] SpriteFacing = ["viewerUpright", "cameraUpright", "camera", "fixed", "cameraRoll"];

    static string SpriteName(string name)
    {
        string path = name.Replace('\\','/').ToLowerInvariant();
        Check(path.Length <= 256 && Regex.IsMatch(path, @"\Asprites/(?:[a-z0-9_-]+/)*[a-z0-9_-]+\.spr\z"),
            "Expected a local sprites/*.spr reference");
        return path;
    }

    static string SpriteFile(string root, string reference)
    {
        string current = root;
        foreach (string part in reference["sprites/".Length..].Split('/'))
        {
            string[] matches = Directory.EnumerateFileSystemEntries(current)
                .Where(f => Path.GetFileName(f).Equals(part, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            Check(matches.Length == 1 && (File.GetAttributes(matches[0]) & FileAttributes.ReparsePoint) == 0,
                "Missing, redirected or ambiguous sprite " + reference);
            current = matches[0];
        }
        return current;
    }

    static void SpriteText(string root, string id, string json)
    {
        var asset = new TextAsset { Id = id, RuntimeAssetId = RuntimeAssetIdGenerator.Generate(id), Text = json };
        using (var file = File.Open(Path.Combine(root,id),FileMode.CreateNew,FileAccess.Write))
            EditorAssetBinarySerializer.Serialize(file,asset);
        Check(ReadText(root,id).Text == json, "Sprite metadata roundtrip " + id);
    }

    /// <summary>Package the SPR references in verified BSP scene data and optional authored effects.
    /// Additional names are relative to the game root, e.g. sprites/example.spr.</summary>
    public static string PackageSprites(string spritesDirectory, string? scenes, string output, float scale,
        IEnumerable<string>? additional = null)
    {
        Check(Path.IsPathFullyQualified(spritesDirectory) && Path.IsPathFullyQualified(output) &&
            (scenes == null || Path.IsPathFullyQualified(scenes)) && float.IsFinite(scale) && scale > 0,
            "Use absolute sprite, scene and output directories and a positive scale");
        var names = new SortedSet<string>(StringComparer.Ordinal);
        int references = 0;
        if (scenes != null)
        {
            using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(scenes, "scenes.json")));
            Check(manifest.RootElement.GetProperty("scale").GetSingle() == scale,"Sprite and scene scales differ");
            foreach (var entry in manifest.RootElement.GetProperty("scenes").EnumerateArray())
            {
                string map = entry.GetProperty("map").GetString() ?? "";
                Check(Regex.IsMatch(map, @"\A[a-zA-Z0-9_-]{1,128}\z"), "Invalid map name");
                using var document = JsonDocument.Parse(ReadText(scenes, map + "/gameplay.htext").Text);
                var scene = document.RootElement;
                Check(scene.GetProperty("game").GetString() == "bsp30" && scene.GetProperty("scale").GetSingle() == scale,
                    "Expected a GoldSrc scene at the selected scale");
                foreach (var entity in scene.GetProperty("entities").EnumerateArray())
                foreach (var field in entity.EnumerateArray())
                {
                    string? key = field.GetProperty("Key").GetString()?.ToLowerInvariant();
                    if (key is not ("model" or "texture" or "endsprite" or "shootmodel")) continue;
                    string value = field.GetProperty("Value").GetString() ?? "";
                    if (!value.EndsWith(".spr",StringComparison.OrdinalIgnoreCase)) continue;
                    names.Add(SpriteName(value));
                    references++;
                }
            }
        }
        if (additional != null)
            foreach (string name in additional) names.Add(SpriteName(name));

        string imported = Path.Combine(output,"cooked","imported");
        Check(!Path.Exists(Path.Combine(output,"sprites")) && !Path.Exists(Path.Combine(imported,"sprites")),
            "Sprite output already exists");
        var inputs = names.Select(source => (source, file: SpriteFile(spritesDirectory,source))).ToArray();
        Directory.CreateDirectory(Path.Combine(output,"sprites"));
        var sprites = new List<object>();
        int frames = 0;
        foreach (var (source, file) in inputs)
        {
            Check(new FileInfo(file).Length is >= 810 and <= 64 * 1024 * 1024, "Invalid sprite length " + source);
            byte[] data = File.ReadAllBytes(file);
            string sha256 = Convert.ToHexString(SHA256.HashData(data));
            string metadata = source[..^4] + "/sprite.htext";
            int count = WriteSprite(output, source, data, scale, sha256);
            frames = checked(frames + count);
            sprites.Add(new { source, metadata, sha256, frames = count });
        }
        var summary = new { references, sprites = sprites.Count, frames, files = checked(1 + sprites.Count + 2 * frames) };
        SpriteText(output,SpriteSetId,JsonSerializer.Serialize(new { version = 1, scale, summary, sprites }));
        return JsonSerializer.Serialize(summary);
    }

    // GoldSrc IDSP v2. The campaign uses single frames, each stepped by the entity clock.
    static int WriteSprite(string root, string source, byte[] data, float scale, string sha256)
    {
        int Int(int offset) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset));
        void Require(bool valid) => Check(valid, "Invalid or unsupported IDSP v2 sprite " + source);
        Require(data.AsSpan().StartsWith("IDSP"u8) && Int(4)==2);
        int orientation=Int(8), format=Int(12), width=Int(20), height=Int(24), count=Int(28), sync=Int(36);
        float radius=F(data,16), beamLength=F(data,32);
        Require((uint)orientation<SpriteFacing.Length && format is >=0 and <=3 && radius>=0 &&
            width is >0 and <=4096 && height is >0 and <=4096 && count is >0 and <=4096 &&
            sync is 0 or 1 && BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(40))==256);
        string prefix = source[..^4] + "/";
        string imported = Path.Combine(root,"cooked","imported");
        Directory.CreateDirectory(Path.Combine(root,prefix,"hmat"));
        Directory.CreateDirectory(Path.Combine(imported,prefix,"htex"));
        var textures = new WindowsLibrary(imported);
        var frames = new List<object>();
        int cursor = 810;
        float Distance(int value)
        {
            float distance = value * scale;
            Require(float.IsFinite(distance));
            return distance;
        }
        for (int frame = 0; frame < count; frame++)
        {
            Require(cursor <= data.Length - 20 && Int(cursor) == 0);
            int x=Int(cursor+4), y=Int(cursor+8), w=Int(cursor+12), h=Int(cursor+16);
            cursor += 20;
            Require(w>0 && w<=width && h>0 && h<=height && cursor<=data.Length-w*h);
            byte[] rgba = new byte[4*w*h];
            for (int j=0; j<w*h; j++)
            {
                int color = data[cursor++];
                // Index-alpha uses palette entry 255 as its constant RGB. Alpha-test reserves index 255.
                int index = format == 2 ? 255 : color;
                data.AsSpan(42+3*index,3).CopyTo(rgba.AsSpan(4*j,3));
                rgba[4*j+3] = format == 2 ? (byte)color : format == 3 && color == 255 ? (byte)0 : (byte)255;
            }
            string texture = $"{prefix}htex/{frame:D4}.htex", material = $"{prefix}hmat/{frame:D4}.hasset";
            using var image = new TextureAsset {
                Id=texture, RuntimeAssetId=RuntimeAssetIdGenerator.Generate(texture),
                Width=(ushort)w, Height=(ushort)h, Colors=rgba,
                ColorFormat=TextureAssetColorFormat.Rgba32, AlphaPrecision=TextureAssetAlphaPrecision.A8
            };
            textures.Write(image,source);
            using var state = Unlit(material, texture, format == 3, additive: format == 1);
            if (format == 2)
            {
                state.RenderState.BlendMode = MaterialBlendMode.AlphaBlend;
                state.RenderState.DepthWriteEnabled = false;
            }
            using (var file = File.Open(Path.Combine(root,material), FileMode.CreateNew,FileAccess.ReadWrite))
            {
                ShaderMaterialAssetBinarySerializer.Serialize(file,state);
                file.Position = 0;
                using var decoded = (ShaderMaterialAsset)ShaderMaterialAssetBinarySerializer.Deserialize(file);
                Require(decoded.Id == material && decoded.DiffuseTextureAssetId == texture &&
                    decoded.RenderState.BlendMode == state.RenderState.BlendMode && decoded.ShaderAssetId == UnlitShaderId);
            }
            frames.Add(new { material, size = new[] {Distance(w),Distance(h)}, pivot = new[] {-Distance(x),Distance(y)},
                duration = 1f });
        }
        Require(cursor == data.Length);
        SpriteText(root,prefix+"sprite.htext",JsonSerializer.Serialize(new {
            version=1, facing=SpriteFacing[orientation], frames, source, sha256, textureFormat=format, orientation,
            beamLength=beamLength*scale, sync
        }));
        return frames.Count;
    }
}
#endif
