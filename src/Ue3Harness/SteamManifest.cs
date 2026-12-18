using System.Text;

namespace helengine.demake.unreal3.Harness;

/// <summary>Read only the quoted-key VDF subset used by local Steam library and installation manifests.</summary>
internal sealed class SteamManifest {
    readonly string Text;
    int Position;

    SteamManifest(string text) => Text = text;

    internal static Dictionary<string,object> Read(string path) {
        using var input = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        if (input.Length == 0) throw new InvalidDataException("Manifesto local vazio.");
        if (input.Length > 16 << 20) throw new InvalidDataException("Manifesto VDF grande demais.");
        using var text = new StreamReader(input,new UTF8Encoding(false,true));
        return new SteamManifest(text.ReadToEnd()).ReadSection(0);
    }

    char Peek() {
        while (Position<Text.Length) {
            if (char.IsWhiteSpace(Text[Position])) Position++;
            else if (Text[Position]=='/' && Position+1<Text.Length && Text[Position+1]=='/') {
                while (Position<Text.Length && Text[Position]!='\n') Position++;
            } else return Text[Position];
        }
        return '\0';
    }

    string Quoted() {
        char first = Peek();
        if (first!='"') throw new InvalidDataException($"Valor VDF sem aspas na linha {Text.AsSpan(0,Position).Count('\n')+1}, categoria {char.GetUnicodeCategory(first)}.");
        Position++;
        var value = new StringBuilder();
        while (Position<Text.Length) {
            char c = Text[Position++];
            if (c=='"') return value.ToString();
            if (c=='\\' && Position<Text.Length && Text[Position] is '\\' or '"') c=Text[Position++];
            if (c=='\0') throw new InvalidDataException("NUL em valor VDF.");
            value.Append(c);
        }
        throw new InvalidDataException("Valor VDF truncado.");
    }

    Dictionary<string,object> ReadSection(int depth) {
        if (depth > 32) throw new InvalidDataException("Profundidade VDF excessiva.");
        var fields = new Dictionary<string,object>(StringComparer.OrdinalIgnoreCase);
        while (true) {
            char token = Peek();
            if (token=='\0' && depth==0 && Position==Text.Length) return fields;
            if (token=='}' && depth>0) { Position++; return fields; }
            string name = Quoted();
            object value;
            if (Peek()=='{') {
                Position++;
                value = ReadSection(depth+1);
            } else value = Quoted();
            if (!fields.TryAdd(name,value)) throw new InvalidDataException("Campo VDF duplicado.");
        }
    }
}
