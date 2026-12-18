using System.Globalization;
using System.Text;

namespace helengine.demake.unreal3.recorder;

// Snapshots only. Preserve the original WalkRecorder column order, including the left-Ctrl convention.
internal readonly record struct Motion(int X,int Y,int Wheel,int Horizontal);
internal static class Frame {
    internal static readonly (string Name,Keys Code)[] Buttons = [
        ("space",Keys.Space),("e",Keys.E),("r",Keys.R),("shift",Keys.ShiftKey),("left_mouse",Keys.LButton),("right_mouse",Keys.RButton),
        ("q",Keys.Q),("g",Keys.G),("c",Keys.C),("f",Keys.F),("t",Keys.T),("ctrl",Keys.LControlKey),
        ("one",Keys.D1),("two",Keys.D2),("three",Keys.D3),("four",Keys.D4),
        ("middle_mouse",Keys.MButton),("mouse4",Keys.XButton1),("mouse5",Keys.XButton2),
        ("w",Keys.W),("a",Keys.A),("s",Keys.S),("d",Keys.D),("tab",Keys.Tab),("enter",Keys.Return),("escape",Keys.Escape),
        ("pause",Keys.Pause),("up",Keys.Up),("down",Keys.Down),("left",Keys.Left),("right",Keys.Right),
        ("b",Keys.B),("h",Keys.H),("i",Keys.I),("j",Keys.J),("k",Keys.K),("l",Keys.L),("m",Keys.M),("n",Keys.N),
        ("o",Keys.O),("p",Keys.P),("u",Keys.U),("v",Keys.V),("x",Keys.X),("y",Keys.Y),("z",Keys.Z),
        ("zero",Keys.D0),("five",Keys.D5),("six",Keys.D6),("seven",Keys.D7),("eight",Keys.D8),("nine",Keys.D9),
        ("left_shift",Keys.LShiftKey),("right_shift",Keys.RShiftKey),("right_ctrl",Keys.RControlKey),
        ("left_alt",Keys.LMenu),("right_alt",Keys.RMenu),("backspace",Keys.Back),
        ("insert",Keys.Insert),("delete",Keys.Delete),("home",Keys.Home),("end",Keys.End),
        ("page_up",Keys.PageUp),("page_down",Keys.PageDown),("caps_lock",Keys.CapsLock),("num_lock",Keys.NumLock),("scroll_lock",Keys.Scroll),
        ("f1",Keys.F1),("f2",Keys.F2),("f3",Keys.F3),("f4",Keys.F4),("f5",Keys.F5),("f6",Keys.F6),
        ("f7",Keys.F7),("f10",Keys.F10),("f11",Keys.F11),("f12",Keys.F12),
        ("num0",Keys.NumPad0),("num1",Keys.NumPad1),("num2",Keys.NumPad2),("num3",Keys.NumPad3),
        ("num4",Keys.NumPad4),("num5",Keys.NumPad5),("num6",Keys.NumPad6),("num7",Keys.NumPad7),
        ("num8",Keys.NumPad8),("num9",Keys.NumPad9),("num_plus",Keys.Add),("num_minus",Keys.Subtract),
        ("num_multiply",Keys.Multiply),("num_divide",Keys.Divide),("num_decimal",Keys.Decimal),("num_separator",Keys.Separator),
        ("oem_minus",Keys.OemMinus),("oem_plus",Keys.Oemplus),("oem_comma",Keys.Oemcomma),("oem_period",Keys.OemPeriod),
        ("oem1",Keys.Oem1),("oem2",Keys.Oem2),("oem3",Keys.Oem3),("oem4",Keys.Oem4),("oem5",Keys.Oem5),
        ("oem6",Keys.Oem6),("oem7",Keys.Oem7),("oem8",Keys.Oem8),("oem102",Keys.Oem102)
    ];
    const int WheelAt=19;
    internal static readonly string LegacyHeader="ms,event,move_x,move_y,mouse_dx,mouse_dy,"+
        string.Join(",",Buttons.Take(WheelAt).Select(b=>b.Name))+",wheel,wheel_x,"+
        string.Join(",",Buttons.Skip(WheelAt).Select(b=>b.Name));
    internal static readonly string Header=LegacyHeader+","+PadState.Columns;
    internal static string Row(long ms,string kind,Func<Keys,bool> down,Motion motion,PadState gamepad=default) {
        Span<byte> states=stackalloc byte[Buttons.Length];
        for(int i=0;i<Buttons.Length;i++)states[i]=(byte)(down(Buttons[i].Code)?1:0);
        int y=states[WheelAt]-states[WheelAt+2],x=states[WheelAt+3]-states[WheelAt+1];
        var s=new StringBuilder(300);
        s.Append(CultureInfo.InvariantCulture,$"{ms},{kind},{x},{y},{motion.X},{motion.Y}");
        for(int i=0;i<states.Length;i++) {
            if(i==WheelAt)s.Append(CultureInfo.InvariantCulture,$",{motion.Wheel},{motion.Horizontal}");
            s.Append(',').Append(states[i]==1?'1':'0');
        }
        return s.Append(',').Append(gamepad.Fields()).ToString();
    }
    internal static string Boundary(long ms,string kind)=>Row(ms,kind,static _=>false,default);
}
