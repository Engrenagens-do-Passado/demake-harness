using helengine.demake.unreal3.Harness;

internal static partial class Program {
    /// @brief Exercise registered libraries, manifest identities, filtering, privacy and strict VDF diagnostics.
    static void Steam(string scratch) {
        string root = Path.Combine(scratch,"client");
        string a = Path.Combine(root,"steamapps");
        string other = Path.Combine(scratch,"secondary");
        string b = Path.Combine(other,"steamapps");
        Directory.CreateDirectory(a);
        Directory.CreateDirectory(Path.Combine(b,"common","Gallery"));
        string libraries = Path.Combine(a,"libraryfolders.vdf");
        string secondary = other.Replace("\\","\\\\");
        File.WriteAllText(libraries, "\"libraryfolders\" { // synthetic library\n \"1\" { \"path\" \"" + secondary + "\" \"apps\" { \"100\" \"5\" } } }");
        string entry = Path.Combine(b,"appmanifest_100.acf");
        File.WriteAllText(entry,"\"AppState\" { \"appid\" \"100\" \"StateFlags\" \"4\" \"name\" \"Glass Gallery\" \"installdir\" \"Gallery\" \"LastOwner\" \"ignored_private_field\" }");
        File.WriteAllText(Path.Combine(a,"appmanifest_200.acf"),"\"AppState\" { \"appid\" \"200\" \"StateFlags\" \"1026\" \"name\" \"Small Example\" \"installdir\" \"Other\" \"BytesDownloaded\" \"5\" \"BytesToDownload\" \"20\" }");
        string results = Path.Combine(scratch,"inventory.json");
        string text = Check(0,"steam","--raiz",root,"--nome","Glass*|Small*","--saida",results);
        Require(text.Contains("100 Glass Gallery local=sim") && text.Contains("200 Small Example local=incompleto") &&
            text.Contains("download=5/20") && !File.ReadAllText(results).Contains("ignored_private_field"),"Manifest filtering and privacy");
        Check(3,"steam","--raiz",a,"--nome","None");
        Check(1,"steam","--raiz",root);
        Check(1,"steam","--raiz",root,"--app","1,1");
        Check(1,"steam","--raiz",root,"--app","1,abc");
        File.WriteAllText(libraries,"\"LibraryFolders\" { \"1\" \"" + secondary + "\" }");
        File.WriteAllText(Path.Combine(a,"appmanifest_300.acf"),"\0\0");
        Check(0,"steam","--raiz",root,"--app","100,200");
        string allNull = Check(2,"steam","--raiz",root,"--nome","Glass*");
        Require(allNull.Contains("appmanifest_300.acf Manifesto VDF preenchido apenas com NUL (bytes=2)."),
            "A nonempty all-NUL manifest has its own diagnostic.");
        string invalid = Path.Combine(a,"appmanifest_300.acf");
        File.WriteAllBytes(invalid, []);
        Require(Check(2,"steam","--raiz",root,"--app","300").Contains("Manifesto local vazio."), "Empty manifest.");
        File.WriteAllBytes(invalid, [0, 0, 1]);
        Require(Check(2,"steam","--raiz",root,"--app","300").Contains("Valor VDF sem aspas"),
            "Partial NUL prefix stays a syntax error.");
        File.WriteAllBytes(invalid, [0xef, 0xbb, 0xbf, 0]);
        Require(Check(2,"steam","--raiz",root,"--app","300").Contains("Valor VDF sem aspas"),
            "A UTF-8 BOM is actual content in a byte-level all-NUL test.");
        File.WriteAllText(invalid, "\"AppState\" { \"name\" \"hidden\0text\" }");
        Require(Check(2,"steam","--raiz",root,"--app","300").Contains("NUL em valor VDF."),
            "An embedded NUL still fails inside a quoted value.");
        File.WriteAllText(entry,"\"AppState\" { \"appid\" \"100\" \"StateFlags\" \"4\" \"name\" \"Bad\" \"installdir\" \"../escape\" }");
        Check(2,"steam","--raiz",root,"--app","100");
        File.WriteAllText(entry,"\"AppState\" { \"appid\" \"200\" \"StateFlags\" \"4\" \"name\" \"Bad\" \"installdir\" \"Gallery\" }");
        Check(2,"steam","--raiz",root,"--app","100");
        File.WriteAllText(entry,"\"AppState\" { \"appid\" \"100\"");
        Check(2,"steam","--raiz",root,"--app","100");
        File.WriteAllBytes(libraries, [0, 0, 0]);
        Require(Check(1,"steam","--raiz",root,"--app","100").Contains("apenas com NUL (bytes=3)"),
            "A corrupt library index must abort discovery.");
        File.WriteAllText(libraries,"\"libraryfolders\" { \"0\" \"../relative\" }");
        Check(1,"steam","--raiz",root,"--app","100");
    }
}
