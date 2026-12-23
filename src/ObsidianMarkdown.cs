using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ReplyCopy {
    // Keep the same row boundaries as the local Obsidian plugin. This runs on
    // explicit Markdown copies and the HTML preview, never on a note on disk.
    internal static class ObsidianMarkdown {
        const RegexOptions I=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
        static readonly Regex Lead=new Regex(@"^( {0,3}(?:> ?)*)(\|.*)$");
        static readonly Regex Divider=new Regex(@"^[ \t]*:?-{2,}:?[ \t]*$");
        static readonly Regex Left=new Regex(@"<br[ \t]*/?>[ \t]*$",I);
        static readonly Regex Right=new Regex(@"^<br[ \t]*/?>[ \t]*",I);
        static readonly Regex Orphan=new Regex(@"^(?:&#x20;|&#32;|&nbsp;|\u00a0)?[ \t]*\|[ \t]*$",I);
        static readonly Regex Stop=new Regex(@"^(?:\||#{1,6}\s|>|~{3}|\x60{3}|\$\$|---|\\\[|%%|<!--|<(?:pre|code|table)\b)",I);
        static readonly Regex StartBlock=new Regex(@"^\uFEFF? {0,3}(?:> ?)*[ \t]*");
        static readonly Regex Marker=new Regex(@"^(\x60{3,}|~{3,})");
        static readonly Regex HtmlOpen=new Regex(@"^<(pre|code|script|style|table|textarea)(?:[ >]|$)",I);
        static readonly Regex Escape=new Regex(@"\\.");
        static readonly Regex Delimiter=new Regex(@"\x60+|\$+");
        static int Pipes(string s) {
            int count=0;
            for(int i=0;i<s.Length;i++) {
                if(s[i]=='\\') i++;
                else if(s[i]=='|') count++;
            }
            return count;
        }
        static bool Complete(string value,int width) {
            string s=value.TrimEnd(' ','\t');
            if(s.Length==0 || s[s.Length-1]!='|' || Pipes(s)!=width) return false;
            int i=s.Length-2;
            while(i>=0 && s[i]=='\\') i--;
            return ((s.Length-2-i)&1)==0;
        }
        static bool Closed(string row) {
            string active="";
            foreach(Match m in Delimiter.Matches(Escape.Replace(row,""))) {
                if(active=="") active=m.Value;
                else if(active==m.Value) active="";
            }
            return active=="";
        }
        static bool Protected(string line,ref Regex block,bool first) {
            string text=StartBlock.Replace(line,"",1);
            if(block!=null) {if(block.IsMatch(text)) block=null;return true;}
            if(first && Regex.IsMatch(text,@"^---[ \t]*$")) block=new Regex(@"^(?:---|\.\.\.)[ \t]*$");
            var fence=Marker.Match(text);
            if(fence.Success) block=new Regex("^"+fence.Value[0]+"{"+fence.Length+@",}[ \t]*$");
            if(text.StartsWith("$$") && text.IndexOf("$$",2,StringComparison.Ordinal)<0) block=new Regex(@"\$\$");
            if(text.StartsWith(@"\[") && !text.Contains(@"\]")) block=new Regex(@"\\\]");
            var html=HtmlOpen.Match(text);
            if(html.Success) {
                var tag="</"+html.Groups[1].Value+">";
                if(text.IndexOf(tag,StringComparison.OrdinalIgnoreCase)<0) block=new Regex(tag,I);
            }
            if(text.StartsWith("<!--") && !text.Contains("-->")) block=new Regex("-->");
            if(text.Trim()=="%%") block=new Regex(@"^%%[ \t]*$");
            return block!=null;
        }
        static string JoinRow(string[] lines,int start,string prefix,int width,out int end) {
            string row=lines[start].Substring(prefix.Length);
            end=start;
            int limit=Math.Min(lines.Length,start+48);
            for(;;) {
                if(Complete(row,width)) return row;
                int n=Pipes(row);
                if(n>=width || row.Length>16384 || (n==1 && row.TrimEnd().EndsWith("|"))) return null;
                int next=end+2;
                while(next<limit && (String.IsNullOrWhiteSpace(lines[next]) || lines[next].Trim()==prefix.Trim())) next+=2;
                if(next>=limit || !lines[next].StartsWith(prefix,StringComparison.Ordinal)) return null;
                string part=lines[next].Substring(prefix.Length).TrimStart();
                if(n==width-1 && Orphan.IsMatch(part)) {end=next;return row.TrimEnd()+" |";}
                if(part.Length==0 || Stop.IsMatch(part) || !Closed(row)) return null;
                bool right=Right.IsMatch(part);
                if(Left.IsMatch(row) || right) {
                    if(!right && Pipes(part)==0 && !Left.IsMatch(part)) return null;
                    row=Left.Replace(row,"").TrimEnd()+"<br>"+Right.Replace(part,"");
                } else if(next==end+2 && Pipes(part)>0 && Complete(row+part,width)) {
                    row=row.TrimEnd()+"<br>"+part;
                } else return null;
                end=next;
            }
        }
        internal static string Repair(string text,out int fixedRows) {
            fixedRows=0;
            if(String.IsNullOrEmpty(text) || text.Length>Gemini.MaxLength || text.IndexOf('|')<0) return text;
            var lines=Regex.Split(text,@"(\r\n|\r|\n)");
            var output=new StringBuilder(text.Length);
            Regex block=null;
            int width=0;
            string prefix="";
            for(int i=0;i<lines.Length;i+=2) {
                string line=lines[i];
                if(Protected(line,ref block,i==0)) width=0;
                else {
                    var m=Lead.Match(line);
                    if(m.Success && i+2<lines.Length) {
                        string lead=m.Groups[1].Value;
                        if(lines[i+2].StartsWith(lead+"|",StringComparison.Ordinal)) {
                            string d=lines[i+2].Substring(lead.Length).TrimEnd();
                            if(d.Length>2 && d.EndsWith("|") && d.IndexOf('-')>=0) {
                                var cols=d.Substring(1,d.Length-2).Split('|');
                                if(cols.Length>=2 && cols.All(c=>Divider.IsMatch(c)) && Complete(m.Groups[2].Value,cols.Length+1)) {
                                    prefix=lead;width=cols.Length+1;
                                    output.Append(line).Append(lines[i+1]);
                                    i+=2;line=lines[i];
                                    output.Append(line);
                                    if(i+1<lines.Length) output.Append(lines[i+1]);
                                    continue;
                                }
                            }
                        }
                    }
                    int end;
                    string row=null;
                    if(width>0 && line.StartsWith(prefix+"|",StringComparison.Ordinal)) {
                        row=JoinRow(lines,i,prefix,width,out end);
                        if(row!=null && end!=i) {fixedRows++;line=prefix+row;i=end;}
                    }
                    if(row==null) width=0;
                }
                output.Append(line);
                if(i+1<lines.Length) output.Append(lines[i+1]);
            }
            return fixedRows==0?text:output.ToString();
        }
    }
}
