using System.ComponentModel;
using System.Runtime.InteropServices;

namespace helengine.demake.unreal3.recorder;

// This process never opens an HID device for output. No pairing, LEDs, rumble or virtual drivers.
internal sealed class GamepadReader {
    [StructLayout(LayoutKind.Sequential)]
    struct Device { public ushort Page,Usage; public uint Flags; public nint Target; }
    [StructLayout(LayoutKind.Sequential)]
    struct Entry { public nint Handle; public uint Type; }
    [StructLayout(LayoutKind.Sequential,Size=32)]
    struct Info { public uint Size,Type,Vendor,Product,Version; public ushort Page,Usage; }
    [DllImport("user32.dll",SetLastError=true)] static extern bool RegisterRawInputDevices(Device[] list,uint count,uint size);
    [DllImport("user32.dll",SetLastError=true)] static extern uint GetRawInputDeviceList([Out] Entry[]? list,ref uint count,uint size);
    [DllImport("user32.dll",EntryPoint="GetRawInputDeviceInfoW",SetLastError=true)] static extern uint DeviceInfo(nint handle,uint command,ref Info info,ref uint size);
    [DllImport("user32.dll",SetLastError=true)] static extern uint GetRawInputData(nint handle,uint command,[Out] byte[] bytes,ref uint size,uint header);
    readonly byte[] buffer=new byte[8192];
    HashSet<nint> devices=[];
    long refresh,nowLast;
    int slots;
    nint selected;
    PadState direct;
    bool registered;
    internal bool Enabled{get;private set;}
    internal PadChoice Mode{get;private set;}
    internal int XboxSlots=>slots;
    internal int SonyCount=>devices.Count;
    internal int InvalidReports{get;private set;}
    internal string Description {
        get {
            var parts=new List<string>();
            if(devices.Count!=0)parts.Add(devices.Count==1?"DualSense":devices.Count+" DualSense");
            for(int i=0;i<4;i++)if((slots&(1<<i))!=0)parts.Add("XInput "+(i+1));
            return parts.Count==0?"Nenhum controle compatível detectado":string.Join("   ·   ",parts);
        }
    }
    static HashSet<nint> Inventory() {
        uint count=0,stride=(uint)Marshal.SizeOf<Entry>();
        for(int retry=0;retry<3;retry++) {
            if(GetRawInputDeviceList(null,ref count,stride)==uint.MaxValue)throw new Win32Exception(Marshal.GetLastWin32Error());
            if(count==0)return [];
            if(count>16384)throw new InvalidOperationException("Contagem de controles inválida.");
            var list=new Entry[count];
            uint got=GetRawInputDeviceList(list,ref count,stride);
            if(got==uint.MaxValue) {
                int err=Marshal.GetLastWin32Error();
                if(err==122)continue;
                throw new Win32Exception(err);
            }
            var result=new HashSet<nint>();
            for(int i=0;i<got;i++) {
                var d=list[i];
                if(d.Type!=2 || d.Handle==0)continue;
                uint size=(uint)Marshal.SizeOf<Info>();
                var value=new Info{Size=size};
                if(DeviceInfo(d.Handle,0x2000000b,ref value,ref size)==uint.MaxValue) {
                    int code=Marshal.GetLastWin32Error();
                    if(code is 6 or 1167)continue; // Removed during enumeration.
                    throw new Win32Exception(code);
                }
                if(value.Type==2 && DualSense.Supports(value.Vendor,value.Product,value.Page,value.Usage))result.Add(d.Handle);
            }
            return result;
        }
        throw new InvalidOperationException("Os controles mudaram durante a identificação. Tente novamente.");
    }
    internal void Refresh(bool force=false) {
        long now=Environment.TickCount64;
        if(!force && now<refresh)return;
        devices=Inventory();slots=Xbox.Connected();
        refresh=now+1200;
        if(!devices.Contains(selected))Forget();
    }
    void Forget() {direct=default;selected=0;nowLast=0;}
    internal void Set(nint window,PadChoice mode,bool active) {
        Enabled=false;Forget();
        Mode=mode;
        bool want=active && mode is PadChoice.Automatic or PadChoice.Sony;
        if(want!=registered) {
            var dev=new Device { Page=1,Usage=5,Flags=want?0x2100u:1u,Target=want?window:0 };
            if(!RegisterRawInputDevices([dev],1,(uint)Marshal.SizeOf<Device>()))throw new Win32Exception(Marshal.GetLastWin32Error());
            registered=want;
        }
        if(active) {InvalidReports=0;Refresh(true);Enabled=mode!=PadChoice.Off;}
    }
    internal void Changed(nint handle,bool removed) {
        if(removed && selected==handle)Forget();
        refresh=0;
    }
    internal static PadState Packet(ReadOnlySpan<byte> bytes,nint expected) {
        // x64 RAWINPUTHEADER followed by RAWHID. A single WM_INPUT may contain multiple reports.
        if(bytes.Length<32 || BitConverter.ToUInt32(bytes)!=2 ||
           BitConverter.ToUInt32(bytes[4..])!=bytes.Length || BitConverter.ToInt64(bytes[8..])!=expected || expected==0)return default;
        uint size=BitConverter.ToUInt32(bytes[24..]),count=BitConverter.ToUInt32(bytes[28..]);
        if(count==0 || size is not (10 or 64 or 78) || (ulong)size*count>(ulong)(bytes.Length-32))return default;
        return DualSense.Decode(bytes.Slice(32+(int)((count-1)*size),(int)size));
    }
    internal void Receive(nint raw) {
        if(!Enabled || !registered)return;
        uint size=(uint)buffer.Length;
        uint got=GetRawInputData(raw,0x10000003,buffer,ref size,24);
        if(got==uint.MaxValue){InvalidReports++;return;}
        if(got<32 || got>buffer.Length || BitConverter.ToUInt32(buffer)!=2)return;
        nint device=(nint)BitConverter.ToInt64(buffer,8);
        if(!devices.Contains(device))return;
        long now=Environment.TickCount64;
        if(selected!=0 && selected!=device && now-nowLast<=250)return;
        var sample=Packet(buffer.AsSpan(0,(int)got),device);
        if(sample.Source==PadSource.None){InvalidReports++;Forget();return;}
        selected=device;direct=sample;nowLast=now;
    }
    internal PadState Read() {
        if(!Enabled)return default;
        if(Environment.TickCount64-nowLast>250)Forget();
        return Xbox.Sample(Mode,direct,slots);
    }
}
