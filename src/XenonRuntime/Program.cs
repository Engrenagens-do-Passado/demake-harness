global using Keys = System.Windows.Forms.Keys;
using helengine;
using helengine.directx9;
using System.Diagnostics;
using System.Text.Json;
using System.Numerics;

namespace XenonRuntime;

record Game(string Title, string Source, string[]? Models, float CameraSpeed, float Heading=0, int Start=0);
interface ILevel
{
    string Status { get; }
    void Step(float seconds, Controls keys);
    void Check();
}

sealed class Controls
{
    readonly HashSet<Keys> held = [], pressed = [];
    public bool Down(Keys k) => held.Contains(k);
    public int Axis(Keys positive, Keys negative) => (Down(positive) ? 1 : 0) - (Down(negative) ? 1 : 0);
    public bool Pressed(Keys key) => pressed.Remove(key);
    public void Push(Keys k) { if (held.Add(k)) pressed.Add(k); }
    public void Release(Keys k) => held.Remove(k);
    public void Clear() { held.Clear(); pressed.Clear(); }
    public void Bind(Form form)
    {
        form.KeyDown += (_, e) => Push(e.KeyCode);
        form.KeyUp += (_, e) => Release(e.KeyCode);
        form.Deactivate += (_, _) => Clear();
    }
}

static class Program
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [STAThread]
    static int Main(string[] args)
    {
        try { return Run(args); }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    static int Run(string[] args)
    {
            bool check = args.Contains("--check");
            string[] paths = args.Where(a => a != "--check").ToArray();
            if (paths.Length > (check ? 2 : 1)) throw new ArgumentException("[private data directory] | --check [private data directory [new.png]]");
            string root = Path.GetFullPath(paths.FirstOrDefault() ??
                Path.Combine(AppContext.BaseDirectory, @"..\..\..\demake-harness\output\private\x360-20261226"));
            var game = JsonSerializer.Deserialize<Game>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "game.json")), Json)!;
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            using var window = new Form { Text = game.Title, ClientSize = new Size(1280,720),
                FormBorderStyle = FormBorderStyle.FixedSingle, MaximizeBox = false,
                StartPosition = FormStartPosition.CenterScreen, ShowInTaskbar = !check };
            var keyboard = new Controls();
            keyboard.Bind(window);
            using var core = new Core(new CoreInitializationOptions { ContentStreamSource = new HostFileSystemContentStreamSource(root) });
            var dx = new ReviewRenderer(paths.ElementAtOrDefault(1)) { Visible = !check, MeasureSamples = check, FrustumCullingEnabled = true };
            dx.AddWindow(window.Handle,1280,720);
            core.Initialize(dx,dx.Render2D,new InputBackendWindows(window.Handle) { ReceiveInputInBackground = false },
                new PlatformInfo("windows","1"));
            using var stage = new Stage(core,dx);
            ILevel level = game.Models == null ? new Survey(stage,game,root) : new ModelInspector(stage,game,root);
            void Frame(float time)
            {
                level.Step(time,keyboard);
                string title = "Helengine    /    Inspeção de recursos    •    " + game.Title + "    •    " + level.Status;
                if (window.Text != title) window.Text = title;
                core.Update(time);
                core.Draw();
            }
            if (check)
            {
                Frame(1f/60);
                if (dx.Samples <= 0 || dx.Triangles == 0) throw new InvalidOperationException("No visible geometry.");
                long first = dx.Samples;
                level.Check();
                Frame(1f/60);
                Console.WriteLine($"{game.Title} PASS samples={first} triangles={dx.Triangles} draws={dx.LastDrawCallCount} {level.Status}");
                return 0;
            }
            window.Show();
            var timer = Stopwatch.StartNew();
            while (!window.IsDisposed)
            {
                Application.DoEvents();
                if (window.IsDisposed || keyboard.Down(Keys.Escape)) break;
                if (!window.Focused || window.WindowState == FormWindowState.Minimized)
                { Thread.Sleep(30); timer.Restart(); continue; }
                double elapsed = timer.Elapsed.TotalSeconds;
                if (elapsed < 1d/120) { Thread.Sleep(1); continue; }
                timer.Restart();
                Frame((float)Math.Min(.05,elapsed));
            }
            return 0;
    }
}
