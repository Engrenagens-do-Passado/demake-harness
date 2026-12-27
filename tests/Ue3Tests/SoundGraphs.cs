using System.Buffers.Binary;
using System.Text;
using helengine.demake.unreal3;

internal static partial class Program
{
    static byte[] SoundGraphFixture(int version=490,int licensee=9)
    {
        string[] classes=["AudioComponent","SoundCue","SoundNodeRandom","SoundNodeDelay","SoundNodeSwitch","SoundNodeWave"];
        string[] objects=["Component","SceneCue","Choice","Delay","State","ToneA","ToneB"];
        string[] names=new[]{"Core","Class","Engine","Package","ExternalPackage","None","IntProperty","FloatProperty","ObjectProperty","ArrayProperty","BoolProperty","NameProperty","StrProperty",
            "SoundCue","FirstNode","ChildNodes","VolumeMultiplier","PitchMultiplier","bAutoPlay","Weights","bRandomizeWithoutReplacement","DelayMin","DelayMax","IntParameterName","Mode","NumChannels","SampleRate","Duration","SampleDataSize","Description"}.Concat(classes).Concat(objects).Distinct().ToArray();
        int N(string text)=>Array.IndexOf(names,text);
        byte[] Body(int id){using var s=new MemoryStream();using var w=new BinaryWriter(s);w.Write(new byte[id==1?8:4]);
            void Name(string text){w.Write(N(text));w.Write(0);}
            void Tag(string name,string type,int size){Name(name);Name(type);w.Write(size);w.Write(0);}
            void Ref(string name,int value){Tag(name,"ObjectProperty",4);w.Write(value);}
            void Float(string name,float value){Tag(name,"FloatProperty",4);w.Write(value);}
            void Int(string name,int value){Tag(name,"IntProperty",4);w.Write(value);}
            void Bool(string name,bool value){Tag(name,"BoolProperty",0);w.Write(value?1:0);}
            void Children(params int[] values){Tag("ChildNodes","ArrayProperty",4+values.Length*4);w.Write(values.Length);foreach(int value in values)w.Write(value);}
            switch(id){
                case 1:Ref("SoundCue",2);Float("VolumeMultiplier",.75f);Float("PitchMultiplier",.9f);Bool("bAutoPlay",false);break;
                case 2:Ref("FirstNode",3);Float("VolumeMultiplier",1.25f);break;
                case 3:Children(4,4,0);Tag("Weights","ArrayProperty",16);w.Write(3);w.Write(.25f);w.Write(.75f);w.Write(0f);Bool("bRandomizeWithoutReplacement",true);break;
                case 4:Children(5);Float("DelayMin",.05f);Float("DelayMax",.1f);break;
                case 5:Children(6,7);Tag("IntParameterName","NameProperty",8);Name("Mode");Tag("Description","StrProperty",7);w.Write(3);w.Write("hi\0"u8);break;
                default:Int("NumChannels",1);Int("SampleRate",22050);Float("Duration",1);Int("SampleDataSize",44100);break;
            }
            Name("None");if(id>=6){w.Write(new byte[16]);byte[] ogg=SyntheticOgg();foreach(int value in new[]{0,ogg.Length,ogg.Length,0})w.Write(value);w.Write(ogg);w.Write(new byte[32]);}return s.ToArray();
        }
        int header=version==490?105:109;byte[][] bodies=Enumerable.Range(1,7).Select(Body).ToArray();using var stream=new MemoryStream();using var writer=new BinaryWriter(stream);writer.Write(new byte[header]);
        foreach(string name in names){writer.Write(name.Length+1);writer.Write(Encoding.Latin1.GetBytes(name+"\0"));writer.Write(0L);}
        int imports=(int)stream.Position;
        void Import(string type,string name,int parent){foreach(int value in new[]{N("Core"),0,N(type),0,parent,N(name),0})writer.Write(value);}
        foreach(string type in classes)Import("Class",type,-9);Import("Package","ExternalPackage",0);Import("SoundNodeWave","ToneA",-7);Import("Package","Engine",0);
        int exports=(int)stream.Position,offset=exports+7*72;
        int[] types=[-1,-2,-3,-4,-5,-6,-6];for(int i=0;i<7;i++){foreach(int value in new[]{types[i],0,0,N(objects[i]),0,0,0,0,bodies[i].Length,offset,0,version==490?0:1,0,0,0,0,0,0})writer.Write(value);offset+=bodies[i].Length;}
        foreach(var body in bodies)writer.Write(body);stream.Position=0;foreach(int value in new[]{unchecked((int)PackageVersion.Tag),licensee<<16|version,exports+7*72,5})writer.Write(value);writer.Write("None\0"u8);writer.Write(0);
        foreach(int value in new[]{names.Length,header,7,exports,9,imports,exports+7*72})writer.Write(value);stream.Position=69;writer.Write(1);return stream.ToArray();
    }
    static void SoundGraphs(string root)
    {
        int before=Count;var raw=SoundGraphFixture();var package=new PropertyPackage("Graph.upk",raw);
        SoundGraph Read(PropertyPackage p,int max=4096)=>new SoundGraphReader(p).Read(1,8,4,ObjectReferenceArrayInterpretation.ConfirmedObjectReferences,max);
        var graph=Read(package);Require(graph.Complete&&graph.Nodes.Length==7&&graph.Links.Length==8,"Complete component/cue/random/delay/state/two-wave graph");
        Require(!graph.DefaultsApplied&&!graph.BranchSelectionExecuted&&!graph.PlaybackExecuted,"No defaults, branch choice or playback manufactured");
        Require(graph.Links.Count(l=>l.Status=="shared")==1&&graph.Links.Count(l=>l.Status=="null")==1,"Shared alternatives and explicit null preserved");
        Require(graph.Links.Where(l=>l.From.ExportId==3).Select(l=>l.Ordinal).SequenceEqual(new int?[]{0,1,2}),"Original alternative order preserved");
        Require(graph.Nodes.Single(n=>n.Address.ExportId==1).Properties.Any(p=>p.Name=="bAutoPlay"&&p.Value is false),"Component activation flag remains false");
        foreach(int id in new[]{1,2,4})foreach(var original in package.ReadTagged(id,id==1?8:4).Items){var preserved=graph.Nodes.Single(n=>n.Address.ExportId==id).Properties.Single(p=>p.Name==original.Name.Text);Require(preserved.ValueHex==Convert.ToHexString(original.RawValue.Span)&&preserved.Offset==original.Offset&&preserved.ValueOffset==original.ValueOffset,"Scalar/delay/gain/pitch bytes and offsets");}
        var weights=package.ReadTagged(3,4).Items.Single(t=>t.Name.Text=="Weights");Require(graph.Nodes.Single(n=>n.Address.ExportId==3).Properties.Single(p=>p.Name=="Weights").ValueHex==Convert.ToHexString(weights.RawValue.Span),"Random weights remain original raw array; no random selection");
        Require(graph.Nodes.Single(n=>n.Address.ExportId==5).Properties.Single(p=>p.Name=="Description").Value is "hi","String parameter through existing FString reader");
        Require(graph.Nodes.Count(n=>n.WaveStatus=="validated-vorbis-payload")==2&&graph.Nodes.Where(n=>n.Wave!=null).All(n=>n.Wave.Stream.Seconds==1),"Both original wave leaves validated");
        Require(ReferenceEquals(new SoundPackage(package).Package,package),"Wave reader reuses checked package");
        Reject(()=>new SoundGraphReader(package).Read(1,4,4,ObjectReferenceArrayInterpretation.ConfirmedObjectReferences),"Component prefix is mandatory");
        Reject(()=>new SoundGraphReader(package).Read(1,8,4,ObjectReferenceArrayInterpretation.Unknown),"ChildNodes schema confirmation mandatory");
        Reject(()=>Read(package,3),"Graph node budget");
        var child=package.ReadTagged(3,4).Items.Single(t=>t.Name.Text=="ChildNodes");
        Reject(()=>Read(new("bad.upk",Change(raw,child.ValueOffset,4))),"Child count exact extent");
        Reject(()=>Read(new("bad.upk",Change(raw,child.ValueOffset+4,999))),"Child reference bounds");
        var first=package.ReadTagged(2,4).Items.Single(t=>t.Name.Text=="FirstNode");
        Reject(()=>Read(new("bad.upk",Change(raw,first.Offset+20,1))),"Single-reference static index");
        Reject(()=>Read(new("bad.upk",Change(raw,first.Offset+8,package.Names.ToList().IndexOf("IntProperty")))),"Single reference typed object required");
        var cyclic=Read(new("cycle.upk",Change(raw,child.ValueOffset+4,3)));Require(!cyclic.Complete&&cyclic.Links.Any(l=>l.Status=="cycle")&&cyclic.Diagnostics.Any(d=>d.Code=="cycle-unexecuted"),"Cycles retained without execution");
        var importedPackage=new PropertyPackage("Graph.upk",Change(raw,first.ValueOffset,-8));var imported=Read(importedPackage);Require(!imported.Complete&&imported.Links.Any(l=>l.Reference==-8&&l.Path=="ExternalPackage.ToneA"&&l.Status=="import-unresolved"),"Unresolved full imported object path retained");
        var external=new PropertyPackage("ExternalPackage.upk",raw);
        var resolved=new SoundGraphReader(importedPackage,_=>new(external,6,4)).Read(1,8,4,ObjectReferenceArrayInterpretation.ConfirmedObjectReferences);Require(resolved.Complete&&resolved.Nodes.Length==3&&resolved.Nodes.Any(n=>n.Path=="ExternalPackage.ToneA"),"Explicit import resolves by exact class and full path");
        Reject(()=>new SoundGraphReader(importedPackage,_=>new(external,7,4)).Read(1,8,4,ObjectReferenceArrayInterpretation.ConfirmedObjectReferences),"Wrong imported full object path rejected");
        var wave=new SoundPackage(package).Read(6);var damaged=raw.ToArray();damaged[wave.InlineOffset+40]^=1;var broken=Read(new("broken.upk",damaged));Require(!broken.Complete&&broken.Diagnostics.Any(d=>d.Code=="wave-payload-unread"),"Corrupt wave blocks completeness rather than inventing audio");
        Reject(()=>new PropertyPackage("short.upk",raw[..^1]),"Package truncation");
        string directory=Path.Combine(root,"sound-graph");Directory.CreateDirectory(directory);File.WriteAllBytes(Path.Combine(directory,"Graph.upk"),raw);
        Require(Check(0,"somgrafo","--raiz",directory,"--arquivo","Graph.upk","--id","1","--inicio","8","--inicio-no","4").Contains("nodes=7 links=8 complete=True"),"Graph CLI real output");
        Check(1,"somgrafo","--raiz",directory,"--arquivo","Graph.upk","--id","999","--inicio","8","--inicio-no","4");
        Check(1,"somgrafo","--raiz",directory,"--arquivo","Graph.upk","--id","1","--inicio","8");
        var mirror=new PropertyPackage("Graph536.me1",SoundGraphFixture(536,43));var mirrorGraph=Read(mirror);Require(mirrorGraph.Complete&&mirrorGraph.Nodes.Count(n=>n.Wave!=null)==2&&mirror.Version.Version==536,"Second verified inline-PC Vorbis model 536/43");
        var mirrorWave=new SoundPackage(mirror).Read(6);Reject(()=>new SoundPackage(new PropertyPackage("bad536.me1",Change(SoundGraphFixture(536,43),mirrorWave.InlineOffset-16,1))).Read(6),"536 external/compressed bulk rejected");
        Reject(()=>new SoundPackage(new PropertyPackage("bad536.me1",Change(SoundGraphFixture(536,43),mirrorWave.InlineOffset-8,1))).Read(6),"536 stored size mismatch rejected");
        Reject(()=>new SoundPackage("wrong.upk",SoundGraphFixture(536,44)),"Unverified licensee rejected");
        File.WriteAllText(Path.Combine(root,"sound-graph-tests.json"),System.Text.Json.JsonSerializer.Serialize(new{checks=Count-before,syntheticNodes=7,syntheticLinks=8,verifiedWaveModels=new[]{"490/9 LE","536/43 LE"},passed=true,defaultsApplied=false,playbackExecuted=false}));
    }
}
