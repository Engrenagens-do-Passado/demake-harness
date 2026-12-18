using System.Text.Json;
using helengine.demake.unreal3.Harness;

namespace helengine.demake.unreal3.recorder;

internal sealed record Game(string Id, string Title, uint Steam, string File);
internal sealed record Match(Game Game, string Image, int Pid, nint Window);

internal sealed class GameCatalog {
    internal readonly Dictionary<string,Game> Installed = new(StringComparer.OrdinalIgnoreCase);
    internal readonly List<string> Warnings = [];
    internal static Game[] Games() {
        using var data=typeof(GameCatalog).Assembly.GetManifestResourceStream("games.json")
            ?? throw new InvalidDataException("Missing game catalog.");
        return JsonSerializer.Deserialize<Game[]>(data)!;
    }

    internal static GameCatalog Detect() {
        var roots=new Dictionary<uint,List<string>>();
        var games=Games();
        var args=new Options(["steam","--app",string.Join(',',games.Where(g=>g.Steam!=0).Select(g=>g.Steam))],"--app");
        string? issue=null;
        try {
            int code=SteamInstallations.Run(args,(app,dir)=>{
                if(!roots.TryGetValue(app,out var list)) roots.Add(app,list=[]);
                list.Add(dir);
            });
            if(code!=0) issue="Uma ou mais bibliotecas Steam não puderam ser conferidas.";
        } catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException) {
            issue=ex.Message;
        }
        var classic=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Microsoft Games","Gears of War");
        roots[0]=[Environment.GetEnvironmentVariable("GEARS_HOME") is string s && !string.IsNullOrWhiteSpace(s)?s:classic];
        var result=Resolve(games,roots,File.Exists);
        if(issue!=null)result.Warnings.Add(issue);
        return result;
    }
    internal static GameCatalog Resolve(Game[] games,Dictionary<uint,List<string>> roots,Func<string,bool> exists) {
        var result=new GameCatalog();
        foreach(var game in games) {
            if(roots.TryGetValue(game.Steam,out var list) && list.Count==1 && Path.IsPathFullyQualified(list[0])) {
                string exe=Path.GetFullPath(Path.Combine(list[0],game.File));
                if(exists(exe)){result.Installed.Add(exe,game);continue;}
            }
            result.Warnings.Add(game.Title+" ausente ou ambíguo");
        }
        return result;
    }

    internal Match? Find(string? fullPath,int pid,nint window) =>
        pid>0 && window!=0 && fullPath!=null && Installed.TryGetValue(fullPath,out var game)
            ? new Match(game,fullPath,pid,window) : null;
}
