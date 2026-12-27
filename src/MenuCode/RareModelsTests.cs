using System.Buffers.Binary;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    static void RareModelTests(Action<bool> check)
    {
        var data = new byte[480];
        var gpu = new byte[128];
        void Put(int offset, int value) => BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(offset), value);
        void Word(int offset, uint value) => BinaryPrimitives.WriteUInt32BigEndian(gpu.AsSpan(offset), value);
        void Reject()
        {
            try { RareModels("invalid", data, gpu); check(false); }
            catch (InvalidDataException) { check(true); }
        }
        Put(20, 176); Put(180, 192);
        Put(192, 0x01010001); Put(196, 232); Put(204, 176); Put(208, 0x01010000);
        Put(216, 1); Put(220, 224);
        Put(232, 0x02010002); Put(236, 276); Put(244, 192); Put(248, 0x1ff00);
        Put(256, 3); Put(260, 264); Put(264, 48); Put(268, 60); Put(272, 20 << 16);
        Put(276, 0x06010003); Put(288, 232); Put(296, 3); Put(300, 1); Put(308, 3); Put(316, 112);
        Word(0, 1); Word(12, 0x3df81000); Word(16, 0x00393a88); Word(20, 5);
        Word(24, 0x05f82000); Word(28, 0x401f3b01); Word(32, 0x405);
        Word(68, 0x3f800000); Word(92, 0x3f800000); Word(84, 0x3c000000); Word(104, 0x38003c00);
        Word(112, 0x00000001); Word(116, 0x00020000);
        var mesh = RareModels("triangle", data, gpu, 1024, 2048).Single();
        check(mesh.Name == "triangle-0");
        check(mesh.Positions.SequenceEqual(new float[] {0,0,0,1,0,0,0,1,0}));
        check(mesh.Uv != null && mesh.Uv.SequenceEqual(new float[] {0,0,1,0,0.5f,1}));
        check(mesh.Indices.SequenceEqual(new uint[] {0,1,2}));
        Put(208, 0x00000200);
        check(RareModels("weights", data, gpu).Single().Uv == null);
        Put(208, 0x01010000);
        Put(248, 0x20001); Put(260, 416); Put(416, 48); Put(420, 60); Put(424, 20 << 16);
        Put(428, 0); Put(432, 12); Put(436, 4 << 16);
        check(RareModels("extra", data, gpu).Single().Positions.SequenceEqual(mesh.Positions));
        Put(432, 11); Reject(); Put(248, 0x1ff00); Put(260, 264);
        Put(296, 0); Put(300, 0); Put(316, 0); Put(348, 112); Put(380, 0x10003);
        check(RareModels("split", data, gpu).Single().Indices.SequenceEqual(mesh.Indices));
        Put(380, 0x20003); Reject(); Put(380, 3);
        Word(116, 0x00030000); Reject(); Word(116, 0x00020000);
        Word(32, 0x406); Reject(); Word(32, 0x405);
        Word(28, 0x40061b01); Reject(); Word(28, 0x401f3b01);
        Word(68, 0x7f800000); Reject(); Word(68, 0);
        Put(268, 59); Reject(); Put(268, 60);
        Put(236, 232); Reject(); Put(236, 276);
        Put(180, 476); Reject();
    }
}
