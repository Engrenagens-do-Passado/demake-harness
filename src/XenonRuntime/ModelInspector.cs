using System.Numerics;
using helengine;

namespace XenonRuntime;

// Each original stream is inspected independently. No inference of placements, LOD or behavior.
sealed class ModelInspector : ILevel
{
    readonly Stage stage;
    readonly Entity[] nodes;
    readonly string[] names;
    int selected;
    float yaw, pitch;
    public string Status => $"{selected+1}/{nodes.Length}    {names[selected]}    •    Tab próximo fluxo    Setas girar    R redefinir";

    public ModelInspector(Stage stage, Game game, string root)
    {
        this.stage = stage;
        string folder = Path.Combine(root, "outros-jogos");
        var wanted = game.Models!.ToHashSet(StringComparer.Ordinal);
        if (wanted.Count == 0 || wanted.Count != game.Models!.Length) throw new InvalidDataException("Invalid selection.");
        var rows = File.ReadLines(Path.Combine(folder, "recursos.tsv")).Select(line => line.Split('\t'))
            .Where(a => a.Length == 10 && a[0] == game.Source && wanted.Contains(a[3])).ToDictionary(a => a[3]);
        var neutral = stage.Material(.77f,.79f,.81f);
        neutral.LightingModel = RuntimeMaterialLightingModel.MetalRoughPbr;
        names = new string[wanted.Count];
        nodes = new Entity[wanted.Count];
        for (int i=0; i<nodes.Length; i++)
        {
            var row = rows[game.Models[i]];
            names[i] = row[3] + "    " + row[2].Split(',')[0];
            using var model = new Resource(row[3],row[4],row[9]).Load<ModelAsset>(folder);
            var points = model.Positions.Select(Stage.V).ToArray();
            var lo = points.Aggregate(Vector3.Min);
            var hi = points.Aggregate(Vector3.Max);
            var span = Vector3.Distance(lo,hi);
            if (!float.IsFinite(span) || span <= 0) throw new InvalidDataException(row[3]);
            // Display units only. The original HELE stream is never modified on disk.
            model.Positions = points.Select(p => Stage.V((p-(lo+hi)*.5f)*(2/span))).ToArray();
            nodes[i] = stage.Place(row[3],stage.Mesh(model),Enumerable.Repeat(neutral,model.Submeshes.Length).ToArray(),Matrix4x4.Identity);
            nodes[i].Enabled = i == 0;
        }
    }

    public void Step(float seconds,Controls keys)
    {
        if (keys.Pressed(Keys.Tab))
        {
            nodes[selected].Enabled = false;
            selected = (selected+1)%nodes.Length;
            nodes[selected].Enabled = true;
        }
        if (keys.Pressed(Keys.R)) yaw = pitch = 0;
        yaw += seconds*keys.Axis(Keys.Right,Keys.Left);
        pitch += seconds*keys.Axis(Keys.Up,Keys.Down);
        stage.Camera(new Vector3(0,0,1.9f),0,0);
        float4.CreateFromYawPitchRoll(yaw,pitch,0,out var rotation);
        nodes[selected].LocalOrientation = rotation;
    }

    public void Check()
    {
        var keys = new Controls();
        for (int i=1; i<=nodes.Length; i++)
        {
            keys.Push(Keys.Tab);
            Step(0,keys);
            keys.Release(Keys.Tab);
            if (selected != i%nodes.Length || !nodes[selected].Enabled || nodes.Count(n=>n.Enabled)!=1)
                throw new InvalidOperationException("Stream selection failed.");
        }
    }
}
