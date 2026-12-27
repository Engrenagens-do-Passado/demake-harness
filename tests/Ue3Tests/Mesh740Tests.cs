using System.Text;
using helengine.demake.unreal3;
internal static class Mesh740Tests {
    internal static int Run() {
        int checks = 0;
        void Check(bool ok) {
            checks++;
            if (!ok)
                throw new Exception("StaticMesh 740 check " + checks);
        }
        void Reject(Action action) {
            bool rejected = false;
            try {
                action();
            }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected);
        }
        foreach (int sets in new[] { 1, 2, 3 })
        foreach (bool colors in new[] { false, true }) {
            byte[] bytes = Fixture(sets, colors);
            var before = (byte[])bytes.Clone();
            var mesh = StaticMeshLod.Read740(bytes, 100);
            Check(mesh.Position(1).X == 1 && mesh.Position(2).Y == 1 && mesh.Uv(1).X == 1 && mesh.Indices.Span.SequenceEqual(new ushort[] { 0, 1, 2 }));
            Check(mesh.Vertices == 3 && mesh.Triangles == 1 && mesh.UvSets == sets && mesh.ColorBytes.Length == (colors ? 12 : 0) && mesh.UnparsedNativeTail.Length == 4);
            Check(bytes.AsSpan().SequenceEqual(before));
            if (colors)
                Check(mesh.VertexColorBytes(2).Span.SequenceEqual(new byte[] { 8, 9, 10, 11 }));
        }
        foreach(int sets in new[]{1,2,3}){
            var repeated = Fixture(sets,true,2);
            var clone = repeated.ToArray();
            var mesh = StaticMeshLod.Read740(repeated,100);
            Check(mesh.ColorBytes.Length==24 && mesh.ColorBytes.Span[..12].SequenceEqual(mesh.ColorBytes.Span[12..]));
            Check(mesh.VertexColorBytes(2).Span.SequenceEqual(new byte[]{8,9,10,11}));
            Check(mesh.NativeBytes.Span.SequenceEqual(clone) && mesh.Indices.Span.SequenceEqual(new ushort[]{0,1,2}));
            int first = repeated.AsSpan().IndexOf(mesh.ColorBytes.Span);
            for(int i=0;i<24;i++){
                var bad = repeated.ToArray();
                bad[first+i]^=1;
                Reject(()=>StaticMeshLod.Read740(bad,100));
            }
            Reject(()=>StaticMeshLod.Read740(Fixture(sets,true,3),100));
            Reject(()=>StaticMeshLod.Read740(repeated.AsMemory(0,first+23),100));
            var mismatch = repeated.ToArray();
            BitConverter.GetBytes(3).CopyTo(mismatch,first-4);
            Reject(()=>StaticMeshLod.Read740(mismatch,100));
        }
        Reject(() => StaticMeshLod.Read740(Fixture(4, false), 100));
        var source = Fixture(1, false);
        Reject(() => StaticMeshLod.Read740(source, 101));
        Reject(() => StaticMeshLod.Read740(source.AsMemory(0, 100), 100));
        byte[] Change(int at, int value) {
            var bytes = (byte[])source.Clone();
            BitConverter.GetBytes(value).CopyTo(bytes, at);
            return bytes;
        }
        Reject(() => StaticMeshLod.Read740(Change(48, 19), 100));
        Reject(() => StaticMeshLod.Read740(Change(52, 2), 100));
        Reject(() => StaticMeshLod.Read740(Change(32, 6), 100));
        Reject(() => StaticMeshLod.Read740(Change(28, 42), 100));
        Check(StaticMeshLod.Read740(Change(28, 42), 100, id => id == 42).Vertices == 3);
        Reject(() => StaticMeshLod.Read740(Change(28, 42), 100, id => id != 42));
        Reject(() => StaticMeshLod.Read740(Change(96, 2), 100));
        Reject(() => StaticMeshLod.Read740(Change(120, 2), 100));
        Reject(() => StaticMeshLod.Read740(Change(241, 6), 100));
        var nan = (byte[])source.Clone();
        BitConverter.GetBytes(float.NaN).CopyTo(nan, 141);
        Reject(() => StaticMeshLod.Read740(nan, 100));
        foreach (var variant in new[] { (740, 27), (741, 26), (740, 0) }) {
            byte[] header = new byte[128];
            BitConverter.GetBytes(0x9e2a83c1u).CopyTo(header, 0);
            BitConverter.GetBytes((uint)(variant.Item1 | (variant.Item2 << 16))).CopyTo(header, 4);
            Reject(() => new StaticMeshPackage("synthetic", header));
        }
        foreach (int length in Enumerable.Range(0, StaticMeshLod.Read740(source, 100).ParsedThrough))
            Reject(() => StaticMeshLod.Read740(source.AsMemory(0, length), 100));
        return checks;
    }
    internal static byte[] Fixture(int sets, bool colors, int copies = 1) {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream, Encoding.UTF8, true);
        void I(params int[] values) {
            foreach (int n in values)
                w.Write(n);
        }
        for (int i = 0; i < 7; i++)
            w.Write(i < 3 ? 0f : 1f);
        I(0, 32, 0, 8, 0, 18, 1, 0, 0, 0, 172, 1);
        I(0, 1, 1, 1, 0, 1, 0, 2, 0, 1, 0, 1);
        w.Write((byte)0);
        I(12, 3, 12, 3);
        foreach (float f in new[] { 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f, 0f })
            w.Write(f);
        I(sets, 8 + 4 * sets, 3, 0, 8 + 4 * sets, 3);
        for (int v = 0; v < 3; v++) {
            w.Write(0x80808080u);
            w.Write(0xff808080u);
            for (int uv = 0; uv < sets; uv++) {
                w.Write(BitConverter.HalfToUInt16Bits((Half)v));
                w.Write(BitConverter.HalfToUInt16Bits((Half)uv));
            }
        }
        I(colors ? 4 : 0, colors ? 3 * copies : 0);
        if (colors) {
            I(4, 3 * copies);
            for (int i = 0; i < 12 * copies; i++)
                w.Write((byte)(i % 12));
        }
        I(3, 2, 3);
        w.Write((ushort)0);
        w.Write((ushort)1);
        w.Write((ushort)2);
        I(0x12345678);
        return stream.ToArray();
    }
}
