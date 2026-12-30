using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace ReplyCopy {
    internal class Candidate {
        public string Path;
        public bool Chosen;
        public string Alias="";
        public void Remember(string label) {
            if (String.IsNullOrWhiteSpace(label)) return;
            string value=WebUtility.HtmlDecode(label).Trim(' ', '*', '\x60');
            if (value.Length==0 || value.Length>512 || value==Name || value.Contains(@":\") || value.Contains(":/") || value.Contains("\n") || value.Contains("\r")) return;
            if (Alias.Length==0 || Alias=="下载" || Alias=="打开" || Alias=="查看") Alias=value;
        }
        public Candidate Clone() { return new Candidate { Path=Path, Alias=Alias, Chosen=Chosen }; }
        public string Name { get { return System.IO.Path.GetFileName(Path); } }
    }

    internal class Reply {
        public readonly List<Candidate> Files = new List<Candidate>();
        public string Body;
        public int Ignored;
        public bool HasPaths;
        static Regex Pattern(string text) {
            return new Regex(text, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(400));
        }
        // ChatGPT in the Windows desktop client can wrap an existing local
        // path as sandbox:/D:/... . A drive letter is mandatory after the
        // wrapper, so sandbox:/mnt/data/... remains an external reference.
        const string DrivePrefix = @"(?:file:/{1,3}|sandbox:/|/)";
        const string Drive = @"(?:" + DrivePrefix + @"?[A-Za-z]:[\\/])";
        const string External = @"(?:\\\\(?=[^\\\s]+\\)|//(?=[^/\s]+/)|file://[^/]|sandbox:/|/mnt/|/Users/|/home/|/tmp/|app://)";
        const string Start = @"(?:" + Drive + "|" + External + ")";
        const string Extension = @"\.[a-zA-Z0-9]{1,12}(?=$|[\s`，。；：！？、,;!?\]\)）】""'<>#]|:\d|\.(?:\s|$))";
        const string Link = @"!?\[(?<label>[^\]\r\n]{0,512})\]\(\s*<?(?<path>" + Start + @"(?:[^()<>\r\n]|\([^()\r\n]*\))+)>?\s*\)";
        const string Enclosed = @"(?<q>[`""'])(?<path>" + Start + @"[^`""'\r\n]+)\k<q>|<(?<path>" + Start + @"[^<>\r\n]+)>";
        const string Bare = @"(?<![a-zA-Z0-9_/\\])(?<path>(?:" + Drive + @"|(?<!:)" + External + @")(?:[^\r\n\t`""'<>|，。；、！？:]*?" + Extension + @"(?:#L\d+(?:[-:]L?\d+)?|:\d+(?::\d+)?)?|[^\s`""'<>|，。；、！？,;）)\]]+))";
        static readonly Regex All = Pattern(Link + "|" + Enclosed + "|" + Bare);
        static readonly Regex Local = Pattern("^" + Drive);
        static readonly Regex Prefix = Pattern("^" + DrivePrefix);
        static readonly Regex Reference = Pattern(@"(?:#L\d+(?:[-:]L?\d+)?|:\d+(?::\d+)?)$");
        static readonly Regex SafeByDefault = Pattern(@"^\.(pdf|docx?|xlsx?|pptx?|od[tsp]|rtf|csv|tsv|png|jpe?g|gif|webp|bmp|txt|md|mp[34]|wav|mov|zip)$");
        static readonly Regex Blocked = Pattern(@"(?:^|\\)(?:\.ssh|\.aws|\.gnupg|\.azure|\.kube|\.git|\.env(?:\.[^\\]*)?|id_rsa|id_ed25519|credentials(?:\.[^\\]*)?|secrets?(?:\.[^\\]*)?)($|\\)|\.(?:pem|pfx|p12|key|kdbx|exe|com|msi|lnk|bat|cmd|ps1|scr|url|vbs|hta|reg|dll)$");
        static readonly Regex Heading = Pattern(@"^\s{0,3}#{1,6}\s+");
        static readonly Regex Bold = Pattern(@"\*\*([^*]+)\*\*");
        static readonly Regex WebLink = Pattern(@"\[([^\]\r\n]{1,300})\]\((https?://[^\s()]+)\)");
        static readonly Regex Device = Pattern(@"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\.|$)");
        static readonly Regex HtmlAnchor = Pattern(@"<a\s[^>]{0,1800}?\bhref\s*=\s*[""'](?<target>"+Drive+@"[^""'<>]{1,900})[""'][^>]{0,900}>(?<text>[\s\S]{1,800}?)</a\s*>");
        static readonly Regex Tag = Pattern("<[^>]{1,500}>");

        // Only ordinary files on local fixed disks. Reject links before following any descendant.
        public static bool Allowed(string path) {
            try {
                if (path.Length < 4 || path.Length > 245 || !Local.IsMatch(path) || path[1] != ':' ||
                    path.IndexOf(':', 2) >= 0 || path.IndexOfAny(new char[] {'*','?','"','<','>','|'}) >= 0 ||
                    Blocked.IsMatch(path)) return false;
                string root = Path.GetPathRoot(path);
                if (new DriveInfo(root).DriveType != DriveType.Fixed) return false;
                string current = root;
                foreach (string segment in path.Substring(root.Length).Split('\\')) {
                    if (segment.Length == 0 || segment.EndsWith(".") || segment.EndsWith(" ") || Device.IsMatch(segment)) return false;
                    current = Path.Combine(current, segment);
                    FileAttributes attr = File.GetAttributes(current);
                    if ((attr & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0) return false;
                }
                return File.Exists(path);
            } catch { return false; }
        }
        public void AddFile(string path, bool selected,string label=null) {
            Candidate found=Files.FirstOrDefault(f=>String.Equals(f.Path,path,StringComparison.OrdinalIgnoreCase));
            if (found!=null) { found.Remember(label); return; }
            if (Files.Count >= 80 || !Allowed(path)) { Ignored++; return; }
            var item=new Candidate { Path=path, Chosen=selected };
            item.Remember(label);
            Files.Add(item);
        }
        static string LocalPath(string target, bool html) {
            string raw=Prefix.Replace(Reference.Replace(target,""),"");
            string path=raw.Replace('/','\\');
            // Only a literal Markdown escape in a forward-slash link can
            // be removed. A directory followed by /_file is never an escape.
            if (!html && raw.Contains("/") && raw.Contains(@"\_") && !Allowed(path) &&
                !raw.Replace(@"\_","_").Contains("\\"))
                path=raw.Replace(@"\_","_").Replace('/','\\');
            if (path.Contains("%") && (html || target.StartsWith("file:",StringComparison.OrdinalIgnoreCase) || !Allowed(path)))
                path=Uri.UnescapeDataString(path).Replace('/','\\');
            return path;
        }
        string ReplacePath(Match match, bool inCode, List<string> labels) {
            string raw = match.Groups["path"].Value.Trim();
            bool isRef = Reference.IsMatch(raw);
            string path = Reference.Replace(raw, "");
            if (Local.IsMatch(path)) {
                path=LocalPath(raw,false);
                if (!inCode) {
                    try {
                        if (path.Length >= 3 && path[1] == ':' && path[2] == '\\' && path.Length < 260 && !path.Contains("\0")) {
                            // Validate every original segment of a sandbox link before
                            // any normalization could erase traversal or junctions.
                            string full = raw.StartsWith("sandbox:",StringComparison.OrdinalIgnoreCase) ? path : Path.GetFullPath(path);
                            AddFile(full, !isRef && SafeByDefault.IsMatch(Path.GetExtension(full)),match.Groups["label"].Value);
                        } else Ignored++;
                    } catch { Ignored++; }
                }
            } else if (!inCode) Ignored++;
            string name = path.TrimEnd('/','\\').Split('/','\\').Last();
            if (name.IndexOfAny(new char[]{'?', '#',':','\r','\n'}) >= 0 || name.Length > 255 || raw.StartsWith("app://",StringComparison.OrdinalIgnoreCase)) name = "附件";
            HasPaths=true;
            if (raw.StartsWith("app://",StringComparison.OrdinalIgnoreCase)) {
                string visible=match.Groups["label"].Value.Trim(' ','*','\x60');
                if (visible.Length>0 && visible.IndexOfAny(new char[]{'/','\\',':'})<0) name=visible;
            }
            labels.Add(String.IsNullOrEmpty(name) ? "附件" : name);
            return "\uFFFC";
        }

        // Only recover links with a label present in the plain text. Do not read HTML as a web page or follow any URL.
        public int RecoverLinks(string input, string html) {
            if (String.IsNullOrEmpty(html) || html.Length > 1500000) return 0;
            int before=Files.Count, scanned=0;
            foreach (Match match in HtmlAnchor.Matches(html)) {
                if (++scanned>100) break;
                string label=WebUtility.HtmlDecode(Tag.Replace(match.Groups["text"].Value,"")).Trim();
                if (label.Length==0 || !input.Contains(label)) continue;
                string target=WebUtility.HtmlDecode(match.Groups["target"].Value);
                string path=LocalPath(target,true);
                if (!Allowed(path)) continue;
                bool known=Files.Any(f=>String.Equals(f.Path,path,StringComparison.OrdinalIgnoreCase));
                AddFile(path,false,label);
                // A recovered file is never preselected. Replace only unambiguous visible labels.
                if (!known && label!=Path.GetFileName(path) && label.Length>=2) {
                    int pos=Body.IndexOf(label,StringComparison.Ordinal);
                    if (pos>=0 && Body.IndexOf(label,pos+label.Length,StringComparison.Ordinal)<0)
                        Body=Body.Remove(pos,label.Length).Insert(pos,Path.GetFileName(path));
                }
            }
            return Files.Count-before;
        }
        public static Reply Parse(string input,bool markdown=false) {
            if (input.Length > 180000) throw new ArgumentException("回复太长，请分段粘贴。");
            var result = new Reply();
            var output = new List<string>();
            string fence = null;
            foreach (string raw in input.Replace("\uFFFC","").Replace("\r\n","\n").Replace('\r','\n').Split('\n')) {
                var trimmed = raw.Trim();
                if (trimmed.StartsWith("```") || trimmed.StartsWith("~~~")) {
                    if (fence == null) fence = trimmed.Substring(0,3);
                    else if (trimmed.StartsWith(fence)) fence = null;
                    if (markdown) output.Add(raw);
                    continue;
                }
                if (trimmed == "") {
                    if (markdown) output.Add(raw);
                    else if (output.Count > 0 && output.Last() != "") output.Add("");
                    continue;
                }
                var labels = new List<string>();
                string line = All.Replace(raw, m => {
                    string token=result.ReplacePath(m,fence!=null,labels);
                    return markdown && m.Groups["q"].Value=="\x60" ? "\x60"+token+"\x60" : token;
                });
                if (labels.Count != 0) {
                    int i = 0;
                    line = Regex.Replace(line, "\uFFFC", m => labels[i++]);
                }
                if (!markdown && fence == null) {
                    line = Bold.Replace(Heading.Replace(line,""), "$1").Replace("`","");
                    line = WebLink.Replace(line, "$1（$2）");
                }
                output.Add(markdown?line:line.TrimEnd());
            }
            result.Body = String.Join(Environment.NewLine,output);
            if (!markdown) result.Body=result.Body.Trim();
            return result;
        }
    }

    internal static class Batch {
        public static string[] Check(IEnumerable<Candidate> files) {
            var selected = files.Where(f => f.Chosen).Select(f => f.Path).ToArray();
            if (selected.Length == 0) throw new IOException("请先选择文件。");
            foreach (var path in selected) if (!Reply.Allowed(path)) throw new IOException("无法使用文件 " + Path.GetFileName(path) + "，请重新选择。");
            return selected;
        }
        public static string Save(string root, string[] paths) {
            string folder = Path.Combine(root, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0,8));
            Directory.CreateDirectory(folder);
            try {
                foreach (var file in paths) {
                    if (!Reply.Allowed(file)) throw new IOException("文件已不可用。");
                    string target = Path.Combine(folder,Path.GetFileName(file));
                    for (int i=2; File.Exists(target); i++)
                        target = Path.Combine(folder,Path.GetFileNameWithoutExtension(file)+" ("+i+")"+Path.GetExtension(file));
                    File.Copy(file,target,false);
                }
            } catch (Exception ex) {
                throw new IOException("暂存未完成，已写入的副本保留在 " + folder + "。 " + ex.Message, ex);
            }
            return folder;
        }
    }
}
