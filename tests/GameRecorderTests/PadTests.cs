using System.Runtime.InteropServices;
using helengine.demake.unreal3.recorder;

internal static class PadTests {
    internal static void Run(string root,Match owner,Action<bool,string> check) {
        check(Marshal.SizeOf<Xbox.State>()==16 && Marshal.SizeOf<Xbox.Input>()==12,"XInput native layout");
        var xbox=new Xbox.Input {Buttons=65535,LX=short.MinValue,LY=short.MaxValue,RX=-1,RY=1,Left=32,Right=255}.Snapshot(3);
        check(xbox==new PadState(PadSource.XInput,4,-32768,32767,-1,1,32,255,0xf3ff),"Xbox ranges, masks and one-based port");
        check(PadState.Columns.Split(',').Distinct().Count()==25,"distinct pad columns");
        check(default(PadState).Fields().Split(',').All(f=>f=="0"),"neutral disconnected state");
        check(Frame.Header==Frame.LegacyHeader+","+PadState.Columns && Frame.LegacyHeader.Split(',').Length==114,"preserve every old column");
        check(DualSense.Supports(0x54C,0xCE6,1,5) && DualSense.Supports(0x54C,0xDF2,1,5),"supported Sony models");
        check(!DualSense.Supports(0x54C,0xCE6,1,6) && !DualSense.Supports(0x45e,0x28e,1,5) &&
              !DualSense.Supports(0x54C,0,1,5),"ignore unrelated devices");
        check(DualSense.Axis(0,false)==-32768 && DualSense.Axis(255,false)==32767 &&
              DualSense.Axis(0,true)==32767 && DualSense.Axis(255,true)==-32768 &&
              DualSense.Axis(128,true)==0 && DualSense.Axis(128,false)==0,"stick limits");
        for(int i=1;i<=255;i++)check(DualSense.Axis((byte)i,false)>DualSense.Axis((byte)(i-1),false) &&
            DualSense.Axis((byte)i,true)<DualSense.Axis((byte)(i-1),true),"monotone sticks");
        byte[] usb=new byte[64];usb[0]=1;usb[1]=255;usb[2]=0;usb[3]=128;usb[4]=255;usb[5]=22;usb[6]=191;
        usb[8]=0xf7;usb[9]=0xff;usb[10]=0xff;
        var sony=DualSense.Decode(usb);
        check(sony==new PadState(PadSource.DualSenseUsb,1,32767,32767,0,-32768,22,191,0xf3f5,7),"USB axes, face, shoulders, NW and extras");
        byte[] bt=new byte[78];bt[0]=49;usb.AsSpan(1).CopyTo(bt.AsSpan(2));
        check(DualSense.Decode(bt)==(sony with{Source=PadSource.DualSenseBluetooth}),"enhanced Bluetooth layout");
        byte[] simple=[1,255,0,128,255,0xf7,0xff,0xff,22,191];
        var expected=sony with{Source=PadSource.DualSenseSimple,Extra=3};
        check(DualSense.Decode(simple)==expected,"basic Bluetooth layout excludes counter");
        Array.Resize(ref simple,78);
        check(DualSense.Decode(simple)==expected,"Windows padded simple packet");
        int[] hats=[1,9,8,10,2,6,4,5,0];
        for(byte hat=0;hat<9;hat++) {
            usb[8]=hat;usb[9]=usb[10]=0;
            check(DualSense.Decode(usb).Buttons==hats[hat],"hat directional mapping");
        }
        foreach(var bad in new byte[][] {[],[1],new byte[63],new byte[79],new byte[64],new byte[12]})
            check(DualSense.Decode(bad)==default,"corrupt or unsupported packet");
        usb[8]=9;check(DualSense.Decode(usb)==default,"invalid hat");
        usb[8]=8;
        string[] expectedNames=["pad_x","pad_a","pad_b","pad_y","pad_lb","pad_rb","","","pad_back","pad_start","pad_ls","pad_rs","pad_home","pad_touch","pad_mute"];
        for(int i=0;i<expectedNames.Length;i++) {
            if(expectedNames[i]=="")continue;
            usb[8]=8;usb[9]=0;usb[10]=0;
            int bit=i+4;
            usb[8+bit/8]|=(byte)(1<<(bit%8));
            var state=DualSense.Decode(usb);
            var fields=state.Fields().Split(',');
            check(fields[Array.IndexOf(PadState.Columns.Split(','),expectedNames[i])]=="1" &&
                fields.Skip(8).Count(f=>f=="1")==1,"single "+expectedNames[i]);
        }
        for(int i=0;i<PadState.Bits.Length;i++) {
            var pad=xbox with{Buttons=PadState.Bits[i]};
            check(pad.Fields().Split(',').Skip(8).Select((v,j)=>v==(i==j?"1":"0")).All(v=>v),"independent XInput bit");
        }
        var record=new byte[32+2*78];
        BitConverter.GetBytes(2u).CopyTo(record,0);BitConverter.GetBytes(record.Length).CopyTo(record,4);BitConverter.GetBytes(42L).CopyTo(record,8);
        BitConverter.GetBytes(78).CopyTo(record,24);BitConverter.GetBytes(2).CopyTo(record,28);
        simple.CopyTo(record,32);bt.CopyTo(record,110);
        check(GamepadReader.Packet(record,42)==DualSense.Decode(bt),"last report wins");
        check(GamepadReader.Packet(record,17)==default && GamepadReader.Packet(record.AsSpan(0,20),42)==default,"filter device and short header");
        BitConverter.GetBytes(uint.MaxValue).CopyTo(record,28);
        check(GamepadReader.Packet(record,42)==default,"report count overflow");
        PadState[] ports=[default,default,default,xbox];
        check(PadState.Pick(PadChoice.Automatic,sony,ports)==sony,"one physical source when the emulated controller also exists");
        check(PadState.Pick(PadChoice.Automatic,default,ports)==xbox,"find nonzero Xbox slot");
        check(PadState.Pick(PadChoice.Off,sony,ports)==default && PadState.Pick(PadChoice.Xbox1,sony,ports)==default,"disabled and disconnected");
        check(PadState.Pick(PadChoice.Xbox4,sony,ports)==xbox && PadState.Pick(PadChoice.Sony,default,ports)==default,"explicit input lock");
        var other=GamepadReader.Describe(PadChoice.Automatic,0,1);
        check(other.Contains("DualSense não detectado") && other.Contains("XInput 1"),"XInput alone is not a detected Sony controller");
        var unplugged=GamepadReader.Describe(PadChoice.Sony,0,1,true);
        check(unplugged.Contains("não detectado") && !unplugged.Contains("XInput"),"direct test ignores unrelated slots");
        check(GamepadReader.Describe(PadChoice.Sony,1,15,true).Contains("Aguardando"),"enumeration alone does not prove a sample");
        check(!GamepadReader.Describe(PadChoice.Sony,1,1).Contains("XInput"),"direct mode only shows Sony HID");
        check(GamepadReader.Describe(PadChoice.Automatic,2,5).Contains("XInput 1, 3"),"auto shows both inventories");
        check(GamepadReader.Describe(PadChoice.Xbox4,1,1).Contains("XInput 4 não detectado"),"empty selected slot");
        check(GamepadReader.Describe(PadChoice.Xbox3,1,4)=="XInput 3 detectado","specific slot");
        check(GamepadReader.Describe(PadChoice.Off,1,15)=="Só teclado e mouse","no gamepad mode");
        check(RecorderForm.TestText(sony with{Buttons=4096}).Contains("Cruz (A)") &&
            RecorderForm.TestText(sony).Contains("L2") && RecorderForm.TestText(xbox).Contains("LT"),"physical button labels during test");
        check(RecorderForm.TestText(xbox).Contains("XInput 4") && RecorderForm.TestText(sony).Contains("Touch"),"local test feedback");
        string file;int reads=0;
        using(var take=new Take(root,owner)){
            file=take.PathName;
            take.Capture(null,()=>false,_=>false,default,false,()=>{reads++;return xbox;});
            take.Capture(owner,()=>true,_=>false,default,true,()=>{reads++;return xbox;});
            check(reads==0 && take.Paused,"no controller sampling outside game or while paused");
            check(take.Resume(owner),"explicit resume");
            take.Capture(owner,()=>true,_=>false,default,true,()=>xbox);
            int focus=0;
            take.Capture(owner,()=>++focus==1,_=>false,default,true,()=>sony);
            check(take.Paused && take.Samples==1 && take.PadSamples==1 && take.LastPad==default,"focus changed mid-read");
        }
        var lines=File.ReadAllLines(file).Skip(1).ToArray();
        check(lines.Count(l=>l.EndsWith(","+xbox.Fields(),StringComparison.Ordinal))==1,"sample on same line and clock");
        check(lines.Where(s=>s.Split(',')[1]!="mark").All(l=>l.Split(',').Skip(2).All(v=>v=="0")),"all boundaries neutral");
        var idle=new GamepadReader();
        check(!idle.Enabled && idle.Read()==default,"idle does not poll any button");
    }
}
