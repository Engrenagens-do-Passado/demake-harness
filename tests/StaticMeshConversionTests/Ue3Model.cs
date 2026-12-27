using System.Text.Json;
using helengine.demake.unreal3;
using helengine.demake.unreal3.conversion;

/// <summary>
/// ue3-model package.upk list
/// ue3-model package.upk exportId newDirectory
/// ue3-model package.upk scene newDirectory (for scene-footage with a source-space camera)
/// ue3-model combine newDirectory firstScene secondScene [moreScenes ...]
/// Pass newDirectory and its model.json to xenon-model-video. This is an isolated
/// mesh preview. The source world transform, textures and materials are not applied.
/// </summary>
internal static class Ue3Model
{
    static readonly MeshRules Preview = new(Axis.X, Axis.Z, Axis.Y, TriangleOrder.Source,
        ExtraUvEncoding.AllowNativeFloat, (index, _) => $"section_{index}");

    public static int Run(string[] args)
    {
        if (args is [_, "combine", var output, ..]) return Ue3SceneSet.Write(output, args[3..]);
        if (args is [_, _, "scene", _]) return Ue3Scene.Write(args[1], args[3]);
        if (args is not [_, _, "list"] && (args.Length != 4 || !int.TryParse(args[2], out _)))
            throw new ArgumentException("ue3-model package (list | exportId newDirectory | scene newDirectory)");
        string name = Path.GetFileName(args[1]);
        byte[] bytes = File.ReadAllBytes(args[1]);
        var package = new StaticMeshPackage(name, bytes);
        if (args.Length == 3)
        {
            int supported = 0, rejected = 0;
            for (int i = 0; i < package.Table.Exports.Length; i++)
            {
                if (package.Table.Exports[i].Kind != "StaticMesh") continue;
                try
                {
                    var mesh = package.Read(i + 1);
                    var lod = mesh.RenderLod0;
                    Console.WriteLine($"MESH {mesh.Id} {mesh.Path} vertices={lod.Vertices} triangles={lod.Triangles}");
                    supported++;
                }
                catch (Exception error) when (error is InvalidDataException or NotSupportedException)
                {
                    Console.WriteLine($"UNSUPPORTED {i + 1} {package.Table.ObjectPath(i + 1)} {error.Message}");
                    rejected++;
                }
            }
            Console.WriteLine($"UE3_LIST {name} {package.Version} supported={supported} rejected={rejected}");
            return 0;
        }

        var selected = package.Read(int.Parse(args[2]));
        string root = Path.GetFullPath(args[3]);
        if (Directory.Exists(root) || File.Exists(root)) throw new IOException("Use a new output directory.");
        string hash = PackageTable.Hash(bytes);
        string id = $"mesh_{hash[..12]}_{selected.Id}.model";
        string channels = Path.ChangeExtension(id, "json");
        using var result = StaticMeshConverter.Convert(selected, id, Preview);
        byte[] model = result.ModelBytes();
        byte[] auxiliary = result.ChannelBytes(channels);
        var profile = new
        {
            source = "ue3",
            models = new[] { id },
            assets = new[] { new { id, file = id, sha256 = PackageTable.Hash(model), name = selected.Path } },
            package = new { name, revision = package.Version.ToString(), sha256 = hash, export = selected.Id },
            lod = new { index = 0, vertices = selected.RenderLod0.Vertices, triangles = selected.RenderLod0.Triangles },
            axes = "X,Z,Y", winding = "source",
            auxiliary = new { file = channels, sha256 = PackageTable.Hash(auxiliary) }
        };
        Directory.CreateDirectory(root);
        File.WriteAllBytes(Path.Combine(root, id), model);
        File.WriteAllBytes(Path.Combine(root, channels), auxiliary);
        File.WriteAllBytes(Path.Combine(root, "model.json"),
            JsonSerializer.SerializeToUtf8Bytes(profile, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"UE3_MODEL {selected.Path} vertices={profile.lod.vertices} triangles={profile.lod.triangles} {id}");
        return 0;
    }
}
