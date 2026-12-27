using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    sealed record Excerpt(string Caption, string Path, int First, int Count, string Contains, string? Sha256 = null);
    sealed record Implementation(string Result, Excerpt Rule, Excerpt Test);
    sealed record FollowUp(string Folder, Dictionary<string, string> Captions, string Kind = "receiver", string? Registration = null);
    sealed record Chapter(string Title, string Overview, string[] Findings, string Limit, Dictionary<string, string> Actions, Dictionary<string, string> Sources, Excerpt[]? Examples = null, FollowUp? Receiver = null, Implementation? Implementation = null, FollowUp[]? Extras = null);
    static string E(string? value) => WebUtility.HtmlEncode(value ?? "");
    static string H(ulong a) => "0x" + a.ToString("x");
    static string ShortName(string name) => name.Split("exec").Last();
    static string RelativeLink(string from, string to) => string.Join("/", Path.GetRelativePath(from, to).Split('/', '\\').Select(Uri.EscapeDataString));
    static string LinkTo(string root, string path, string label)
    {
        if (!File.Exists(path)) throw new FileNotFoundException(path);
        return $"<a href=\"{E(RelativeLink(root, path))}\">{E(label)}</a>";
    }
    static string SelectLines(IEnumerable<string> lines, Excerpt sample)
    {
        if (sample.First < 1 || sample.Count is < 1 or > 80 || string.IsNullOrWhiteSpace(sample.Contains))
            throw new InvalidDataException("Invalid excerpt bounds.");
        var selected = lines.Skip(sample.First - 1).Take(sample.Count).ToArray();
        if (selected.Length != sample.Count || !selected.Any(x => x.Contains(sample.Contains, StringComparison.Ordinal)))
            throw new InvalidDataException("Missing excerpt anchor: " + sample.Caption);
        int indent = selected.Where(x => x.Length > 0).Select(x => x.Length - x.TrimStart(' ').Length).DefaultIfEmpty().Min();
        return string.Join("\n", selected.Select(x => x.Length >= indent ? x[indent..] : x));
    }
    static string SelectSource(Excerpt sample, byte[] source)
    {
        string digest = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(source));
        if (!sample.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ||
            !digest.Equals(sample.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Unverified C# excerpt: " + sample.Caption);
        string text = new UTF8Encoding(false, true).GetString(source).TrimStart('\uFEFF');
        return SelectLines(text.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n'), sample);
    }
    static string ExcerptBlock(string root, Excerpt sample, bool csharp = false)
    {
        var path = Under(root, sample.Path);
        string data = csharp ? SelectSource(sample, File.ReadAllBytes(path)) : SelectLines(File.ReadLines(path), sample);
        string link = LinkTo(root, path, $"Abrir leitura completa · linhas {sample.First} a {sample.First + sample.Count - 1}");
        return $"<details class=\"action\"><summary>{E(sample.Caption)}</summary><div class=\"inside\"><pre tabindex=\"0\">{E(data)}</pre><p>{link}</p></div></details>";
    }
    static void BrowseTests(Action<bool> check)
    {
        ExtraTests(check);
        string[] lines = ["x", "      First", "        Next", "x"];
        var e = new Excerpt("Title", "test", 2, 2, "Next");
        check(SelectLines(lines, e) == "First\n  Next");
        byte[] source = Encoding.UTF8.GetBytes("\uFEFFx\r\n      First\r\n        Next\r\n");
        string digest = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(source));
        var rule = e with { Path = "Menu.cs", Sha256 = digest };
        check(SelectSource(rule, source) == "First\n  Next");
        foreach (var wrong in new[] { rule with { Path = "Menu.c" }, rule with { Sha256 = null },
            rule with { Sha256 = new string('a', 64) }, rule with { Count = 3 }, rule with { Contains = "other" } })
        {
            try { SelectSource(wrong, source); check(false); } catch (InvalidDataException) { check(true); }
        }
        check(E("<script>&") == "&lt;script&gt;&amp;");
        foreach (var wrong in new[] { e with { First = 0 }, e with { Count = 0 }, e with { Count = 5 }, e with { Contains = "absent" } })
        {
            try { SelectLines(lines, wrong); check(false); } catch (InvalidDataException) { check(true); }
        }
    }
    static string CodeBlock(string root, string dir, CodeStatus item, string title, Body body)
    {
        if (item.File == null || item.Entry != body.Start || item.Bytes != body.Size) throw new InvalidDataException(item.Label);
        string path = Under(dir, item.File);
        if (Hash(path) != item.Sha256) throw new InvalidDataException("Unverified code: " + path);
        string code = File.ReadAllText(path);
        int end = code.StartsWith("/* Private static analysis.", StringComparison.Ordinal) ? code.IndexOf("*/", StringComparison.Ordinal) : -1;
        var output = new StringBuilder();
        output.Append($"<h4>{E(title)}</h4><div class=\"meta\">{H(item.Entry)} · {item.Bytes} bytes · {LinkTo(root, path, "Abrir arquivo")}</div>");
        if (body.Instructions.Length == 1 && body.Instructions[0].Mnemonic == "RET")
            output.Append("<p>O destino apenas retorna. O efeito visível depende de qual implementação o jogo chama.</p>");
        if (item.Warnings.Length > 0)
            output.Append($"<details><summary>{item.Warnings.Length} {(item.Warnings.Length == 1 ? "observação" : "observações")} do Kuna</summary><pre>{E(JsonSerializer.Serialize(item.Warnings, Json))}</pre></details>");
        output.Append($"<pre tabindex=\"0\"><code>{E(code[(end < 0 ? 0 : end + 2)..].Trim())}</code></pre>");
        output.Append("<details><summary>Ver instruções e bytes</summary><pre tabindex=\"0\">");
        foreach (var op in body.Instructions) output.AppendLine(E($"{op.Address:x}  {op.Bytes,-26}  {op.Text}"));
        output.Append("</pre></details>");
        return output.ToString();
    }
    sealed record ExtraCode(string Registration, string Content, int Bodies, int Notes);
    static object ValidateDirect(FlowBatch data, Edge[] edges, Body[] primary, Findings f, byte[] bytes,
                                 ulong from, out string registration)
    {
        var parent = primary.Single(x => x.Start == from);
        VerifyBody(parent, f, bytes);
        var body = data.Bodies.Single();
        VerifyBody(body, f, bytes);
        registration = edges.Single(e => e.Target == parent.Start).Name;
        CheckDirectTarget(parent, body.Start);
        if (body.Name != $"menu_helper_{body.Start:x}" || primary.Any(p => body.Start < p.End && p.Start < body.End))
            throw new InvalidDataException("Unexpected direct helper.");
        return new { f.Sha256, parent = parent.Name, from, parent.ByteHash, to = body.Start,
                     helper = body.Name, helperHash = body.ByteHash };
    }
    static string ProofName(string kind) => kind switch
    {
        "receiver" => "dispatch.json", "direct" => "direct.json", "scene" => "scene.json",
        _ => throw new InvalidDataException("Unknown extra menu proof.")
    };
    static void ClaimRanges(Body[] items, List<Body> taken)
    {
        foreach (var b in items)
        {
            if (b.End <= b.Start || taken.Any(p => b.Start < p.End && p.Start < b.End))
                throw new InvalidDataException("Repeated or overlapping native routine.");
            taken.Add(b);
        }
    }
    static void CheckCaptions(Body[] bodies, Dictionary<string, string> captions)
    {
        if (bodies.Length == 0 || captions.Count != bodies.Length ||
            bodies.Any(b => !captions.TryGetValue(b.Start.ToString("x"), out string? title) || string.IsNullOrWhiteSpace(title)))
            throw new InvalidDataException("Each extra routine requires one caption.");
    }
    static void ExtraTests(Action<bool> check)
    {
        void Reject(Action action)
        {
            try { action(); check(false); } catch (InvalidDataException) { check(true); }
        }
        var b = new Body("sample", 32, 34, 2, "", [], [], []);
        CheckCaptions([b], new() { ["20"] = "First" });
        var used = new List<Body>();
        ClaimRanges([b, b with { Start = 34, End = 38 }], used);
        check(used.Count == 2 && ProofName("scene") == "scene.json" && ProofName("receiver") == "dispatch.json"
                && ProofName("direct") == "direct.json");
        Reject(() => ClaimRanges([b], used));
        Reject(() => ClaimRanges([b with { Start = 31, End = 33 }], used));
        Reject(() => ClaimRanges([b with { Start = 41, End = 41 }], used));
        Reject(() => CheckCaptions([b], new() { ["20"] = " " }));
        Reject(() => CheckCaptions([b], new() { ["21"] = "Other" }));
        Reject(() => CheckCaptions([b], new() { ["20"] = "Ok", ["21"] = "Extra" }));
        Reject(() => ProofName("other"));
    }
    static ExtraCode Extra(FollowUp follow, string material, string root, Findings f, byte[] bytes,
                           string provider, Body[] primary, Edge[] edges, List<Body> used)
    {
        string folder = Under(root, follow.Folder);
        string src = Under(folder, $"targets/{f.Id}/{ProofName(follow.Kind)}");
        string dir = Under(folder, $"impl-code/{f.Id}");
        var data = Load<FlowBatch>(Under(folder, $"targets/{f.Id}/bodies.json"));
        var output = Load<Status>(Under(dir, "index.json"));
        if (data.Game != f.Id || output.Game != f.Id || output.ImageSha256 != f.Sha256 || data.Sha256 != f.Sha256 ||
           data.ProviderHash != provider || output.KunaSha256 != provider || data.Unresolved.Count != 0 ||
           Hash(Under(dir, "kuna.json")) != output.LogSha256 || data.Bodies.Length != output.Routines.Length)
            throw new InvalidDataException("Invalid additional routines.");
        CheckCaptions(data.Bodies, follow.Captions);
        ClaimRanges(data.Bodies, used);
        var record = Load<JsonElement>(src);
        var section = new StringBuilder();
        string registration;
        object proof;
        switch (follow.Kind)
        {
            case "scene":
            {
                var q = record.GetProperty("query").Deserialize<SceneQuery>(Json)!;
                int i = 0;
                proof = SceneEvidence(q, material, f, bytes, provider, (_, _) => data.Bodies[i++]);
                if (i != data.Bodies.Length) throw new InvalidDataException("Unverified scene method.");
                registration = q.Registration;
                section.Append($"<h4>Como a cena comunica o fechamento</h4><p>{E(q.Client)} chama {E(q.BaseClient)}. A retirada da cena pode disparar {E(q.EventName)}. O retorno de CloseScene por si só não confirma a entrega da resposta.</p>");
                break;
            }
            case "direct":
            {
                var from = record.GetProperty("from").GetUInt64();
                proof = ValidateDirect(data, edges, primary, f, bytes, from, out registration);
                section.Append($"<h4>Próxima chamada</h4><p>A rotina em {H(from)} chama diretamente {H(data.Bodies.Single().Start)}.</p>");
                break;
            }
            default:
            {
                var query = record.GetProperty("query").Deserialize<DispatchQuery>(Json)!;
                var info = ResolveDispatch(query, material, f, bytes, provider);
                proof = DispatchEvidence(query, f, bytes, provider, info, data.Bodies);
                registration = query.Registration;
                section.Append($"<h4>Como o menu responde em {E(query.Receiver)}</h4>");
                section.Append($"<p>{E(string.Join(" → ", info.Path.Select(x => x.Name)))}</p>");
                section.Append($"<p>A chamada em {H(info.CallSite.Address)} usa a posição {H((ulong)info.Slot)} da tabela. Na classe {E(query.Receiver)}, o destino é {H(info.Target)}. Na classe que declarou a função, o destino é {H(info.Method.Target)}.</p>");
                break;
            }
        }
        if (JsonSerializer.Serialize(proof, Json) != File.ReadAllText(src) ||
            follow.Registration != null && registration != follow.Registration)
            throw new InvalidDataException("Changed receiver, event or direct call proof.");
        section.Append($"<p>{LinkTo(root, src, "Conferir a cadeia de chamadas")}</p>");
        foreach (var body in data.Bodies)
        {
            string label = follow.Captions[body.Start.ToString("x")];
            section.Append("<details class=\"extra\"><summary>" + E(label) + "</summary>");
            section.Append(CodeBlock(root, dir, output.Routines.Single(x => x.Entry == body.Start), "Código da rotina", body));
            section.Append("</details>");
        }
        return new(registration, section.ToString(), data.Bodies.Length, output.Routines.Sum(s => s.Warnings.Length));
    }
    static int Browse(string material, string guidePath, string file)
    {
        var guide = Load<Dictionary<string, Chapter>>(guidePath);
        var menu = Load<Dictionary<string, string[]>>(Under(material, "plan.json"));
        var routes = Load<Dictionary<string, Route>>(Under(material, "links.json"));
        if (!Path.IsPathFullyQualified(file) || guide.Count == 0 || !menu.Keys.Order().SequenceEqual(guide.Keys.Order()))
            throw new InvalidDataException("Mismatched guide.");
        var root = Path.GetDirectoryName(file)!;
        var page = new StringBuilder();
        var nav = new StringBuilder();
        int n = 0, entries = 0, links = 0, totalBodies = 0, totalNotes = 0;
        foreach (var (id, chapter) in guide)
        {
            var f = Verified(Under(material, "catalog"), id);
            var bytes = File.ReadAllBytes(f.Path);
            var regs = Load<Batch>(Under(material, $"registrations/{id}/batch.json"));
            var flow = Load<FlowBatch>(Under(material, $"wrappers/{id}.json"));
            var native = Load<FlowBatch>(Under(material, $"targets/{id}/bodies.json"));
            var edges = Load<Edge[]>(Under(material, $"targets/{id}/edges.json"));
            var layer = Under(material, $"entry-code/{id}");
            var dst = Under(material, $"impl-code/{id}");
            var first = Load<Status>(Under(layer, "index.json"));
            var last = Load<Status>(Under(dst, "index.json"));
            if (new[] { regs.Sha256, flow.Sha256, native.Sha256, first.ImageSha256, last.ImageSha256, routes[id].Sha256 }.Any(h => h != f.Sha256)
                || new[] { regs.ProviderHash, flow.ProviderHash, native.ProviderHash, last.KunaSha256 }.Any(h => h != first.KunaSha256)
                || first.LogSha256 != Hash(Under(layer, "kuna.json")) || last.LogSha256 != Hash(Under(dst, "kuna.json"))
                || !regs.Targets.Select(x => x.Name).SequenceEqual(menu[id]) || !menu[id].Order().SequenceEqual(chapter.Actions.Keys.Order())
                || flow.Unresolved.Count != 0 || native.Unresolved.Count != 0 || regs.Game != id || first.Game != id || last.Game != id
                || flow.Bodies.Length != menu[id].Length || flow.Bodies.Length != first.Routines.Length || edges.Length != routes[id].Links.Count
                || !native.Bodies.Select(b => b.Start).Order().SequenceEqual(edges.Select(e => e.Target).Distinct().Order()) || native.Bodies.Length != last.Routines.Length)
                throw new InvalidDataException("Incomplete or inconsistent evidence: " + id);
            foreach (var body in flow.Bodies.Concat(native.Bodies)) VerifyBody(body, f, bytes);
            var used = native.Bodies.ToList();
            var followUps = new List<FollowUp>();
            if (chapter.Receiver != null) followUps.Add(chapter.Receiver);
            followUps.AddRange(chapter.Extras ?? []);
            var details = followUps.Select(follow => Extra(follow, material, root, f, bytes,
                first.KunaSha256, native.Bodies, edges, used)).ToArray();
            foreach (var item in details)
            {
                if (!chapter.Actions.ContainsKey(item.Registration) || !edges.Any(x => x.Name == item.Registration))
                    throw new InvalidDataException("Unlisted secondary registration.");
                totalBodies += item.Bodies;
                totalNotes += item.Notes;
            }
            n++; entries += flow.Bodies.Length; links += edges.Length; totalBodies += native.Bodies.Length;
            totalNotes += first.Routines.Concat(last.Routines).Sum(s => s.Warnings.Length);
            nav.Append($"<a href=\"#{id}\">{E(chapter.Title)}</a>");
            page.Append($"<section id=\"{id}\"><a class=\"top\" href=\"#inicio\">Voltar à lista</a><h2>{E(chapter.Title)}</h2><p class=\"lead\">{E(chapter.Overview)}</p>");
            if (chapter.Implementation is { } port)
            {
                if (string.IsNullOrWhiteSpace(port.Result) || port.Rule.Path == port.Test.Path)
                    throw new InvalidDataException("Missing independent C# test: " + id);
                page.Append($"<div class=\"rules\"><h3>Na Helengine</h3><p>{E(port.Result)}</p>");
                page.Append(ExcerptBlock(root, port.Rule, true));
                page.Append(ExcerptBlock(root, port.Test, true));
                page.Append("</div><h3>O que o original faz</h3>");
            }
            page.Append("<ol>");
            foreach (var item in chapter.Findings) page.Append($"<li>{E(item)}</li>");
            page.Append($"</ol><p class=\"limit\">{E(chapter.Limit)}</p>");
            if (chapter.Examples is { Length: > 0 })
            {
                page.Append("<h3>Trechos do menu</h3>");
                foreach (var sample in chapter.Examples) page.Append(ExcerptBlock(root, sample));
            }
            page.Append("<h3>Código nativo por ação</h3>");
            foreach (var (name, caption) in chapter.Actions)
            {
                var t = Registration(f, name);
                if (t != regs.Targets.Single(t => t.Name == name)) throw new InvalidDataException("Registration changed.");
                var b = flow.Bodies.Single(x => x.Name == name);
                var edge = edges.SingleOrDefault(x => x.Name == name);
                page.Append($"<details class=\"action\" id=\"{id}-{t.Entry:x}\"><summary>{E(caption)}</summary><div class=\"inside\"><p class=\"symbol\">{E(name)}</p>");
                var installed = f.Initialized?.SingleOrDefault(r => r.Pair.Name == name);
                if (installed != null)
                    page.Append($"<p>A inicialização em {H(installed.Routine)} instala a rotina em {H(t.Entry)}. A tabela no arquivo começa sem esse ponteiro.</p>");
                if (edge != null)
                {
                    var fresh = Link(f, bytes, b, routes[id]);
                    if (JsonSerializer.Serialize(edge) != JsonSerializer.Serialize(fresh)) throw new InvalidDataException("Edge changed: " + name);
                    string relation = edge.Slot != null ? $"Tabela {H(edge.Table!.Value)} + 0x{edge.Slot:x}" : "Chamada direta";
                    page.Append($"<p>Entrada {H(t.Entry)} → {relation} → {H(edge.Target)}</p>");
                    if (edges.Count(e => e.Target == edge.Target) > 1)
                        page.Append("<p>Mais de uma ação chega a este endereço. O pseudocódigo conserva o primeiro rótulo atribuído.</p>");
                    bool hasReceiver = details.Any(x => x.Registration == name);
                    foreach (var detail in details.Where(x => x.Registration == name)) page.Append(detail.Content);
                    page.Append(CodeBlock(root, dst, last.Routines.Single(r => r.Entry == edge.Target), hasReceiver && edge.Slot != null ? "Destino na classe base" : "Destino nativo", native.Bodies.Single(x => x.Start == edge.Target)));
                }
                else
                {
                    page.Append("<p>A leitura cobriu a rotina até o retorno. Há várias chamadas internas e nenhuma foi marcada como destino único.</p>");
                    if (b.Calls.Length > 0)
                        page.Append($"<p class=\"meta\">Chamadas diretas verificadas · {E(string.Join(" · ", b.Calls.Distinct().Select(H)))}</p>");
                }
                page.Append(CodeBlock(root, layer, first.Routines.Single(r => r.Entry == t.Entry), "Entrada registrada", b));
                page.Append("</div></details>");
            }
            page.Append("<details class=\"sources\"><summary>Fontes, versão e limites</summary>");
            page.Append($"<p>{E(f.Machine)} · {flow.Bodies.Length} entradas · {used.Count} rotinas nativas distintas</p><p>SHA-256 do executável</p><code>{f.Sha256}</code>");
            page.Append($"<p>SHA-256 do Kuna</p><code>{first.KunaSha256}</code><ul>");
            page.Append("<li>" + LinkTo(root, Under(material, $"targets/{id}/edges.json"), "Vínculos e instruções") + "</li>");
            foreach (var (label, path) in chapter.Sources)
                page.Append("<li>" + LinkTo(root, Under(root, path), label) + "</li>");
            page.Append("</ul></details><p><a class=\"top\" href=\"#inicio\">Voltar à lista de jogos</a></p></section>");
        }
        string html = Page.Replace("@@NAV@@", nav.ToString()).Replace("@@STATS@@", $"{n} jogos · {entries} entradas · {totalBodies} rotinas nativas distintas")
            .Replace("@@CONTENT@@", page.ToString());
        if (guide.Values.All(x => x.Implementation != null))
            html = html.Replace("@@READ@@", "Escolha um jogo. Abra a regra em C# e o teste. Abaixo, confira de onde veio cada decisão.");
        else
            html = html.Replace("@@READ@@", "Escolha um jogo e abra uma ação. Você pode ler o pseudocódigo e conferir as instruções originais.");
        using var writer = new StreamWriter(new FileStream(file, FileMode.CreateNew, FileAccess.Write), new UTF8Encoding(false));
        writer.Write(html);
        Console.WriteLine($"BROWSE_OK games={n} registrations={entries} links={links} native={totalBodies} notes={totalNotes}");
        return 0;
    }
    const string Page = """
<!doctype html>
<html lang="pt-BR">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="default-src 'none';style-src 'unsafe-inline';base-uri 'none';form-action 'none'">
<title>Menus · Código e evidências</title>
<style>
:root{color-scheme:dark;--bg:#10151a;--ink:#f4f2eb;--meta:#bdc8d3;--link:#93e4ce;--rule:#49535f;--note:#ffd891}
*{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--ink);font:clamp(1.2rem,1.2vw + .7rem,1.5rem)/1.62 'Segoe UI',Arial,sans-serif;letter-spacing:.01em}
main{max-width:52em;margin:auto;padding:0 clamp(1rem,4vw,4rem) 6rem}
h1,h2,h3,h4{line-height:1.18;text-wrap:balance}h1{font-size:clamp(2rem,5vw,4rem);margin:.35em 0}h2{font-size:1.9em;margin:.45em 0}h3{margin-top:1.75em}h4{margin-bottom:.4em}
p,li{max-width:64ch}li{margin:.6em 0;padding-left:.3em}li::marker{color:var(--link);font-weight:700}
header{padding:2em 0 1.5em}.tag,.top,.meta{color:var(--meta);font-size:.9em}
a{color:var(--link);text-decoration-thickness:.09em;text-underline-offset:.21em;overflow-wrap:anywhere}
a:hover,summary:hover{color:white}a:focus-visible,summary:focus-visible,pre:focus-visible{outline:4px solid var(--note);outline-offset:5px}
nav{display:grid;gap:.25em 1.3em;grid-template-columns:repeat(auto-fit,minmax(min(17em,100%),1fr));margin-top:1.3em}
nav a{border-bottom:1px solid var(--rule);padding:.55em 0;text-decoration:none;font-weight:600}
section{border-top:2px solid var(--rule);margin:1.3em 0;padding:1.6em 0;scroll-margin:1rem}
.lead{color:var(--link);font-size:1.11em}.limit{color:var(--note);border-left:4px solid currentColor;padding-left:1em}
.rules{padding:.8em 1em;margin:1.3em 0;background:#15272b;border-left:4px solid var(--link)}.rules h3{margin:0}.rules .action{border-color:#4a6b69}
summary{cursor:pointer;padding:.65em .2em;color:var(--link);font-weight:600}summary::marker{color:var(--meta)}
.action{border-top:1px solid var(--rule)}.action>summary{color:var(--ink)}.action[open]>summary{color:var(--link)}
.inside{padding:0 0 1em .7em;border-left:2px solid var(--rule)}.sources{margin-top:.8em}
code,pre,.symbol{font: .88em/1.62 Consolas,'Cascadia Mono',monospace;overflow-wrap:anywhere}.symbol{color:var(--meta)}
pre{font-size:max(1rem,.84em);white-space:pre-wrap;background:#090e12;padding:1em;color:#e2edf7;tab-size:4}
pre code{font:inherit}@media(max-width:600px){ol{padding-left:1.3em}.inside{padding-left:.4em}pre{padding:.5em}}
</style>
</head>
<body><main id="inicio"><header><div class="tag">Demake Harness · Consulta privada</div>
<h1>Como os menus respondem</h1><p class="lead">@@STATS@@</p>
<p>@@READ@@</p>
<nav aria-label="Jogos">@@NAV@@</nav>
<details><summary>Como ler o código</summary>
<p>O Kuna gerou pseudocódigo a partir dos executáveis locais. Tipos, parâmetros e nomes inferidos podem divergir do C++ original. Os rótulos com o prefixo <code>impl_</code> identificam destinos que rastreamos.</p>
<p>Uma entrada registrada faz a ponte entre a interface e o código nativo. Uma chamada virtual aponta para a implementação da classe estudada. Uma subclasse pode usar outra versão durante o jogo.</p>
<p>A leitura foi estática. Os endereços usam a base preferencial da imagem. Os avisos do decompilador e os bytes conferidos aparecem dentro de cada ação. Os scripts vêm dos pacotes locais. Os trechos em C# mostram a implementação escrita para a Helengine e seus testes. Os números de função e deslocamentos valem para a edição examinada.</p>
</details></header>@@CONTENT@@</main></body></html>
""";
}
