using System.ComponentModel;

namespace helengine.demake.unreal3.recorder;

internal sealed class RecorderForm : Form {
    readonly Foreground focus;
    readonly GamepadReader pads=new();
    readonly ComboBox padMode=new(){DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat};
    readonly Button testPad=new(){Text="Testar controle",FlatStyle=FlatStyle.Flat};
    readonly Label padLine=new();
    long padTestUntil;
    long padRefresh;
    PadChoice Choice=>(PadChoice)padMode.SelectedIndex;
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
        ClientSize=new Size(768,604);FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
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
        padMode.Items.AddRange(["Automático  ·  DualSense ou Xbox","DualSense direto","Xbox / XInput 1","Xbox / XInput 2","Xbox / XInput 3","Xbox / XInput 4","Sem controle"]);
        padMode.SetBounds(30,407,430,40);padMode.Font=new Font(Font.FontFamily,14);padMode.SelectedIndex=0;
        padMode.AccessibleName="Controle que será gravado";
        testPad.SetBounds(477,401,248,46);
        padMode.SelectedIndexChanged+=(_,_)=>{padRefresh=0;padLine.Text=pads.Selected(Choice);};
        testPad.Click+=(_,_)=>Guard(ToggleTest);
        Controls.AddRange([padMode,testPad]);
        Line(padLine,453,69,"Identificando controle…",13,true).ForeColor=Mint;
        save.SetBounds(30,535,208,50);save.Text="Parar e salvar";save.FlatStyle=FlatStyle.Flat;
        save.BackColor=Color.FromArgb(43,64,85);save.Enabled=false;save.Click+=(_,_)=>Guard(Save);
        Button show=new(){Text="Ver jogos",FlatStyle=FlatStyle.Flat};
        show.SetBounds(258,535,173,50);
        show.Click+=(_,_)=>MessageBox.Show(this,string.Join(Environment.NewLine,GameCatalog.Games().Select(game=>
            (games.Installed.ContainsValue(game)?"OK    ":"—     ")+game.Title))+
            Environment.NewLine+Environment.NewLine+"Pasta local"+Environment.NewLine+folder,
            "Jogos disponíveis",MessageBoxButtons.OK,MessageBoxIcon.Information);
        var open=new Button{Text="Abrir pasta",FlatStyle=FlatStyle.Flat};
        open.SetBounds(451,535,175,50);
        open.Click+=(_,_)=>Guard(()=>{Directory.CreateDirectory(root);System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(root){UseShellExecute=true});});
        Controls.AddRange([save,show,open]);
        Deactivate+=(_,_)=>{if(padTestUntil!=0)Guard(EndTest);};
        FormClosing+=(_,_)=>{timer.Stop();Guard(EndTest);Guard(Save);focus.Dispose();};
        timer.Tick+=(_,_)=>Guard(Poll);
        timer.Start();
    }
    protected override void WndProc(ref Message m) {
        if(m.Msg==0xfe)pads.Changed(m.LParam,m.WParam==2);
        if(m.Msg==0xff) {
            if(take is {Paused:false} session && focus.Same(session.Owner)) {
                mouse.Receive(m.LParam);pads.Receive(m.LParam);
            } else if(padTestUntil!=0 && ContainsFocus && take==null)pads.Receive(m.LParam);
        }
        base.WndProc(ref m);
    }
    void ToggleTest() {
        if(take!=null)return;
        if(padTestUntil!=0){EndTest();return;}
        if(Choice==PadChoice.Off){padLine.Text="Selecione um controle para testar.";padRefresh=Environment.TickCount64+2500;return;}
        pads.Set(Handle,Choice,true);
        padTestUntil=Environment.TickCount64+20000;padRefresh=0;
        testPad.Text="Encerrar teste";
        padMode.Enabled=false;
        status.Text="Teste de controle";
        detail.Text="Mexa os dois analógicos e aperte os botões. Nada será salvo.";
    }
    void EndTest() {
        if(padTestUntil==0)return;
        padTestUntil=0;pads.Set(Handle,Choice,false);
        testPad.Text="Testar controle";padMode.Enabled=true;
        status.Text="Pronto para gravar";
        detail.Text="Abra um jogo da lista e aperte F8 dentro dele.";
        padRefresh=0;padLine.Text=pads.Selected(Choice);
    }
    internal static string TestText(PadState pad) {
        if(pad.Source==PadSource.None)return "Aguardando o controle…";
        string[] labels=pad.Source==PadSource.XInput?
            ["↑","↓","←","→","Start","Back","LS","RS","LB","RB","A","B","X","Y"]:
            ["↑","↓","←","→","Options","Criar","L3","R3","L1","R1","Cruz (A)","Círculo (B)","Quadrado (X)","Triângulo (Y)"];
        var pressed=labels.Where((_,i)=>(pad.Buttons&PadState.Bits[i])!=0).ToList();
        if((pad.Extra&1)!=0)pressed.Add("PS");
        if((pad.Extra&2)!=0)pressed.Add("Touch");
        if((pad.Extra&4)!=0)pressed.Add("Mute");
        string triggers=pad.Source==PadSource.XInput?$"LT  {pad.LT}     RT  {pad.RT}":$"L2  {pad.LT}     R2  {pad.RT}";
        return pad.Label+"    "+string.Join(" ",pressed)+Environment.NewLine+
            $"L  {pad.LX} / {pad.LY}     R  {pad.RX} / {pad.RY}     {triggers}";
    }
    void Guard(Action work) {
        try {work();}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException) {
            timer.Stop();
            string error=ex.Message;
            try {EndTest();Save();} catch(Exception saveError) {error+=" · "+saveError.Message;}
            status.Text="Captura interrompida";status.ForeColor=Peach;detail.Text=error;
            Text="Demake Harness  |  Erro de gravação";save.Enabled=false;
        }
    }
    void Save() {
        var session=take;take=null;
        if(session==null)return;
        try {try {mouse.Set(Handle,false);}finally{pads.Set(Handle,Choice,false);}} finally {session.Dispose();}
        testPad.Enabled=padMode.Enabled=true;
        padLine.Text=$"{session.PadSamples:N0} amostras do controle  ·  {session.Samples:N0} no total";
        padRefresh=Environment.TickCount64+6000;
        status.Text="Salvo   "+session.GameTime();status.ForeColor=Mint;
        detail.Text=session.Owner.Game.Title+"   ·   F8 para outra gravação";
        counts.Text=$"{session.Samples:N0} amostras  ·  {session.Markers} marcas";
        lastFile.Text=session.PathName;save.Enabled=false;
        Text="Demake Harness  |  Salvo";
    }
    void Pause() {
        if(take==null || take.Paused)return;
        mouse.Set(Handle,false);pads.Set(Handle,Choice,false);take.Pause();
        padLine.Text="Controle pausado";
        status.Text="Pausado";status.ForeColor=Color.Gold;
        detail.Text=take.Owner.Game.Title+"   ·   F8 no jogo para retomar";
        Text="Demake Harness  |  Pausado";
    }
    void Poll() {
        long now=Environment.TickCount64;
        pads.Refresh();
        if(padTestUntil!=0){
            if(!ContainsFocus || now>=padTestUntil){EndTest();return;}
            if(now>=padRefresh){
                padRefresh=now+50;
                var pad=pads.Read();
                padLine.Text=pad.Source==PadSource.None?pads.Selected(Choice,true):TestText(pad);
            }
            return;
        }
        if(take==null && now>=padRefresh){
            padRefresh=now+500;
            padLine.Text=pads.Selected(Choice);
        }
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
                pads.Set(Handle,Choice,true);
                if(take==null)take=new Take(root,current);
                else if(!take.Resume(current)){mouse.Set(Handle,false);pads.Set(Handle,Choice,false);return;}
            } catch {mouse.Set(Handle,false);pads.Set(Handle,Choice,false);throw;}
            testPad.Enabled=padMode.Enabled=false;
            save.Enabled=true;update=0;
            lastFile.Text=take.PathName;
            Text="● Gravando  |  "+current.Game.Title;
            System.Media.SystemSounds.Asterisk.Play();
        }
        if(take==null || take.Paused)return;
        take.Capture(current,()=>focus.Same(current),Foreground.Control,mouse.Drain(),bookmark,pads.Read);
        if(take.Paused){mouse.Set(Handle,false);pads.Set(Handle,Choice,false);padLine.Text="Controle pausado";status.Text="Pausado";detail.Text="F8 no jogo para retomar";return;}
        if(Environment.TickCount64>=update || bookmark) {
            update=Environment.TickCount64+200;
            status.Text="Gravando   "+take.GameTime();status.ForeColor=Peach;
            padLine.Text=Choice==PadChoice.Off?"Só teclado e mouse":take.LastPad.Label+$"   ·   {take.PadSamples:N0} amostras"+
                (pads.InvalidReports==0?"":"   ·   "+pads.InvalidReports+" pacotes inválidos");
            detail.Text=current.Game.Title;counts.Text=$"{take.Samples:N0} amostras  ·  {take.Markers} marcas";
        }
    }
}
internal static class RecorderTime {
    internal static string GameTime(this Take take)=>TimeSpan.FromMilliseconds(take.Elapsed).ToString(@"hh\:mm\:ss");
}
