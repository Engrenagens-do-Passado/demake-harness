using helengine.demake.unreal3.recorder;
using System.Windows.Forms;

internal static class Program {
    static int checks;
    static void Assert(bool ok,string message) {
        if(!ok)throw new InvalidDataException(message);
        checks++;
    }
    [STAThread]
    static int Main(string[] args) {
        if(args.Length is <1 or >2 || !Path.IsPathFullyQualified(args[0]) || Path.Exists(args[0]))
            throw new ArgumentException("Supply a new absolute test directory and optionally --installed.");
        var path=Directory.CreateDirectory(args[0]).FullName;
        var games=GameCatalog.Games();
        Assert(games.Length==7 && games.Select(g=>g.Id).Distinct().Count()==7,"catalog");
        var roots=games.ToDictionary(g=>g.Steam,g=>new List<string>{Path.Combine(path,g.Id)});
        var catalog=GameCatalog.Resolve(games,roots,_=>true);
        Assert(catalog.Installed.Count==7,"all simulated installations");
        var matches=catalog.Installed.Keys.Select((k,i)=>catalog.Find(k,i+1,i+1)!).ToList();
        foreach(var item in matches) {
            Assert(item!=null && item.Game.File.EndsWith(Path.GetFileName(item.Image)),"matching image");
            Assert(catalog.Find(Path.Combine(path,Path.GetFileName(item!.Image)),item.Pid,item.Window)==null,"same name elsewhere");
            Assert(catalog.Find(item.Image,0,item.Window)==null && catalog.Find(item.Image,item.Pid,0)==null,"not foreground");
        }
        roots[games[0].Steam].Add(path);
        Assert(GameCatalog.Resolve(games,roots,_=>true).Installed.Count==6,"ambiguous root");
        Assert(GameCatalog.Resolve(games,roots,_=>false).Installed.Count==0,"unknown binary");
        string[] header=Frame.Header.Split(',');
        const string legacy="ms,event,move_x,move_y,mouse_dx,mouse_dy,space,e,r,shift,left_mouse,right_mouse,q,g,c,f,t,ctrl,one,two,three,four,middle_mouse,mouse4,mouse5,wheel,wheel_x,w,a,s,d,tab,enter,escape,pause,up,down,left,right";
        Assert(Frame.Header.StartsWith(legacy+",",StringComparison.Ordinal),"legacy replay prefix");
        Assert(header.Distinct().Count()==header.Length,"distinct columns");
        var buttons=Frame.Buttons.Select(b=>b.Code).ToHashSet();
        Assert(buttons.Count==Frame.Buttons.Length,"distinct buttons");
        Assert(!buttons.Overlaps([Keys.F8,Keys.F9,Keys.LWin,Keys.RWin,Keys.PrintScreen]),"recorder and system keys");
        Assert(Enumerable.Range((int)Keys.A,26).All(k=>buttons.Contains((Keys)k)),"alphabet");
        Assert(Enumerable.Range(0,10).All(k=>buttons.Contains(Keys.D0+k) && buttons.Contains(Keys.NumPad0+k)),"number rows");
        foreach(var (name,code) in Frame.Buttons) {
            var fields=Frame.Row(123,"sample",k=>k==code,new Motion(-5,17,-120,240)).Split(',');
            Assert(fields.Length==header.Length && fields[Array.IndexOf(header,name)]=="1",name);
            Assert(fields[4]=="-5" && fields[5]=="17" && fields[25]=="-120" && fields[26]=="240","motion");
        }
        var sample=Frame.Row(1,"sample",k=>k is Keys.A or Keys.W or Keys.RShiftKey or Keys.XButton1,default);
        Assert(sample.StartsWith("1,sample,-1,1,"),"diagonal");
        byte[] raw=new byte[48];
        BitConverter.GetBytes(0x400).CopyTo(raw,28);
        BitConverter.GetBytes((short)-120).CopyTo(raw,30);
        BitConverter.GetBytes(-12).CopyTo(raw,36);
        BitConverter.GetBytes(15).CopyTo(raw,40);
        var m=RelativeMouse.Accumulate(default,raw);
        Assert(m==new Motion(-12,15,-120,0),"vertical wheel");
        raw[29]=8;raw[24]=1;
        Assert(RelativeMouse.Accumulate(m,raw)==new Motion(-12,15,-120,-120),"horizontal wheel on absolute device");
        raw[0]=1;
        Assert(RelativeMouse.Accumulate(m,raw)==m && RelativeMouse.Accumulate(m,raw.AsSpan(0,36))==m,"non mouse or short");
        foreach(var owner in matches) {
            string file;
            using(var take=new Take(path,owner)) {
                file=take.PathName;
                Assert(Path.GetFileName(Path.GetDirectoryName(file))==owner.Game.Id,"one folder per game");
                take.Capture(owner,()=>true,k=>k is Keys.A or Keys.W,new Motion(2,1,0,0),false);
                take.Capture(null,()=>false,_=>throw new Exception("Should not read controls outside game"),default,false);
                Assert(take.Paused && take.Samples==1,"paused on focus loss");
                var different=matches.First(o=>o.Game.Id!=owner.Game.Id);
                Assert(!take.Resume(different) && !take.Resume(owner with {Window=999}) && !take.Resume(owner with {Pid=999}),"session identity");
                Assert(take.Resume(owner),"resume");
                int tests=0;
                take.Capture(owner,()=>++tests==1,_=>true,default,true);
                Assert(take.Paused && take.Markers==0 && take.Samples==1,"discard on focus change during sampling");
                Assert(take.Resume(owner),"explicit resume");
                take.Capture(owner,()=>true,_=>false,default,true);
                Assert(take.Markers==1 && take.Samples==2,"mark");
            }
            var rows=File.ReadAllLines(file);
            Assert(rows[0]==Frame.Header && rows.Skip(1).Select(r=>r.Split(',')[1]).SequenceEqual(
                ["start","sample","pause","resume","pause","resume","mark","stop"]),"frame order");
            Assert(rows.Skip(1).All(r=>r.Split(',').Length==header.Length),"file columns");
            Assert(rows[^1].Split(',').Skip(2).All(value=>value=="0"),"end frame neutral");
        }
        PadTests.Run(path,matches[0],Assert);
        using(var window=new RecorderForm(catalog,path)){
            Assert(window.Text.Contains("Demake") && !window.Visible,"idle window");
        }
        Console.WriteLine($"RECORDER_TESTS PASS checks={checks} buttons={buttons.Count} columns={header.Length}");
        if(args.Length==2) {
            if(args[1]!="--installed")return 1;
            var devices=new GamepadReader();
            devices.Refresh(true);
            Console.WriteLine($"GAMEPAD_READY xinputSlots={devices.XboxSlots} dualsense={devices.SonyCount} status={devices.Description}");
            var real=GameCatalog.Detect();
            foreach(var pair in real.Installed)Console.WriteLine($"GAME_READY {pair.Value.Id} {Path.GetFileName(pair.Key)}");
            foreach(var error in real.Warnings)Console.Error.WriteLine(error);
            if(real.Installed.Count!=7)return 2;
        }
        return 0;
    }
}
