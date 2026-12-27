using System.Buffers.Binary;
using System.Text;
using helengine;
using helengine.demake.windows;
using helengine.files;
using helengine.skinning.runtime;

/// <summary>Offline regression checks for the HELE skin plugin and standalone HSKN v1 compatibility.</summary>
internal static class BspSceneSkinTests
{
    const string Name = "studio/fixture/mesh.hmodel";

    /// <summary>Models a sequential package stream that exposes no length, current position or seek API.</summary>
    sealed class ForwardOnly(byte[] bytes) : Stream
    {
        readonly MemoryStream input = new(bytes, writable:false);
        public override bool CanRead => input.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer,int offset,int count) => input.Read(buffer,offset,count);
        public override int ReadByte() => input.ReadByte();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void Write(byte[] buffer,int offset,int count) => throw new NotSupportedException();
        public override void SetLength(long length) => throw new NotSupportedException();
        public override void Flush() { }
        protected override void Dispose(bool disposing)
        {
            if (disposing) input.Dispose();
            base.Dispose(disposing);
        }
    }

    static void Check(bool valid, string field)
    {
        if (!valid) throw new InvalidDataException("HELE skin test failed at " + field);
    }

    static void Reject(byte[] data, ModelAsset model, string label, bool forwardOnly = false)
    {
        using Stream stream = forwardOnly ? new ForwardOnly(data) : new MemoryStream(data, writable:false);
        try { using var invalid = SkinBinding.Read(stream, model); }
        catch (Exception e) when (e is InvalidDataException or InvalidOperationException or EndOfStreamException)
        {
            Check(stream.CanRead, "borrowed rejected stream");
            return;
        }
        throw new InvalidDataException("Skin accepted " + label);
    }

    static byte[] SetInt32(byte[] source, int position, int value)
    {
        byte[] result = (byte[])source.Clone();
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(position), value);
        return result;
    }

    static byte[] SetByte(byte[] source, int position, byte value)
    {
        byte[] result = (byte[])source.Clone();
        result[position] = value;
        return result;
    }

    static void Equal(SkinBinding input, SkinBinding actual)
    {
        Check(actual.ModelId == input.ModelId && actual.Id == "studio/fixture/mesh.hskin", "ids");
        Check(input.Joints.SequenceEqual(actual.Joints), "joint poses and UTF-8 paths");
        Check(input.Offsets.SequenceEqual(actual.Offsets) && input.Points.SequenceEqual(actual.Points), "influences");
    }

    /// <summary>Construct an independent legacy fixture using the .NET string encoding of the original authoring tool.</summary>
    static byte[] Legacy(string path)
    {
        using var memory = new MemoryStream();
        using var writer = new BinaryWriter(memory, Encoding.UTF8, leaveOpen:true);
        writer.Write("HSKN"u8);
        writer.Write(1);
        writer.Write(Name);
        writer.Write(1);
        writer.Write(2);
        writer.Write(2);
        writer.Write(path);
        writer.Write(-1);
        foreach (float v in new float[] {1,2,3,0,0,0,1}) writer.Write(v);
        writer.Write(0);
        writer.Write(1);
        writer.Write(2);
        for (int i = 0; i < 2; i++)
        {
            writer.Write(0);
            writer.Write(1f);
            writer.Write((float)i);
            writer.Write(2f);
            writer.Write(3f);
        }
        writer.Flush();
        return memory.ToArray();
    }

    public static void Run()
    {
        using var model = new ModelAsset { Id = Name, Positions = [float3.Zero,float3.UnitX] };
        string path = "Raiz/Antebraço/" + new string('a', 140);
        using var skin = new SkinBinding(Name,
            [new("Raiz",-1,BonePose.Identity), new(path,0,new BonePose(new float3(1,-2,3),new float4(.5f,.5f,-.5f,.5f)))],
            [0,2,3], [new(0,.25f,float3.UnitX),new(1,.75f,float3.UnitY),new(1,1,float3.UnitZ)]);
        using var output = new MemoryStream();
        BspSceneSkinSerializer.Serialize(output,skin);
        Check(output.CanWrite,"borrowed editor stream");
        byte[] data = output.ToArray();
        output.Position = 0;
        var header = global::helengine.EngineBinaryHeaderSerializer.Read(output);
        Check(header.FormatId == PackagedAssetBinarySerializer.FormatId &&
              header.RecordKind == (ushort)PackagedAssetBinarySerializer.RecordKind &&
              header.Version == PackagedAssetBinarySerializer.CurrentVersion &&
              header.ValueKind == (ushort)EditorAssetBinaryValueKind.SkinBindingAsset, "official HELE dispatch");
        using (var reader = global::helengine.EngineBinaryReader.Create(output,header.Endianness))
        {
            var policy = RealBinaryCodec.ReadAndValidatePolicy(reader,RealRepresentation.Policy);
            Check(reader.ReadByte()==SkinBindingReader.LayoutVersion && reader.ReadString()==Name,"payload header");
            Check(policy.StorageBits == data[13] && policy.ArithmeticBits == data[14],"precision marker");
        }
        output.Position = 0;
        using (var decoded = (SkinBinding)EditorAssetBinarySerializer.Deserialize(output))
            Equal(skin, decoded);
        Check(output.Position == output.Length, "editor payload size");
        output.Position = 0;
        using (var decoded = SkinBinding.Read(output,model)) Equal(skin,decoded);
        Check(output.CanRead && output.Position == output.Length,"borrowed runtime stream");
        using (var forward = new ForwardOnly(data))
        using (var decoded = SkinBinding.Read(forward,model)) Equal(skin,decoded);
        using var runtime = new MemoryStream();
        skin.Write(runtime);
        Check(data.SequenceEqual(runtime.ToArray()),"editor and runtime byte equivalence");

        // At 64 bits a float-only writer would silently round all three of these components.
        var precise = new float3(Real.FromDouble(1d / 7),Real.FromDouble(1d / 11),Real.FromDouble(-1d / 13));
        using (var exact = new SkinBinding(Name,
            [new("Raiz",-1,new BonePose(precise,float4.Identity))],[0,1,2],
            [new(0,1,precise),new(0,1,float3.Zero)]))
        using (var buffer = new MemoryStream())
        {
            BspSceneSkinSerializer.Serialize(buffer,exact);
            buffer.Position=0;
            using var restored = SkinBinding.Read(buffer,model);
            Equal(exact,restored);
        }

        int other = RealRepresentation.Policy.StorageBits == 64 ? 32 : 64;
        using var foreign = new MemoryStream();
        EditorAssetBinarySerializer.Serialize(foreign,skin,new NumericPrecisionPolicy(other,other));
        Check(foreign.Length - data.Length == (7 * skin.Joints.Length + 3 * skin.Points.Length) *
            (other - RealRepresentation.Policy.StorageBits) / 8, "precision-dependent layout");
        foreign.Position = 0;
        using (var decoded = (SkinBinding)EditorAssetBinarySerializer.Deserialize(foreign)) Equal(skin,decoded);
        Reject(foreign.ToArray(),model,"foreign runtime numeric policy");

        int table = 20 + Encoding.UTF8.GetByteCount(Name);
        int scalar = RealRepresentation.Policy.StorageBits / 8;
        int rootParent = table + 12 + 4 + Encoding.UTF8.GetByteCount("Raiz");
        int point = data.Length - skin.Points.Length * (8 + 3 * scalar);
        foreach (int index in new[] {0,4,5,6,8,10,12,13,14,15}) Reject(SetByte(data,index,255),model,"header byte "+index);
        Reject(SetInt32(data,16,int.MaxValue),model,"unbounded model id",true);
        Reject(SetByte(data,20,0xff),model,"malformed UTF-8");
        Reject(SetInt32(data,table,65537),model,"joint count");
        Reject(SetInt32(data,table+4,3),model,"vertex count");
        Reject(SetInt32(data,table+8,int.MaxValue),model,"point count");
        Reject(SetInt32(data,table+8,16777216),model,"point count with no matching payload");
        Reject(SetInt32(data,table+12,int.MaxValue),model,"unbounded joint name");
        Reject(SetInt32(data,rootParent,0),model,"cyclic parent");
        Reject(SetInt32(data,rootParent+4+7*scalar-4,0),model,"zero rotation quaternion");
        Reject(SetInt32(data,point-8,0),model,"empty influence range");
        Reject(SetInt32(data,point,2),model,"unknown influence joint");
        Reject(SetInt32(data,point+4,BitConverter.SingleToInt32Bits(float.NaN)),model,"NaN weight");
        Reject(SetInt32(data,point+4,0),model,"unnormalized weights");
        Reject(SetInt32(data,point+8+scalar-4,unchecked((int)0x7ff80000)),model,"NaN point");
        Reject(data[..^1],model,"truncated HELE");
        Reject(data[..^1],model,"truncated forward-only HELE",true);
        Reject([..data,0],model,"trailing HELE");
        Reject([..data,0],model,"trailing forward-only HELE",true);

        byte[] old = Legacy(path);
        using (var file = new MemoryStream(old))
        using (var loaded = SkinBinding.Read(file,model))
        {
            Check(loaded.Joints.Single().Path==path && loaded.Joints[0].Bind.Translation==new float3(1,2,3) &&
                loaded.Points[1].Offset==new float3(1,2,3),"HSKN v1 data");
            using var migrated = new MemoryStream();
            BspSceneSkinSerializer.Serialize(migrated,loaded);
            migrated.Position = 0;
            using var restored = SkinBinding.Read(migrated,model);
            Equal(loaded,restored);
        }
        using (var legacy = new ForwardOnly(old))
        using (var loaded = SkinBinding.Read(legacy,model)) Check(loaded.Points.Length==2,"forward-only HSKN");
        Reject(SetInt32(old,4,2),model,"legacy version");
        Reject(old[..^1],model,"truncated HSKN");
        Reject([..old,0],model,"trailing HSKN");
        Reject(SetInt32(old,8,-1),model,"legacy name overflow",true);
        model.Id = "studio/fixture/other.hmodel";
        Reject(old,model,"legacy wrong mesh");
        Reject(data,model,"HELE wrong mesh");
        skin.Offsets[0] = 1;
        using var invalid = new MemoryStream();
        try { BspSceneSkinSerializer.Serialize(invalid,skin); }
        catch (InvalidDataException)
        {
            Check(invalid.Length==0,"validation before editor header");
            Console.WriteLine($"HELE_SKIN_OK policy={RealRepresentation.Policy.Identity} editor=OK runtime=OK legacy=OK rejection=OK");
            return;
        }
        throw new InvalidDataException("Editor accepted a mutated skin.");
    }
}
