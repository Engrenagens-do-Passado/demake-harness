using System.Buffers.Binary;
using System.Numerics;

namespace helengine.demake.unreal3;

public static partial class StaticMeshInstances
{
    /// <summary>
    /// A single cooked 536/43 StaticMeshActor placed directly in a Level. Slot zero is its
    /// StaticMeshComponent. Local prefab overrides are resolved from export archetypes.
    /// The returned transform follows UE3 row-vector order in original source units.
    /// </summary>
    public static StaticMeshInstance ReadActor(PropertyPackage package, int actorId)
    {
        ArgumentNullException.ThrowIfNull(package);
        if (package.Version is not (536, 43, false))
            throw new InvalidDataException("Unsupported static mesh actor revision " + package.Version);
        var table = package.Table;
        var actor = Export(table, actorId, "StaticMeshActor");
        Export(table, actor.Parent, "Level");
        var tags = ActorProperties536(package, actor);
        int componentId = (Field(tags, "StaticMeshComponent", "ObjectProperty")?.Value as NativeObjectReference)?.Index ?? 0;
        var component = Export(table, componentId, "StaticMeshComponent");
        if (component.Parent != actorId)
            throw new InvalidDataException($"Foreign component #{componentId} in actor #{actorId}");
        var fields = ComponentProperties536(package, actor, component);
        int mesh = (Field(fields, "StaticMesh", "ObjectProperty")?.Value as NativeObjectReference)?.Index ?? 0;
        if (mesh > 0) Export(table, mesh, "StaticMesh");
        if (mesh < 0 && table.Imports[-mesh - 1].Kind != "StaticMesh")
            throw new InvalidDataException($"Invalid mesh import {mesh}");

        // Subtract PrePivot in actor-local space. ComponentToWorld prepends local scale
        // exactly once. Neither the actor's pivot nor its location is a scaled vertex.
        var pivot = Vector(tags, "PrePivot", Vector3.Zero);
        var location = Vector(tags, "Location", Vector3.Zero);
        var scale = Vector(tags, "DrawScale3D", Vector3.One) *
                    ((float?)Field(tags, "DrawScale", "FloatProperty")?.Value ?? 1);
        if (Field(tags, "Translation", "StructProperty") != null ||
            fields.Items.Any(t => t.Name.Text is "AbsoluteTranslation" or "AbsoluteRotation" or "AbsoluteScale"
                && t.Value is not false))
            throw new InvalidDataException("Unsupported absolute component transform or actor translation");
        var pose = Pose(fields) * Matrix4x4.CreateTranslation(-pivot) *
                   Matrix4x4.CreateScale(scale) * Pose(tags) * Matrix4x4.CreateTranslation(location);
        var instance = new StaticMeshInstance(actorId, 0, componentId, mesh, pose)
        {
            Scale = (float?)Field(fields, "Scale", "FloatProperty")?.Value ?? 1,
            Scale3D = Vector(fields, "Scale3D", Vector3.One),
            Materials = MaterialReferences(fields, table),
            HiddenGame = Field(tags, "bHidden", "BoolProperty")?.Value is true ||
                         Field(fields, "HiddenGame", "BoolProperty")?.Value is true,
            CollideActors = (bool?)Field(fields, "CollideActors", "BoolProperty")?.Value
        };
        var world = instance.ComponentToWorld;
        Validate(world);
        if (MathF.Abs(world.GetDeterminant()) < 1e-12f)
            throw new InvalidDataException("Degenerate static mesh actor transform");
        return instance;
    }

    const ulong HasStack536 = 0x0200000000000000UL;

    static TaggedProperties ActorProperties536(PropertyPackage package, PackageTable.Export actor)
    {
        // Empty state stack: node, state node, 64-bit probe mask, latent action,
        // zero pushed states, no script offset, net index. Other stack forms are unknown.
        var bytes = package.ExportBytes(actor.Id).Span;
        if ((actor.Flags & HasStack536) == 0 || bytes.Length < 32 ||
            BinaryPrimitives.ReadInt32LittleEndian(bytes) != actor.Class ||
            BinaryPrimitives.ReadInt32LittleEndian(bytes[4..]) != actor.Class ||
            BinaryPrimitives.ReadInt32LittleEndian(bytes[20..]) != 0 ||
            BinaryPrimitives.ReadInt32LittleEndian(bytes[24..]) != -1)
            throw new InvalidDataException("Unsupported 536/43 actor stack");
        var fields = package.ReadTagged(actor.Id, 32);
        if (!fields.NativeTail.IsEmpty) throw new InvalidDataException("Unexpected actor data after properties");
        if (actor.Archetype <= 0)
        {
            RequireDefault536(package.Table, actor.Archetype, "Engine.Default__StaticMeshActor");
            return fields;
        }
        var prefab = Export(package.Table, actor.Archetype, "StaticMeshActor");
        if ((prefab.Flags & HasStack536) != 0 || prefab.Archetype > 0 ||
            prefab.Parent <= 0 || package.Table.Exports[prefab.Parent - 1].Kind == "Level")
            throw new InvalidDataException("Unsupported static mesh actor archetype");
        RequireDefault536(package.Table, prefab.Archetype, "Engine.Default__StaticMeshActor");
        var defaults = package.ReadTagged(prefab.Id, 4);
        if (!defaults.NativeTail.IsEmpty) throw new InvalidDataException("Unexpected actor archetype data");
        if (Field(fields, "StaticMeshComponent", "ObjectProperty") is null)
            throw new InvalidDataException("A level actor must own its own component");
        return Override536(fields, defaults);
    }

    static TaggedProperties ComponentProperties536(PropertyPackage package, PackageTable.Export actor,
        PackageTable.Export component)
    {
        var tags = package.ReadTagged(component.Id, 8);
        if (component.Archetype <= 0)
        {
            RequireDefault536(package.Table, component.Archetype, "Engine.Default__StaticMeshActor.StaticMeshComponent0");
            return tags;
        }
        var prefab = Export(package.Table, actor.Archetype, "StaticMeshActor");
        var original = Export(package.Table, component.Archetype, "StaticMeshComponent");
        var owner = package.ReadTagged(prefab.Id, 4);
        if (original.Parent != prefab.Id ||
            (Field(owner, "StaticMeshComponent", "ObjectProperty")?.Value as NativeObjectReference)?.Index != original.Id)
            throw new InvalidDataException("Mismatched component archetype owner");
        RequireDefault536(package.Table, original.Archetype, "Engine.Default__StaticMeshActor.StaticMeshComponent0");
        return Override536(tags, package.ReadTagged(original.Id, 8));
    }

    static void RequireDefault536(PackageTable table, int reference, string expected)
    {
        if (reference != 0 && (reference > 0 || reference < -table.Imports.Length ||
                              table.ObjectPath(reference) != expected))
            throw new InvalidDataException("Unresolved or unexpected archetype " + reference);
    }

    static TaggedProperties Override536(TaggedProperties local, TaggedProperties inherited)
    {
        // Preserve explicit false, zero and null references. An omitted property alone inherits.
        var names = local.Items.Select(t => t.Name.Text).ToHashSet(StringComparer.Ordinal);
        return local with { Items = [.. local.Items, .. inherited.Items.Where(t => !names.Contains(t.Name.Text))] };
    }
}
