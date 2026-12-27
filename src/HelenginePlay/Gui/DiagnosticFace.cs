using System.Numerics;
using System.Text;
using helengine.gui2d;

namespace helengine.demake.play;

/// <summary>
/// Small, original diagnostic alphabet for the engine's GuiSceneView. No OS
/// font or content file is required. Text coordinates are in a 640 by 360 view.
/// </summary>
internal sealed class DiagnosticFace
{
    // Five columns, top bit first in each seven-bit column.
    static readonly Dictionary<char,string> Columns = new()
    {
        ['A']="3f4848483f", ['B']="7f49494936", ['C']="3e41414122", ['D']="7f4141413e",
        ['E']="7f49494941", ['F']="7f48484840", ['G']="3e4141492f", ['H']="7f0808087f",
        ['I']="00417f4100", ['J']="0201417e40", ['K']="7f08142241", ['L']="7f01010101",
        ['M']="7f2010207f", ['N']="7f1008047f", ['O']="3e4141413e", ['P']="7f48484830",
        ['Q']="3e4145433f", ['R']="7f484c4a31", ['S']="3249494926", ['T']="40407f4040",
        ['U']="7e0101017e", ['V']="7c0201027c", ['W']="7f0204027f", ['X']="6314081463",
        ['Y']="60100f1060", ['Z']="4345495161", ['0']="3e4549513e", ['1']="00217f0100",
        ['2']="2345494931", ['3']="2241494936", ['4']="0c1424447f", ['5']="7249494946",
        ['6']="3e49494926", ['7']="4047485060", ['8']="3649494936", ['9']="324949493e",
        ['a']="020515150f", ['b']="7f1109110e", ['c']="0e1111110a", ['d']="0e1109117f",
        ['e']="0e1515150c", ['f']="081f484020", ['g']="182525251e", ['h']="7f1010100f",
        ['i']="00115f0100", ['j']="0201115e00", ['k']="7f04040a11", ['l']="00417f0100",
        ['m']="1f100f100f", ['n']="1f1010100f", ['o']="0e1111110e", ['p']="1f14141408",
        ['q']="081414141f", ['r']="1f08081010", ['s']="0915151512", ['t']="103e110102",
        ['u']="1e0101011f", ['v']="1c0201021c", ['w']="1e0106011e", ['x']="110a040a11",
        ['y']="181505051e", ['z']="1113151911", ['?']="2040454830", ['!']="00007d0000",
        ['.']="0001010000", [',']="0001030000", [':']="0012120000", [';']="0001130000",
        ['-']="0808080808", ['_']="0101010101", ['+']="08083e0808", ['#']="147f147f14",
        ['/']="0304081060", ['\\']="6010080403", ['%']="6104081043", ['&']="3649552255",
        ['(']="001c224100", [')']="0041221c00", ['[']="007f414100", [']']="0041417f00",
        ['<']="0008142200", ['>']="0022140800", ['=']="1414141414", ['*']="28107c1028",
        ['"']="0060006000", ['\'']="0000600000", ['|']="00007f0000", [' ']="0000000000"
    };

    readonly GuiSceneView view;
    public GuiCanvas Canvas => view.Canvas;

    public DiagnosticFace(int width, int height)
    {
        const int w = 8 * 16, h = 12 * 16;
        byte[] rgba = new byte[w * h * 4];
        GuiGlyph[] glyphs = new GuiGlyph[256];
        for (int i = 0; i < 256; ++i)
        {
            int x = i % 16 * 8 + 1, y = i / 16 * 12 + 1;
            string decomposed = ((char)i).ToString().Normalize(NormalizationForm.FormD);
            byte[] columns = Convert.FromHexString(Columns.GetValueOrDefault(decomposed[0], Columns['?']));
            void Mark(int dx, int dy) => rgba.AsSpan(4 * ((y + dy) * w + x + dx), 4).Fill(255);
            for (int u = 0; u < 5; u++)
                for (int v = 0; v < 7; v++)
                    if ((columns[u] & (64 >> v)) != 0) Mark(u, v + 2);
            if (decomposed.Length > 1)
            {
                switch (decomposed[1])
                {
                    case '\u0300': Mark(1,0); Mark(2,1); break;
                    case '\u0301': Mark(2,1); Mark(3,0); break;
                    case '\u0302': Mark(1,1); Mark(2,0); Mark(3,1); break;
                    case '\u0303': Mark(0,1); Mark(1,0); Mark(2,0); Mark(3,1); Mark(4,0); break;
                    case '\u0308': Mark(1,0); Mark(3,0); break;
                    case '\u0327': Mark(2,9); break;
                }
            }
            glyphs[i] = new(6, 13, 5, 13, [(float)x / w, (float)y / h,
                (float)(x + 5) / w, (float)(y + 10) / h], "diagnostic");
        }
        var font = new GuiFace(1,13,glyphs);
        var scene = new GuiSceneData("", "", "", [0,0,0], 0, [], [],
            new() { ["diagnostic"] = font }, []) { FitMenu = false };
        view = new GuiSceneView(scene, _ => new GuiTexture(w, h, rgba), width, height);
    }

    /// <summary>Draw a single line. Alignment codes are 0 left, 1 centre and 2 right.</summary>
    public void Text(string label, float x, float y, float scale, Vector4 color, float width = 0, int align = 0)
    {
        if (!(scale > 0) || !float.IsFinite(scale) || align is < 0 or > 2)
            throw new ArgumentException("Invalid diagnostic text bounds.");
        view.Text(label, "diagnostic", new(x - 2, y * 4 / 3 - 2, width + 4, 13 * scale), scale, align, 0, 0, color);
    }
}
