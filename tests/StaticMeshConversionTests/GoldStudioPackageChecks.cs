using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using helengine;
using helengine.skinning.runtime;

/// <summary>Exercise a runtime-only Studio package through the engine. No MDL files or JSON sidecars are consulted.</summary>
internal static class GoldStudioPackageChecks
{
    static void Require(bool ok, string label)
    {
        if (!ok) throw new InvalidDataException("Studio package: " + label);
    }

    static string StringField(JsonElement item, string key) =>
        item.GetProperty(key).GetString() ?? throw new InvalidDataException("Missing Studio field " + key);

    static JsonDocument Metadata(Core core, string id)
    {
        var asset = core.ContentManager.Load<TextAsset>(id,RuntimeContentProcessorIds.TextAsset);
        Require(asset.Id == id && asset.RuntimeAssetId != 0, "text identity " + id);
        return JsonDocument.Parse(asset.Text);
    }

    public static void Run(string directory)
    {
        Require(Path.IsPathFullyQualified(directory), "expected absolute package directory");
        var content = new HostFileSystemContentStreamSource(directory);
        using var core = new Core(new CoreInitializationOptions {ContentStreamSource=content});
        core.Initialize(null,null,null,new PlatformInfo("test","1"));
        using var package = Metadata(core,"studio-set.htext");
        var summary = package.RootElement.GetProperty("summary");
        Require(summary.GetProperty("complete").GetBoolean(),"incomplete set");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int variants = 0, images = 0, clips = 0;
        long triangles = 0, samples = 0, vertices = 0, hitboxes = 0;
        foreach (var row in package.RootElement.GetProperty("models").EnumerateArray())
        {
            var name = StringField(row,"file").ToLowerInvariant();
            Require(Regex.IsMatch(name,@"\A[a-z0-9_()-]{1,128}\.mdl\z") && seen.Add(name) &&
                    StringField(row,"status") == "converted", "invalid set member");
            string prefix = $"studio/{name[..^4]}/";
            string metadata = prefix + "studio.htext";
            Require(StringField(row.GetProperty("details"),"metadata") == metadata, "metadata reference");
            using var document = Metadata(core,metadata);
            var actor = document.RootElement;
            var details = actor.GetProperty("summary");
            Require(StringField(details,"metadata") == metadata, "actor identity");
            bool hasBoxes=actor.TryGetProperty("hitboxes",out var boxes);
            Require(hasBoxes==details.TryGetProperty("hitboxes",out var declared),"joint box declaration");
            if (hasBoxes)
            {
                Require(boxes.GetArrayLength()==declared.GetInt32() &&
                    row.GetProperty("details").GetProperty("hitboxes").GetInt32()==boxes.GetArrayLength(),
                    "joint box count");
                hitboxes+=boxes.GetArrayLength();
            }
#if HELENGINE_SCENE_COOK
            var loaded=new AnimatedModelDefinition(core.ContentManager,metadata);
            Require(loaded.JointBoxes.Count==(hasBoxes ? boxes.GetArrayLength() : 0),"runtime joint box count");
            for(int i=0;i<loaded.JointBoxes.Count;i++)
            {
                var box=loaded.JointBoxes[i];
                var min=boxes[i].GetProperty("min");
                var max=boxes[i].GetProperty("max");
                Require(box.Joint==boxes[i].GetProperty("joint").GetInt32() && box.Group==boxes[i].GetProperty("group").GetInt32() &&
                    box.Min==new float3(min[0].GetSingle(),min[1].GetSingle(),min[2].GetSingle()) &&
                    box.Max==new float3(max[0].GetSingle(),max[1].GetSingle(),max[2].GetSingle()),"joint box readback");
            }
#endif

            var files = new HashSet<string>(StringComparer.Ordinal);
            foreach (var record in actor.GetProperty("records").EnumerateArray())
            {
                var info = record.GetProperty("detail");
                var id = CanonicalPackagedAssetPath.ValidateCanonical(StringField(info,"Id"));
                Require(id.StartsWith(prefix,StringComparison.Ordinal) &&
                        Regex.IsMatch(id[prefix.Length..],@"\A(?:hmodel/[a-f0-9]{24}\.(?:hmodel|hskin)|htex/[a-f0-9]{24}\.htex|hmat/[a-f0-9]{24}\.hasset)\z") &&
                        files.Add(id), "invalid or repeated asset path");
                var path = id.EndsWith(".htex",StringComparison.Ordinal)
                    ? ShaderRuntimeMaterialLoader.ResolveImportedTexturePackagePath(id) : id;
                using var data = content.OpenRead(path);
                Require(Convert.ToHexString(SHA256.HashData(data)) == StringField(info,"sha256"), "content mismatch " + path);
            }

            var textures = actor.GetProperty("textures");
            foreach (var entry in textures.EnumerateArray())
            {
                string id = StringField(entry,"texture"), state = StringField(entry,"material");
                Require(files.Remove(id) && files.Remove(state), "unregistered material");
                using var image = core.ContentManager.Load<TextureAsset>(
                    ShaderRuntimeMaterialLoader.ResolveImportedTexturePackagePath(id),RuntimeContentProcessorIds.TextureAsset);
                Require(image.Id == id && image.RuntimeAssetId != 0 && entry.GetProperty("width").GetInt32() == image.Width &&
                        entry.GetProperty("height").GetInt32() == image.Height, "texture dimensions or identity");
                using var file = content.OpenRead(state);
                using var shader = (ShaderMaterialAsset)ShaderMaterialAssetBinarySerializer.Deserialize(file);
                Require(shader.Id == state && shader.RuntimeAssetId != 0 && shader.DiffuseTextureAssetId == image.Id &&
                        !shader.ReceivesShadows && !shader.CastsShadows, "material texture binding");
                images++;
            }
            var families = actor.GetProperty("families");
            foreach (var option in actor.GetProperty("models").EnumerateArray())
            {
                if (option.GetProperty("model").GetString() is not string id) continue;
                string skin = StringField(option,"skin");
                Require(files.Remove(id) && files.Remove(skin) && skin == Path.ChangeExtension(id,".hskin"),
                        "unregistered skin");
                using var model = core.ContentManager.Load<ModelAsset>(id,RuntimeContentProcessorIds.ModelAsset);
                var slots = option.GetProperty("materials");
                Require(model.Id == id && model.RuntimeAssetId != 0 && model.Submeshes.Length == slots.GetArrayLength(),
                        "model identity or material count");
                using var file = content.OpenRead(skin);
                var binding = SkinBinding.Read(file,model);
                using var release = (object)binding as IDisposable;
                Require(binding.Joints.Length == details.GetProperty("joints").GetInt32(), "joint count");
                for (int i = 0; i < model.Submeshes.Length; i++)
                {
                    var slot = slots[i];
                    var texture = textures[families[0][slot.GetProperty("skinRef").GetInt32()].GetInt32()];
                    Require(model.Submeshes[i].MaterialSlotName == StringField(slot,"slot") &&
                            StringField(slot,"texture") == StringField(texture,"texture") &&
                            StringField(slot,"material") == StringField(texture,"material"), "submesh material linkage");
                }
                triangles += model.Indices32.Length / 3;
                variants++;
            }
            Require(files.Count == 0, "unreferenced output");
            if (details.GetProperty("clips").GetInt32() == 0) continue;
            var result = GoldClipsTests.CheckAssets(directory,prefix,actor);
            clips += result.clips;
            samples += result.poses;
            vertices += result.vertices;
        }
        Require(seen.Count > 0 && seen.Count == summary.GetProperty("selected").GetInt32() &&
                images == summary.GetProperty("textures").GetInt32() && triangles == summary.GetProperty("triangles").GetInt64() &&
                hitboxes == (summary.TryGetProperty("hitboxes",out var totalBoxes) ? totalBoxes.GetInt64() : 0) &&
                clips == summary.GetProperty("clips").GetInt32(), "set totals");
        Console.WriteLine($"GOLD_STUDIO_PACKAGE_OK models={seen.Count} variants={variants} triangles={triangles} " +
                          $"textures={images} clips={clips} samples={samples} deformedVertices={vertices} hitboxes={hitboxes}");
    }
}
