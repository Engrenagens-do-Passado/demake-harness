using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace helengine.demake.unreal3.recorder;

internal sealed class Foreground(GameCatalog games) : IDisposable {
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    Process? game;
    Match? active;
    int rejected;
    long recheck;

    internal bool Same(Match expected) {
        nint hwnd=GetForegroundWindow();
        return hwnd!=0 && hwnd==expected.Window && GetWindowThreadProcessId(hwnd,out int id)!=0 && expected.Pid==id;
    }
    internal Match? Current() {
        nint hwnd=GetForegroundWindow();
        if(hwnd==0 || GetWindowThreadProcessId(hwnd,out int id)==0 || id<=0)return null;
        if(active!=null && active.Pid==id && active.Window==hwnd && game is {HasExited:false})return active;
        if(rejected==id && Environment.TickCount64<recheck)return null;
        game?.Dispose();game=null;active=null;rejected=id;recheck=Environment.TickCount64+1000;
        try {
            using var candidate=Process.GetProcessById(id);
            if(!games.Installed.Keys.Any(p=>string.Equals(Path.GetFileNameWithoutExtension(p),candidate.ProcessName,StringComparison.OrdinalIgnoreCase)))return null;
            var found=games.Find(candidate.MainModule?.FileName,id,hwnd);
            if(found==null || !Same(found))return null;
            game=Process.GetProcessById(id);
            if(!string.Equals(game.MainModule?.FileName,found.Image,StringComparison.OrdinalIgnoreCase))return null;
            rejected=0;
            return active=found;
        } catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException) {
            return null;
        }
    }
    internal static bool Running(Match session) {
        try {
            using var owner=Process.GetProcessById(session.Pid);
            return !owner.HasExited && string.Equals(owner.MainModule?.FileName,session.Image,StringComparison.OrdinalIgnoreCase);
        } catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException) {
            return false;
        }
    }
    internal static bool Control(Keys code)=>(GetAsyncKeyState((int)code)&0x8000)!=0;
    public void Dispose()=>game?.Dispose();
}

internal sealed class RelativeMouse {
    [StructLayout(LayoutKind.Sequential)]
    struct Device { public ushort Page,Usage; public uint Flags; public nint Target; }
    [DllImport("user32.dll",SetLastError=true)] static extern bool RegisterRawInputDevices(Device[] list,uint count,uint size);
    [DllImport("user32.dll")] static extern uint GetRawInputData(nint handle,uint command,[Out] byte[] bytes,ref uint size,uint header);
    readonly byte[] packet=new byte[128];
    Motion pending;
    internal bool Enabled {get;private set;}
    internal void Set(nint handle,bool enabled) {
        pending=default;
        if(enabled==Enabled)return;
        var dev=new Device{Page=1,Usage=2,Flags=enabled?0x100u:1u,Target=enabled?handle:0};
        if(!RegisterRawInputDevices([dev],1,(uint)Marshal.SizeOf<Device>()))throw new Win32Exception(Marshal.GetLastWin32Error());
        Enabled=enabled;
    }
    internal void Receive(nint handle) {
        if(!Enabled)return;
        uint size=(uint)packet.Length;
        uint n=GetRawInputData(handle,0x10000003,packet,ref size,24);
        if(n<=packet.Length)pending=Accumulate(pending,packet.AsSpan(0,(int)n));
    }
    internal static Motion Accumulate(Motion old,ReadOnlySpan<byte> p) {
        if(p.Length<44 || BitConverter.ToUInt32(p)!=0)return old;
        bool relative=(p[24]&1)==0;
        var flags=BitConverter.ToUInt16(p[28..]);
        var delta=BitConverter.ToInt16(p[30..]);
        return new Motion(old.X+(relative?BitConverter.ToInt32(p[36..]):0), old.Y+(relative?BitConverter.ToInt32(p[40..]):0),
            old.Wheel+((flags&0x400)!=0?delta:0), old.Horizontal+((flags&0x800)!=0?delta:0));
    }
    internal Motion Drain(){var value=pending;pending=default;return value;}
}
