using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using helengine;
using helengine.animation.runtime;
using helengine.demake.windows;
using helengine.skinning.runtime;

internal static class GoldClipsTests
{
    const int Bones = 244, Channels = 492, Blended = 540, Descriptors = 604, Groups = 1132;
    const string Prefix = "studio/sample/";
    const string Companion = "sample01.mdl";

    static void Write(byte[] b, int p, int value) => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(p), value);
    static void Write(byte[] b, int p, float value) => BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(p), value);
    static void Text(byte[] b, int p, string s) => Encoding.Latin1.GetBytes(s).CopyTo(b,p);
    static void Check(bool ok, string detail)
    {
        if (!ok) throw new InvalidDataException("GoldClips: " + detail);
    }
    static void Near(double actual, double expected, string detail) =>
        Check(Math.Abs(actual-expected) < 1e-6, $"{detail}: {actual} vs {expected}");
    static void Reject(Action operation, string reason)
    {
        try { operation(); }
        catch (InvalidDataException) { return; }
        throw new InvalidDataException("GoldClips accepted " + reason);
    }

    internal static (byte[] Model,byte[] Group) Fixture()
    {
        var model = new byte[Groups+208];
        var group = new byte[106];
        Text(model,0,"IDST"); Write(model,4,10); Write(model,72,model.Length);
        Write(model,140,2); Write(model,144,Bones);
        Write(model,148,1); Write(model,152,468);
        Write(model,164,3); Write(model,168,Descriptors);
        Write(model,172,2); Write(model,176,Groups);
        Text(model,Bones,"Root"); Write(model,Bones+32,-1);
        Write(model,Bones+64,10f); Write(model,Bones+88,.5f);
        int child = Bones+112;
        Text(model,child,"Hand L"); Write(model,child+68,2f); Write(model,child+72,3f);
        Write(model,child+108,MathF.PI/2);
        for(int axis=0; axis<6; axis++)
        {
            Write(model,Bones+40+4*axis,-1);
            Write(model,child+40+4*axis,axis==5 ? 0 : -1);
        }
        Write(model,468,1); Write(model,472,32); Write(model,476,-30f); Write(model,480,30f);

        void Sequence(int index, int offset, int frames, int blends, int groupIndex)
        {
            int p=Descriptors+176*index;
            Text(model,p,"same_name"); Write(model,p+32,4f); Write(model,p+36,1); Write(model,p+56,frames);
            Write(model,p+40,17); Write(model,p+44,index==0 ? 2 : index==1 ? 3 : 0);
            Write(model,p+120,blends); Write(model,p+124,offset); Write(model,p+156,groupIndex);
        }
        Sequence(0,Channels,5,1,0);
        Write(model,Descriptors+68,64); Write(model,Descriptors+76,20f);
        model[Channels]=24; model[Channels+22]=24;
        // Two literal values, one held frame, then two new values. The second value is -2.
        new byte[] {2,3,1,0,254,255, 2,2,3,0,4,0, 2,5,0,0,1,0}.CopyTo(model,Channels+24);
        Sequence(1,Blended,1,2,0);
        Write(model,Descriptors+176+32,0f);
        Write(model,Descriptors+176+128,8);
        Write(model,Descriptors+176+136,-45f); Write(model,Descriptors+176+144,45f);
        model[Blended]=48; model[Blended+24]=28;
        new byte[] {1,1,2,0,1,1,6,0}.CopyTo(model,Blended+48);
        Sequence(2,76,2,1,1);
        Write(model,Descriptors+352+68,2); Write(model,Descriptors+352+72,1);
        Text(model,Groups,"default");
        Text(model,Groups+104+32,@"models\" + Companion);
        Text(group,0,"IDSQ"); Write(group,4,10); Write(group,72,group.Length); Text(group,8,@"models\" + Companion);
        group[76]=24;
        new byte[] {2,2,0,0,254,255}.CopyTo(group,100);
        return (model,group);
    }

    static HierarchyAnimationClipAsset Load(string output, GoldClips.Clip clip)
    {
        string file=Path.Combine(output,clip.Asset.Id);
        using var stream=File.OpenRead(file);
        Check(Convert.ToHexString(SHA256.HashData(stream))==clip.Asset.Sha256,"wrong HELE hash");
        stream.Position=0;
        return HierarchyAnimationClipReader.Deserialize(stream);
    }

    /// <summary>Samples converted assets through the real Helengine hierarchy and skinning runtime, without opening a window.</summary>
    public static void CheckLibrary(string manifestPath)
    {
        Check(Path.IsPathFullyQualified(manifestPath) && Path.GetFileName(manifestPath)=="studio.json",
            "expected absolute path to studio.json");
        var directory=Directory.GetParent(manifestPath)!;
        Check(directory.Parent?.Name=="studio" && directory.Parent.Parent!=null &&
              Regex.IsMatch(directory.Name,@"\A[a-z0-9_()-]{1,128}\z"),"unexpected package structure");
        string root=directory.Parent!.Parent!.FullName, prefix=$"studio/{directory.Name}/";
        using var document=JsonDocument.Parse(File.ReadAllBytes(manifestPath));
        var counts=CheckAssets(root,prefix,document.RootElement);
        Console.WriteLine($"GOLD_CLIPS_LIBRARY_OK variants={counts.variants} clips={counts.clips} " +
            $"samples={counts.poses} deformedVertices={counts.vertices} movingVariantClips={counts.changed}");
    }

    /// <summary>Validates one complete asset set from an offline report or a packaged Helengine TextAsset.</summary>
    public static (int variants,int clips,int poses,long vertices,int changed) CheckAssets(
        string root, string prefix, JsonElement manifest)
    {
        Check(Path.IsPathFullyQualified(root) && Regex.IsMatch(prefix,@"\Astudio/[a-z0-9_()-]{1,128}/\z"),
            "invalid content prefix");
        var summary=manifest.GetProperty("summary");
        var result=manifest.GetProperty("clips").Deserialize<GoldClips.Library>(
            new JsonSerializerOptions {RespectRequiredConstructorParameters=true})
            ?? throw new InvalidDataException("Studio conversion has no animation collection.");
        Check(summary.GetProperty("manifest").GetString()==prefix+"studio.json" &&
              summary.GetProperty("clips").GetInt32()==result.Clips.Length && result.Clips.Length>0,"manifest mismatch");
        CheckEvents(result.Clips);
        int jointCount=summary.GetProperty("joints").GetInt32();
        var content=new HostFileSystemContentStreamSource(root);
        using var core=new Core(new CoreInitializationOptions {ContentStreamSource=content});
        core.Initialize(null,null,null,new PlatformInfo("test","1"));
        int variants=0, poses=0, changed=0;
        long vertices=0;
        foreach (var variant in manifest.GetProperty("models").EnumerateArray())
        {
            if(variant.GetProperty("model").GetString() is not string id) continue;
            Check(CanonicalPackagedAssetPath.ValidateCanonical(id).StartsWith(prefix,StringComparison.Ordinal) &&
                  Regex.IsMatch(id[prefix.Length..],@"\Ahmodel/[0-9a-f]{24}\.hmodel\z") &&
                  variant.GetProperty("skin").GetString()==Path.ChangeExtension(id,".hskin"),"invalid model identity");
            using var actor=SkinnedModel.Open(core,content,id[..^".hmodel".Length]);
            variants++;
            Check(actor.Pose.Length==jointCount && actor.Model.Positions.Length>0,"incomplete skin");
            var atStart=new float3[actor.Model.Positions.Length];
            foreach(var clip in result.Clips)
            {
                string expected=FormattableString.Invariant($"{prefix}hanimclip/{clip.Sequence:D4}-{clip.Blend}.hanimclip");
                Check(clip.Asset.Id==expected && clip.Tracks==jointCount && clip.Frames is >0 and <=65536 &&
                      (clip.Fps>0 || (clip.Fps==0 && clip.Frames==1)) &&
                      clip.Duration==(clip.Frames==1 ? 0 : (clip.Frames-1)/(double)clip.Fps),"invalid clip identity or timing");
                using var anim=Load(root,clip);
                Check(anim.Duration==clip.Duration && anim.Tracks.Length==jointCount,"animation descriptor mismatch");
                bool moves=false;
                for(int frame=0; frame<clip.Frames; frame++)
                {
                    actor.Sample(anim,frame==0 ? 0 : frame/(double)clip.Fps);
                    foreach(var joint in actor.Pose)
                    {
                        Check(double.IsFinite((double)joint.Translation.LengthSquared()) &&
                              Math.Abs((double)joint.Rotation.LengthSquared()-1)<.001,"invalid joint transform");
                    }
                    var positions=actor.Model.Positions;
                    for (int i=0; i<positions.Length; i++)
                    {
                        Check(double.IsFinite((double)positions[i].LengthSquared()) &&
                              Math.Abs((double)actor.Model.Normals[i].LengthSquared()-1)<.001,"invalid deformed vertex");
                    }
                    if(frame==0)positions.CopyTo(atStart,0);
                    else moves|=!positions.AsSpan().SequenceEqual(atStart);
                    poses++;
                    vertices+=positions.Length;
                }
                actor.Sample(anim,0);
                Check(actor.Model.Positions.AsSpan().SequenceEqual(atStart),"clip is not seekable");
                if(moves)changed++;
            }
        }
        Check(variants>0,"no visible body variants");
        return (variants,result.Clips.Length,poses,vertices,changed);
    }

    static void CheckEvents(GoldClips.Clip[] clips)
    {
        foreach (var group in clips.GroupBy(c => c.Sequence))
        {
            var expected = group.First().Events ?? throw new InvalidDataException("Missing event array");
            foreach (var clip in group)
            {
                Check(clip.Events != null && expected.SequenceEqual(clip.Events),"sequence events differ by blend");
                foreach (var marker in expected)
                {
                    Check(marker != null && (uint)marker.Frame < clip.Frames && marker.Options is {Length: <= 64} &&
                          double.IsFinite(marker.Seconds) && marker.Seconds == (marker.Frame == 0 ? 0 : marker.Frame/(double)clip.Fps),
                          "invalid event metadata");
                }
            }
        }
    }

    static void EventTests(string scratch, string mdl, BindJoint[] joints, byte[] original, GoldClips.Library baseline)
    {
        const int records = 7, start = Groups, directory = start + records*76;
        byte[] body = new byte[original.Length + records*76];
        original.AsSpan(0,Groups).CopyTo(body);
        original.AsSpan(Groups).CopyTo(body.AsSpan(directory));
        Write(body,72,body.Length);
        Write(body,176,directory);
        void Table(int index, int first, int count)
        {
            Write(body,Descriptors+176*index+48,count);
            Write(body,Descriptors+176*index+52,start + first*76);
        }
        void Marker(int index, int frame, int code, int type, string options)
        {
            int p = start + index*76;
            Write(body,p,frame); Write(body,p+4,code); Write(body,p+8,type);
            Text(body,p+12,options);
        }
        Table(0,0,5);
        Marker(0,0,1003,1,"target\0ignored");
        Marker(1,4,5001,2,new string('M',64));
        Marker(2,2,1003,-3,"décor ");
        Marker(3,2,1003,-3,"décor ");
        Marker(4,0,0,-1,"");
        Table(1,5,1);
        Marker(5,0,42,0,"still");
        Table(2,6,1);
        Write(body,Descriptors+352+32,3f);
        Marker(6,1,77,6,"external");

        var result = GoldClips.Convert(mdl,Path.Combine(scratch,"events"),joints,body,Prefix);
        var text = JsonSerializer.Serialize(result);
        var decoded = JsonSerializer.Deserialize<GoldClips.Library>(text,
            new JsonSerializerOptions { RespectRequiredConstructorParameters=true })!;
        CheckEvents(decoded.Clips);
        Check(baseline.Clips.All(c => c.Events.Length == 0),"empty event arrays");
        Check(decoded.Clips.Take(3).Select(c=>c.Asset.Sha256).SequenceEqual(
              baseline.Clips.Take(3).Select(c=>c.Asset.Sha256)),"events changed the pose payload");
        GoldClips.SequenceEvent[] expected = [
            new(0,1003,1,"target",0), new(4,5001,2,new string('M',64),1),
            new(2,1003,-3,"décor ",.5), new(2,1003,-3,"décor ",.5), new(0,0,-1,"",0)
        ];
        Check(decoded.Clips[0].Events.SequenceEqual(expected),"event order, duplicates, boundaries or option extent");
        Check(decoded.Clips[1].Events is [{ Frame:0, Code:42, Type:0, Options:"still", Seconds:0 }] &&
              decoded.Clips[2].Events.SequenceEqual(decoded.Clips[1].Events),"zero-rate marker on both blends");
        Check(decoded.Clips[3].Events.SequenceEqual([new GoldClips.SequenceEvent(1,77,6,"external",1d/3)]),
              "external sequence must use local events and double-precision time");
        int rejected = 0;
        void Bad(Action<byte[]> mutation, string detail)
        {
            var broken = (byte[])body.Clone();
            mutation(broken);
            string output = Path.Combine(scratch,"bad-events-" + rejected++);
            Reject(()=>GoldClips.Convert(mdl,output,joints,broken,Prefix),detail);
            Check(!Directory.Exists(output),"failed event validation emitted a clip");
        }
        Bad(b=>Write(b,Descriptors+48,-1),"negative event count");
        Bad(b=>Write(b,Descriptors+48,int.MaxValue),"event count overflow");
        Bad(b=>Write(b,Descriptors+52,int.MaxValue),"event offset overflow");
        Bad(b=>Write(b,Descriptors+52,start-4),"event table inside descriptors");
        Bad(b=>Write(b,Descriptors+52,start+2),"misaligned event table");
        Bad(b=>Write(b,Descriptors+176+52,start+76),"event records shared by unrelated sequences");
        Bad(b=>Write(b,Descriptors+352+52,directory-72),"event options read into group directory");
        Bad(b=>{Write(b,Descriptors+60,1); Write(b,Descriptors+64,start);},"pivot table inside event records");
        Bad(b=>Write(b,start,-1),"negative event frame");
        Bad(b=>Write(b,start+76,5),"event frame after the last key");
        Bad(b=>Write(b,start+5*76,1),"nonzero frame on a constant pose");
        Console.WriteLine($"GOLD_CLIP_EVENTS_OK records={records} clipMarkers={decoded.Clips.Sum(c=>c.Events.Length)} rejected={rejected}");
    }

#if HELENGINE_SCENE_COOK
    sealed class Draws(params int[] values) : Random
    {
        public int Count { get; private set; }
        public override int Next(int maxValue)
        {
            Check(Count < values.Length && maxValue == (Count==0 ? 2 : 5),"unexpected draw or weight sum");
            return values[Count++];
        }
    }

    static void ActivityTests(string root, GoldClips.Library library)
    {
        using var core=new Core(new CoreInitializationOptions {ContentStreamSource=new HostFileSystemContentStreamSource(root)});
        core.Initialize(null,null,null,new PlatformInfo("test","1"));
        AnimatedModelDefinition Load(string name, GoldClips.Clip[] clips, bool legacy=false)
        {
            var data=JsonSerializer.SerializeToNode(new
            {
                textures=Array.Empty<object>(), families=new int[][] { [] }, models=Array.Empty<object>(),
                clips=new { Clips=clips.Reverse() }
            })!;
            if (legacy)
                foreach (var row in data["clips"]!["Clips"]!.AsArray())
                {
                    row!.AsObject().Remove("Activity");
                    row.AsObject().Remove("Weight");
                }
            string id=Prefix+name+".htext";
            using (var file=File.Open(Path.Combine(root,id),FileMode.CreateNew,FileAccess.Write))
                helengine.files.EditorAssetBinarySerializer.Serialize(file,new TextAsset { Id=id, Text=data.ToJsonString() });
            return new AnimatedModelDefinition(core.ContentManager,id);
        }
        var clips=library.Clips;
        var actor=Load("activities",clips);
        Check(actor[0].Activity==17 && actor[0].ActivityWeight==2 && actor[1,1].ActivityWeight==3,
            "descriptor metadata through HELE");
        var draws=new Draws(1,2,0);
        Check(actor.TrySelectActivity(17,draws,out var pick) && pick==actor[1] && draws.Count==3,
            "duplicate labels, alternate blend and trailing zero weight");
        Check(actor.TrySelectActivity(17,new Draws(0,3,0),out pick) && pick==actor[0],"upper bound is exclusive");
        var zero=Load("zero",clips.Select(c=>c with {Activity=0,Weight=0}).ToArray());
        Check(zero.TrySelectActivity(0,new Draws(),out pick) && pick==zero[2],"last zero-weight take in sequence order");
        var old=Load("legacy",clips,true);
        Check(!old.TrySelectActivity(0,new Draws(),out pick) && pick==null && old.Contains("same_name"),
            "ungrouped package must retain label lookup without inventing a group");
        Reject(()=>Load("invalid", [clips[0] with {Weight=-1}]),"invalid packaged weight");
        Reject(()=>Load("duplicate", [clips[0],clips[0]]),"duplicate sequence and blend");
        Console.WriteLine("GOLD_CLIP_ACTIVITIES_OK order=OK blends=OK weights=OK legacy=OK");
    }
#endif

    public static void Run(string scratch)
    {
        Check(Path.IsPathFullyQualified(scratch) && !Path.Exists(scratch),"expected new absolute fixture directory");
        Directory.CreateDirectory(scratch);
        var (model, group) = Fixture();
        BindJoint[] joints=[new("Root",-1,BonePose.Identity),new("Root/Hand%20L",0,BonePose.Identity)];
        string mdl=Path.Combine(scratch,"sample.mdl"), side=Path.Combine(scratch,Companion);
        File.WriteAllBytes(mdl,model);
        string output=Path.Combine(scratch,"valid");
        int n=0;
        string Bad()=>Path.Combine(scratch,"bad"+n++);
        void BadMain(Action<byte[]> change, string reason)
        {
            var bytes=(byte[])model.Clone(); change(bytes);
            Reject(()=>GoldClips.Convert(mdl,Bad(),joints,bytes,Prefix),reason);
        }
        void BadGroup(Action<byte[]> change, string reason)
        {
            var bytes=(byte[])group.Clone(); change(bytes);
            File.WriteAllBytes(side,bytes);
            Reject(()=>GoldClips.Convert(mdl,Bad(),joints,model,Prefix),reason);
        }

        Reject(()=>GoldClips.Convert(mdl,Bad(),joints,model,Prefix),"missing sibling");
        BadGroup(b=>b[3]=(byte)'T',"invalid companion signature");
        BadGroup(b=>Write(b,4,11),"unexpected companion revision");
        BadGroup(b=>Write(b,72,105),"companion length mismatch");
        BadGroup(b=>b[8]=(byte)'x',"companion from another model");
        BadGroup(b=>b[100]=3,"truncated companion channel");
        var renamed=(byte[])model.Clone();
        Text(renamed,8,"original.mdl");
        var alternate=(byte[])group.Clone();
        Text(alternate,8,@"models\original01.mdl");
        File.WriteAllBytes(side,alternate);
        var aliases=GoldClips.Convert(mdl,Path.Combine(scratch,"aliases"),joints,renamed,Prefix);
        Check(aliases.Groups[1].AuthoredName=="original01.mdl" && aliases.Groups[1].Source==Companion,"distribution alias");
        File.WriteAllBytes(side,group);

        var result=GoldClips.Convert(mdl,output,joints,model,Prefix);
#if HELENGINE_SCENE_COOK
        ActivityTests(output,result);
#endif
        BadMain(b=>Write(b,Descriptors+44,-1),"negative descriptor weight");
        EventTests(scratch,mdl,joints,model,result);
        Check(result.Groups.Length==2 && result.Groups[1].Sha256==Convert.ToHexString(SHA256.HashData(group)),"group hashes");
        Check(result.Controllers is [{Joint:1,Type:32,Start:-30,End:30}],"controller metadata");
        Check(result.Clips is [{Sequence:0,Loop:true,Duration:1,Frames:5},{Sequence:1,Blend:0,Duration:0},
            {Sequence:1,Blend:1},{Sequence:2,Group:1}],"sequence and blend order");
        Check(result.Clips.Select(c=>c.Asset.Id).Distinct().Count()==4,"repeated label disambiguation");
        Check(result.Clips[1].BlendAxes is [{Type:8,Start:-45,End:45}],"blend metadata");
        Near(result.Clips[0].LinearMovementMetres[0],20*.0254,"separate movement");
        using var first=Load(output,result.Clips[0]);
        using var left=Load(output,result.Clips[1]);
        using var right=Load(output,result.Clips[2]);
        using var external=Load(output,result.Clips[3]);
        Check(first.Tracks.Length==2 && first.Tracks[1].TargetPath==joints[1].Path,"order and escaped paths");
        Check(first.Tracks[0].PositionTimes.SequenceEqual(new double[]{0,.25,.5,.75,1}),"key times");
        Check(first.Tracks[0].RotationTimes.Length==1 && first.Tracks[1].PositionTimes.Length==1,"constant keys");
        double[] expected=[10.5,9,9,11.5,12];
        for(int i=0; i<expected.Length; i++)
            Near((double)first.Tracks[0].PositionValues[i].X,expected[i]*.0254,"literal, held or signed sample");
        Near((double)left.Tracks[0].PositionValues[0].X,11*.0254,"first blend");
        Near((double)right.Tracks[0].PositionValues[0].X,13*.0254,"second blend");
        Near((double)external.Tracks[0].PositionValues[1].X,9*.0254,"external sample");
        Near((double)external.Tracks[1].PositionValues[0].Z,0,"motion bone axis suppression");

        // The production skinning plugin checks the skeleton and invokes the engine's hierarchy evaluator.
        using var core=new Core(new CoreInitializationOptions {ContentStreamSource=new HostFileSystemContentStreamSource(scratch)});
        core.Initialize(null,null,null,new PlatformInfo("test","1"));
        using var mesh=new ModelAsset { Id="sample.hmodel", Positions=[float3.Zero], Normals=[float3.UnitY],
            TexCoords=[new float2(0,0)], Indices16=[], Indices32=[], Submeshes=[] };
        using var skin=new SkinnedModel(core,mesh,new SkinBinding(mesh.Id,joints,[0,1],[new(1,1,float3.UnitX)]));
        skin.Sample(first,.125);
        Near((double)skin.Pose[0].Translation.X,9.75*.0254,"interpolated translation");
        Near((double)mesh.Positions[0].X,9.75*.0254+Math.Sqrt(.5),"parent transform and spherical interpolation");
        Near((double)mesh.Positions[0].Y,3*.0254,"converted vertical axis");
        Near((double)mesh.Positions[0].Z,-2*.0254-Math.Sqrt(.5),"converted depth axis");
        skin.Sample(external,0);
        Near((double)mesh.Positions[0].Z,0,"constant tracks replace prior animated values");

        BadMain(b=>Write(b,4,9),"older main format");
        BadMain(b=>Write(b,168,int.MaxValue),"descriptor overflow");
        BadMain(b=>Write(b,Descriptors+32,float.NaN),"nonfinite rate");
        BadMain(b=>Write(b,Descriptors+32,0f),"zero rate");
        BadMain(b=>Write(b,Descriptors+56,0),"zero frames");
        BadMain(b=>Write(b,Descriptors+120,3),"unsupported blend count");
        BadMain(b=>Write(b,Descriptors+156,-1),"negative group");
        BadMain(b=>Write(b,Descriptors+124,Blended),"overlapping animation data");
        BadMain(b=>Write(b,Descriptors+124,Bones),"samples inside a skeleton table");
        BadMain(b=>Write(b,152,Bones+112),"controller table overlapping bones");
        BadMain(b=>Write(b,176,Descriptors),"group table overlapping sequences");
        BadMain(b=>Write(b,Bones+40,0),"controller attached to an unrelated axis");
        BadMain(b=>Write(b,Bones+112+32,-1),"incompatible bones");
        BadMain(b=>b[Channels]=2,"offset inside channel table");
        BadMain(b=>b[Channels]=26,"interrupted value stream");
        BadMain(b=>b[Channels+24]=0,"zero valid samples");
        BadMain(b=>b[Channels+25]=0,"zero length run");
        BadMain(b=>b[Channels+25]=6,"run beyond frame count");
        BadMain(b=>b[Channels+22]=22,"borrowing a sample from a second channel");
        BadMain(b=>Text(b,Groups+104+32,"../sample01.mdl\0"),"path traversal");
        Reject(()=>GoldClips.Convert(mdl,Bad(),joints,model,"../"),"unsafe output path");
        var unnamed=(byte[])model.Clone();
        unnamed[Bones+112]=0;
        var namedByIndex=new BindJoint[]{joints[0],joints[1] with {Path="Root/$joint1"}};
        string anonymousOutput=Path.Combine(scratch,"unnamed");
        var anonymous=GoldClips.Convert(mdl,anonymousOutput,namedByIndex,unnamed,Prefix);
        using var unnamedClip=Load(anonymousOutput,anonymous.Clips[0]);
        Check(unnamedClip.Tracks[1].TargetPath=="Root/$joint1","unnamed joint fallback");
        var empty=(byte[])model.Clone();
        Write(empty,164,0);
        Check(GoldClips.Convert(mdl,Bad(),joints,empty,Prefix).Clips.Length==0,"static model");
        Console.WriteLine("GOLD_CLIPS_OK sequences=3 clips=4 tracks=8 skin=OK");
    }
}
