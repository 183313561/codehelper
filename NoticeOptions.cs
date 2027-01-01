using System;
using System.IO;
using System.Text;

internal enum NoticeMode { SystemToast, Banner, Off }

internal static class NoticeOptions {
    internal static NoticeMode Parse(string saved) {
        string value=(saved??"").Trim();
        if(String.Equals(value,"banner",StringComparison.OrdinalIgnoreCase))return NoticeMode.Banner;
        if(String.Equals(value,"off",StringComparison.OrdinalIgnoreCase))return NoticeMode.Off;
        return NoticeMode.SystemToast;
    }
    internal static string SaveName(NoticeMode mode) {
        return mode==NoticeMode.Banner?"banner":mode==NoticeMode.Off?"off":"system";
    }
    internal static string Describe(NoticeMode mode) {
        return mode==NoticeMode.Banner?"顶部横幅":mode==NoticeMode.Off?"关闭提醒":"Windows 系统通知";
    }
    static string FileName(string folder) {return Path.Combine(folder,"notice-mode.txt");}
    internal static NoticeMode Load(string folder) {
        try {
            var file=new FileInfo(FileName(folder));
            if(file.Exists && file.Length<=64) return Parse(File.ReadAllText(file.FullName));
        } catch {}
        return NoticeMode.SystemToast;
    }
    internal static bool Save(string folder, NoticeMode mode) {
        try {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FileName(folder), SaveName(mode), Encoding.ASCII);
            return true;
        } catch {return false;}
    }
}
