using System.Globalization;
using System.Text.Json;

namespace helengine.demake.windows;

public sealed partial class WindowsLibrary
{
    // Only this offline adapter knows BSP axes, units, render modes and solidity flags.
    // Geometry and trigger boxes share an index even when a volume has no visible faces.
    sealed class BspSceneLayout
    {
        internal readonly record struct Style(bool Solid, byte Opacity, bool Additive);
        readonly Dictionary<int,Style> styles = new();
        readonly double[][] volumes;
        readonly List<object> anchors = new();
        readonly List<object> interactions = new();
        readonly List<int> groups = new();
        readonly HashSet<int> hiddenSolids = new();
        readonly List<object> colliders = new();
        readonly List<object> fluids = new();

        public BspSceneLayout(JsonElement data, JsonElement poses, float scale)
        {
            bool gold = data.GetProperty("game").GetString()=="bsp30";
            if(data.TryGetProperty("liquids",out var water))
            {
                foreach(var cell in water.Deserialize<LiquidBox[]>() ?? throw new InvalidDataException("Invalid fluid table"))
                {
                    var b=cell.Bounds;
                    Check(b is {Length:6} && b.All(float.IsFinite) && b[0]<b[3] && b[1]<b[4] && b[2]<b[5],
                        "Invalid fluid bounds");
                    float[] bounds=[b[0]*scale,b[2]*scale,-b[4]*scale,b[3]*scale,b[5]*scale,-b[1]*scale];
                    fluids.Add(new { kind=cell.Contents,bounds });
                }
            }
            double[][] raw=data.GetProperty("bounds").Deserialize<double[][]>() ??
                throw new InvalidDataException("Missing BSP boxes");
            volumes=new double[raw.Length][];
            for(int i=0;i<raw.Length;i++)
            {
                var b=raw[i];
                Check(b is {Length:6} && b.All(double.IsFinite) && b[0]<=b[3] && b[1]<=b[4] && b[2]<=b[5],
                    "Invalid BSP box");
                volumes[i]=[b[0]*scale,b[2]*scale,-b[4]*scale,b[3]*scale,b[5]*scale,-b[1]*scale];
            }
            var rows=data.GetProperty("entities").Deserialize<KeyValuePair<string,string>[][]>() ??
                throw new InvalidDataException("Missing entity records");
            foreach(var fields in rows)
            {
                string Field(string key)=>fields.FirstOrDefault(kv=>kv.Key==key).Value ?? "";
                int Integer(string key)
                {
                    string value=Field(key);
                    if(value=="")return 0;
                    if(!int.TryParse(value,NumberStyles.Integer,CultureInfo.InvariantCulture,out int number))
                        throw new InvalidDataException($"Invalid integer field {key}");
                    return number;
                }
                string model=Field("model");
                int group=0;
                if(model.StartsWith('*'))
                {
                    Check(int.TryParse(model.AsSpan(1),NumberStyles.None,CultureInfo.InvariantCulture,out group) &&
                        group>0 && group<volumes.Length,"Invalid entity model number");
                    if(gold)
                    {
                        string kind=Field("classname");
                        // The same spawn bit has different meanings on different brush classes.
                        bool solid=kind switch
                        {
                            "func_illusionary" => false,
                            "func_rotating" => (Integer("spawnflags")&0x40)==0,
                            "func_water" or "func_door" => Integer("skin")==0 && (Integer("spawnflags")&8)==0,
                            "func_door_rotating" or "func_train" => (Integer("spawnflags")&8)==0,
                            _ => true
                        };
                        int mode=Integer("rendermode");
                        int alpha=mode is 2 or 5 ? Integer("renderamt") : 255;
                        Check(alpha is >=0 and <=255,"Render amount out of range");
                        Check(styles.TryAdd(group,new Style(solid,(byte)alpha,mode==5)),"Ambiguous BSP model owner");
                        // AAATRIGGER also appears on real trigger volumes. Admit only classes
                        // whose hidden brushes were verified to be solid at spawn.
                        if(solid && kind is "func_button" or "func_wall" or "func_breakable" or "func_door")
                            hiddenSolids.Add(group);
                        if(kind is "func_button" or "func_rot_button" or "func_healthcharger" or "func_recharge" ||
                            (kind is "func_door" or "func_door_rotating") && (Integer("spawnflags")&256)!=0)
                        {
                            // Two one-unit expansions form the query box. The facing test uses the
                            // absolute minimum plus the once-expanded size. The Z axis is reversed.
                            var v=volumes[group];
                            double d=2d*scale;
                            double[] reach=[v[0]-d,v[1]-d,v[2]-d,v[3]+d,v[4]+d,v[5]+d];
                            double[] aim=[v[0]-d,v[1]-d,v[2],v[3],v[4],v[5]+d];
                            interactions.Add(new { group,reach,aim });
                        }
                    }
                }
                string position=Field("origin");
                float[]? origin=null;
                if(position!="")
                {
                    var values=position.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
                    Check(values.Length==3,"Expected three origin coordinates");
                    float Coordinate(int index)
                    {
                        if(!float.TryParse(values[index],NumberStyles.Float,CultureInfo.InvariantCulture,out float v) ||
                            !float.IsFinite(v*scale))throw new InvalidDataException("Invalid origin coordinate");
                        return v*scale;
                    }
                    origin=[Coordinate(0),Coordinate(2),-Coordinate(1)];
                }
                anchors.Add(new { group,origin });
            }
            foreach(var pose in poses.EnumerateArray())
            {
                int id=pose.GetProperty("Model").GetInt32();
                if(pose.GetProperty("Independent").GetBoolean())groups.Add(id);
                if(!pose.GetProperty("Independent").GetBoolean() && styles.TryGetValue(id,out var s))
                    Check(s.Solid && s.Opacity==255 && !s.Additive,
                        $"Brush {id} needs Independent geometry to preserve its collision or blend state");
            }
        }

        public Style Surface(int group,string name)
        {
            if((uint)group>=(uint)volumes.Length)throw new InvalidDataException("Invalid surface group");
            var style=styles.GetValueOrDefault(group,new Style(true,255,false));
            if(name.StartsWith('!') || name is "sky" or "null" or "origin" or "hint" or "skip" or "aaatrigger")
                style=style with {Solid=false};
            return style;
        }

        public bool AcceptHidden(int group) => hiddenSolids.Contains(group) && groups.Contains(group);

        public void AddGlassCollider(int group,string model,int triangles)
        {
            Check(triangles>0 && groups.Contains(group),"Unassigned refractive brush");
            colliders.Add(new { group,model,triangles });
        }

        public void AddCollider(int group,string model,int triangles)
        {
            Check(triangles>0 && hiddenSolids.Remove(group),"Invalid or duplicate hidden collision mesh");
            colliders.Add(new { group,model,triangles });
        }

        public object Package(List<object> surfaces)=>new { version=2,volumes,anchors,groups,interactions,fluids,surfaces,colliders };
    }
}
