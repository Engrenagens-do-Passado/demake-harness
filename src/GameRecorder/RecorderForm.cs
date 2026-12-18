using System.ComponentModel;

namespace helengine.demake.unreal3.recorder;

internal sealed class RecorderForm : Form {
    readonly Foreground focus;
    readonly RelativeMouse mouse=new();
    readonly System.Windows.Forms.Timer timer=new(){Interval=10};
    readonly Label status=new(), detail=new(), counts=new(), lastFile=new();
    readonly Button save=new();
    readonly string root;
    Match? last;
    Take? take;
    bool startHeld=true,markHeld=true;
    long update;
    static readonly Color Paper=Color.FromArgb(240,244,251),Mint=Color.FromArgb(107,242,185),Peach=Color.FromArgb(255,164,113);

    internal RecorderForm(GameCatalog games,string folder) {
        root=folder;focus=new(games);
        Text="Demake Harness  |  Gravador de jogo";
        StartPosition=FormStartPosition.CenterScreen;
        Font=new Font("Segoe UI",12);ForeColor=Paper;BackColor=Color.FromArgb(21,26,37);
        AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);
        ClientSize=new Size(768,493);FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
        Label Line(Label label,int y,int height,string text,float size=13,bool bold=false) {
            label.Font=new Font(Font.FontFamily,size,bold?FontStyle.Bold:FontStyle.Regular);
            label.SetBounds(30,y,708,height);label.Text=text;label.UseMnemonic=false;
            label.AutoEllipsis=true;Controls.Add(label);return label;
        }
        var header=Line(new Label(),22,29,"DEMAKE HARNESS     /     CONTROLES DE JOGO",12,true);
        header.ForeColor=Color.FromArgb(144,187,255);
        Line(status,59,55,"Pronto para gravar",24,true).ForeColor=Mint;
        Line(detail,119,57,"Abra um jogo da lista e aperte F8 dentro dele.",15);
        Line(new Label(),179,39,"F8   Iniciar ou salvar          F9   Marcar momento",16,true);
        Line(new Label(),225,60,"Ao trocar de janela, a captura pausa. Volte ao jogo e use F8 para retomar. Pare antes de digitar em chats ou telas de acesso.",12);
        Line(counts,294,55,games.Installed.Count+" de "+GameCatalog.Games().Length+" jogos localizados  ·  5 botões do mouse e duas rodas",13,true);
        Line(lastFile,353,55,games.Warnings.Count>0?string.Join(" · ",games.Warnings):folder,11);
        save.SetBounds(30,417,208,50);save.Text="Parar e salvar";save.FlatStyle=FlatStyle.Flat;
        save.BackColor=Color.FromArgb(43,64,85);save.Enabled=false;save.Click+=(_,_)=>Guard(Save);
        Button show=new(){Text="Ver jogos",FlatStyle=FlatStyle.Flat};
        show.SetBounds(258,417,173,50);
        show.Click+=(_,_)=>MessageBox.Show(this,string.Join(Environment.NewLine,GameCatalog.Games().Select(game=>
            (games.Installed.ContainsValue(game)?"OK    ":"—     ")+game.Title))+
            Environment.NewLine+Environment.NewLine+"Pasta local"+Environment.NewLine+folder,
            "Jogos disponíveis",MessageBoxButtons.OK,MessageBoxIcon.Information);
        var open=new Button{Text="Abrir pasta",FlatStyle=FlatStyle.Flat};
        open.SetBounds(451,417,175,50);
        open.Click+=(_,_)=>Guard(()=>{Directory.CreateDirectory(root);System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(root){UseShellExecute=true});});
        Controls.AddRange([save,show,open]);
        FormClosing+=(_,_)=>{timer.Stop();Guard(Save);focus.Dispose();};
        timer.Tick+=(_,_)=>Guard(Poll);
        timer.Start();
    }
    protected override void WndProc(ref Message m) {
        if(m.Msg==0xff && take is {Paused:false} session && focus.Same(session.Owner))mouse.Receive(m.LParam);
        base.WndProc(ref m);
    }
    void Guard(Action work) {
        try {work();}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException) {
            timer.Stop();
            string error=ex.Message;
            try {Save();} catch(Exception saveError) {error+=" · "+saveError.Message;}
            status.Text="Captura interrompida";status.ForeColor=Peach;detail.Text=error;
            Text="Demake Harness  |  Erro de gravação";save.Enabled=false;
        }
    }
    void Save() {
        var session=take;take=null;
        if(session==null)return;
        try {mouse.Set(Handle,false);} finally {session.Dispose();}
        status.Text="Salvo   "+session.GameTime();status.ForeColor=Mint;
        detail.Text=session.Owner.Game.Title+"   ·   F8 para outra gravação";
        counts.Text=$"{session.Samples:N0} amostras  ·  {session.Markers} marcas";
        lastFile.Text=session.PathName;save.Enabled=false;
        Text="Demake Harness  |  Salvo";
    }
    void Pause() {
        if(take==null || take.Paused)return;
        mouse.Set(Handle,false);take.Pause();
        status.Text="Pausado";status.ForeColor=Color.Gold;
        detail.Text=take.Owner.Game.Title+"   ·   F8 no jogo para retomar";
        Text="Demake Harness  |  Pausado";
    }
    void Poll() {
        var current=focus.Current();
        if(last!=current) {
            startHeld=markHeld=true;
            if(take!=null && current!=take.Owner) {
                if(current==null)Pause();else Save();
            }
            last=current;
            if(take==null && current!=null){status.Text="Jogo em foco";status.ForeColor=Mint;detail.Text=current.Game.Title+"   ·   F8 para gravar";}
            else if(take==null && current==null && status.Text=="Jogo em foco"){
                status.Text="Pronto para gravar";detail.Text="Abra um jogo da lista e aperte F8 dentro dele.";
            }
        }
        if(current==null){
            if(take!=null && Environment.TickCount64>=update){
                update=Environment.TickCount64+500;
                if(!Foreground.Running(take.Owner))Save();
            }
            return;
        }
        if(!focus.Same(current)){Pause();return;}
        bool start=Foreground.Control(Keys.F8),mark=Foreground.Control(Keys.F9);
        bool toggle=start && !startHeld,bookmark=mark && !markHeld;
        startHeld=start;markHeld=mark;
        if(toggle){
            if(take is {Paused:false}) {Save();return;}
            if(!focus.Same(current))return;
            mouse.Set(Handle,true);
            try {
                if(take==null)take=new Take(root,current);
                else if(!take.Resume(current)){mouse.Set(Handle,false);return;}
            } catch {mouse.Set(Handle,false);throw;}
            save.Enabled=true;update=0;
            lastFile.Text=take.PathName;
            Text="● Gravando  |  "+current.Game.Title;
            System.Media.SystemSounds.Asterisk.Play();
        }
        if(take==null || take.Paused)return;
        take.Capture(current,()=>focus.Same(current),Foreground.Control,mouse.Drain(),bookmark);
        if(take.Paused){mouse.Set(Handle,false);status.Text="Pausado";detail.Text="F8 no jogo para retomar";return;}
        if(Environment.TickCount64>=update || bookmark) {
            update=Environment.TickCount64+200;
            status.Text="Gravando   "+take.GameTime();status.ForeColor=Peach;
            detail.Text=current.Game.Title;counts.Text=$"{take.Samples:N0} amostras  ·  {take.Markers} marcas";
        }
    }
}
internal static class RecorderTime {
    internal static string GameTime(this Take take)=>TimeSpan.FromMilliseconds(take.Elapsed).ToString(@"hh\:mm\:ss");
}
