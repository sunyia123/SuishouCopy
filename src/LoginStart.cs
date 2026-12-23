using System;
using System.IO;
using System.Reflection;
using Microsoft.Win32;

namespace ReplyCopy {
    // An opt-in registration for this Windows user only. The registration is the
    // source of truth, so moving the portable folder cannot silently enable it.
    internal sealed class LoginStart {
        const string KeyPath=@"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ValueName="随手复制";
        internal const string Argument="--suishou-copy-startup";
        readonly Func<string> read;
        readonly Action<string> write;
        readonly string command;

        internal LoginStart() : this(Assembly.GetExecutingAssembly().Location,ReadValue,WriteValue) {}
        internal LoginStart(string executable,Func<string> get,Action<string> set) {
            command="\""+executable+"\" "+Argument;
            read=get;
            write=set;
        }
        static string ReadValue() {
            using(var key=Registry.CurrentUser.OpenSubKey(KeyPath,false)) {
                if (key==null) return null;
                object value=key.GetValue(ValueName,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (value!=null && key.GetValueKind(ValueName)!=RegistryValueKind.String)
                    throw new IOException("同名启动项已被占用。");
                return (string)value;
            }
        }
        static void WriteValue(string value) {
            using(var key=Registry.CurrentUser.CreateSubKey(KeyPath)) {
                if (key==null) throw new IOException("无法更改当前用户的启动项。");
                if (value==null) key.DeleteValue(ValueName,false);
                else key.SetValue(ValueName,value,RegistryValueKind.String);
            }
        }
        internal string Read() {
            string value=read();
            if (value!=null && (!value.StartsWith("\"",StringComparison.Ordinal) ||
                !value.EndsWith(".exe\" "+Argument,StringComparison.OrdinalIgnoreCase) ||
                value.IndexOf('"',1)!=value.Length-Argument.Length-2))
                throw new IOException("已有其他同名启动项，未修改。");
            return value;
        }
        internal bool IsCurrent(string value) {
            return String.Equals(value,command,StringComparison.OrdinalIgnoreCase);
        }
        internal void Apply(string previous,bool enabled,Action save) {
            if (IsCurrent(previous)==enabled) { save(); return; }
            if (enabled && command.Length>260)
                throw new IOException("启动路径过长，请把程序放到较短的目录。");
            if (Read()!=previous) throw new IOException("启动项已有变化，请重新打开设置。");
            string next=enabled?command:null;
            write(next);
            try {
                if (read()!=next) throw new IOException("未能保存启动项，请检查 Windows 启动应用设置。");
                save();
            } catch {
                if (read()==next) write(previous);
                throw;
            }
        }
    }
}
