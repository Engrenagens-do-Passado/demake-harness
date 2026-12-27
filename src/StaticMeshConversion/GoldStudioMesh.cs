using helengine.skinning.runtime;

namespace helengine.demake.windows;

public sealed partial class WindowsLibrary
{
    List<object> StudioModels(byte[] b, string prefix, BindJoint[] joints, StudioTexture[] textures,
                              int[][] families, out int triangles)
    {
        int parts = I(b,204);
        int body = StudioTable(b,I(b,208),parts,76,64);
        int budget = 2_000_000;
        var models = new List<object>();
        triangles = 0;
        for (int bodyPartIndex = 0; bodyPartIndex < parts; bodyPartIndex++, body += 76)
        {
            string bodyPart = StudioName(b,body,64);
            int variants = I(b,body+64), divisor = I(b,body+68);
            Check(divisor > 0 && models.Count + (long)variants <= 1024, "Invalid Studio body group");
            int at = StudioTable(b,I(b,body+72),variants,112,256);
            for (int index = 0; index < variants; index++, at += 112)
            {
                string name = StudioName(b,at,64);
                string? model = null, skin = null;
                var materials = new List<StudioSlot>();
                int count = I(b,at+72);
                Check(I(b,at+104) == 0 && I(b,at+108) == 0, "Unsupported Studio model groups");
                if (count == 0)
                {
                    // A blank variant is selectable and contributes no mesh.
                    Check(I(b,at+80) == 0 && I(b,at+92) == 0, "Studio geometry without mesh commands");
                }
                else
                {
                    string source = $"{prefix}part/{bodyPartIndex}/{index}";
                    model = CanonicalPackagedAssetPath.Normalize(prefix + Key(source,"hmodel"));
                    skin = Path.ChangeExtension(model,".hskin");
                    int table = StudioTable(b,I(b,at+76),count,20,1024);
                    var mesh = new Mesh();
                    var points = new List<SkinPoint>();
                    for (int m = 0; m < count; m++, table += 20)
                    {
                        int reference = I(b,table+8);
                        Check((uint)reference < families[0].Length, "Studio mesh has an invalid skin reference");
                        var tex = textures[families[0][reference]];
                        int first = mesh.indices.Count;
                        StudioCommands(b,at,table,joints,tex,mesh,points,ref budget);
                        mesh.Part(tex.name,first);
                        materials.Add(new(tex.name,tex.texture,tex.material,tex.flags,reference));
                    }
                    StudioGeometry(source,model,skin,joints,mesh,points);
                    triangles += mesh.indices.Count/3;
                }
                models.Add(new {bodyPart,bodyPartIndex,@base=divisor,index,name,model,skin,materials});
            }
        }
        Check(triangles > 0, "Studio body contains no triangles");
        return models;
    }

    /// <summary>Expand signed strip/fan packets. A corner can split at a UV or normal seam.</summary>
    static void StudioCommands(byte[] b, int model, int surface, BindJoint[] joints, StudioTexture tex,
                               Mesh mesh, List<SkinPoint> points, ref int budget)
    {
        int nv = I(b,model+80), nn = I(b,model+92);
        int vertexJoints = StudioTable(b,I(b,model+84),nv,1,32768);
        int vertices = StudioTable(b,I(b,model+88),nv,12,32768);
        int normalJoints = StudioTable(b,I(b,model+96),nn,1,32768);
        int normals = StudioTable(b,I(b,model+100),nn,12,32768);
        int remaining = I(b,surface), p = I(b,surface+4);
        Check(remaining > 0 && remaining <= budget && p >= StudioHeaderSize, "Invalid Studio mesh packet");
        budget -= remaining;
        var corners = new Dictionary<(int,int,short,short),uint>();
        for (;;)
        {
            Range(b,p,1,2);
            int command = BitConverter.ToInt16(b,p);
            p += 2;
            if (command == 0) break;
            int size = Math.Abs(command);
            Check(size >= 3 && size - 2 <= remaining, "Invalid Studio strip or fan length");
            remaining -= size - 2;
            Range(b,p,size,8);
            uint first = 0, previous = 0;
            for (int k = 0; k < size; k++, p += 8)
            {
                int v = U(b,p), n = U(b,p+2);
                short s = BitConverter.ToInt16(b,p+4), t = BitConverter.ToInt16(b,p+6);
                var key = (v,n,s,t);
                if (!corners.TryGetValue(key,out uint current))
                {
                    Check(v < nv && n < nn, "Studio corner outside its vertex or normal table");
                    int joint = b[vertexJoints+v];
                    Check(joint < joints.Length && joint == b[normalJoints+n], "Incompatible Studio skin joint");
                    int a = vertices+v*12, d = normals+n*12;
                    var local = GoldStudioSpace.Position(F(b,a),F(b,a+4),F(b,a+8));
                    var normal = GoldStudioSpace.Direction(F(b,d),F(b,d+4),F(b,d+8));
                    var bind = joints[joint].Bind;
                    var point = Stored(bind.TransformPoint(local));
                    // A few original items include zero normals. Keep the data for Helengine's skinning policy.
                    double squared = (double)normal.LengthSquared();
                    Check(float.IsFinite((float)point.LengthSquared()) && (squared == 0 || Math.Abs(squared-1) < .01),
                          "Invalid Studio position or normal");
                    current = (uint)mesh.positions.Count;
                    corners.Add(key,current);
                    mesh.positions.Add(point);
                    mesh.normals.Add(Stored(float4.RotateVector(normal,bind.Rotation)));
                    mesh.uv.Add(new((float)s / tex.width,(float)t / tex.height));
                    points.Add(new(joint,1,local));
                }
                if (k == 0) first = current;
                if (k >= 2)
                {
                    // Reverse Studio's front face once. Strips alternate, fans retain the anchor.
                    bool odd = command > 0 && (k & 1) != 0;
                    mesh.indices.Add(odd ? previous : first);
                    mesh.indices.Add(current);
                    mesh.indices.Add(odd ? first : previous);
                    if (command > 0) first = previous;
                }
                previous = current;
            }
        }
        Check(remaining == 0, "Studio strip/fan triangle count mismatch");
    }

    void StudioGeometry(string source, string id, string skin, BindJoint[] joints, Mesh mesh, List<SkinPoint> points)
    {
        using var model = new ModelAsset {
            Id=id, Positions=mesh.positions.ToArray(), Normals=mesh.normals.ToArray(), TexCoords=mesh.uv.ToArray(),
            Indices16=[], Indices32=mesh.indices.ToArray(), Submeshes=mesh.slots.ToArray(),
            BoundsMin=mesh.positions.Aggregate(float3.Min), BoundsMax=mesh.positions.Aggregate(float3.Max)
        };
        Write(model,source);
        using var file = File.OpenRead(Path.Combine(root,id));
        using var decoded = (ModelAsset)PackagedAssetBinarySerializer.Deserialize(file);
        // ModelAsset's packaged wire format carries vertices, not editor preview bounds.
        Check(decoded.Id == id && decoded.RuntimeAssetId == model.RuntimeAssetId &&
              decoded.Positions.Aggregate(float3.Min).Equals(model.BoundsMin) &&
              decoded.Positions.Aggregate(float3.Max).Equals(model.BoundsMax),
              "Studio model identity or bounds mismatch");
        var binding = new SkinBinding(id,joints.ToArray(),Enumerable.Range(0,points.Count+1).ToArray(),points.ToArray());
        using var releaseBinding = (object)binding as IDisposable;
        using var buffer = new MemoryStream();
#if HELENGINE_SCENE_COOK
        BspSceneSkinSerializer.Serialize(buffer,binding);
#else
        // Published converter dependencies may predate the HELE skin value kind.
        binding.Write(buffer);
#endif
        buffer.Position = 0;
        var read = SkinBinding.Read(buffer,decoded);
        using var releaseRead = (object)read as IDisposable;
        Check(read.Joints.SequenceEqual(joints) && read.Offsets.SequenceEqual(binding.Offsets) &&
              read.Points.SequenceEqual(points), "Studio skin roundtrip mismatch");
        for (int i = 0; i < read.Points.Length; i++)
        {
            var point = read.Points[i];
            var actual = read.Joints[point.Joint].Bind.TransformPoint(point.Offset);
            Check(Stored(actual).Equals(decoded.Positions[i]), "Studio skin fails to reconstruct bind mesh");
        }
        buffer.Position = 0;
        string sha256 = Hash(buffer);
        using var output = File.Open(Path.Combine(root,skin),FileMode.CreateNew,FileAccess.Write);
        buffer.WriteTo(output);
        Record(source,"skin",new {Id=skin,sha256,joints=joints.Length,points=points.Count,
                                  zeroNormals=decoded.Normals.Count(n=>n == float3.Zero)});
    }
}
