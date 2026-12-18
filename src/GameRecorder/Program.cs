namespace helengine.demake.unreal3.recorder;

internal static class Program {
    [STAThread]
    static int Main(string[] args) {
        if (args.Length!=0) return 1;
        using var only=new Mutex(true,@"Local\Helengine.Demake.GameRecorder",out var first);
        if (!first) return 2;
        ApplicationConfiguration.Initialize();
        try {
            var games=GameCatalog.Detect();
            var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Demake Harness","inputs");
            Application.Run(new RecorderForm(games,folder));
            return 0;
        } catch(Exception ex) {
            MessageBox.Show(ex.Message,"Gravador de jogo",MessageBoxButtons.OK,MessageBoxIcon.Error);
            return 1;
        }
    }
}
