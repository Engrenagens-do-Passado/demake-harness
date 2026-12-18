using System.Globalization;
using System.Text;
using System.Text.Json;
namespace helengine.demake.unreal3.ReferenceWindow;

internal static class Gallery {
    internal sealed record Film(string Name,string Type,string Detail,string? History,string? Archived,string? Recorded);
    static string Value(JsonElement e,string id)=>e.GetProperty(id).GetString()??throw new InvalidDataException(id);
    internal static async Task<int> Run(string list,string layout,string ff,string dest) {
        var input=JsonSerializer.Deserialize<Film[]>(File.ReadAllBytes(list),Program.Json)!;
        Program.Require(!Path.Exists(dest) && input.Length is >=1 and <=100,"Use an unused output directory and at least one film");
        Directory.CreateDirectory(dest);
        var data=new List<object>();
        var hashes=new List<History.Stage>();
        var locale=CultureInfo.GetCultureInfo("pt-BR");
        for(int i=0;i<input.Length;i++) {
            var f=input[i];
            string file=$"video-{i+1:00}.mp4",poster=$"poster-{i+1:00}.jpg",source,checksum,metrics,date,duration;
            string? before=null;
            Program.Require((f.History==null)!=(f.Archived==null),"Supply one evidence type");
            var r=JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(f.History??f.Archived!));
            if(f.History!=null) {
                var clip=r.GetProperty("recordings").EnumerateArray().Single(c=>Value(c,"role")=="emulator");
                var decode=r.GetProperty("decoderPreview");
                source=Value(clip,"file");checksum=Value(clip,"sha256");
                before=$"antes-{i+1:00}.mp4";
                hashes.Add(History.Preserve(Value(decode,"file"),Path.Join(dest,before),Value(decode,"sha256"),"decoder"));
                date=r.GetProperty("recordedUtc").GetDateTimeOffset().UtcDateTime.ToString("dd/MM/yyyy · HH:mm 'UTC'",locale);
                metrics=r.GetProperty("presentationFps").GetDouble().ToString("F2",locale)+" FPS medidos   ·   "+r.GetProperty("displayed")+" de "+r.GetProperty("sourceFrames")+" quadros exibidos";
                duration=(r.GetProperty("sourceFrames").GetInt32()/30d).ToString("0.#",locale)+" s";
            } else {
                Program.Require(Value(r,"step")=="verified-recording-excerpt","Unknown archive");
                source=Path.Join(Path.GetDirectoryName(f.Archived!)!,"abertura-ps1.mp4");checksum=Value(r,"previewSha256");
                metrics="Trecho da gravação preservada   ·   FPS de apresentação sem medição neste corte";
                date=DateOnly.ParseExact(f.Recorded!,"yyyy-MM-dd",CultureInfo.InvariantCulture).ToString("dd/MM/yyyy",locale);
                duration=r.GetProperty("seconds").GetDecimal().ToString("0.#",locale)+" s";
            }
            hashes.Add(History.Preserve(source,Path.Join(dest,file),checksum,"display"));
            var c=await Program.Run(ff,["-nostdin","-v","error","-n","-threads","1","-filter_threads","1","-protocol_whitelist","file","-i",source,
                "-vf","fps=2,thumbnail=12,scale=640:480","-frames:v","1","-q:v","2","-threads","1",Path.Join(dest,poster)],60);
            Program.Successful(c);Program.Require(new FileInfo(Path.Join(dest,poster)).Length>150,"Empty poster");
            data.Add(new{f.Name,f.Type,f.Detail,file,poster,before,duration,metrics,date});
        }
        string html=layout=="default"?ReviewPages.Gallery:File.ReadAllText(layout);
        Program.Require(html.Split("__FILMS__").Length==2 && !html.Contains("https://") && !html.Contains("http://"),"Local player only");
        var final=html.Replace("__FILMS__",JsonSerializer.Serialize(data,Program.Json));
        Program.Require(!final.Contains("__FILMS__") && hashes.Select(x=>x.File).Distinct().Count()==hashes.Count && hashes.All(x=>Program.Hash(x.File)==x.Sha256),"Inconsistent gallery");
        File.WriteAllText(Path.Join(dest,"index.html"),final,new UTF8Encoding(false));
        Program.WriteNew(Path.Join(dest,"evidence.json"),new{data,hashes,pageSha=Program.Hash(Path.Join(dest,"index.html")),source=Program.Identity(list)});
        Console.WriteLine("GALLERY_OK items="+data.Count+" videos="+hashes.Count+" "+dest);
        return 0;
    }
}
