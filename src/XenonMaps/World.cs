using System.IO;
using System.Numerics;
using Reclaimer.Blam.Common;
using Reclaimer.Geometry;

namespace helengine.demake.xenon;

internal static partial class Program
{
    record Placement(string Model, string Region, string Name, float[] Matrix);
    record Binding(string Model, int Part, string Material, int? Shader, int? Bitmap, float U, float V);

    static float[] Pack(Matrix4x4 m)
    {
        float[] a = [m.M11,m.M12,m.M13,m.M14, m.M21,m.M22,m.M23,m.M24,
            m.M31,m.M32,m.M33,m.M34, m.M41,m.M42,m.M43,m.M44];
        if (!a.All(float.IsFinite) || !Matrix4x4.Invert(m, out _)) throw new InvalidDataException("Invalid BSP placement.");
        return a;
    }

    static Binding Link(string name, int part, Material? material)
    {
        var map = material?.TextureMappings.FirstOrDefault(t => t.Usage == TextureUsage.Diffuse && t.Texture != null);
        var scale = map?.Tiling ?? Vector2.One;
        return new(name, part, material?.Name ?? "", material?.Id, map?.Texture.Id, scale.X, scale.Y);
    }

    static int World(string output, object source, IIndexItem[] tags)
    {
        var bsps = tags.Where(t => t.ClassCode == "sbsp").ToArray();
        if (bsps.Length == 0) throw new InvalidDataException("No structure BSP tags.");
        var geometry = new List<Geometry>();
        var placements = new List<Placement>();
        var bindings = new List<Binding>();
        var textures = new List<Texture>();
        var errors = new List<object>();
        foreach (var tag in bsps)
        {
            try
            {
                if (!ContentFactory.TryGetGeometryContent(tag, out var provider)) throw new InvalidDataException("Missing BSP reader.");
                var model = provider.GetContent().EnumerateModels().Single();
                var valid = new Dictionary<int, bool>();
                foreach (var region in model.Regions)
                foreach (var p in region.Permutations)
                foreach (var i in p.MeshIndices)
                {
                    string name = $"sbsp-{tag.Id}-{i}";
                    try
                    {
                        var transform = Pack(p.GetFinalTransform());
                        if (valid.TryAdd(i, false))
                        {
                            var mesh = model.Meshes[i] ?? throw new InvalidDataException("No section data.");
                            var row = ReadMesh(mesh, name);
                            var links = mesh.Segments.Where(s => mesh.GetTriangleIndicies(s).Any())
                                .Select((s, n) => Link(name, n, s.Material)).ToArray();
                            if (links.Length != row.Submeshes.Length) throw new InvalidDataException("Segment mismatch.");
                            geometry.Add(row);
                            bindings.AddRange(links);
                            valid[i] = true;
                        }
                        if (valid[i]) placements.Add(new(name, region.Name, p.Name, transform));
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    { errors.Add(new { name, region = region.Name, ex.Message }); }
                }
                Console.WriteLine($"{tag.TagName} sections={valid.Count(v => v.Value)}/{valid.Count} placements(total)={placements.Count}");
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            { errors.Add(new {tag = ToTag(tag), ex.Message}); }
        }
        var byId = tags.ToDictionary(t => t.Id);
        foreach (int id in bindings.Where(b => b.Bitmap.HasValue).Select(b => b.Bitmap!.Value).Distinct())
        {
            try
            {
                if (!byId.TryGetValue(id, out var item) || item.ClassCode != "bitm" || !ContentFactory.TryGetBitmapContent(item, out var image))
                    throw new InvalidDataException("No bitmap tag.");
                var dds = image.GetContent().ToDds(0);
                byte[] pixels = ReadSurface(dds);
                string name = $"bitm-{id}";
                using var file = new FileStream(Path.Combine(output, name + ".rgba"), FileMode.CreateNew);
                file.Write(pixels);
                textures.Add(new(name, dds.Width, dds.Height, name + ".rgba"));
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or IOException or UnauthorizedAccessException))
            { errors.Add(new {bitmap = id, ex.Message}); }
        }
        Write(output, "world.json", new {source, bsps = bsps.Select(ToTag), placements, bindings, errors});
        Console.WriteLine($"models={geometry.Count} textures={textures.Count} placements={placements.Count} errors={errors.Count}");
        if (geometry.Count == 0) return 1;
        Write(output, "assets.json", new {textures, models = geometry});
        return errors.Count == 0 ? 0 : 2;
    }

    static void WorldTest()
    {
        var m = new Material { Id = 9, Name = "stone" };
        m.TextureMappings.Add(new() { Usage = "normal", Texture = new() { Id = 2 } });
        if (Link("a", 0, m).Bitmap != null) throw new Exception("Normal treated as diffuse.");
        m.TextureMappings.Add(new() { Usage = TextureUsage.Diffuse, Texture = new() { Id = 3 }, Tiling = new(2,3) });
        if (Link("a", 1, m) != new Binding("a", 1, "stone", 9, 3, 2, 3) ||
            Pack(Matrix4x4.CreateTranslation(5,6,7))[13] != 6) throw new Exception("World binding or matrix.");
    }
}
