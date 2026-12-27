using System.Globalization;
using System.Text.Json;
using helengine.character.runtime;

namespace helengine.demake.desktop;

// Ordered key/value pairs preserve distinct outputs sharing the same event name.
internal sealed class MapEntity(KeyValuePair<string,string>[] fields)
{
    public string this[string field] => fields.FirstOrDefault(x=>x.Key==field).Value ?? "";
    public float Number(string field) => float.Parse(this[field],CultureInfo.InvariantCulture);
    public double Seconds(string field) => double.Parse(this[field],CultureInfo.InvariantCulture);
    public double Delay(string output,string target,string action)
    {
        var args=fields.Where(x=>x.Key==output).Select(x=>x.Value.Split([',','\u001b']))
            .Single(a=>a.Length==5 && a[0]==target && a[1]==action);
        return double.Parse(args[3],CultureInfo.InvariantCulture);
    }
    public float3 Origin(float scale)
    {
        var values=this["origin"].Split(' ',StringSplitOptions.RemoveEmptyEntries)
            .Select(v=>float.Parse(v,CultureInfo.InvariantCulture)).ToArray();
        if(values.Length!=3)throw new InvalidDataException("Expected three map coordinates");
        return new(values[0]*scale,values[2]*scale,-values[1]*scale);
    }
    public static MapEntity[] Read(string root)
    {
        var fields=JsonSerializer.Deserialize<KeyValuePair<string,string>[][]>(
            File.ReadAllBytes(Path.Combine(root,"entities.json"))) ?? throw new InvalidDataException("Entity data missing");
        return fields.Select(row=>new MapEntity(row)).ToArray();
    }
}

internal abstract record SceneActions(double Delay);
internal sealed record Ride(double Start,int Brush,PlatformRoute Route) : SceneActions(Start);
internal sealed record Passage(double Start,Gateway Entry,Gateway Exit,Func<float3,float,bool> Close,
                               float3 OutsideTrigger,float3 InsideTrigger) : SceneActions(Start);
