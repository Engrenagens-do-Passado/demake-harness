namespace helengine.demake.unreal3.ReferenceWindow;

internal static class OpeningTests {
    internal static int Run(string folder){
        Program.Require(Path.IsPathFullyQualified(folder)&&!Path.Exists(folder),"Supply an unused test directory");
        Directory.CreateDirectory(folder);
        int count=0;
        void Pass(bool ok){Program.Require(ok,"Regression "+count);count++;}
        void Fail(Action a){try{a();}catch(InvalidDataException){count++;return;}throw new InvalidDataException("Accepted invalid input "+count);}
        // The original offline templates ended in exactly one LF, even on Windows.
        foreach(string template in new[]{ReviewPages.Gallery,ReviewPages.Menus})
            Pass(template.EndsWith("</html>\n",StringComparison.Ordinal) && !template.Contains('\r'));
        var path=Path.Join(folder,"mock.bik");File.WriteAllText(path,"Synthetic fixture");
        var src=new Opening.Source("mock.bik",Program.Hash(path));
        var p=new Opening.Plan("synthetic","configured-startup",30,folder,[src],"Synthetic conversion tests");
        Opening.Validate(p);
        foreach(string bad in new[]{"..","a/../b","name?","x.mp4;cmd","x\n","x:y","/absolute"})Fail(()=>History.Leaf(bad));
        Fail(()=>Opening.Validate(p with{Sources=[src with{File="../mock.bik"}]}));
        Fail(()=>Opening.Validate(p with{Sources=[src with{Sha256=new string('0',64)}]}));
        Fail(()=>Opening.Validate(p with{Sources=[]}));
        Fail(()=>Opening.Validate(p with{Evidence="gameplay"}));
        Fail(()=>Opening.Validate(p with{Seconds=31}));
        var t=new Track(0,"video","binkvideo","1/30",0,1.016m,"30/1","30/1","30",null,null);
        var a=new Track(1,"audio","binkaudio_dct","1/44100",0,1,null,null,null,"44100",2);
        var m=new Media(0,1,"bink",[t],default);
        var silent=Opening.Describe(p,src,m,0,0);
        Pass(silent.Frames==30 && silent.AudioStreams==0 && silent.AudioIndex==null);
        var part=Opening.Describe(p,src,m with{Tracks=[t,a]},30,1.016m);
        Pass(part.Frames==31 && part.StartFrame==30 && part.AudioIndex==0);
        var graph=Opening.Graph([silent,part]);
        Pass(graph.Contains("anullsrc") && graph.Contains("end_sample=45570") && graph.Contains("concat=n=2"));
        Fail(()=>Opening.Describe(p,src,m with{Tracks=[t,a,a]},0,0));
        Fail(()=>Opening.Describe(p,src with{AudioIndex=1},m with{Tracks=[t,a]},0,0));
        Fail(()=>Opening.Describe(p,src,m with{Tracks=[t with{Codec="h264"}]},0,0));
        Fail(()=>Opening.Describe(p,src,m with{Tracks=[t with{DurationSeconds=null}]},0,0));
        Pass(Opening.Describe(p,src with{AudioIndex=1},m with{Tracks=[t,a,a]},0,0).AudioIndex==1);
        Pass(Opening.Describe(p,src,m with{Tracks=[t with{DurationSeconds=81}]},0,0).Frames==900);
        Pass(History.Clock(200,100,300,220500,220500,10000000)==20);
        Fail(()=>History.Clock(201,100,300,220500,220500,10000000));
        Fail(()=>History.Clock(200,100,300,220499,220500,10000000));
        Fail(()=>History.Clock(200,100,300,220500,220500,0));
        string dest=Path.Join(folder,"nested/copy");
        var first=History.Preserve(path,dest,src.Sha256,"test");
        Pass(first==History.Preserve(path,dest,src.Sha256,"test"));
        File.WriteAllText(dest,"other");
        Fail(()=>History.Preserve(path,dest,src.Sha256,"test"));
        Pass(File.ReadAllText(dest)=="other");
        Console.WriteLine("OPENING_TESTS PASS "+count);return 0;
    }
}
