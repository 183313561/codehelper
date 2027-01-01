using System;
using System.IO;
using System.Reflection;
using System.Drawing;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

internal sealed class SystemNotice {
    internal const string Id="CodeHelper.Local.483D5BDD";
    internal const string Tag="copy-result", Group="local";
    internal const int PreviewSeconds=12;
    const string Key=@"Software\Classes\AppUserModelId\"+Id;
    internal static readonly string Folder=Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData),"CodeHelper.483D5BDD");
    ToastNotifier sender;
    ToastNotification current;
    DateTime expires;
    internal Action Failed { get; set; }
    // Identity for this user's unpackaged desktop app. No protocol or command is registered.
    static void RegisterName() {
        string icon=Path.Combine(Folder,"icon.png");
        Directory.CreateDirectory(Folder);
        if(!File.Exists(icon)) {
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("CodeHelper.ico"))
            using(var source=new Icon(stream,64,64))
            using(var bitmap=source.ToBitmap()) bitmap.Save(icon,System.Drawing.Imaging.ImageFormat.Png);
        }
        using(var key=Registry.CurrentUser.CreateSubKey(Key)) {
            if(!Object.Equals(key.GetValue("DisplayName"),"验证码助手")) key.SetValue("DisplayName","验证码助手");
            if(!Object.Equals(key.GetValue("IconUri"),icon)) key.SetValue("IconUri",icon);
            if(!Object.Equals(key.GetValue("IconBackgroundColor"),"0")) key.SetValue("IconBackgroundColor","0");
        }
    }
    // Read the current policy only, never change it or classify a copy as an alarm.
    internal static string Restriction() {
        try {
            var value=ToastNotificationManager.GetDefault().NotificationMode;
            if(value==ToastNotificationMode.AlarmsOnly) return "系统仅允许闹钟弹窗，可按 Win + N 查看通知。";
            if(value==ToastNotificationMode.PriorityOnly) return "系统仅允许优先通知，可按 Win + N 查看通知。";
        } catch { }
        return null;
    }
    public bool Prepare() {
        try {
            if(sender==null) {
                RegisterName();
                sender=ToastNotificationManager.CreateToastNotifier(Id);
                ClearOwn();
            }
            try { return sender.Setting==NotificationSetting.Enabled; }
            catch (Exception ex) {
                // Windows can report ERROR_NOT_FOUND until the first delivery.
                if (ex.HResult==unchecked((int)0x80070490)) return true;
                throw;
            }
        } catch { return false; }
    }
    static void ClearOwn() {
        try { ToastNotificationManager.History.Remove(Tag,Group,Id); } catch { }
    }
    // The caller can choose a fixed template only. Sensitive data never enters the toast.
    internal static string Template(bool sample,bool demo) {
        string title=sample ? "系统通知预览" : demo ? "测试码已复制" : "验证码已复制";
        string detail=sample ? "这是提醒预览，剪贴板内容未改动。" :
            "按 Ctrl + V 粘贴，180 秒后自动清除。";
        return "<toast duration=\"short\"><visual><binding template=\"ToastGeneric\"><text>"+
            title+"</text><text>"+detail+"</text></binding></visual><audio silent=\"true\"/></toast>";
    }
    public bool Show(bool sample,bool demo) {
        try {
            if(!Prepare()) return false;
            var doc=new XmlDocument();
            doc.LoadXml(Template(sample,demo));
            var limit=DateTimeOffset.UtcNow.AddSeconds(sample?PreviewSeconds:PrivateClipboard.LifetimeSeconds);
            var toast=new ToastNotification(doc) {
                Tag=Tag,Group=Group,ExpirationTime=limit,ExpiresOnReboot=true
            };
            if(current!=null) current.Failed-=OnFailed;
            current=toast;
            expires=limit.UtcDateTime;
            toast.Failed+=OnFailed;
            sender.Show(toast);
            return true;
        } catch {
            Dismiss();
            sender=null;
            return false;
        }
    }
    void OnFailed(ToastNotification toast,ToastFailedEventArgs e) {
        var app=System.Windows.Application.Current;
        if(app==null || app.Dispatcher.HasShutdownStarted) return;
        app.Dispatcher.BeginInvoke(new Action(delegate {
            if(current!=toast)return;
            Dismiss();
            if(Failed!=null)Failed();
        }));
    }
    public void Maintain(DateTime now) {
        if(current!=null && now>=expires) Dismiss();
    }
    public void Dismiss() {
        var old=current;
        if(old==null)return;
        current=null;
        try { old.Failed-=OnFailed; } catch { }
        try { if(sender!=null)sender.Hide(old); } catch { }
        ClearOwn();
    }
}
