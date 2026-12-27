using helengine.files;
using helengine.skinning.runtime;

namespace helengine.demake.windows;

/// <summary>Registers the optional skin codec with the editor without adding helengine.files to the player.</summary>
public sealed class BspSceneSkinSerializer : IEditorAssetPayloadSerializer
{
    /// <summary>The value kind reserved for this plugin by helengine.core.</summary>
    public EditorAssetBinaryValueKind ValueKind => EditorAssetBinaryValueKind.SkinBindingAsset;

    /// <summary>Installs the plugin serializer and delegates the envelope and numeric marker to the editor.</summary>
    public static void Serialize(Stream destination, SkinBinding binding)
    {
        EditorAssetPayloadSerializerRegistry.Register(new BspSceneSkinSerializer());
        EditorAssetBinarySerializer.Serialize(destination, binding);
    }

    /// <summary>Only concrete bindings have the model identity and influence tables required by the codec.</summary>
    public bool Handles(Asset asset) => asset is SkinBinding;

    /// <summary>Reject invalid mutable tables before the editor writes the header.</summary>
    public void Validate(Asset asset) => ((SkinBinding)asset).ValidateForSerialization();

    /// <summary>
    /// The editor and runtime expose different writer types. As for hierarchy clips, share the runtime payload
    /// implementation and forward bytes with the editor's exact endianness and numeric policy.
    /// </summary>
    public void Write(helengine.files.EngineBinaryWriter writer, Asset asset)
    {
        ArgumentNullException.ThrowIfNull(writer);
        using var stream = new MemoryStream();
        using (var payload = global::helengine.EngineBinaryWriter.Create(stream, writer.Endianness))
        {
            payload.NumericPolicy = writer.NumericPolicy;
            SkinBindingReader.Write(payload, (SkinBinding)asset);
        }
        var bytes = stream.GetBuffer();
        for (int i = 0; i < stream.Length; i++) writer.WriteByte(bytes[i]);
    }

    /// <summary>The editor dispatches an already validated envelope and the runtime decodes its binding tables.</summary>
    public Asset Read(global::helengine.EngineBinaryReader reader) => SkinBindingReader.ReadPayload(reader);
}
