using System.Buffers.Binary;
using System.Numerics;
using helengine.demake.unreal3;

/// <summary>Independent synthetic bytes and adversarial mutations; no original game data is embedded.</summary>
internal static class Mesh727Tests {
    sealed record Fixture(byte[] Bytes, int Header, int Section, int Positions, int Compression, int Origin, int Scale, int Packed, int Attributes, int Indices, int Colors, int ColorCount, int VertexCount, int String, int Platform);
    static int Checks;
    internal static int Rejections { get; private set; }
    static void Need(bool condition, string message) {
        Checks++;
        if (!condition)
            throw new Exception(message);
    }
    static void Reject(Action action, string message) {
        bool rejected = false;
        try {
            action();
        }
        catch (InvalidDataException) { rejected = true; }
        Need(rejected, message);
        Rejections++;
    }
    static Fixture Make(int positionStride = 8, int sets = 2) {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        void Int(int n) => w.Write(n);
        int Here() => checked((int)stream.Position);
        foreach (float v in new[] { 0f, 0f, 0f, 1f, 1f, 1f, 1.7321f })
            w.Write(v);
        Int(2);
        w.Write(new byte[96]);
        int header = Here();
        Int(19);
        Int(1);
        Int(0);
        Int(0);
        Int(0);
        Int(1000 + Here() + 4);
        Int(1);
        int section = Here();
        foreach (int v in new[] { -1, 0, 0, 1, 0, 1, 0, 2, 0, 1, 0, 1 })
            Int(v);
        int name = Here();
        Int(0);
        int platform = Here();
        w.Write((byte)0);
        int positions = Here();
        Int(positionStride);
        Int(3);
        int compression = Here();
        w.Write((ushort)(positionStride == 8 ? 1 : 0));
        int origin = Here();
        w.Write(0f);
        w.Write(0f);
        w.Write(0f);
        int scale = Here();
        w.Write(1f);
        w.Write(1f);
        w.Write(1f);
        Int(positionStride);
        Int(3);
        int packed = Here();
        if(positionStride == 8) {
            foreach (short v in new short[] { -32767, -32767, -32767, 32767, 32767, 32767, -32767, 32767, 0, 0, 32767, 32767 }) w.Write(v);
        } else {
            foreach(float v in new float[] { -1,-1,-1, 1,1,-1, 0,0,1 }) w.Write(v);
        }
        Int(sets);
        Int(8+sets*4);
        int vertexCount = Here();
        Int(3);
        Int(0);
        Int(8+sets*4);
        Int(3);
        int attributes = Here();
        w.Write(new byte[3*(8+sets*4)]);
        int colors = Here();
        Int(0);
        int colorCount = Here();
        Int(0);
        Int(3);
        Int(2);
        Int(3);
        int indices = Here();
        w.Write((ushort)0);
        w.Write((ushort)1);
        w.Write((ushort)2);
        Int(0x45671234);
        return new(stream.ToArray(), header, section, positions, compression, origin, scale, packed, attributes, indices, colors, colorCount, vertexCount, name, platform);
    }
    static StaticMesh727Inspection.NativeResult Read(byte[] bytes) => StaticMesh727Inspection.ReadNative(bytes, 1000, StaticMesh727PositionInterpretation.SignedNormalized32767Hypothesis, id => id == 2);
    internal static StaticMeshInfo ExtraUvFixture(int sets,int positionStride=12) {
        var f=Make(positionStride,sets);
        for(int v=0;v<3;v++)for(int set=0;set<sets;set++){
            int at=f.Attributes+v*(8+sets*4)+8+set*4;
            BinaryPrimitives.WriteUInt16LittleEndian(f.Bytes.AsSpan(at),BitConverter.HalfToUInt16Bits((Half)(v*.25f+set*.5f)));
            BinaryPrimitives.WriteUInt16LittleEndian(f.Bytes.AsSpan(at+2),BitConverter.HalfToUInt16Bits((Half)(-v*.5f-set*.25f)));
        }
        var read=Read(f.Bytes);
        return new(1,"synthetic/uv",new(0,0,0,[],f.Bytes),f.Bytes,read.Lod);
    }
    internal static int Run() {
        Checks = 0;
        Rejections = 0;
        var f = Make();
        var result = Read(f.Bytes);
        var lod = result.Lod;
        Need(lod.Vertices == 3 && lod.Triangles == 1, "exact counts");
        Need(lod.UvSets == 2 && lod.VertexStride == 16 && !lod.FullPrecisionUv, "exact channels");
        Need(lod.Position(0) == new Vector3(-1, -1, -1) && lod.Position(1) == new Vector3(1, 1, -1) && lod.Position(2) == new Vector3(0, 0, 1), "SNorm hypothesis endpoints");
        Need(result.Evidence.MaximumBoundsDeviation == 0, "extrema equal source bounds");
        Need(result.Evidence.DeclaredLodCount == 1, "source single LOD count retained");
        Need(lod.NativeBytes.Span.SequenceEqual(f.Bytes), "original native block unchanged");
        Need(lod.PositionBytes.Length == 36 && result.Evidence.PackedPositionBytes == 24, "decoded and packed streams distinct");
        Need(lod.UnparsedNativeTail.Length == 4, "opaque tail retained");
        Need(lod.Sections[0].Material == -1 && lod.Sections[0].Triangles == 1, "material and section preserved");
        Need(lod.Uv(2, 1) == Vector2.Zero, "UV accessor reused");
        Need(lod.VertexColorBytes(0).IsEmpty, "no invented vertex colors");
        Reject(() => StaticMesh727Inspection.ReadNative(f.Bytes, 1000, StaticMesh727PositionInterpretation.Unspecified, id => true), "explicit hypothesis required");
        Reject(() => StaticMesh727Inspection.ReadNative(f.Bytes, 1000, StaticMesh727PositionInterpretation.SignedNormalized32767Hypothesis, id => false), "owned body required");
        foreach (var v in new[] { new PackageVersion(727, 74, false), new(727, 75, true), new(576, 21, false), new(801, 30, false), new(887, 41, false) })
            Reject(() => StaticMesh727Inspection.RequireVersion(v), "variant gate remains exact");
        StaticMesh727Inspection.RequireVersion(new(727, 75, false));
        Need(true, "exact gate accepts");
        void BadInt(int at, int value, string message) {
            var bytes = (byte[])f.Bytes.Clone();
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(at), value);
            Reject(() => Read(bytes), message);
        }
        BadInt(f.Header + 20, 1, "false absolute raw offset");
        BadInt(f.Header, 20, "internal revision");
        BadInt(f.Header + 4, 3, "unverified LOD count unsupported");
        BadInt(f.Header + 8, 1, "nonempty raw bulk unsupported");
        BadInt(f.Section + 16, 1, "section gap");
        BadInt(f.Section + 20, 2, "section overflow");
        BadInt(f.Section + 28, 3, "section vertex bounds");
        BadInt(f.Section + 36, -1, "negative fragment count");
        BadInt(f.Positions, 12, "wrong packed stride");
        BadInt(f.Positions + 4, -1, "negative vertex count");
        BadInt(f.Origin, 0x7f800000, "nonfinite origin");
        BadInt(f.Scale, 0x40000000, "scale mismatches source bounds");
        BadInt(f.VertexCount, 4, "attribute count mismatch");
        BadInt(f.String, int.MaxValue, "unbounded section string");
        BadInt(f.Colors, 4, "unsupported color stream");
        BadInt(f.ColorCount, 3, "unprovided color data");
        var shortBad = (byte[])f.Bytes.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(shortBad.AsSpan(f.Compression), 2);
        Reject(() => Read(shortBad), "unverified compression enum");
        shortBad = (byte[])f.Bytes.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(shortBad.AsSpan(f.Indices), 3);
        Reject(() => Read(shortBad), "index out of range");
        shortBad = (byte[])f.Bytes.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(shortBad.AsSpan(f.Packed + 6), 0);
        Reject(() => Read(shortBad), "unexpected packed W");
        shortBad = (byte[])f.Bytes.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(shortBad.AsSpan(f.Attributes + 8), 0x7c00);
        Reject(() => Read(shortBad), "infinite UV");
        shortBad = (byte[])f.Bytes.Clone();
        shortBad[f.Platform] = 1;
        Reject(() => Read(shortBad), "unsupported platform payload");
        var ambiguous = (byte[])f.Bytes.Clone();
        f.Bytes.AsSpan(f.Header, 28).CopyTo(ambiguous.AsSpan(32));
        BinaryPrimitives.WriteInt32LittleEndian(ambiguous.AsSpan(52), 1000 + 32 + 24);
        Reject(() => Read(ambiguous), "ambiguous header rejected");
        foreach (int length in new[] { 0, 31, f.Header + 27, f.Packed + 1, f.Attributes + 1, f.Indices + 5 })
            Reject(() => Read(f.Bytes.AsSpan(0, length).ToArray()), "truncated native block");
        Reject(() => new StaticMeshLod(f.Bytes, 3, 3, 2, 16, false, lod.Sections, lod.Indices.ToArray(), 0, f.Attributes, f.Indices, lod.ParsedThrough, 8, decodedPositions: new byte[35]), "reject partial float3 stream");
        for (int i = 0; i < lod.ParsedThrough; i++)
            Reject(() => Read(f.Bytes.AsSpan(0, i).ToArray()), "covered prefix " + i);
        foreach(var pair in new[]{(8,1),(12,1),(12,2)}) {
            var extra=Make(pair.Item1,pair.Item2);
            var read=Read(extra.Bytes);
            Need(read.Lod.Vertices==3 && read.Lod.Triangles==1 && read.Lod.UvSets==pair.Item2 && read.Lod.VertexStride==8+pair.Item2*4,"new family counts");
            Need(read.Evidence.PositionStride==pair.Item1 && read.Evidence.PackedPositionBytes==3*pair.Item1,"evidence source width");
            Need(read.Lod.NativeBytes.Span.SequenceEqual(extra.Bytes),"new native bytes unchanged");
            Need(read.Lod.Position(0)==new Vector3(-1,-1,-1) && read.Lod.Position(2)==new Vector3(0,0,1),"new family positions");
            Need(read.Lod.AttributeBytes.Length==3*(8+pair.Item2*4),"new family attributes");
            Need(read.Lod.Uv(2,pair.Item2-1)==Vector2.Zero && read.Lod.VertexColorBytes(0).IsEmpty,"new family channel access");
            if(pair.Item1==12) Need(read.Lod.PositionBytes.Span.SequenceEqual(extra.Bytes.AsSpan(extra.Packed,36)),"float3 original bytes exact");
            void Bad(int at,int value,string message){var b=(byte[])extra.Bytes.Clone();BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(at),value);Reject(()=>Read(b),message);}
            Bad(extra.Positions,16,"unsupported source width");
            Bad(extra.Packed-8,pair.Item1==8?12:8,"source bulk width mismatch");
            Bad(extra.Packed-4,2,"source bulk count mismatch");
            Bad(extra.Attributes-20,99,"unsupported attribute stride");
            Bad(extra.Attributes-12,1,"unsupported full precision UV");
            var marker=(byte[])extra.Bytes.Clone();BinaryPrimitives.WriteUInt16LittleEndian(marker.AsSpan(extra.Compression),(ushort)(pair.Item1==8?0:1));Reject(()=>Read(marker),"wrong position marker");
            if(pair.Item1==12){Bad(extra.Packed,0x7f800000,"nonfinite float position");Bad(extra.Origin,0x3f800000,"nonidentity float origin");Bad(extra.Scale,0x40000000,"nonidentity float scale");Bad(extra.Packed,unchecked((int)0xc0000000),"float position violates bounds");}
            var uv=(byte[])extra.Bytes.Clone();BinaryPrimitives.WriteUInt16LittleEndian(uv.AsSpan(extra.Attributes+8+(pair.Item2*2-1)*2),0x7c00);Reject(()=>Read(uv),"last UV component nonfinite");
            for(int i=0;i<read.Lod.ParsedThrough;i++)Reject(()=>Read(extra.Bytes.AsSpan(0,i).ToArray()),"new family truncated prefix");
        }
        foreach(var pair in new[]{(8,1),(8,2),(12,1),(12,2)}) {
            var fixture=Make(pair.Item1,pair.Item2);
            var bytes=(byte[])fixture.Bytes.Clone();
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(fixture.Header+4),2);
            var one=Read(fixture.Bytes);var two=Read(bytes);
            Need(two.Evidence.DeclaredLodCount==2,"two source LODs declared explicitly");
            Need(two.Lod.Vertices==one.Lod.Vertices&&two.Lod.Triangles==one.Lod.Triangles,"LOD0 counts unchanged");
            Need(two.Lod.NativeBytes.Span.SequenceEqual(bytes),"two LOD source bytes retained");
            Need(two.Lod.PositionBytes.Span.SequenceEqual(one.Lod.PositionBytes.Span),"LOD0 positions unchanged");
            Need(two.Lod.AttributeBytes.Span.SequenceEqual(one.Lod.AttributeBytes.Span),"UV and tangent/normal stream unchanged");
            Need(two.Lod.ColorBytes.Span.SequenceEqual(one.Lod.ColorBytes.Span),"color stream unchanged");
            Need(two.Lod.IndexBytes.Span.SequenceEqual(one.Lod.IndexBytes.Span),"LOD0 indices unchanged");
            Need(two.Lod.Sections[0].RawRecord.Span.SequenceEqual(one.Lod.Sections[0].RawRecord.Span),"section bytes unchanged");
            Need(two.Lod.UnparsedNativeTail.Span.SequenceEqual(one.Lod.UnparsedNativeTail.Span),"further LOD bytes remain opaque, not decoded");
            Need(two.Evidence.CollisionBytes==one.Evidence.CollisionBytes&&two.Lod.NativeBytes.Span.Slice(32,two.Evidence.CollisionBytes).SequenceEqual(one.Lod.NativeBytes.Span.Slice(32,one.Evidence.CollisionBytes)),"collision bytes unchanged");
            foreach(int count in new[]{0,3,int.MinValue,int.MaxValue}){var bad=(byte[])bytes.Clone();BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(fixture.Header+4),count);Reject(()=>Read(bad),"LOD count outside observed one/two subset");}
            var mixed=(byte[])bytes.Clone();fixture.Bytes.AsSpan(fixture.Header,28).CopyTo(mixed.AsSpan(32));BinaryPrimitives.WriteInt32LittleEndian(mixed.AsSpan(52),1000+32+24);Reject(()=>Read(mixed),"ambiguous single/two LOD anchors rejected");
            for(int i=0;i<two.Lod.ParsedThrough;i++)Reject(()=>Read(bytes.AsSpan(0,i).ToArray()),"two LOD header truncated LOD0 prefix");
        }
        foreach(int sets in new[]{3,4})foreach(int width in new[]{8,12}){
            var info=ExtraUvFixture(sets,width);var mesh=info.RenderLod0;
            Need(mesh.UvSets==sets&&mesh.VertexStride==8+sets*4&&mesh.Vertices==3&&mesh.Triangles==1,"three/four half UV family counts");
            Need(mesh.NativeBytes.Span.SequenceEqual(info.RawExport.Span),"three/four UV source unchanged");
            for(int v=0;v<3;v++)for(int set=0;set<sets;set++)Need(mesh.Uv(v,set)==new Vector2(v*.25f+set*.5f,-v*.5f-set*.25f),"distinct UV values retained for every set");
            var uvFixture=Make(width,sets);
            void Bad(int at,int value){var bytes=(byte[])uvFixture.Bytes.Clone();BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(at),value);Reject(()=>Read(bytes),"invalid extra UV metadata");}
            Bad(uvFixture.Attributes-24,5);Bad(uvFixture.Attributes-20,8);Bad(uvFixture.Attributes-16,2);Bad(uvFixture.Attributes-12,1);Bad(uvFixture.Attributes-8,4);Bad(uvFixture.Attributes-4,2);
            for(int set=0;set<sets;set++){var bytes=(byte[])uvFixture.Bytes.Clone();BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(uvFixture.Attributes+8+set*4+2),0x7e00);Reject(()=>Read(bytes),"NaN rejected in every additional UV set");}
            for(int i=0;i<mesh.ParsedThrough;i++)Reject(()=>Read(uvFixture.Bytes.AsSpan(0,i).ToArray()),"truncated three/four UV prefix");
        }
        ScaleCases();ColorCases();
        return Checks;
    }

    internal static StaticMeshInfo ColorFixture(int sets=4){var f=Make(8,sets);var bytes=WithColors(f);for(int v=0;v<3;v++)for(int set=0;set<sets;set++){int at=f.Attributes+v*(8+sets*4)+8+set*4;BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(at),BitConverter.HalfToUInt16Bits((Half)(v+.5f*set+.125f)));BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(at+2),BitConverter.HalfToUInt16Bits((Half)(-v-.5f*set-.25f)));}return new(1,"Synthetic.Color",null!,bytes,Read(bytes).Lod);}
    static byte[] WithColors(Fixture f){
        using var s=new MemoryStream();using var w=new BinaryWriter(s);w.Write(f.Bytes.AsSpan(0,f.Colors));
        foreach(int n in new[]{4,3,4,3})w.Write(n);
        w.Write(new byte[]{1,2,3,4,5,6,7,8,201,202,203,204});
        w.Write(f.Bytes.AsSpan(f.Colors+8));return s.ToArray();
    }
    static void ColorCases(){
        for(int sets=1;sets<=4;sets++){
            var f=Make(8,sets);var bytes=WithColors(f);var m=Read(bytes).Lod;
            Need(m.ColorBytes.Span.SequenceEqual(new byte[]{1,2,3,4,5,6,7,8,201,202,203,204}),"727 exact four-byte color plane");
            Need(m.VertexColorBytes(2).Span.SequenceEqual(new byte[]{201,202,203,204}),"727 last vertex color");
            Need(m.NativeBytes.Span.SequenceEqual(bytes)&&m.UvSets==sets&&m.PositionBytes.Span.SequenceEqual(Read(f.Bytes).Lod.PositionBytes.Span)&&m.AttributeBytes.Span.SequenceEqual(Read(f.Bytes).Lod.AttributeBytes.Span),"727 colors do not alter positions or UV channels");
            void Bad(int at,int value,string why){var b=bytes.ToArray();BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(at),value);Reject(()=>Read(b),why);}
            Bad(f.Colors,8,"unsupported color stride");Bad(f.Colors+4,-1,"negative color count");Bad(f.Colors+4,2,"missing vertex color");Bad(f.Colors+4,6,"unverified multiple color planes");Bad(f.Colors+8,8,"wrong color bulk width");Bad(f.Colors+12,2,"color bulk count differs");
            Bad(f.Colors+28,2,"LOD population differs after colors");
            for(int end=0;end<m.ParsedThrough;end++)Reject(()=>Read(bytes[..end]),"colored stream truncated at "+end);
        }
    }
    static void ScaleCases(){
        foreach(int lodCount in new[]{1,2})foreach(var pair in new[]{(129f,(short)32512),(513f,(short)32703),(66197f,(short)32766)}){
            var f=Make();var bytes=f.Bytes.ToArray();BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(f.Header+4),lodCount);
            void Float(int at,float value)=>BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(at),value);
            float bound=pair.Item1*pair.Item2/32767f;
            for(int axis=0;axis<2;axis++){Float(12+axis*4,bound);Float(f.Scale+axis*4,pair.Item1);}
            Float(20,0);Float(f.Scale+8,1);
            for(int v=0;v<3;v++)for(int axis=0;axis<3;axis++){
                short value=axis==2?(short)0:(short)(Math.Sign(BinaryPrimitives.ReadInt16LittleEndian(f.Bytes.AsSpan(f.Packed+v*8+axis*2)))*pair.Item2);
                BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(f.Packed+v*8+axis*2),value);
            }
            var read=Read(bytes);
            Need(read.Evidence.Extent==new Vector3(pair.Item1,pair.Item1,1),"integer source scale retained beyond ceil-reconstructed bounds");
            Need(read.Lod.Position(0).Z==0&&read.Lod.Position(2).Z==0,"planar axis does not invent thickness");
            Need(read.Evidence.MaximumBoundsDeviation<=pair.Item1/32767+.002f,"original one-quantum extrema tolerance");
            Need(read.Lod.NativeBytes.Span.SequenceEqual(bytes),"extended scale source bytes unchanged");
            void Bad(int at,float value,string reason){var b=bytes.ToArray();BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(at),value);Reject(()=>Read(b),reason);}
            Bad(f.Scale,pair.Item1+MathF.Ceiling(pair.Item1/32767)+2,"scale beyond one-quantum interval");
            Bad(f.Scale,pair.Item1-.5f,"fractional packed scale");
            Bad(f.Scale,0,"zero packed scale");Bad(f.Scale,-1,"negative packed scale");Bad(f.Scale,float.PositiveInfinity,"infinite scale");Bad(f.Scale,float.NaN,"NaN scale");
            Bad(f.Origin,.1f,"origin mismatch remains rejected");
            var bad=bytes.ToArray();BinaryPrimitives.WriteInt16LittleEndian(bad.AsSpan(f.Packed+2),0);Reject(()=>Read(bad),"packed extrema inconsistent with bounds");
            bad=bytes.ToArray();BinaryPrimitives.WriteUInt16LittleEndian(bad.AsSpan(f.Packed+6),0);Reject(()=>Read(bad),"scale extension does not relax W");
        }
        foreach(var pair in new[]{(129f,127.99609f),(513f,511.99805f),(66197f,66194.98f),(1f,0f),(1f,1f)})Need(StaticMesh727Inspection.ScaleConsistent(pair.Item1,pair.Item2),"observed scale interval");
        foreach(var pair in new[]{(130f,127.99609f),(0f,0f),(-1f,0f),(1.5f,1f),(128f,129f),(float.PositiveInfinity,1f),(1f,float.NaN)})Need(!StaticMesh727Inspection.ScaleConsistent(pair.Item1,pair.Item2),"invalid scale interval");
    }
}
