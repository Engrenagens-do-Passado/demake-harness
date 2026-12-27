#if HELENGINE_SCENE_COOK
using System.Text.Json;
using System.Text.RegularExpressions;
using helengine;
using helengine.animation.runtime;
using helengine.demake.windows;
using helengine.directx11;
using helengine.events.runtime;
using helengine.skinning.runtime;
using SharpDX.Direct3D11;
using Buffer = SharpDX.Direct3D11.Buffer;

internal static class GoldClipsRenderChecks
{
    static void Check(bool ok, string detail)
    {
        if(!ok)throw new InvalidDataException("Animated package check failed at " + detail);
    }

    sealed class Counts
    {
        public int Actors, Pieces, Slots, Materials, Textures, Clips, Poses;
        public long Vertices;
        public int Pairs, BlendedPoses, Marks;
        public long BlendedVertices;
        public int JointBoxes, Rays;
    }

    /// <summary>Retains an independent CPU reference and a readback buffer for the corresponding GPU mesh.</summary>
    sealed class Piece : IDisposable
    {
        readonly MeshComponent mesh;
        readonly SkinnedModel reference;
        readonly DirectX11ModelResource model;
        readonly Buffer vertices, indices, staging;
        readonly DeviceContext context;

        public Piece(Core core, DirectX11Renderer3D renderer, MeshComponent mesh, string stem, string[] slots,
            Dictionary<string,RuntimeMaterial> materials, HashSet<DirectX11TextureResource> textures)
        {
            this.mesh=mesh;
            Check(mesh.Parent.LayerMask==0 && mesh.Materials.Length==slots.Length,"hidden initial pose and material count");
            for(int i=0;i<slots.Length;i++)
            {
                var material=(ShaderRuntimeMaterial)mesh.Materials[i];
                var texture=(DirectX11TextureResource)material.ResolvePrimaryTexture();
                Check(material.Id==slots[i] && material.Layout.ShaderAssetId=="MeshUnlit" &&
                    !material.CastsShadows && !material.ReceivesShadows &&
                    !texture.IsDisposed && texture.Texture!=null && texture.Resource!=null &&
                    texture.Width>0 && texture.Height>0,"unlit texture");
                if(!materials.TryAdd(slots[i],material))
                    Check(ReferenceEquals(materials[slots[i]],material),"reused material slot");
                textures.Add(texture);
            }
            model=(DirectX11ModelResource)mesh.Model;
            vertices=model.VertexBuffer;
            indices=model.IndexBuffer;
            context=renderer.Device.ImmediateContext;
            reference=SkinnedModel.Open(core,core.ContentManager.ContentStreamSource,stem);
            try
            {
                Check(model.VertexCount==reference.Model.Positions.Length && model.IndexCount>0,"mesh size");
                staging=new Buffer(renderer.Device,vertices.Description.SizeInBytes,ResourceUsage.Staging,
                    BindFlags.None,CpuAccessFlags.Read,ResourceOptionFlags.None,0);
            }
            catch
            {
                reference.Dispose();
                throw;
            }
        }

        public int Compare(HierarchyAnimationClipAsset clip, double seconds, float3 location,
            ReadOnlySpan<(int Joint,BonePose Local)> locals = default)
        {
            reference.Sample(clip,seconds,locals);
            var raw=reference.Model;
            Check(mesh.Parent.LocalPosition==location && mesh.Parent.LayerMask==1 &&
                model.BoundsMin==raw.BoundsMin && model.BoundsMax==raw.BoundsMax,"placement and deformed bounds");
            Check(mesh.Model==model && vertices==model.VertexBuffer && indices==model.IndexBuffer,"reused GPU mesh");
            context.CopyResource(vertices,staging);
            context.MapSubresource(staging,MapMode.Read,MapFlags.None,out var stream);
            try
            {
                using(stream)
                {
                    var data=stream.ReadRange<VertexPositionNormalUV>(model.VertexCount);
                    for(int i=0;i<data.Length;i++)
                    {
                        var expected=new VertexPositionNormalUV(raw.Positions[i],raw.Normals[i],raw.TexCoords[i]);
                        Check(data[i].Position.Equals(expected.Position) && data[i].Normal.Equals(expected.Normal) &&
                            data[i].TexCoord.Equals(expected.TexCoord),"GPU vertex mismatch");
                    }
                    return data.Length;
                }
            }
            finally { context.UnmapSubresource(staging,0); }
        }

        public void CheckReleased() => Check(vertices.IsDisposed && indices.IsDisposed,"model disposal");

        public void Dispose()
        {
            staging.Dispose();
            reference.Dispose();
        }
    }

    /// <summary>Checks a default actor or every nonempty variant in a packaged set through a single Helengine core.</summary>
    public static void Run(string metadata)
    {
        bool set=Path.GetFileName(metadata)=="studio-set.htext";
        Check(Path.IsPathFullyQualified(metadata) && (set || Path.GetFileName(metadata)=="studio.htext"),
            "absolute studio.htext or studio-set.htext");
        var directory=Directory.GetParent(metadata)!;
        Check(set || (directory.Parent?.Name=="studio" && directory.Parent.Parent!=null),"package directory");
        string root=set ? directory.FullName : directory.Parent!.Parent!.FullName;
        var content=new HostFileSystemContentStreamSource(root);
        using var core=new Core(new CoreInitializationOptions {ContentStreamSource=content});
        var renderer=new DirectX11Renderer3D();
        core.Initialize(renderer,renderer.Render2D,null,new PlatformInfo("windows","1"));
        var counts=new Counts();
        if(set)
        {
            var catalog=core.ContentManager.Load<TextAsset>("studio-set.htext",RuntimeContentProcessorIds.TextAsset);
            using var index=JsonDocument.Parse(catalog.Text);
            var summary=index.RootElement.GetProperty("summary");
            Check(catalog.Id=="studio-set.htext" && summary.GetProperty("complete").GetBoolean(),"incomplete catalog");
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var row in index.RootElement.GetProperty("models").EnumerateArray())
            {
                string path=row.GetProperty("details").GetProperty("metadata").GetString()!;
                Check(seen.Add(path),"duplicate actor metadata");
                Verify(core,renderer,content,path,true,counts);
            }
            Check(counts.Actors>0 && counts.Actors==summary.GetProperty("converted").GetInt32() &&
                  counts.Clips==summary.GetProperty("clips").GetInt32(),"catalog counts");
        }
        else Verify(core,renderer,content,"studio/"+directory.Name+"/studio.htext",false,counts);
        Console.WriteLine($"GOLD_SKIN_LIBRARY_OK actors={counts.Actors} pieces={counts.Pieces} slots={counts.Slots} " +
            $"materials={counts.Materials} textures={counts.Textures} clips={counts.Clips} poses={counts.Poses} " +
            $"vertices={counts.Vertices} digest=OK release=OK pairs={counts.Pairs} blendedPoses={counts.BlendedPoses} " +
            $"blendedVertices={counts.BlendedVertices} marks={counts.Marks} hitboxes={counts.JointBoxes} rays={counts.Rays}");
    }

    static void Verify(Core core, DirectX11Renderer3D renderer, IContentStreamSource content, string path,
        bool allVariants, Counts counts)
    {
        Check(Regex.IsMatch(path,@"\Astudio/[a-z0-9_()-]{1,128}/studio\.htext\z"),"actor metadata path");
        string prefix=path[..^"studio.htext".Length];
        var asset=core.ContentManager.Load<TextAsset>(path,RuntimeContentProcessorIds.TextAsset);
        using var document=JsonDocument.Parse(asset.Text);
        var manifest=document.RootElement;
        var animation=manifest.GetProperty("clips").Deserialize<GoldClips.Library>(
            new JsonSerializerOptions {RespectRequiredConstructorParameters=true})
            ?? throw new InvalidDataException("Missing animation collection");
        Check(asset.Id==path && animation.Clips.Length>0,"metadata");
        var draws=core.ObjectManager.Drawables3D;
        int baseline=draws.Count;
        int baselineEntities=core.ObjectManager.Entities.Count;
        var pieces=new List<Piece>();
        var materials=new Dictionary<string,RuntimeMaterial>(StringComparer.Ordinal);
        var textures=new HashSet<DirectX11TextureResource>();
        using var actor=new AnimatedModel(core);
        try
        {
            foreach(var part in manifest.GetProperty("models").EnumerateArray())
            {
                if((!allVariants && part.GetProperty("index").GetInt32()!=0) ||
                   part.GetProperty("model").GetString() is not string model)
                    continue;
                Check(model.StartsWith(prefix,StringComparison.Ordinal) && model.EndsWith(".hmodel",StringComparison.Ordinal),
                    "default mesh path");
                string stem=model[..^".hmodel".Length];
                string[] slots=part.GetProperty("materials").EnumerateArray().Select(m=>m.GetProperty("material").GetString()!).ToArray();
                actor.Add(stem,slots);
                Check(draws.Count==baseline+pieces.Count+1,"mesh registration");
                pieces.Add(new(core,renderer,(MeshComponent)draws[^1],stem,slots,materials,textures));
                counts.Slots+=slots.Length;
            }
            Check(pieces.Count>0,"empty default variant");
            var first=animation.Clips[0];
            bool rejected=false;
            try { actor.Pose(first.Asset.Id,0,float3.Zero,float4.Identity,expectedSha256:"wrong digest"); }
            catch(InvalidDataException) { rejected=true; }
            Check(rejected,"clip identity check");
            foreach(var clip in animation.Clips)
            {
                using var stream=content.OpenRead(CanonicalPackagedAssetPath.ValidateCanonical(clip.Asset.Id));
                using var comparison=HierarchyAnimationClipReader.Deserialize(stream);
                Check(comparison.Duration==clip.Duration && comparison.Tracks.Length==clip.Tracks,"clip description");
                double[] times=clip.Duration==0 ? [0] : [0,.375*clip.Duration,clip.Duration];
                foreach(double seconds in times)
                {
                    var location=new float3(counts.Poses,2,3);
                    actor.Pose(clip.Asset.Id,seconds,location,float4.Identity,expectedSha256:clip.Asset.Sha256);
                    foreach(var piece in pieces)counts.Vertices+=piece.Compare(comparison,seconds,location);
                    counts.Poses++;
                }
            }
            CheckBlends(core,path,actor,animation,pieces,counts);
            actor.Hide();
            Check(draws.Skip(baseline).All(d=>d.Parent.LayerMask==0),"hidden actor");
            actor.Dispose();
            Check(draws.Count==baseline,"unregistered drawables");
            foreach(var piece in pieces)piece.CheckReleased();
            foreach(var texture in textures)
                Check(texture.IsDisposed && texture.Texture==null && texture.Resource==null,"released actor texture: "+path);
            counts.Actors++;
            counts.Pieces+=pieces.Count;
            counts.Materials+=materials.Count;
            counts.Textures+=textures.Count;
            counts.Clips+=animation.Clips.Length;
        }
        finally
        {
            foreach(var piece in pieces)piece.Dispose();
        }
        if (manifest.TryGetProperty("hitboxes",out var boxes) && boxes.GetArrayLength()>0)
            CheckQueries(core,path,manifest,animation,counts);
        Check(core.ObjectManager.Entities.Count==baselineEntities,"released actor entities: "+path);
    }

    /// <summary>Fire through each authored box, comparing a query before upload to the actual rendered skeleton.</summary>
    static void CheckQueries(Core core,string path,JsonElement manifest,GoldClips.Library library,Counts counts)
    {
        var definition=new AnimatedModelDefinition(core.ContentManager,path);
        var part=manifest.GetProperty("models").EnumerateArray().First(p=>p.GetProperty("model").ValueKind==JsonValueKind.String);
        int variant=part.GetProperty("index").GetInt32()*part.GetProperty("base").GetInt32();
        var source=core.ContentManager.ContentStreamSource;
        using var rig=SkinnedModel.Open(core,source,part.GetProperty("model").GetString()![..^7]);
        using var actor=definition.Instantiate(core,variant);
        Check(actor.HasJointBoxes && !actor.HasPose,"joint boxes were not attached to the model");
        var position=new float3(4,1,-3);
        float4.CreateFromYawPitchRoll(.57f,.08f,-.1f,out var orientation);
        var world=new BonePose(position,orientation);
        var seen=new SortedSet<int>();
        int start=counts.Rays;
        foreach(var row in library.Clips.Where(c=>c.Blend==0 && (c.Sequence==0 || c.Blends==2)))
        {
            var take=definition[row.Sequence];
            float? weight=take.BlendRange==null ? null : 127/255f;
            double seconds=take.Duration*.375;
            using var input=source.OpenRead(take.Asset);
            using var lower=HierarchyAnimationClipReader.Deserialize(input);
            if (weight.HasValue)
            {
                using var other=source.OpenRead(take.BlendRange!.Alternate.Asset);
                using var upper=HierarchyAnimationClipReader.Deserialize(other);
                rig.SampleLayers(lower,seconds,[new JointLayer(upper,seconds,Enumerable.Range(0,lower.Tracks.Length).ToArray(),weight.Value)]);
            }
            else rig.Sample(lower,seconds);
            var before=actor.HasPose;
            var rays=new List<(float3 Start,float3 Direction,JointBoxHit Hit)>();
            foreach(var box in definition.JointBoxes)
            {
                var center=world.TransformPoint(rig.Pose[box.Joint].TransformPoint((box.Min+box.Max)*.5f));
                foreach(var direction in new[]{float3.UnitX,-float3.UnitY,float3.UnitZ})
                {
                    var origin=center-direction*3;
                    Check(actor.Raycast(take,seconds,weight,position,orientation,origin,direction,3,out var hit),
                        "simulation ray missed a box center on "+path);
                    var selected=definition.JointBoxes[hit.Index];
                    Check(hit.Joint==selected.Joint && hit.Group==selected.Group && hit.Distance>=0 && hit.Distance<=3,
                        "original joint and group");
                    seen.Add(hit.Group);
                    rays.Add((origin,direction,hit));
                }
            }
            Check(actor.HasPose==before,"simulation query changed presentation");
            if(weight.HasValue) actor.PoseBlended(take,seconds,weight.Value,position,orientation);
            else actor.Pose(take,seconds,position,orientation);
            core.Update(0);
            foreach(var ray in rays)
            {
                Check(actor.Raycast(ray.Start,ray.Direction,3,out var hit) &&
                    hit.Index==ray.Hit.Index && hit.Joint==ray.Hit.Joint && hit.Group==ray.Hit.Group &&
                    Math.Abs(hit.Distance-ray.Hit.Distance)<1e-5 && (hit.Point-ray.Hit.Point).Length()<1e-5,
                    "presented pose differs from simulation query on "+path);
                counts.Rays++;
            }
        }
        Check(counts.Rays>start,"missing box query pose");
        counts.JointBoxes+=definition.JointBoxes.Count;
        Console.WriteLine($"actor={path} hitboxes={definition.JointBoxes.Count} rays={counts.Rays-start} groups={string.Join(',',seen)}");
    }

    static BonePose[] LocalSamples(Core core, HierarchyAnimationClipAsset clip, double seconds)
    {
        var targets = Enumerable.Range(0,clip.Tracks.Length).Select(_ => new Entity(core)).ToArray();
        try
        {
            HierarchyAnimationEvaluator.Apply(clip,targets,seconds);
            return targets.Select(node=>new BonePose(node.LocalPosition,node.LocalOrientation)).ToArray();
        }
        finally { foreach (var node in targets) node.Dispose(); }
    }

    /// <summary>Compare actual DX11 data to independently sampled local poses applied as rigid overrides.</summary>
    static void CheckBlends(Core core,string path,AnimatedModel actor,GoldClips.Library animation,List<Piece> pieces,Counts counts)
    {
        var pairs=animation.Clips.Where(c=>c.Blend==0 && c.Blends==2 && c.BlendAxes is [{Type:not 0}]).ToArray();
        if (pairs.Length==0) return;
        var definition=new AnimatedModelDefinition(core.ContentManager,path);
        foreach(var pair in pairs)
        {
            var take=definition[pair.Sequence];
            var range=take.BlendRange ?? throw new InvalidDataException("Missing animation axis.");
            Check(range.Alternate==definition[pair.Sequence,1] && range.Start==pair.BlendAxes[0].Start &&
                range.End==pair.BlendAxes[0].End,"paired take identity");
            using var clock=new EventTimeline<Action>();
            clock.Fired+=(_,run)=>run();
            using var playback=new AnimationPlayback(clock,1000);
            var marks=new List<AnimationMark>();
            playback.Marked+=marks.Add;
            int completed=0;
            playback.Play(take,()=>completed++);
            clock.AdvanceTo((long)(take.Duration*375));
            var source=core.ContentManager.ContentStreamSource;
            using var lowerStream=source.OpenRead(take.Asset);
            using var upperStream=source.OpenRead(range.Alternate.Asset);
            using var lower=HierarchyAnimationClipReader.Deserialize(lowerStream);
            using var upper=HierarchyAnimationClipReader.Deserialize(upperStream);
            var from=LocalSamples(core,lower,playback.Seconds);
            var to=LocalSamples(core,upper,playback.Seconds);
            var location=new float3(3,2,1);
            var overrides=new (int Joint,BonePose Local)[from.Length];
            for(int step=0;step<=4;step++)
            {
                float input=range.Start+(range.End-range.Start)*(step/4f);
                if (range.Angular && range.End<range.Start) input=-input;
                playback.SetBlend(input);
                playback.Apply(actor,location,float4.Identity);
                float weight=(step*255/4)/255f;
                for(int j=0;j<from.Length;j++)
                {
                    var expected=step switch
                    {
                        0=>from[j],4=>to[j],
                        _=>new BonePose(float3.Lerp(from[j].Translation,to[j].Translation,weight),
                            float4.Slerp(from[j].Rotation,to[j].Rotation,weight))
                    };
                    overrides[j]=(j,expected);
                }
                foreach(var piece in pieces)
                    counts.BlendedVertices+=piece.Compare(lower,playback.Seconds,location,overrides);
                counts.BlendedPoses++;
            }
            clock.AdvanceTo((long)Math.Ceiling(take.Duration*1000));
            Check(completed==1 && marks.SequenceEqual(take.Events.OrderBy(mark=>mark.Seconds)),"single event timeline");
            counts.Pairs++;
            counts.Marks+=marks.Count;
            playback.Play(take);
            playback.Apply(actor,location,float4.Identity);
            foreach(var piece in pieces) piece.Compare(lower,0,location);
            bool rejected=false;
            try { actor.PoseBlended(take with { Digest="mismatch" },0,.5f,location,float4.Identity); }
            catch(InvalidDataException) { rejected=true; }
            Check(rejected,"cached paired take identity");
            Console.WriteLine($"blend={take.Label} sequence={take.Sequence} range={range.Start}..{range.End} " +
                $"joints={from.Length} marks={marks.Count} samples=5");
        }
    }
}
#endif
