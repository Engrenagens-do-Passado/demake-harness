using System.Buffers.Binary;
using helengine.files;

namespace helengine.demake.windows;

public sealed partial class WindowsLibrary
{
    internal const string UnlitShaderId = "MeshUnlit";

    /// <summary>Builds the one-pass textured material used by geometry and skeletal imports.
    /// The texture ID is relative to the engine's cooked/imported directory.</summary>
    public static ShaderMaterialAsset Unlit(string id, string texture, bool masked, byte opacity=255,
        bool additive=false, float maskThreshold=128f/255f, bool textureAlpha=false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(texture);

        // Shader constants are always 32-bit GPU data, independently of the HELE coordinate profile.
        static byte[] Buffer(float x, float y, float z, float w)
        {
            var bytes = new byte[16];
            BinaryPrimitives.WriteSingleLittleEndian(bytes, x);
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(4), y);
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(8), z);
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(12), w);
            return bytes;
        }

        if(!float.IsFinite(maskThreshold) || maskThreshold is <0 or >1)
            throw new ArgumentOutOfRangeException(nameof(maskThreshold));
        float intensity=additive ? opacity/255f : 1;
        var material = new ShaderMaterialAsset {
            Id = id,
            RuntimeAssetId = RuntimeAssetIdGenerator.Generate(id),
            ShaderAssetId = UnlitShaderId,
            VertexProgram = UnlitShaderId + ".vs",
            PixelProgram = UnlitShaderId + ".ps",
            Variant = "default",
            DiffuseTextureAssetId = texture,
            CastsShadows = false,
            ReceivesShadows = false,
            ConstantBuffers = [
                new MaterialConstantBufferAsset { Name = "BaseColorBuffer", Data = Buffer(intensity,intensity,intensity,additive?1:opacity/255f) },
                new MaterialConstantBufferAsset { Name = "AlphaMaskBuffer", Data = Buffer(masked ? 1 : 0,maskThreshold,0,0) }
            ]
        };
        material.RenderState.CullMode = MaterialCullMode.None;
        material.RenderState.BlendMode = opacity==255 && !textureAlpha ? MaterialBlendMode.Opaque : MaterialBlendMode.AlphaBlend;
        if(additive)
        {
#if HELENGINE_SCENE_COOK
            material.RenderState.BlendMode = MaterialBlendMode.Additive;
#else
            throw new NotSupportedException("Additive materials require the current Helengine scene compiler.");
#endif
        }
        material.RenderState.DepthTestEnabled = true;
        material.RenderState.DepthWriteEnabled = !additive && opacity==255 && !textureAlpha;
        return material;
    }
}
