using System.Diagnostics;
using System.Runtime.InteropServices;

namespace helengine.demake.unreal3.recorder;

// Each recording belongs to one identified game process and one foreground window.
internal sealed class Take : IDisposable {
    readonly StreamWriter writer;
    readonly Stopwatch time=Stopwatch.StartNew();
    long nextFlush;
    long last=-1;
    bool closed;
    internal Match Owner { get; }
    internal string PathName { get; }
    internal bool Paused {get;private set;}
    internal int Samples {get;private set;}
    internal long Elapsed=>time.ElapsedMilliseconds;
    internal PadState LastPad {get;private set;}
    internal int PadSamples {get;private set;}
    internal int Markers {get;private set;}

    internal Take(string root,Match owner) {
        Owner=owner;
        string dir=Path.Combine(root,owner.Game.Id);
        Directory.CreateDirectory(dir);
        PathName=Path.Combine(dir,DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfffffff'Z'")+"-"+owner.Game.Id+".csv");
        writer=new StreamWriter(new FileStream(PathName,FileMode.CreateNew,FileAccess.Write,FileShare.Read));
        try {
            writer.WriteLine(Frame.Header);
            writer.WriteLine(Frame.Boundary(0,"start"));
            writer.Flush();
        } catch {writer.Dispose();throw;}
    }
    internal void Pause() {
        if(Paused||closed)return;
        Paused=true;LastPad=default;writer.WriteLine(Frame.Boundary(Elapsed,"pause"));writer.Flush();
    }
    internal bool Resume(Match? active) {
        if(!Paused || closed || active!=Owner)return false;
        writer.WriteLine(Frame.Boundary(Elapsed,"resume"));writer.Flush();
        Paused=false;
        return true;
    }
    internal void Capture(Match? active,Func<bool> stillInGame,Func<Keys,bool> down,Motion move,bool mark,Func<PadState>? readPad=null) {
        if(closed||Paused)return;
        if(active!=Owner || !stillInGame()){Pause();return;}
        long ms=Elapsed;
        if(ms==last && !mark && move==default)return;
        var pad=readPad?.Invoke()??default;
        string row=Frame.Row(ms,mark?"mark":"sample",down,move,pad);
        if(!stillInGame()){Pause();return;}
        writer.WriteLine(row);
        LastPad=pad;
        if(pad.Source!=PadSource.None)PadSamples++;
        Samples++;last=ms;
        if(mark)Markers++;
        if(ms>=nextFlush || mark){writer.Flush();nextFlush=ms+250;}
    }
    public void Dispose() {
        if(closed)return;
        closed=true;
        time.Stop();
        using(writer)writer.WriteLine(Frame.Boundary(Elapsed,"stop"));
    }
}
