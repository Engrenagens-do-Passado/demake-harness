using System.Net;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    static void DecompReview(TextWriter html, DecompTool left, DecompTool right, DecompPair[] pairs)
    {
        static string H(string? value) => WebUtility.HtmlEncode(value ?? "—");
        static string Tool(DecompTool t) => $"{H(t.Tool)} {H(t.Version)}";
        static string Cell(DecompListing? row) => row == null ? "Missing" :
            $"{H(row.Source.Status)} · {row.Source.InstructionCount} instructions · {row.ListedBytes}/{row.Source.Size} bytes";
        static string Format(DecompInstruction? i) => i == null ? "—" : $"{i.Bytes}  {H(i.Text)}";
        html.Write("""
            <!doctype html><html lang="en"><head><meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'">
            <title>Static decompiler review</title>
            <style>
            body{font:16px/1.45 system-ui;color:#162336;background:#f5f7f8;margin:2vw}
            section,article,table{background:white}section{border-top:3px solid #19606e;margin:2em 0;padding:1em}
            h1,h2{margin:0}a{color:#15558a}table{width:100%;border-collapse:collapse}
            th,td{text-align:left;padding:.5em;border-bottom:1px solid #dde4e8}
            .pair{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:1em}
            pre{font:14px/1.45 Consolas,monospace;background:#142335;color:#f0f6fa;overflow:auto;max-height:70vh;padding:1em}
            .wide{overflow-x:auto}strong{color:#933515}summary{cursor:pointer;margin:1em 0}
            @media(max-width:850px){.pair{display:block}}
            </style></head><body><h1 id="top">Static decompiler review</h1>
            <p>Each pair uses the same ELF hash and virtual address. Coverage counts decoded bytes in the selected range.
            A common instruction can still lack a useful translation. Source and gameplay equivalence are untested.</p>
            """);
        html.Write($"<div class=wide><table><thead><tr><th>Function</th><th>{Tool(left)}</th><th>{Tool(right)}</th><th>Comparison</th></tr></thead><tbody>");
        for (int n = 0; n < pairs.Length; n++)
        {
            var p = pairs[n];
            html.Write($"<tr><td><a href=\"#f{n}\">{H(p.Name)}</a></td><td>{Cell(p.Left)}</td><td>{Cell(p.Right)}</td><td>{H(p.State)}</td></tr>");
        }
        html.Write("</tbody></table></div>");
        void Listing(DecompTool tool, DecompListing? listing)
        {
            html.Write($"<article><h3>{Tool(tool)}</h3><p>{Cell(listing)}</p>");
            if (listing != null)
            {
                var r = listing.Source;
                if (r.RenderedExact != null) html.Write($"<p>Provider reported {r.RenderedExact} exact renderings.</p>");
                if (r.UnmodeledInstructions != null) html.Write($"<strong>{r.UnmodeledInstructions} unmodeled instructions</strong>");
                foreach (var warning in r.Warnings ?? []) html.Write($"<p><strong>{H(warning)}</strong></p>");
                html.Write($"<pre>{H(listing.Pseudocode)}</pre>");
            }
            html.Write("</article>");
        }
        for (int n = 0; n < pairs.Length; n++)
        {
            var p = pairs[n];
            html.Write($"<section id=\"f{n}\"><a href=\"#top\">All functions</a><h2>{H(p.Name)}</h2>");
            html.Write($"<p><code>{H(p.Architecture)} · {H(p.Address)}</code> · {H(p.State)}</p>");
            html.Write($"<p>{p.SameEncoding} identical encodings · {p.LoadedDifferences} ELF relocation differences · " +
                $"{p.MnemonicChanges} mnemonic changes · {p.CommonTargets} common direct targets · " +
                $"{p.LoadedTargetChanges} relocated targets · {p.Conflicts} conflicts</p>");
            if (p.Review.Length > 0)
            {
                html.Write($"<details><summary>Review {p.Review.Length} assembly differences</summary><div class=wide><table>" +
                    $"<tr><th>VA</th><th>Reason</th><th>{Tool(left)}</th><th>{Tool(right)}</th></tr>");
                foreach (var item in p.Review)
                    html.Write($"<tr><td>{H(item.Address)}</td><td>{H(item.Reason)}</td><td><code>{Format(item.Left)}</code></td>" +
                        $"<td><code>{Format(item.Right)}</code></td></tr>");
                html.Write("</table></div></details>");
            }
            html.Write("<div class=pair>");
            Listing(left, p.Left);
            Listing(right, p.Right);
            html.Write("</div></section>");
        }
        html.Write("</body></html>");
    }
}
