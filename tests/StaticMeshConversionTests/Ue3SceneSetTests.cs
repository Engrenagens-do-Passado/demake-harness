using System.Text.Json;
using helengine.demake.unreal3;

internal static class Ue3SceneSetTests
{
    public static void Run()
    {
        string scratch = Directory.CreateTempSubdirectory("ue3-scene-set-").FullName;
        string Scene(string name, bool right = true, bool brokenLink = false, bool mismatch = false)
        {
            string folder = Directory.CreateDirectory(Path.Combine(scratch, name)).FullName;
            string model = "mesh_" + name, texture = "color_" + name + ".texture";
            string material = name + ".Material";
            // The composer treats a payload as opaque. Actual HELE reads are exercised
            // separately by the material tests and the scene renderer.
            object Asset(string id)
            {
                byte[] data = System.Text.Encoding.ASCII.GetBytes(id);
                File.WriteAllBytes(Path.Combine(folder, id), data);
                return new { id, file = id, heleSha256 = PackageTable.Hash(data) };
            }
            var source = new {
                name = name + ".me1", sha256 = PackageTable.Hash(System.Text.Encoding.ASCII.GetBytes(name)),
                revision = "536/43", axes = "XYZ", winding = "source"
            };
            File.WriteAllBytes(Path.Combine(folder, "assets.json"), JsonSerializer.SerializeToUtf8Bytes(
                new { source, assets = new[] { Asset(model + ".model"), Asset(texture) } }));
            var world = new {
                source, yRight = right, inspectionColors = true,
                diffuse = new Dictionary<string,string> { [material] = brokenLink ? "absent.texture" : texture },
                placements = new[] { new {
                    model, actor = 1, slot = 0, mesh = 2, component = 3,
                    matrix = new[] { 1f,0,0,0,0,1,0,0,0,0,1,0,10,20,30,1 },
                    materials = mismatch ? Array.Empty<string>() : new[] { material }
                }},
                bindings = new[] { new { model, part = 0, material = "None", u = 1, v = 1 } },
                skipped = Array.Empty<object>()
            };
            File.WriteAllBytes(Path.Combine(folder, "world.json"), JsonSerializer.SerializeToUtf8Bytes(world));
            return folder;
        }
        string a = Scene("A"), b = Scene("B"), c = Scene("C"), destination = Path.Combine(scratch, "result");
        Ue3SceneSet.Write(destination, a, b, c);
        using var world = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(destination, "world.json")));
        var root = world.RootElement;
        var placed = root.GetProperty("placements");
        if (placed.GetArrayLength() != 3 || placed[0].GetProperty("source").GetString() != "A.me1" ||
            placed[2].GetProperty("actor").GetInt32() != 1 || placed[2].GetProperty("matrix")[12].GetSingle() != 10 ||
            root.GetProperty("diffuse").GetProperty("B.Material").GetString() != "color_B.texture" ||
            placed[1].GetProperty("materials")[0].GetString() != "B.Material" ||
            PackageFiles.Digest(Path.Combine(destination, "color_B.texture")) != PackageFiles.Digest(Path.Combine(b, "color_B.texture")))
            throw new InvalidDataException("Scene set lost package identity, texture data or transforms");
        void Reject(string second)
        {
            string target = Path.Combine(scratch, "rejected");
            try { Ue3SceneSet.Write(target, a, second); }
            catch (InvalidDataException) when (!Path.Exists(target)) { return; }
            throw new InvalidDataException("Invalid scene input created a result");
        }
        Reject(a);
        Reject(Scene("WrongBasis", right: false));
        Reject(Scene("Missing", brokenLink: true));
        Reject(Scene("Overrides", mismatch: true));
        File.AppendAllText(Path.Combine(c, "color_C.texture"), "changed");
        Reject(c);
        Console.WriteLine("UE3_SCENE_SET_TESTS PASS");
    }
}
