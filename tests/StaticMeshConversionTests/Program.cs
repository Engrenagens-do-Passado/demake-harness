using System.Text;
using helengine.demake.unreal3;
using helengine.demake.unreal3.conversion;
using helengine;

internal static class Program
{
    static int checks;
    static void Require(bool value, string message) { checks++; if (!value) throw new InvalidDataException(message); }
    static void Reject(Action operation, string message)
    {
        try { operation(); } catch (InvalidDataException) { checks++; return; }
        throw new InvalidDataException("Expected rejection: " + message);
    }

    static byte[] Fixture(bool full = false, bool nan = false, int sets = 1, bool duplicate = false)
    {
        string[] names = ["Core", "Class", "StaticMesh", "Object", "None", "Marker", "IntProperty"];
        byte[] folder = Encoding.Latin1.GetBytes("None\0"); int s = 20 + folder.Length, start = s + 80;
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true);
        w.Write(new byte[start]);
        foreach (string name in names) { byte[] b = Encoding.Latin1.GetBytes(name + "\0"); w.Write(b.Length); w.Write(b); w.Write(0L); }
        int imports = (int)stream.Position;
        foreach (int n in new[] { 0, 0, 1, 0, 0, 2, 0 }) w.Write(n);
        int exports = (int)stream.Position, body = exports + 72;
        w.Write(new byte[72]); w.Write(42);
        foreach (int n in new[] { 5, 0, 6, 0, 4, 0, 19, 4, 0 }) w.Write(n);
        w.Write(new byte[40]); w.Write(8); w.Write(0);
        w.Write(new byte[24]); w.Write(1);
        foreach (int n in new[] { 1, 17, 18, 19, 0, 1, 0, 2 }) w.Write(n);
        foreach (int n in new[] { 12, 4, 12, 4 }) w.Write(n);
        float[] xyz = duplicate ? [0, 0, 0, 1, 0, 0, 0, 0, 0, 1, 0, 0] : [0, 0, 0, 1, 0, 0, 0, 1, 0, 8, 9, 10];
        foreach (float v in xyz) w.Write(v);
        int stride = 12 + sets * (full ? 8 : 4);
        foreach (int n in new[] { sets, stride, 4, full ? 1 : 0, stride, 4 }) w.Write(n);
        for (int vertex = 0; vertex < 4; vertex++)
        {
            w.Write(new byte[] { 255, 128, 127, 33, 128, 128, 255, 44, 10, 20, 30, 40 });
            if (full) { w.Write(70000.25f); w.Write(-2.25f); }
            else { w.Write(vertex == 3 && nan ? (ushort)0x7e31 : BitConverter.HalfToUInt16Bits((Half).25f)); w.Write(BitConverter.HalfToUInt16Bits((Half)(-2.25f))); }
            for (int set = 1; set < sets; set++)
                if (full) { w.Write(.5f); w.Write(.75f); }
                else { w.Write(BitConverter.HalfToUInt16Bits((Half).5f)); w.Write(BitConverter.HalfToUInt16Bits((Half).75f)); }
        }
        w.Write(Enumerable.Repeat((byte)0x5a, 32).ToArray());
        w.Write(0); w.Write(2); w.Write(3); w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)(duplicate ? 0 : 2));
        w.Write(new byte[] { 0xde, 0xad, 0xbe, 0xef });
        int bytes = (int)stream.Position - body; stream.Position = exports;
        foreach (int n in new[] { -1, 0, 0, 3, 0, 0, 0, 0, bytes, body, 0, 0, 0, 0, 0, 0, 0, 0 }) w.Write(n);
        stream.Position = 0; w.Write(PackageVersion.Tag); w.Write(9 << 16 | 490); w.Write(body); w.Write(folder.Length); w.Write(folder); w.Write(0);
        foreach (int n in new[] { names.Length, start, 1, exports, 1, imports, body }) w.Write(n);
        stream.Position = s + 44;
        foreach (int n in new[] { 1, 1, names.Length, 0 }) w.Write(n);
        return stream.ToArray();
    }

    public static int Main(string[] args)
    {
        try
        {
            if(args is ["ue3-model", ..]) return Ue3Model.Run(args);
            if(args is ["gold-studio-test",var studioFixtures])
            {
                GoldStudioFixtures.Run(studioFixtures);
                return 0;
            }
            if(args is ["gold-studio-check",var studioDirectory])
            {
                GoldStudioPackageChecks.Run(studioDirectory);
                return 0;
            }
            if(args is ["gold-clips-test",var clipRoot])
            {
                GoldClipsTests.Run(clipRoot);
                return 0;
            }
            if(args is ["gold-clips-check",var clipManifest])
            {
                GoldClipsTests.CheckLibrary(clipManifest);
                return 0;
            }
            if(args is ["gold-studio" or "gold-studio-mesh",var mdlPath,var studioRoot])
            {
                Console.WriteLine(helengine.demake.windows.WindowsLibrary.ConvertStudio(mdlPath,studioRoot,args[0]=="gold-studio"));
                return 0;
            }
            if(args is ["gold-studio-set",var studioSource,var studioPackage,var selection,..] && args.Length <= 5)
            {
                Console.WriteLine(helengine.demake.windows.WindowsLibrary.ConvertStudioSet(studioSource,studioPackage,
                    selection,args.Length == 5 ? args[4] : null));
                return 0;
            }
            if(args is ["bsp-test",var fixtureRoot])
            {
                BspFixtures.Run(fixtureRoot);
                return 0;
            }
#if HELENGINE_SCENE_COOK
            if(args is ["gold-sprite-test",var spriteFixtures])
            {
                GoldSpriteChecks.Run(spriteFixtures);
                return 0;
            }
            if(args is ["gold-sprite-set",var spriteSource,var spriteScenes,var spriteRoot,var spriteUnits,..])
            {
                Console.WriteLine(helengine.demake.windows.WindowsLibrary.PackageSprites(spriteSource,
                    spriteScenes=="-"?null:spriteScenes,spriteRoot,
                    float.Parse(spriteUnits,System.Globalization.CultureInfo.InvariantCulture),args.Skip(5)));
                return 0;
            }
            if(args is ["gold-sprite-check",var spritesContent])
            {
                GoldSpriteChecks.Load(spritesContent);
                return 0;
            }
#if HELENGINE_CAMERA_TESTS
            if(args is ["xenon-model-video",var modelFolder,var videoProfile,var modelVideo])
            {
                XenonModelVideo.Run(modelFolder,videoProfile,modelVideo);
                return 0;
            }
            if(args is ["scene-footage",var surveySource,var cameraFile,var outputFolder,var sceneScale])
            {
                SceneFootage.Run(surveySource,cameraFile,outputFolder,float.Parse(sceneScale,System.Globalization.CultureInfo.InvariantCulture));
                return 0;
            }
            if(args is ["gold-viewmodel-check",var viewModelRoot, ..] && args.Length<=3)
            {
                GoldViewModelTests.Run(viewModelRoot,args.Length==3 ? args[2] : null);
                return 0;
            }
#endif
            if(args is ["gold-skin-check",var actorMetadata])
            {
                GoldClipsRenderChecks.Run(actorMetadata);
                return 0;
            }
            if(args is ["gold-skin-test",var skinFixtures])
            {
                GoldClipsSkinTests.Run(skinFixtures);
                return 0;
            }
            if(args is ["source-prop-test",var propTestRoot])
            {
                SourcePropChecks.Run(propTestRoot);
                return 0;
            }
            if(args is ["source-props",var sourceRoot,var propOverlay,var propScale,.. var modelNames] && modelNames.Length!=0)
            {
                Console.WriteLine(helengine.demake.windows.WindowsLibrary.SourceProps(sourceRoot,propOverlay,
                    float.Parse(propScale,System.Globalization.CultureInfo.InvariantCulture),modelNames));
                return 0;
            }
            if(args is ["bsp-package",var settingsRoot,var sceneSet,var actorSet,var packageRoot,.. var spriteInput] && spriteInput.Length<=1)
            {
                Console.WriteLine(helengine.demake.windows.WindowsLibrary.PackageScenes(settingsRoot,sceneSet,
                    actorSet=="-"?null:actorSet,packageRoot,spriteInput.SingleOrDefault()));
                return 0;
            }
            if(args is ["bsp-controls",var inputProfile,var actionDestination])
            {
                var mapping=helengine.demake.windows.WindowsLibrary.BuildActionMap(inputProfile);
                using var actionOutput=File.Open(actionDestination,FileMode.CreateNew,FileAccess.Write);
                actionOutput.Write(mapping);
                Console.WriteLine($"INPUT_MAP_OK bytes={mapping.Length}");
                return 0;
            }
            if(args is ["bsp-scene-load",var contentRoot])
            {
                BspSceneTests.Load(contentRoot);
                return 0;
            }
            if(args is ["bsp-scene-test",var sceneOutput])
            {
                BspSceneTests.Run(sceneOutput);
                return 0;
            }
            if(args is ["bsp-scenes",var converted, var sceneRoot, var planFile, var units])
            {
                var plans=helengine.demake.windows.WindowsLibrary.ReadMapPlan(planFile);
                var roots=plans.Select(p=>Path.Combine(converted,p.Name)).ToArray();
                for(int i=0;i<roots.Length;i++)
                {
                    using var file=System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(Path.Combine(roots[i],"level.json")));
                    string? revision=file.RootElement.GetProperty("inputs").GetProperty(plans[i].Name+".bsp").GetString();
                    if(!string.Equals(revision,plans[i].Sha256,StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Unexpected map revision: "+plans[i].Name);
                    string? graph=file.RootElement.GetProperty("inputs").TryGetProperty("graphs/"+plans[i].Name+".nod",out var nav)
                        ? nav.GetString() : null;
                    if(!string.Equals(graph,plans[i].NavigationSha256,StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Unexpected navigation revision: "+plans[i].Name);
                }
                float scale=float.Parse(units,System.Globalization.CultureInfo.InvariantCulture);
                Console.WriteLine(helengine.demake.windows.WindowsLibrary.WriteScenes(roots,sceneRoot,scale));
                return 0;
            }
#endif
            if(args is ["bsp-set",var mapsRoot,var setRoot,var mapPlan])
            {
                Console.WriteLine(helengine.demake.windows.WindowsLibrary.ConvertBspSet(mapsRoot,setRoot,mapPlan));
                return 0;
            }
            if(args is ["bsp-level",var map,var destination,var poseFile])
            {
                var poses=System.Text.Json.JsonSerializer.Deserialize<helengine.demake.windows.WindowsLibrary.BrushPose[]>(
                    File.ReadAllBytes(poseFile),new System.Text.Json.JsonSerializerOptions { RespectRequiredConstructorParameters=true,
                        UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow })
                    ?? throw new InvalidDataException("Missing poses");
                Console.WriteLine(helengine.demake.windows.WindowsLibrary.ConvertBsp(map,destination,poses));
                return 0;
            }
            if(args is ["windows",var path,var output])
            {
                Console.WriteLine(helengine.demake.windows.WindowsLibrary.ConvertDirectory(path,output));
                return 0;
            }
            if(args is ["windows-level",var game,var media,var textures,var level])
            {
                Console.WriteLine(helengine.demake.windows.WindowsLibrary.ConvertLevel(game,media,textures,level));
                return 0;
            }
            if(args is ["windows-rigs",var packages,var library])
            {
                Console.WriteLine(helengine.demake.windows.WindowsLibrary.ConvertRigs(packages,library));
                return 0;
            }
            if(args is ["windows-materials",var dataRoot,var baseIwd,var localized,var links])
            {
                Console.WriteLine(helengine.demake.windows.WindowsLibrary.ResolveMaterials(dataRoot,baseIwd,localized,links));
                return 0;
            }
            if(args is ["windows-test", var scratch])
            {
                WindowsFixtures.Run(scratch);
                return 0;
            }
            if(args.Length!=0) throw new ArgumentException("windows <input directory> <new library>");
            byte[] iwi=new byte[36];
            "IWi"u8.CopyTo(iwi);
            iwi[3]=5; iwi[4]=11; iwi[6]=iwi[8]=4; iwi[10]=1; iwi[12]=36;
            iwi[29]=0xf8;
            var pixels=helengine.demake.windows.WindowsLibrary.DecodeIwi(iwi);
            Require(pixels.Length==64 && pixels[0]==255 && pixels[1]==0 && pixels[3]==255,"IWi red block");
            iwi[3]=6;
            Require(pixels.SequenceEqual(helengine.demake.windows.WindowsLibrary.DecodeIwi(iwi)),"IWi versions");
            Reject(()=>helengine.demake.windows.WindowsLibrary.DecodeIwi(iwi[..35]),"Truncated IWi");
            iwi[3]=7;
            Reject(()=>helengine.demake.windows.WindowsLibrary.DecodeIwi(iwi),"Unknown IWi version");
            return Synthetic();
        }
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
    static int Synthetic()
    {
        Ue3Diffuse536Tests.Run();
        Ue3SceneSetTests.Run();
        const string key = "synthetic/one.model";
        var data = Fixture(sets: 2);
        var hash = PackageTable.Hash(data);
        var source = new StaticMeshPackage("fixture.upk", data).Read(1);
        var policy = new MeshRules(Axis.X, Axis.Y, Axis.Z, TriangleOrder.Source, ExtraUvEncoding.RequireHalf,
            (section, material) => $"part_{section}_{material}");
        var axes = Enum.GetValues<Axis>();
        int bases = 0;
        foreach (Axis x in axes)
        foreach (Axis y in axes)
        foreach (Axis z in axes)
        {
            var rules = policy with { X = x, Y = y, Z = z };
            if (new[] { x, y, z }.Select(a => Math.Abs((int)a)).Distinct().Count() != 3)
            {
                Reject(() => StaticMeshConverter.Convert(source, key, rules), "Repeated axis");
                continue;
            }
            bases++;
            System.Numerics.Vector3 Unit(Axis a)
            {
                var unit = new System.Numerics.Vector3();
                unit[Math.Abs((int)a) - 1] = Math.Sign((int)a);
                return unit;
            }
            var sign = System.Numerics.Vector3.Dot(Unit(x), System.Numerics.Vector3.Cross(Unit(y), Unit(z)));
            float At(Axis a) => System.Numerics.Vector3.Dot(Unit(a), new(8,9,10));
            foreach (var order in Enum.GetValues<TriangleOrder>())
            {
                using var result = StaticMeshConverter.Convert(source, key, rules with { Order = order });
                var p = result.Model.Positions[3];
                Require((float)p.X == At(x) && (float)p.Y == At(y) && (float)p.Z == At(z), "Signed position");
                Require(result.Model.Indices16.SequenceEqual(order == TriangleOrder.Source ? new ushort[]{0,1,2} : new ushort[]{2,1,0}), "Explicit order");
                Require(result.Materials.SequenceEqual(new[]{1}) && result.Model.Submeshes.Single().MaterialSlotName == "part_0_1", "Material binding");
                var tangent = Convert.FromBase64String(result.Channels["tangentUnorm8"]);
                Require(tangent[3] == (sign > 0 ? 44 : 211), "Handedness");
                Require(result.Model.Positions.Length == 4 && !result.HistoricalPrefixOnly, "Unreferenced vertex");
                Require(Convert.FromBase64String(result.Channels["uvHalf"]).Length == 16, "Every extra UV");
                Require(Convert.FromBase64String(result.Channels["rgba8"]).AsSpan(0,4).SequenceEqual(new byte[]{30,20,10,40}), "Exact color");
            }
        }
        Require(bases == 48 && PackageTable.Hash(data) == hash, "Basis count or source integrity");
        var full = new StaticMeshPackage("full.upk", Fixture(full:true, sets:2)).Read(1);
        Reject(() => StaticMeshConverter.Convert(full,key,policy), "No implicit narrowing");
        var inspection = policy with { ExtraUv=ExtraUvEncoding.AllowNativeFloat };
        using var raw = StaticMeshConverter.Convert(full,key,inspection);
        Require(!raw.Channels.ContainsKey("uvHalf") && raw.Channels["sourceUvEncoding"] == "float32-le" &&
            Convert.FromBase64String(raw.Channels["sourceVertexBytesBase64"]).AsSpan().SequenceEqual(full.RenderLod0.AttributeBytes.Span), "Keep native float stream");
        Reject(() => StaticMeshConverter.HistoricalPrefixForComparison(full,key,inspection), "No historical narrow");
        Reject(() => StaticMeshConverter.Convert(source,key,policy with{X=(Axis)int.MinValue}), "Unknown axis");
        Reject(() => StaticMeshConverter.Convert(source,key,policy with{Order=(TriangleOrder)7}), "Unknown order");
        Reject(() => StaticMeshConverter.Convert(source,key,policy with{ExtraUv=(ExtraUvEncoding)9}), "Unknown encoding");
        Reject(() => StaticMeshConverter.Convert(source,key,policy with{MaterialSlot=(_,_)=>" "}), "Missing slot");
        Reject(() => StaticMeshConverter.Convert(source,"../a",policy), "Invalid key");
        Reject(() => StaticMeshConverter.Convert(new StaticMeshPackage("nan.upk",Fixture(nan:true)).Read(1),key,policy), "Nonfinite UV");
        GoldNavigationChecks.Run();
        BspLiquidChecks.Run();
        Console.WriteLine($"STATIC_MESH_CONVERSION_OK checks={checks} bases={bases} orders=2");
        return 0;
    }
}
