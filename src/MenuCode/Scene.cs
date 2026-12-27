using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    // A single observed UE3 x86 scene-event path. All addresses come from a private
    // query. A verified table entry is a static candidate, never a live receiver.
    sealed record SceneQuery(string Game, string Sha256, string Registration, string Client, string BaseClient,
        string BaseCall, string Scene, Dictionary<string, Owner> Owners, string StackSite, string SceneSite,
        string EventName, string EventInit, string TestSite, string NotifySite);
    sealed record SceneName(string Name, ulong Init, ulong Literal, ulong Builder, uint Storage, string Sha256);
    sealed record SceneNotice(ulong Test, uint Member, ulong Site, uint Slot, ulong Transfer);

    static uint Word32(ReadOnlySpan<byte> x, int i) => BinaryPrimitives.ReadUInt32LittleEndian(x[i..]);

    // A push of the exact name, a constructor, and two stores of its return
    // value to adjacent words. Reject other scheduling and unrelated strings.
    static SceneName ReadSceneName(Findings f, byte[] bytes, string name, ulong site)
    {
        if (f.PointerSize != 4 || !Regex.IsMatch(name, @"\AOn[A-Za-z0-9_]{3,80}\z"))
            throw new InvalidDataException("Expected an x86 menu event.");
        var span = bytes.AsSpan(Offset(f, site, 56, true), 56);
        bool eq(int pos, string hex) => bytes.AsSpan(Offset(f, site + (uint)pos, hex.Length / 2, true), hex.Length / 2)
            .SequenceEqual(Convert.FromHexString(hex));
        if (!eq(0,"68") || !eq(5,"8d8c24") || !eq(12,"8915") || !eq(18,"e8") ||
            !eq(23,"8b08890d") || !eq(31,"8b50046a016a0168") || !eq(43,"8d8c24") || !eq(50,"8915"))
            throw new InvalidDataException("Unexpected event name initialization.");
        uint data = Word32(span, 27), literal = Word32(span, 1);
        if ((data & 3) != 0 || data == 0 || Word32(span, 52) != checked(data + 4) ||
            !f.Names.Any(n => n.Name == name && f.ImageBase + n.Rva == literal) ||
            ReadLabel(f, bytes, literal, 96) != name)
            throw new InvalidDataException("Unpaired event name or storage.");
        var builder = RefOperand(f, bytes, site + 18, "call");
        Offset(f, builder, 1, true);
        return new(name, site, literal, builder, data, Convert.ToHexStringLower(SHA256.HashData(span)));
    }

    // Consume only complete adjacent reachable instructions. The body and
    // instruction bytes are tied to the binary by VerifyBody before this call.
    static byte[] SequenceAt(Body body, ulong site, int size)
    {
        var result = new byte[size];
        int pos = Array.FindIndex(body.Instructions, x => x.Address == site);
        int used = 0;
        while (used < size)
        {
            if (pos < 0 || pos >= body.Instructions.Length) throw new InvalidDataException("Missing scene instruction.");
            var op = body.Instructions[pos++];
            if (op.Address != site + (uint)used || op.Size <= 0 || op.Size > size - used || op.Bytes.Length != 2 * op.Size)
                throw new InvalidDataException("Broken scene instruction boundary.");
            Convert.FromHexString(op.Bytes).CopyTo(result, used);
            used += op.Size;
        }
        return result;
    }

    static uint SceneVirtualSlot(Body body, ulong site, bool passScene)
    {
        var x = SequenceAt(body, site, passScene ? 13 : 12);
        int start = passScene ? 5 : 4;
        if (!x.AsSpan(0, start).SequenceEqual(Convert.FromHexString(passScene ? "8b16508b82" : "8b178b82")) ||
            !x.AsSpan(start + 4).SequenceEqual(Convert.FromHexString(passScene ? "8bceffd0" : "8bcfffd0")))
            throw new InvalidDataException("Unexpected scene dispatch sequence.");
        uint slot = Word32(x, start);
        if (slot is < 4 or > 0x4000 || (slot & 3) != 0) throw new InvalidDataException("Bad scene slot.");
        return slot;
    }

    static SceneNotice ReadSceneNotice(Body body, ulong test, ulong site, uint name)
    {
        var guard = SequenceAt(body, test, 25);
        var x = SequenceAt(body, site, 37);
        uint member = Word32(guard, 9), slot = Word32(x, 10);
        if (site != checked(test + 45) || !guard.AsSpan(0, 2).SequenceEqual(Convert.FromHexString("83be")) ||
            !guard.AsSpan(6, 3).SequenceEqual(Convert.FromHexString("008dbe")) ||
            !guard.AsSpan(13).SequenceEqual(Convert.FromHexString("7506837f0800743d8b0f85c9")) ||
            member is < 4 or > 0x10000 || member % 4 != 0 || Word32(guard, 2) != member + 4 ||
            !x.AsSpan(0, 2).SequenceEqual(Convert.FromHexString("8b0d")) || Word32(x, 2) != checked(name + 4) ||
            !x.AsSpan(6, 4).SequenceEqual(Convert.FromHexString("8b168b92")) || slot is < 4 or > 0x4000 || slot % 4 != 0 ||
            !x.AsSpan(14, 8).SequenceEqual(Convert.FromHexString("6a008d44241050a1")) || Word32(x, 22) != name ||
            !x.AsSpan(26).SequenceEqual(Convert.FromHexString("5751508bce89742420ffd2")))
            throw new InvalidDataException("Event operands or checks changed.");
        var gate = SequenceAt(body, test + 25, 20);
        if (!gate.AsSpan().SequenceEqual(Convert.FromHexString("743c8b118b4244ffd0f7d81bc083c00185c07425")))
            throw new InvalidDataException("Delegate guard changed.");
        return new(test, member, site, slot, site + 35);
    }

    // Re-run the exact same checks when rendering an archived trace. The provider
    // either measures each requested body or returns its previously measured copy.
    static object SceneEvidence(SceneQuery q, string material, Findings f, byte[] bytes, string provider,
                                Func<ulong, string, Body> get)
    {
        var route = Load<Dictionary<string, Route>>(Under(material, "links.json"))[f.Id];
        var wrappers = Load<FlowBatch>(Under(material, $"wrappers/{f.Id}.json"));
        if (f.PointerSize != 4 || q.Game != f.Id || q.Sha256 != f.Sha256 || route.Sha256 != f.Sha256 ||
            wrappers.Game != f.Id || wrappers.ProviderHash != provider || wrappers.Sha256 != f.Sha256 || wrappers.Unresolved.Count != 0 ||
            q.Owners.Count != 2 || q.Client == q.BaseClient || !q.Registration.EndsWith("execCloseScene", StringComparison.Ordinal))
            throw new InvalidDataException("Incompatible scene analysis.");
        var edge = Link(f, bytes, wrappers.Bodies.Single(b => b.Name == q.Registration), route);
        if (edge.Slot is not int offset) throw new InvalidDataException("Expected a virtual scene entry.");
        ulong Table(string name, Owner meta)
        {
            if (!Regex.IsMatch(name, @"\AU[A-Za-z0-9_]{3,80}\z") ||
                !f.Registrations().Any(r => r.Name.StartsWith("int" + name + "exec", StringComparison.Ordinal) ||
                                          r.Name.StartsWith(name + "exec", StringComparison.Ordinal)))
                throw new InvalidDataException("Scene class missing from the menu catalog.");
            return OwnerTable(f, bytes, name, meta);
        }
        var client = q.Owners[q.Client];
        var parent = q.Owners[q.BaseClient];
        var table = Table(q.Client, client);
        var baseTable = Table(q.BaseClient, parent);
        var sceneTable = Table(q.Scene, route.Owners[q.Scene]);
        ulong init = Va(q.BaseCall);
        if (init < Va(client.Constructor) || checked(init + 5) > Va(client.TableStore) ||
            RefOperand(f, bytes, init, "call") != Va(parent.Constructor))
            throw new InvalidDataException("Missing base client initialization.");

        var visited = new List<Body>();
        Body Read(ulong vtable, uint slot, string label)
        {
            ulong at = Pointer(f, bytes, checked(vtable + slot));
            Offset(f, at, 1, true);
            if (at == edge.Target || at == edge.Wrapper || visited.Any(b => b.Start <= at && at < b.End))
                throw new InvalidDataException("Repeated or overlapping scene method.");
            string name = $"scene_{label}_{at:x}";
            var body = get(at, name);
            if (body.Start != at || body.Name != name || visited.Any(b => b.Start < body.End && at < b.End))
                throw new InvalidDataException("Unexpected scene body.");
            VerifyBody(body, f, bytes);
            visited.Add(body);
            return body;
        }

        var close = Read(table, (uint)offset, "override");
        var baseClose = Read(baseTable, (uint)offset, "parent");
        CheckDirectTarget(close, baseClose.Start);
        uint stackSlot = SceneVirtualSlot(baseClose, Va(q.StackSite), true);
        if (Pointer(f, bytes, checked(baseTable + stackSlot)) != Pointer(f, bytes, checked(table + stackSlot)))
            throw new InvalidDataException("Clients have different stack behavior.");
        var stack = Read(table, stackSlot, "stack");
        uint sceneSlot = SceneVirtualSlot(stack, Va(q.SceneSite), false);
        var scene = Read(sceneTable, sceneSlot, "notification");
        var evt = ReadSceneName(f, bytes, q.EventName, Va(q.EventInit));
        var notice = ReadSceneNotice(scene, Va(q.TestSite), Va(q.NotifySite), evt.Storage);
        var dispatch = Read(sceneTable, notice.Slot, "delegate");
        return new
        {
            query = q, f.Sha256, provider, edge, table, baseTable, sceneTable, init, stackSlot, sceneSlot,
            eventName = evt, notice, dispatch = dispatch.Start,
            methods = visited.Select(b => new { b.Name, b.Start, b.Size, b.ByteHash }).ToArray(),
            scope = "Static x86 client and scene tables. Event dispatch is conditional. Neither the live scene nor callback arrival is observed."
        };
    }

    static int Scene(string kuna, string material, string query, string destination)
    {
        string provider = RequireKuna(kuna);
        var q = Load<SceneQuery>(query);
        var f = Verified(Under(material, "catalog"), q.Game);
        var bytes = File.ReadAllBytes(f.Path);
        NewFolder(destination);
        string root = Under(destination, f.Id);
        NewFolder(root);
        var bodies = new List<Body>();
        var result = SceneEvidence(q, material, f, bytes, provider, (at, label) =>
        {
            var full = MeasureTarget(kuna, root, f, bytes, at, label);
            bodies.Add(full);
            return full;
        });
        if (Hash(f.Path) != f.Sha256 || Hash(kuna) != provider) throw new InvalidDataException("Changed input.");
        Save(Under(root, "scene.json"), result);
        Save(Under(root, "bodies.json"), new FlowBatch(f.Id, f.Sha256, provider, bodies.ToArray(), new()));
        Console.WriteLine($"SCENE_OK {f.Id} event={q.EventName} bodies={bodies.Count} runtime=false");
        return 0;
    }
}
