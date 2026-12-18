using System.Globalization;
using System.Runtime.InteropServices;

namespace helengine.demake.unreal3.recorder;

// One snapshot, one source. The standard button mask follows XINPUT_GAMEPAD.
internal enum PadSource { None, XInput, DualSenseUsb, DualSenseBluetooth, DualSenseSimple }
internal enum PadChoice { Automatic, Sony, Xbox1, Xbox2, Xbox3, Xbox4, Off }
internal readonly record struct PadState(PadSource Source,int Slot,short LX,short LY,short RX,short RY,
    byte LT,byte RT,ushort Buttons,byte Extra=0) {
    internal const string Columns="pad_source,pad_slot,pad_lx,pad_ly,pad_rx,pad_ry,pad_lt,pad_rt,"+
        "pad_up,pad_down,pad_left,pad_right,pad_start,pad_back,pad_ls,pad_rs,pad_lb,pad_rb,"+
        "pad_a,pad_b,pad_x,pad_y,pad_touch,pad_mute,pad_home";
    internal static readonly ushort[] Bits=[1,2,4,8,16,32,64,128,256,512,4096,8192,16384,32768];
    internal string Fields() {
        var line=new System.Text.StringBuilder(110);
        line.Append(CultureInfo.InvariantCulture,$"{(int)Source},{Slot},{LX},{LY},{RX},{RY},{LT},{RT}");
        foreach(ushort mask in Bits)line.Append((Buttons&mask)==0?",0":",1");
        foreach(int mask in new int[]{2,4,1})line.Append((Extra&mask)==0?",0":",1");
        return line.ToString();
    }
    internal string Label=>Source switch {
        PadSource.XInput=>"Xbox / XInput "+Slot,
        PadSource.DualSenseUsb=>"DualSense USB",
        PadSource.DualSenseBluetooth=>"DualSense Bluetooth",
        PadSource.DualSenseSimple=>"DualSense Bluetooth básico",
        _=>"Sem amostra do controle"
    };
    internal static PadState Pick(PadChoice mode,PadState sony,ReadOnlySpan<PadState> xbox) {
        if(mode==PadChoice.Off)return default;
        if(mode==PadChoice.Sony)return sony;
        if(mode==PadChoice.Automatic){
            if(sony.Source!=PadSource.None)return sony;
            foreach(var x in xbox)if(x.Source==PadSource.XInput)return x;
            return default;
        }
        int slot=mode-PadChoice.Xbox1;
        return (uint)slot<(uint)xbox.Length?xbox[slot]:default;
    }
}

internal static class Xbox {
    [StructLayout(LayoutKind.Sequential)]
    internal struct Input {
        internal ushort Buttons;
        internal byte Left,Right;
        internal short LX,LY,RX,RY;
        internal readonly PadState Snapshot(int index)=>new(PadSource.XInput,index+1,LX,LY,RX,RY,Left,Right,(ushort)(Buttons&0xf3ff));
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct State { internal uint Packet; internal Input Gamepad; }
    [StructLayout(LayoutKind.Sequential)]
    struct Capabilities { public byte Type,Subtype; public ushort Flags; public Input Limits; public ushort LeftMotor,RightMotor; }
    [DllImport("xinput1_4.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern uint XInputGetState(uint index,out State state);
    [DllImport("xinput1_4.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern uint XInputGetCapabilities(uint index,uint flags,out Capabilities caps);
    internal static int Connected() {
        int slots=0;
        for(uint i=0;i<4;i++)if(XInputGetCapabilities(i,1,out _)==0)slots|=1<<(int)i;
        return slots;
    }
    internal static PadState Sample(PadChoice mode,PadState sony,int slots) {
        if(mode==PadChoice.Off || mode==PadChoice.Sony || (mode==PadChoice.Automatic && sony.Source!=PadSource.None))
            return PadState.Pick(mode,sony,[]);
        Span<PadState> states=stackalloc PadState[4];
        states.Clear();
        for(int i=0;i<4;i++) {
            if((slots&(1<<i))==0 || (mode!=PadChoice.Automatic && (int)mode!=(int)PadChoice.Xbox1+i))continue;
            uint error=XInputGetState((uint)i,out var state);
            if(error==0){states[i]=state.Gamepad.Snapshot(i);break;}
            if(error!=1167)throw new System.ComponentModel.Win32Exception((int)error);
        }
        return PadState.Pick(mode,sony,states);
    }
}

internal static class DualSense {
    internal static bool Supports(uint vendor,uint product,uint page,uint usage)=>
        vendor==0x054c && product is 0x0ce6 or 0x0df2 && page==1 && usage==5;
    // Preserve the physical midpoint and both end stops. Up is positive on both sticks.
    internal static short Axis(byte raw,bool reverse) {
        int v=reverse?128-raw:raw-128;
        int range=raw<128?128:127;
        return (short)(v*(v<0?32768:32767)/range);
    }
    internal static PadState Decode(ReadOnlySpan<byte> report) {
        if(report.IsEmpty)return default;
        PadSource source=(report[0],report.Length) switch {
            (1,64)=>PadSource.DualSenseUsb,
            (49,78)=>PadSource.DualSenseBluetooth,
            (1,10 or 78)=>PadSource.DualSenseSimple,
            _=>PadSource.None
        };
        if(source==PadSource.None)return default;
        bool simple=source==PadSource.DualSenseSimple;
        var data=report[(source==PadSource.DualSenseBluetooth?2:1)..];
        int b=simple?4:7;
        int face=data[b],other=data[b+1],trigger=simple?7:4;
        int dpad=(face&15) switch {0=>1,1=>9,2=>8,3=>10,4=>2,5=>6,6=>4,7=>5,8=>0,_=>-1};
        if(dpad<0)return default;
        int buttons=dpad|((face&0x10)<<10)|((face&0x60)<<7)|((face&0x80)<<8)|
            ((other&3)<<8)|((other&16)<<1)|((other&32)>>1)|(other&192);
        return new(source,1,Axis(data[0],false),Axis(data[1],true),Axis(data[2],false),Axis(data[3],true),
            data[trigger],data[trigger+1],(ushort)buttons,(byte)(data[b+2]&(simple?3:7)));
    }
}
