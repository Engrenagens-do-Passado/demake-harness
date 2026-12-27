using System.IO;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using Reclaimer.Blam.Common;
using Reclaimer.Drawing;
using Reclaimer.Geometry;
using Reclaimer.Geometry.Vectors;
using Reclaimer.IO;
using Halo3 = Reclaimer.Blam.Halo3;

namespace helengine.demake.xenon;

internal static partial class Program
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    record Texture(string Name, int Width, int Height, string Rgba);
    record Geometry(string Name, float[] Positions, float[] Uv, int[] Indices, float[]? Normals, Part[] Submeshes);
    record Part(string MaterialSlotName, int IndexStart, int IndexCount);
    record Tag(int Id, string ClassCode, string TagName);
    record Selection(string Sha256, int[] Textures, int[] Models);

    public static int Main(string[] args)
    {
        try
        {
            if (args is ["--test"]) { Test(); return 0; }
            if (args is not (["index" or "plan" or "world", _, _] or ["batch", _, _, _]))
                throw new ArgumentException("index|plan|world <map> <new-folder> | batch <map> <new-folder> <selection.json> | --test");
            string map = Path.GetFullPath(args[1]), output = Path.GetFullPath(args[2]);
            if (Path.Exists(output)) throw new IOException("Use a new directory.");
            using var input = File.OpenRead(map);
            string sha256 = Convert.ToHexStringLower(SHA256.HashData(input));
            Selection? plan = null;
            if (args[0] == "batch")
            {
                plan = JsonSerializer.Deserialize<Selection>(File.ReadAllText(args[3]), Json) ?? throw new InvalidDataException("Missing selection.");
                Validate(plan, sha256);
            }
            var cache = CacheFactory.ReadCacheFile(map);
            if (cache.ByteOrder != ByteOrder.BigEndian || cache.CacheType is not (CacheType.Halo3Retail or CacheType.Halo3ODST or CacheType.HaloReachRetail))
                throw new InvalidDataException($"Unsupported map {cache.CacheType}, {cache.ByteOrder}.");
            var tags = cache.TagIndex.Where(t => t != null).ToArray();
            Console.WriteLine($"{cache.CacheType} {cache.BuildString} {cache.ByteOrder} tags={tags.Length} bitm={tags.Count(t => t.ClassCode == "bitm")} mode={tags.Count(t => t.ClassCode == "mode")}");
            object source = new
            {
                map = Path.GetFileName(map), sha256, cache.BuildString, variant = cache.CacheType.ToString(),
                byteOrder = cache.ByteOrder.ToString(), reader = typeof(CacheFactory).Assembly.GetName().Version?.ToString()
            };
            Directory.CreateDirectory(output);
            if (args[0] == "world") return World(output, source, tags);
            if (plan == null)
            {
                Write(output, "tags.json", new { source, tags = tags.Select(ToTag) });
                if (args[0] == "plan")
                {
                    var all = new Selection(sha256, tags.Where(t => t.ClassCode == "bitm").Select(t => t.Id).ToArray(),
                        tags.Where(t => t.ClassCode == "mode").Select(t => t.Id).ToArray());
                    Validate(all, sha256);
                    Write(output, "selection.json", all);
                }
                return 0;
            }
            return Extract(map, output, source, tags.ToDictionary(t => t.Id), plan);
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }

    static Tag ToTag(IIndexItem item) => new(item.Id, item.ClassCode, item.TagName);

    static void Validate(Selection plan, string expected)
    {
        if (!string.Equals(plan.Sha256, expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Map SHA-256 mismatch.");
        if (plan.Textures == null || plan.Models == null) throw new InvalidDataException("Supply both selection arrays.");
        var ids = plan.Textures.Concat(plan.Models).ToArray();
        if (ids.Length == 0 || ids.Any(i => i < 0) || ids.Distinct().Count() != ids.Length)
            throw new InvalidDataException("Select unique non-negative tag IDs.");
    }

    static string HashFile(string path)
    {
        using var input = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(input));
    }

    static int Extract(string map, string output, object source, Dictionary<int, IIndexItem> tags, Selection plan)
    {
        var textures = new List<Texture>();
        var models = new List<Geometry>();
        var accepted = new List<object>();
        var rejected = new List<object>();
        int bitmapCount = 0;
        // The provider may consult sibling maps. Record the set available without claiming all were read.
        var companions = new[] {"mainmenu.map", "shared.map", "campaign.map", "bitmaps.map"}
            .Where(name => !name.Equals(Path.GetFileName(map), StringComparison.OrdinalIgnoreCase))
            .Select(name => Path.Combine(Path.GetDirectoryName(map)!, name)).Where(File.Exists)
            .Select(path => new {map = Path.GetFileName(path), sha256 = HashFile(path)}).ToArray();
        foreach (var (id, code) in plan.Textures.Select(i => (i, "bitm")).Concat(plan.Models.Select(i => (i, "mode"))))
        {
            if (!tags.TryGetValue(id, out var item) || item.ClassCode != code)
            {
                rejected.Add(new {id, code, error = "Tag missing or of a different class."});
                continue;
            }
            var tag = ToTag(item);
            try
            {
                if (code == "bitm")
                {
                    if (!ContentFactory.TryGetBitmapContent(item, out var pixels)) throw new InvalidDataException("No bitmap reader.");
                    var bitmap = pixels.GetContent();
                    if (bitmap.SubmapCount < 1) throw new InvalidDataException("Empty bitmap.");
                    var layers = new List<Texture>();
                    var surfaces = new List<object>();
                    for (int index = 0; index < bitmap.SubmapCount; index++)
                    {
                        var dds = bitmap.ToDds(index);
                        byte[] rgba = ReadSurface(dds);
                        string stem = index == 0 ? $"bitm-{id}" : $"bitm-{id}-{index}";
                        var texture = new Texture(stem, dds.Width, dds.Height, stem + ".rgba");
                        using (var file = new FileStream(Path.Combine(output, texture.Rgba), FileMode.CreateNew)) file.Write(rgba);
                        layers.Add(texture);
                        surfaces.Add(new {submap = index, texture, sha256 = Convert.ToHexStringLower(SHA256.HashData(rgba))});
                    }
                    textures.AddRange(layers);
                    accepted.Add(new {tag, bitmap.SubmapCount, surfaces});
                    bitmapCount++;
                }
                else
                {
                    if (!ContentFactory.TryGetGeometryContent(item, out var geometry)) throw new InvalidDataException("No geometry reader.");
                    var model = geometry.GetContent().EnumerateModels().Single();
                    var meshes = model.Meshes.Select((mesh, i) => ReadMesh(mesh, $"mode-{id}-{i}")).ToArray();
                    if (meshes.Length == 0) throw new InvalidDataException("Empty model.");
                    models.AddRange(meshes);
                    accepted.Add(new {tag, bones = model.Bones.Count, meshes = meshes.Select(m => new
                    {
                        m.Name, vertices = m.Positions.Length / 3, triangles = m.Indices.Length / 3,
                        normals = m.Normals != null, m.Submeshes
                    })});
                }
            }
            catch (Exception e) when (e is not (OutOfMemoryException or UnauthorizedAccessException))
            {
                rejected.Add(new {tag, error = e.GetType().Name, e.Message, provider = e.TargetSite?.DeclaringType?.FullName,
                    resources = DescribeUnavailable(item)});
            }
        }
        if (accepted.Count != 0) Write(output, "assets.json", new {textures, models});
        string? assetsSha256 = accepted.Count == 0 ? null : HashFile(Path.Combine(output, "assets.json"));
        Write(output, "source.json", new { source, companions, plan, accepted, rejected, assetsSha256 });
        Console.WriteLine($"bitm={bitmapCount}/{plan.Textures.Length} surfaces={textures.Count} mode={accepted.Count-bitmapCount}/{plan.Models.Length} " +
            $"meshes={models.Count} vertices={models.Sum(m => m.Positions.Length)/3} triangles={models.Sum(m => m.Indices.Length)/3} failed={rejected.Count}");
        return rejected.Count == 0 ? 0 : 2;
    }

    // Distinguish a missing resource entry from a missing file without guessing a substitute model.
    static object? DescribeUnavailable(IIndexItem item)
    {
        if (item.CacheFile.CacheType != CacheType.Halo3Retail) return null;
        try
        {
            List<int> ids = [];
            if (item.ClassCode == "mode")
                ids.Add(item.ReadMetadata<Halo3.RenderModelTag>().ResourcePointer.ResourceIndex);
            else
            {
                var bitmap = item.ReadMetadata<Halo3.BitmapTag>();
                ids.AddRange(bitmap.Resources.Concat(bitmap.InterleavedResources).Select(r => r.ResourcePointer.ResourceIndex));
            }
            var zone = item.CacheFile.TagIndex.GetGlobalTag("zone").ReadMetadata<Halo3.CacheFileResourceGestaltTag>();
            return ids.Distinct().Select(id =>
            {
                var entry = zone.ResourceEntries[id];
                return new {id, entry.SegmentIndex, entry.FixupSize, entry.FixupOffset};
            }).ToArray();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return new { unavailable = error.Message };
        }
    }

    static void Write(string folder, string name, object value)
    {
        using var file = new FileStream(Path.Combine(folder, name), FileMode.CreateNew);
        JsonSerializer.Serialize(file, value, Json);
    }

    static void ConvertChannels(byte[] bgra, int width, int height)
    {
        if (width <= 0 || height <= 0 || bgra.Length != checked(width * height * 4))
            throw new InvalidDataException("Expected one 2D surface.");
        for (int i = 0; i < bgra.Length; i += 4) (bgra[i], bgra[i+2]) = (bgra[i+2], bgra[i]);
    }

    static byte[] ReadSurface(DdsImage dds)
    {
        if (dds.Depth > 1 || dds.ArraySize > 1 || dds.CubemapFlags != 0 || (long)dds.Width * dds.Height > 4096L * 4096)
            throw new InvalidDataException("Expected a single 2D surface of at most 4096² pixels.");
        var decoded = dds.AsUncompressed();
        var format = decoded.CreateDescriptor().DxgiFormat;
        if (format is not (DxgiFormat.B8G8R8A8_UNorm or DxgiFormat.B8G8R8X8_UNorm))
            throw new InvalidDataException("Unexpected decoded pixel layout " + format);
        byte[] rgba = decoded.CopyPixelData();
        ConvertChannels(rgba, dds.Width, dds.Height);
        if (format == DxgiFormat.B8G8R8X8_UNorm)
            for (int i = 3; i < rgba.Length; i += 4) rgba[i] = 255;
        return rgba;
    }

    static Geometry ReadMesh(Mesh mesh, string name)
    {
        var xyz = mesh.PositionBounds.CreateExpansionMatrix();
        var uv = mesh.TextureBounds.CreateExpansionMatrix();
        var positions = mesh.GetPositions()?.Select(p => Vector3.Transform(p, xyz)).SelectMany(p => new[] {p.X, p.Y, p.Z}).ToArray();
        var coords = mesh.GetTexCoords()?.Select(t => Vector2.Transform(t, uv)).SelectMany(t => new[] {t.X, t.Y}).ToArray();
        var normals = mesh.GetNormals()?.SelectMany(n => new[] {n.X, n.Y, n.Z}).ToArray();
        List<int> indices = [];
        List<Part> parts = [];
        foreach (var segment in mesh.Segments)
        {
            int start = indices.Count;
            indices.AddRange(mesh.GetTriangleIndicies(segment));
            int count = indices.Count - start;
            if (count == 0) continue;
            if (count % 3 != 0) throw new InvalidDataException("Incomplete triangle in " + name);
            var slot = segment.Material?.Name;
            parts.Add(new Part(string.IsNullOrWhiteSpace(slot) ? $"slot_{parts.Count}" : slot, start, count));
        }
        if (positions == null || coords == null || positions.Length != 3 * mesh.VertexCount || coords.Length != 2 * mesh.VertexCount ||
            indices.Count == 0 || indices.Any(i => (uint)i >= mesh.VertexCount) ||
            (normals != null && (normals.Length != positions.Length || normals.Any(x => !float.IsFinite(x)))) ||
            positions.Any(x => !float.IsFinite(x)) || coords.Any(x => !float.IsFinite(x)))
            throw new InvalidDataException($"Invalid positions, UVs or triangles in {name}.");
        return new(name, positions, coords, indices.ToArray(), normals, parts.ToArray());
    }

    static void Test()
    {
        WorldTest();
        byte[] value = [1, 2, 3, 4];
        ConvertChannels(value, 1, 1);
        if (!value.AsSpan().SequenceEqual(new byte[] {3, 2, 1, 4})) throw new Exception("BGRA conversion failed.");
        if (!ReadSurface(new DdsImage(1, 1, DxgiFormat.A8_UNorm, [77])).SequenceEqual(new byte[] {0, 0, 0, 77}))
            throw new Exception("Single-channel alpha conversion failed.");
        if (!ReadSurface(new DdsImage(1, 1, XboxFormat.Y8, [67])).SequenceEqual(new byte[] {67, 67, 67, 255}))
            throw new Exception("Single-channel luminance conversion failed.");
        if (!ReadSurface(new DdsImage(1, 1, DxgiFormat.B8G8R8X8_UNorm, [8,7,6,5])).SequenceEqual(new byte[] {6,7,8,255}))
            throw new Exception("Opaque BGRA conversion failed.");
        try { ConvertChannels(value, 2, 1); throw new Exception("Truncated input accepted."); }
        catch (InvalidDataException) { }
        Validate(new Selection("ab", [1], [2]), "AB");
        foreach (var plan in new[] {new Selection("bb", [1], [2]), new Selection("ab", [1], [1]),
            new Selection("ab", [], []), new Selection("ab", [], [-3])})
        {
            try { Validate(plan, "ab"); throw new Exception("Invalid selection accepted."); }
            catch (InvalidDataException) { }
        }
        var buffer = new VertexBuffer();
        buffer.PositionChannels.Add([new RealVector3(Vector3.Zero), new RealVector3(Vector3.UnitX), new RealVector3(Vector3.UnitY)]);
        buffer.TextureCoordinateChannels.Add([new RealVector2(Vector2.Zero), new RealVector2(Vector2.UnitX), new RealVector2(Vector2.UnitY)]);
        var triangle = new Mesh
        {
            VertexBuffer = buffer, PositionBounds = new RealBounds3D(Vector3.One, new Vector3(3)),
            IndexBuffer = IndexBuffer.FromArray(new int[] {0,1,2}, IndexFormat.TriangleList)
        };
        triangle.Segments.Add(new MeshSegment {IndexStart = 0, IndexLength = 3});
        var mesh = ReadMesh(triangle, "triangle");
        if (!mesh.Positions.SequenceEqual(new float[] {1,1,1,3,1,1,1,3,1}) || mesh.Submeshes.Single().IndexCount != 3 ||
            mesh.Normals != null || !mesh.Uv.SequenceEqual(new float[] {0,0,1,0,0,1}))
            throw new Exception("Mesh expansion failed.");
        triangle.IndexBuffer = IndexBuffer.FromArray(new int[] {0,1,3}, IndexFormat.TriangleList);
        try { ReadMesh(triangle, "invalid"); throw new Exception("Out-of-range triangle accepted."); }
        catch (InvalidDataException) { }
        Console.WriteLine("XENON_MAPS PASS");
    }
}
