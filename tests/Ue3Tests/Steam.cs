using helengine.demake.unreal3.Harness;

internal static partial class Program {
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
        Check(2,"steam","--raiz",root,"--nome","Glass*");
        File.WriteAllText(entry,"\"AppState\" { \"appid\" \"100\" \"StateFlags\" \"4\" \"name\" \"Bad\" \"installdir\" \"../escape\" }");
        Check(2,"steam","--raiz",root,"--app","100");
        File.WriteAllText(entry,"\"AppState\" { \"appid\" \"200\" \"StateFlags\" \"4\" \"name\" \"Bad\" \"installdir\" \"Gallery\" }");
        Check(2,"steam","--raiz",root,"--app","100");
        File.WriteAllText(entry,"\"AppState\" { \"appid\" \"100\"");
        Check(2,"steam","--raiz",root,"--app","100");
        File.WriteAllText(libraries,"\"libraryfolders\" { \"0\" \"../relative\" }");
        Check(1,"steam","--raiz",root,"--app","100");
    }
}
