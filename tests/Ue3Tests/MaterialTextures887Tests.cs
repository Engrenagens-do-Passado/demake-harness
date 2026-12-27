using System.Buffers.Binary;
using helengine.demake.unreal3;

internal static partial class Program
{
    static void MaterialTextures887Checks()
    {
        byte[] data = new byte[(21 + 2 + 4) * 4];
        void Set(int i, int value) => BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(i * 4), value);
        Set(0,1);
        Set(3,2);
        Set(8,1);
        Set(9,2);
        Set(10,-5);
        Set(11,76);
        Set(18,1);
        Set(23,0x316014c8);
        Require(MaterialTextures887.Decode(data).SequenceEqual([-5,76]), "887 material signed texture list");
        Reject(() => MaterialTextures887.Decode(data[..^1]), "Short trailer");
        Set(9,int.MaxValue);
        Reject(() => MaterialTextures887.Decode(data), "Texture count overflow");
        Set(9,2);
        Set(18,int.MaxValue);
        Reject(() => MaterialTextures887.Decode(data), "Material record count overflow");
        Set(18,1);
        Set(12,2);
        Reject(() => MaterialTextures887.Decode(data), "Unexpected material flag");
        Set(12,0);
        Set(23,1372559816);
        Set(24,1);
        Set(26,1);
        Set(8,2); // WallWalking_M exports #257 and #274 use a second UV channel.
        Require(MaterialTextures887.Decode(data).SequenceEqual([-5,76]), "887 variable trailer");
        Set(26,2);
        Reject(() => MaterialTextures887.Decode(data), "Unknown trailer flag");
    }
}
