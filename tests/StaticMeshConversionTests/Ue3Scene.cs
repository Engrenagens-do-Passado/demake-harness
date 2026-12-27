using System.Numerics;
using System.Text.Json;
using helengine.demake.unreal3;
using helengine.demake.unreal3.conversion;

/// <summary>One local package, LOD0. SceneFootage applies the same XYZ basis change
/// to the completed instance transform and to the source camera exactly once.</summary>
internal static class Ue3Scene
{
    static readonly MeshRules Source = new(Axis.X, Axis.Y, Axis.Z, TriangleOrder.Source,
        ExtraUvEncoding.AllowNativeFloat, (index, _) => $"section_{index}");

    static float[] Rows(Matrix4x4 m) =>
        [m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,
         m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44];

    static IEnumerable<StaticMeshInstance> Instances(PropertyPackage package)
    {
        var exports = package.Table.Exports;
        for (int i = 0; i < exports.Length; i++)
        {
            var e = exports[i];
            if (e.Parent <= 0 || exports[e.Parent - 1].Kind != "Level") continue;
            if (e.Kind == "StaticMeshActor" && package.Version is (536,43,false))
                yield return StaticMeshInstances.ReadActor(package, i + 1);
            if (e.Kind == "StaticMeshCollectionActor")
                foreach (var item in StaticMeshInstances.ReadCollection(package, i + 1))
                    yield return item;
        }
    }

    public static int Write(string file, string output)
    {
        string root = Path.GetFullPath(output);
        if (Path.Exists(root)) throw new IOException("Use a new output directory.");
        string name = Path.GetFileName(file);
        byte[] bytes = File.ReadAllBytes(file);
        string hash = PackageTable.Hash(bytes);
        var package = new PropertyPackage(name, bytes);
        var items = Instances(package).ToArray();
        var visible = items.Where(i => !i.HiddenGame && i.MeshId > 0).ToArray();
        if (visible.Length == 0) throw new InvalidDataException("No supported visible local mesh placements.");
        var meshes = new StaticMeshPackage(name, bytes);
        string Key(int id) => $"mesh_{hash[..12]}_{id}";
        string Material(int id) => id == 0 ? "None" : package.Table.ObjectPath(id);
        Dictionary<int,int[]> sections = [];
        HashSet<int> materialIds = [.. visible.SelectMany(item => item.Materials)];
        List<object> assets = [], bindings = [];
        Directory.CreateDirectory(root);
        var profile536 = package.Version is (536,43,false) ? new Ue3Diffuse536(package,root,assets) : null;
        var byModel = visible.ToLookup(item => item.MeshId);
        foreach (int export in visible.Select(x => x.MeshId).Distinct().Order())
        {
            var info = meshes.Read(export);
            string model = Key(export), id = model + ".model";
            using var converted = StaticMeshConverter.Convert(info, id, Source);
            var all = info.RenderLod0.Sections;
            int[] order = Enumerable.Range(0, all.Length).Where(i => all[i].Triangles > 0)
                .OrderBy(i => all[i].FirstIndex).ToArray();
            sections.Add(export, order);
            // A single UV channel is expressible in this inspection model. Select it
            // only when every nonempty slot and component agrees on the same set.
            int uvSet = 0;
            bool uvConflict = false;
            if (profile536 != null)
            {
                var channels = byModel[export].SelectMany(item => order.Select(index =>
                    profile536.UvSet(index < item.Materials.Count && item.Materials[index] != 0
                        ? item.Materials[index] : all[index].Material))).Distinct().ToArray();
                if (channels is [var channel] && channel >= 0 && channel < info.RenderLod0.UvSets) uvSet = channel;
                else uvConflict = true;
                if (uvSet > 0)
                    for (int i = 0; i < converted.Model.TexCoords.Length; i++)
                    {
                        var uv = info.RenderLod0.Uv(i, uvSet);
                        converted.Model.TexCoords[i] = new(uv.X, uv.Y);
                    }
            }
            byte[] data = converted.ModelBytes();
            File.WriteAllBytes(Path.Combine(root, id), data);
            assets.Add(new { id, file = id, heleSha256 = PackageTable.Hash(data), export, name = info.Path, uvSet, uvConflict });
            for (int part = 0; part < order.Length; part++)
            {
                int reference = all[order[part]].Material;
                materialIds.Add(reference);
                bindings.Add(new { model, part, material = Material(reference), reference, bitmap = (int?)null, u = 1, v = 1 });
            }
        }
        var placements = visible.Select(i => new
        {
            model = Key(i.MeshId), matrix = Rows(i.ComponentToWorld),
            materials = i.Materials.Count == 0 ? null : sections[i.MeshId].Select(s =>
                s < i.Materials.Count && i.Materials[s] != 0 ? Material(i.Materials[s]) : null).ToArray(),
            actor = i.ActorId, slot = i.Slot, component = i.ComponentId, mesh = i.MeshId
        });
        var skipped = items.Where(i => i.HiddenGame || i.MeshId <= 0).Select(i => new
        {
            actor = i.ActorId, slot = i.Slot, component = i.ComponentId, mesh = i.MeshId,
            reason = i.HiddenGame ? "hidden" : i.MeshId < 0 ? "external" : "unresolved"
        }).ToArray();
        var source = new { name, sha256 = hash, revision = package.Version.ToString(), axes = "XYZ", winding = "source" };
        Dictionary<string, string> diffuse = package.Version switch
        {
            (536,43,false) => profile536!.Resolve(materialIds),
            (887,41,false) => Ue3Diffuse887.Resolve(package, file, root, assets),
            _ => new(StringComparer.Ordinal)
        };
        File.WriteAllBytes(Path.Combine(root, "assets.json"), JsonSerializer.SerializeToUtf8Bytes(new { source, assets }));
        File.WriteAllBytes(Path.Combine(root, "world.json"), JsonSerializer.SerializeToUtf8Bytes(
            new { source, yRight = true, inspectionColors = true, placements, bindings, skipped, diffuse }));
        Console.WriteLine($"UE3_SCENE {name} slots={items.Length} visible={visible.Length} skipped={skipped.Length} " +
            $"models={sections.Count} textures={assets.Count - sections.Count} bindings={bindings.Count}");
        return 0;
    }
}
