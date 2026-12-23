using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Renderers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace ReplyCopy {
    internal static class MarkdownBody {
        // Keep the portable executable self-contained. Only resolve the bundled dependencies.
        static MarkdownBody() {
            AppDomain.CurrentDomain.AssemblyResolve+=delegate(object sender,ResolveEventArgs e) {
                string name=new AssemblyName(e.Name).Name;
                switch (name) {
                    case "Markdig": case "System.Memory": case "System.Buffers":
                    case "System.Numerics.Vectors": case "System.Runtime.CompilerServices.Unsafe": break;
                    default: return null;
                }
                return Assembly.Load(Resources.Read(name+".dll"));
            };
        }
        static readonly Regex Syntax=new Regex(@"(?m)^[ ]{0,3}(?:#{1,6}[ \t]|[-*+>][ \t]|\d{1,9}\.[ \t]|\x60{3}|~{3}|\|)|\*\*|__|\x60|\]\(|~~",RegexOptions.CultureInvariant);
        internal static bool LooksLikeMarkdown(string s) {
            return s.Length<=Gemini.MaxLength && Syntax.IsMatch(s);
        }
        // Keep Markdig types out of the initializer so the resolver is ready before JIT binding.
        static class Renderer {
            // Raw HTML stays disabled. Only allow a literal, attribute-free line
            // break in rendered table cells, outside inline code and math.
            static readonly Regex CellTags=new Regex(@"</?(?:td|th|code|pre)\b[^>]*>|&lt;br[ \t]*/?&gt;|\$+",
                RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            static string TableBreaks(string html) {
                if(html.IndexOf("<table>",StringComparison.Ordinal)<0 || html.IndexOf("&lt;br",StringComparison.OrdinalIgnoreCase)<0) return html;
                bool cell=false,code=false;
                int math=0;
                return CellTags.Replace(html,m=>{
                    string part=m.Value;
                    if(part[0]=='<') {
                        bool open=part[1]!='/';
                        int at=open?1:2;
                        if(part[at]=='t') {cell=open;math=0;}
                        else code=open;
                    } else if(cell && !code) {
                        if(part[0]=='$') {
                            if(math==0) math=part.Length;
                            else if(math==part.Length) math=0;
                        } else if(math==0) return "<br />";
                    }
                    return part;
                });
            }
            static readonly MarkdownPipeline Pipeline=new MarkdownPipelineBuilder { MaximumNestingDepth=48 }
                .DisableHtml().UsePipeTables(new Markdig.Extensions.Tables.PipeTableOptions { UseGfmRules=true })
                .UseEmphasisExtras(Markdig.Extensions.EmphasisExtras.EmphasisExtraOptions.Strikethrough)
                .UseSoftlineBreakAsHardlineBreak().Build();
            static string SafeLink(string url) {
                Uri uri;
                if (url!=null && url.Length<=4096 && Uri.TryCreate(url,UriKind.Absolute,out uri) &&
                    (uri.Scheme=="https" || uri.Scheme=="http") && uri.UserInfo.Length==0) return uri.AbsoluteUri;
                return "#";
            }
            internal static string Render(string body) {
                var document=Markdown.Parse(body,Pipeline);
                // Pasting must not cause embedded images to be fetched. Render their alt text as links.
                foreach (var link in ((MarkdownObject)document).Descendants<LinkInline>()) link.IsImage=false;
                using (var writer=new StringWriter(CultureInfo.InvariantCulture)) {
                    var html=new HtmlRenderer(writer);
                    Pipeline.Setup(html);
                    html.LinkRewriter=SafeLink;
                    html.Render(document);
                    return TableBreaks(writer.ToString());
                }
            }
        }
        internal static byte[] Format(string body) {
            if (body.Length>Gemini.MaxLength) return null;
            int rows;
            string fragment=Renderer.Render(ObsidianMarkdown.Repair(body,out rows));
            if (String.IsNullOrWhiteSpace(fragment) || fragment.Length>2000000) return null;
            const string header="Version:1.0\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
            const string before="<html><head><meta charset=\"utf-8\"></head><body><!--StartFragment-->";
            const string after="<!--EndFragment--></body></html>";
            // Windows CF_HTML uses UTF-8 byte offsets from the very first byte of the header.
            var culture=CultureInfo.InvariantCulture;
            int start=String.Format(culture,header,0,0,0,0).Length;
            int begin=start+before.Length;
            int end=begin+Encoding.UTF8.GetByteCount(fragment);
            string info=String.Format(culture,header,start,end+after.Length,begin,end);
            return Encoding.UTF8.GetBytes(info+before+fragment+after+"\0");
        }
    }
}
