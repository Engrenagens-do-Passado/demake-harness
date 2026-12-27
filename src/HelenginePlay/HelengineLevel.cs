using System.Numerics;
using System.Text.RegularExpressions;
using helengine;
using helengine.files;

namespace helengine.demake.play;

public sealed partial class PlayWorld
{
    sealed record Surface(string Name,string Model,string? Texture,int Triangles);
    sealed record Level(Surface[] Surfaces);

    // The positions of WindowsLibrary surfaces are Z-up in source units.
    // Transform them once, before collecting triangles and uploading vertices.
    void TransformLevelMesh(ModelAsset raw)
    {
        if(raw.Positions.Length==0 || raw.Submeshes.Length==0 ||
           (raw.Normals!=null && raw.Normals.Length!=raw.Positions.Length))
            throw new InvalidDataException("Malformed level model "+raw.Id);
        for(int i=0;i<raw.Positions.Length;i++)
        {
            var p=raw.Positions[i];
            raw.Positions[i]=new(p.X*scale,p.Z*scale,-p.Y*scale);
            if(raw.Normals!=null)
            {
                var n=raw.Normals[i];
                raw.Normals[i]=new(n.X,n.Z,-n.Y);
            }
        }
    }

    Entity DrawLevelMesh(ModelAsset raw,string? texture,string label,string? directory=null)
    {
        var material=Material(texture==null?null:new(texture,texture,""),label,sourceDirectory:directory);
        return Place(raw.Id,Mesh(raw),Enumerable.Repeat(material,raw.Submeshes.Length).ToArray(),Matrix4x4.Identity);
    }

    void Surfaces()
    {
        var level=Read<Level>(Path.Combine(root,"level.json"));
        foreach(var row in level.Surfaces)
        {
            using var raw=Load<ModelAsset>(new(row.Model,row.Model,""));
            if(raw.Indices32.Length!=checked(3*row.Triangles))throw new InvalidDataException(row.Model);
            if(Regex.IsMatch(row.Name,@"^(wc/)?sky_",RegexOptions.IgnoreCase) ||
               row.Name is "wc/caulk_shadow" or "wc/shadowcaster" or "wc/hdrportal_darken" or "wc/hdrportal_lighten"
                   or "wc/ch_godray01")
            {
                hidden++;
                continue;
            }
            TransformLevelMesh(raw);
            Emit(raw,Matrix4x4.Identity,row.Model,_=>row.Name);
            if(graphics)DrawLevelMesh(raw,row.Texture,row.Name);
        }
    }

    /// <summary>Place one additional Z-up HELE mesh. Its motion and collision are owned by the caller.</summary>
    public Entity LoadMesh(string modelID,string? textureID,string sourceDirectory,string materialName="")
    {
        if(!graphics)throw new InvalidOperationException("Mesh placement needs a rendering world.");
        if(!Path.IsPathFullyQualified(sourceDirectory))throw new ArgumentException("Expected absolute asset directory.");
        using var raw=Load<ModelAsset>(new(modelID,modelID,""),sourceDirectory);
        TransformLevelMesh(raw);
        return DrawLevelMesh(raw,textureID,materialName,sourceDirectory);
    }
}
