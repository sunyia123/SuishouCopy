using System;
using System.Text.RegularExpressions;

namespace ReplyCopy {
    internal static class Gemini {
        internal const int MaxLength=180000;
        static readonly Regex BrowserTitle=new Regex(
            @"(?:^|\s+[-–—|·]\s+)(?:Google\s+)?Gemini(?:$|\s+[-–—|·]\s+)",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        internal static bool IsBrowser(string name) {
            switch(name.ToLowerInvariant()) {
                case "chrome": case "msedge": case "firefox": case "brave": case "vivaldi":
                case "opera": case "arc": case "chromium": case "zen": case "msedgewebview2":
                case "chrome_proxy": case "msedge_proxy": return true;
            }
            return false;
        }
        internal static bool HasTitle(string title) { return BrowserTitle.IsMatch(title.Trim()); }
        internal static bool Matches(string owner,string header,bool foregroundGemini) {
            if (String.Equals(owner,"Gemini",StringComparison.OrdinalIgnoreCase) ||
                String.Equals(owner,"Google Gemini",StringComparison.OrdinalIgnoreCase)) return true;
            if (!IsBrowser(owner)) return false;
            // Inspect only CF_HTML metadata. Never treat a URL quoted in the fragment as provenance.
            if (!String.IsNullOrEmpty(header)) {
                foreach(string line in header.Split('\n')) {
                    if (line.IndexOf('<')>=0 || line.IndexOf('\0')>=0) break;
                    if (!line.StartsWith("SourceURL:",StringComparison.OrdinalIgnoreCase)) continue;
                    Uri uri;
                    return Uri.TryCreate(line.Substring(10).Trim(),UriKind.Absolute,out uri) &&
                        uri.Scheme=="https" && uri.IsDefaultPort && uri.UserInfo.Length==0 &&
                        String.Equals(uri.Host,"gemini.google.com",StringComparison.OrdinalIgnoreCase);
                }
            }
            return foregroundGemini;
        }

        // Read only the contiguous prefix of complete fences. Preserve the exact original suffix,
        // including any later code, whitespace, line endings and Markdown syntax.
        static int LineEnd(string s,int pos) {
            while (pos<s.Length && s[pos]!='\n' && s[pos]!='\r') pos++;
            return pos;
        }
        static int NextLine(string s,int pos) {
            if (pos<s.Length && s[pos]=='\r') pos++;
            if (pos<s.Length && s[pos]=='\n') pos++;
            return pos;
        }
        static int Indent(string s,int pos) {
            int limit=Math.Min(s.Length,pos+3);
            while (pos<limit && s[pos]==' ') pos++;
            return pos;
        }
        static int SkipBlank(string s,int pos) {
            while (pos<s.Length) {
                int p=pos;
                while (p<s.Length && (s[p]==' ' || s[p]=='\t')) p++;
                if (p==s.Length) return p;
                if (s[p]!='\r' && s[p]!='\n') break;
                pos=NextLine(s,p);
            }
            return pos;
        }
        internal static string Clean(string s) {
            bool preserve;
            return Clean(s,out preserve);
        }
        internal static string Clean(string s,out bool preserve) {
            preserve=false;
            if (String.IsNullOrEmpty(s) || s.Length>MaxLength) return s;
            int pos=SkipBlank(s,s[0]=='\uFEFF'?1:0);
            bool removed=false;
            while (pos<s.Length) {
                int first=Indent(s,pos);
                if (first>=s.Length || (s[first]!='\x60' && s[first]!='~')) break;
                char marker=s[first];
                int p=first;
                while (p<s.Length && s[p]==marker) p++;
                int width=p-first;
                if (width<3) break;
                int end=LineEnd(s,p);
                if (marker=='\x60' && s.IndexOf(marker,p,end-p)>=0) break;
                preserve=true;
                pos=NextLine(s,end);
                bool closed=false;
                while (pos<s.Length) {
                    int mark=Indent(s,pos);
                    p=mark;
                    while (p<s.Length && s[p]==marker) p++;
                    int run=p-mark;
                    while (p<s.Length && (s[p]==' ' || s[p]=='\t')) p++;
                    end=LineEnd(s,p);
                    pos=NextLine(s,end);
                    if (run>=width && p==end) { closed=true;break; }
                }
                if (!closed) return s;
                removed=true;
                pos=SkipBlank(s,pos);
            }
            if (!removed || pos==s.Length) return s;
            string body=s.Substring(pos);
            if (String.IsNullOrWhiteSpace(body)) return s;
            preserve=false;
            return body;
        }
    }
}
