using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;

namespace ReplyCopy {
    internal sealed class PromptItem {
        public readonly string Title,Body;
        public PromptItem(string title,string body) {
            if (String.IsNullOrWhiteSpace(title) || String.IsNullOrWhiteSpace(body)) throw new InvalidDataException("请填写标题和正文。");
            if (title.Length>64 || title.IndexOfAny(new[]{'\r','\n'})>=0 || body.Length>20000)
                throw new InvalidDataException("标题最多 64 个字，正文最多 20000 个字。");
            Title=title.Trim(); Body=body;
        }
        public bool Matches(string term) {
            return Title.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0 || Body.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0;
        }
    }

    // Only deliberate edits are persisted. Clipboard history is never serialized.
    internal sealed class PromptBook {
        readonly string path;
        List<PromptItem> entries=new List<PromptItem>();
        public IEnumerable<PromptItem> Items { get { return entries.AsReadOnly(); } }
        internal static readonly string LocalPath=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"常用Prompt.xml");
        public PromptBook(string file) {
            path=file;
            try {
                using (var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                    if(input.Length>32*1024*1024) throw new InvalidDataException("常用 Prompt 文件过大。");
                    var doc=new XmlDocument { XmlResolver=null };
                    using (var reader=XmlReader.Create(input,new XmlReaderSettings {
                        DtdProcessing=DtdProcessing.Prohibit, XmlResolver=null, MaxCharactersInDocument=32000000
                    })) doc.Load(reader);
                    if(doc.DocumentElement==null || doc.DocumentElement.Name!="prompts") throw new InvalidDataException("无法识别常用 Prompt 文件。");
                    foreach(XmlNode node in doc.DocumentElement.ChildNodes) {
                        if(node.Name!="prompt" || node.Attributes==null || node.Attributes["title"]==null || entries.Count>=200 ||
                            node.ChildNodes.Cast<XmlNode>().Any(n=>n.NodeType!=XmlNodeType.Text && n.NodeType!=XmlNodeType.CDATA))
                            throw new InvalidDataException("常用 Prompt 文件格式不正确。");
                        entries.Add(new PromptItem(node.Attributes["title"].Value,node.InnerText));
                    }
                }
            } catch(FileNotFoundException) {
                entries.Add(new PromptItem("提取行动项","请从以下内容中提取待办事项，列出负责人和截止日期。没有写明的信息请标注为待确认。"));
            }
        }
        public void Change(PromptItem before,PromptItem after) {
            var next=new List<PromptItem>(entries);
            if(before==null) {
                if(after==null || next.Count>=200) throw new InvalidOperationException("最多保存 200 条常用 Prompt。");
                next.Insert(0,after);
            } else {
                int i=next.IndexOf(before);
                if(i<0) throw new InvalidOperationException("这条 Prompt 已更改，请重新打开列表。");
                if(after==null) next.RemoveAt(i); else next[i]=after;
            }
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                using(var writer=XmlWriter.Create(temp,new XmlWriterSettings {
                    Encoding=new UTF8Encoding(false),Indent=true,NewLineHandling=NewLineHandling.Entitize
                })) {
                    writer.WriteStartElement("prompts");
                    foreach(var entry in next) {
                        writer.WriteStartElement("prompt");
                        writer.WriteAttributeString("title",entry.Title);
                        writer.WriteString(entry.Body);writer.WriteEndElement();
                    }
                    writer.WriteEndElement();
                }
                if(File.Exists(path)) File.Replace(temp,path,null); else File.Move(temp,path);
                entries=next;
            } finally { if(File.Exists(temp)) File.Delete(temp); }
        }
    }
}
