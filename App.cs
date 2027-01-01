using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using ClipResult = PrivateClipboard.Result;

[assembly:AssemblyTitle("验证码助手")]
[assembly:AssemblyDescription("本地识别手机连接的消息预览和通知")]
[assembly:AssemblyVersion("1.4.1.0")]

internal sealed class Assistant {
    readonly Window w;
    readonly TextBlock state, detail, last, expiry, hint;
    readonly Button toggle, demo, manual;
    readonly FreshEvents filter = new FreshEvents();
    readonly PreviewFeed cards=new PreviewFeed();
    readonly DeliveryGate gate=new DeliveryGate();
    DateTime previewTime;
    bool fallbackReady, desktopAway;
    string lastSource;
    readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Normal);
    readonly Forms.NotifyIcon tray = new Forms.NotifyIcon();
    readonly Forms.ContextMenuStrip menu = new Forms.ContextMenuStrip();
    readonly Forms.ToolStripMenuItem change = new Forms.ToolStripMenuItem("开始自动复制");
    readonly CopyBanner alert = new CopyBanner();
    readonly SystemNotice systemNotice = new SystemNotice();
    readonly Forms.ToolStripMenuItem noticeMenu = new Forms.ToolStripMenuItem("提醒方式");
    readonly ComboBox noticeChoice;
    NoticeMode mode;
    string noticeWarning;
    string restriction;
    DateTime nextModeCheck;
    PrivateClipboard clip;
    bool active, asking, suspended, locked, busy, quitting, preview;
    int generation, copyNumber, errors;
    DateTime lastTick, nextRead;
    string feedback;
    string lastTime;
    string lastResult;
    [DllImport("user32.dll")] static extern IntPtr OpenInputDesktop(uint flags,bool inherit,uint access);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    static bool Available() {
        var d=OpenInputDesktop(0,false,1);
        if (d==IntPtr.Zero) return false;
        CloseDesktop(d);
        return true;
    }

    T Find<T>(string name) where T:class { return (T)w.FindName(name); }
    static Window LoadWindow() {
        using (var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
            return (Window)XamlReader.Load(stream);
    }
    internal Assistant(bool design) {
        preview = design;
        w = LoadWindow();
        state=Find<TextBlock>("State"); detail=Find<TextBlock>("Detail");
        last=Find<TextBlock>("Last"); expiry=Find<TextBlock>("Expiry"); hint=Find<TextBlock>("Hint");
        toggle=Find<Button>("Toggle"); demo=Find<Button>("Try");
        manual=Find<Button>("Extract");
        noticeChoice=Find<ComboBox>("NoticeChoice");
        foreach (NoticeMode value in Enum.GetValues(typeof(NoticeMode)))
            noticeChoice.Items.Add(NoticeOptions.Describe(value));
        if (preview) { noticeChoice.SelectedIndex=0; return; }
        w.SourceInitialized+=delegate {
            clip=new PrivateClipboard(new WindowInteropHelper(w).Handle);
            lastTick=DateTime.UtcNow;
            SystemEvents.SessionSwitch+=SessionChanged;
            SystemEvents.PowerModeChanged+=PowerChanged;
            timer.Interval=TimeSpan.FromMilliseconds(125);
            timer.Tick+=Tick;
            timer.Start();
        };
        w.StateChanged+=delegate { if (w.WindowState==WindowState.Minimized && active) w.Hide(); };
        w.Closing+=(sender,e)=>{
            if (!quitting && (active || (clip!=null && clip.Pending))) {
                e.Cancel=true;
                w.Hide();
            } else { quitting=true; Cleanup(); }
        };
        toggle.Click+=delegate { Toggle(); };
        change.Click+=delegate { Toggle(); };
        demo.Click+=delegate { Demo(); };
        manual.Click+=delegate { ExtractOnce(); };
        Find<Button>("Phone").Click+=delegate {
            try {
                Process.Start(new ProcessStartInfo(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),
                    @"shell:AppsFolder\Microsoft.YourPhone_8wekyb3d8bbwe!App"){UseShellExecute=false});
            } catch { MessageBox.Show(w,"请在 Windows 开始菜单搜索并打开「手机连接」。","验证码助手"); }
        };
        Find<Button>("PreviewAlert").Click+=delegate { PreviewAlert(); };
        Find<Button>("Notifications").Click+=delegate {
            try { Process.Start(new ProcessStartInfo("ms-settings:notifications"){UseShellExecute=true}); }
            catch { noticeWarning="请打开 Windows 设置 → 系统 → 通知。"; Render(); }
        };
        Find<Button>("Quit").Click+=delegate { Quit(); };
        menu.Items.Add("打开助手",null,delegate { Show(); });
        menu.Items.Add(change);
        foreach (NoticeMode value in Enum.GetValues(typeof(NoticeMode))) {
            var target=value;
            var item=new Forms.ToolStripMenuItem(NoticeOptions.Describe(target));
            item.Click+=delegate { noticeChoice.SelectedIndex=(int)target; };
            noticeMenu.DropDownItems.Add(item);
        }
        menu.Items.Add(noticeMenu);
        systemNotice.Failed=delegate {
            if (!quitting && mode==NoticeMode.SystemToast) {
                noticeWarning="系统通知发送失败，可改用顶部横幅。"; Render();
            }
        };
        ChooseMode(NoticeOptions.Load(SystemNotice.Folder), false);
        noticeChoice.SelectionChanged+=delegate {
            if(noticeChoice.SelectedIndex>=0 && !quitting)
                ChooseMode((NoticeMode)noticeChoice.SelectedIndex,true);
        };
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("退出助手",null,delegate { Quit(); });
        tray.Icon=System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
        tray.ContextMenuStrip=menu;
        tray.MouseClick+=(s,e)=>{ if (e.Button==Forms.MouseButtons.Left) Show(); };
        tray.Visible=true;
        Render();
    }
    // Startup does not request additional permissions or show the main window.
    // EnsureHandle initializes the clipboard owner and timer even before first Show().
    async Task BeginLogin() {
        if (quitting || active || asking) return;
        new WindowInteropHelper(w).EnsureHandle();
        asking=true;
        Render();
        try {
            for(int attempt=0;attempt<6;attempt++) {
                if(quitting) return;
                bool? permitted=null;
                try { permitted=PhoneFeed.Permitted; } catch { }
                if(!permitted.HasValue && attempt<5) { await Task.Delay(1500); continue; }
                if(permitted!=true) break;
                active=true;
                lastTime=lastResult=null;
                ResetSession(true);
                return;
            }
            feedback="登录时未能访问通知，自动复制已暂停。请检查权限后手动开启。";
        } catch {
            active=false;
            feedback="自动复制未能启动，请手动开启。";
        } finally {
            asking=false;
            if(!quitting) Render();
        }
    }
    void Show() {
        if (quitting) return;
        UpdateNotificationMode();
        w.Show(); w.WindowState=WindowState.Normal; w.Activate();
    }
    void Quit() { quitting=true; w.Close(); }
    void Cleanup() {
        active=false; generation++; copyNumber++;
        timer.Stop();
        systemNotice.Dismiss();
        alert.Dispose();
        cards.Dispose(); gate.Dispose(); filter.Dispose();
        SystemEvents.SessionSwitch-=SessionChanged;
        SystemEvents.PowerModeChanged-=PowerChanged;
        if(clip!=null) for (int i=0;i<10 && !clip.Maintain(true);i++) Thread.Sleep(35);
        tray.Visible=false;
        tray.Dispose(); menu.Dispose();
    }
    void SessionChanged(object o,SessionSwitchEventArgs e) {
        w.Dispatcher.BeginInvoke(new Action(delegate {
            if (quitting) return;
            switch(e.Reason) {
                case SessionSwitchReason.SessionLock:
                case SessionSwitchReason.ConsoleDisconnect:
                case SessionSwitchReason.RemoteDisconnect: locked=true; break;
                case SessionSwitchReason.SessionUnlock:
                case SessionSwitchReason.ConsoleConnect:
                case SessionSwitchReason.RemoteConnect: locked=false; break;
            }
            ResetSession(true);
        }));
    }
    void PowerChanged(object o,PowerModeChangedEventArgs e) {
        if (e.Mode==PowerModes.StatusChange) return;
        w.Dispatcher.BeginInvoke(new Action(delegate {
            if (quitting) return;
            suspended=e.Mode==PowerModes.Suspend;
            ResetSession(true);
        }));
    }
    void ResetSession(bool clear) {
        ClearNotice();
        generation++; copyNumber++; errors=0;
        DateTime now=DateTime.UtcNow;
        filter.Reset(now); gate.Reset(); cards.Reset(now);
        previewTime=DateTime.MinValue; fallbackReady=false;
        desktopAway=active && !locked && !suspended && !Available();
        if (active && !locked && !suspended && !desktopAway) cards.Poll(now);
        if (clear && clip!=null) clip.Maintain(true);
        feedback=null;
        nextRead=DateTime.MinValue;
        Render();
    }
    void Stop(string why) {
        active=false;
        ResetSession(true);
        feedback=why;
        Render();
    }
    async void Toggle() {
        if (asking || quitting || clip==null) return;
        if (active) { Stop("已暂停，可随时重新开启。"); return; }
        Show();
        asking=true;
        feedback="正在检查 Windows 通知访问权限…"; Render();
        try {
            if (!await PhoneFeed.Request()) {
                feedback="请在 Windows 设置 → 隐私和安全性 → 通知中允许访问通知。";
                return;
            }
            if (quitting) return;
            active=true; lastTime=null; lastResult=null;
            ResetSession(true);
        } catch {
            feedback="无法访问通知，请检查 Windows 的通知权限后重试。";
        } finally {
            asking=false;
            if (!quitting) Render();
        }
    }
    void ClearNotice() {
        alert.Dismiss();
        systemNotice.Dismiss();
    }
    void ChooseMode(NoticeMode next,bool save) {
        ClearNotice();
        mode=next;
        noticeChoice.SelectedIndex=(int)mode;
        for(int i=0;i<noticeMenu.DropDownItems.Count;i++)
            ((Forms.ToolStripMenuItem)noticeMenu.DropDownItems[i]).Checked=i==(int)mode;
        Find<Button>("PreviewAlert").IsEnabled=mode!=NoticeMode.Off;
        noticeWarning=null;
        if(mode==NoticeMode.SystemToast && !systemNotice.Prepare())
            noticeWarning="系统通知不可用，可检查 Windows 设置或改用顶部横幅。";
        if(save && !NoticeOptions.Save(SystemNotice.Folder,mode))
            noticeWarning="本次已切换，未能保存提醒方式。";
        UpdateNotificationMode();
        if(save)Render();
    }
    void UpdateNotificationMode() {
        nextModeCheck=DateTime.UtcNow.AddSeconds(3);
        string value=mode==NoticeMode.SystemToast ? SystemNotice.Restriction() : null;
        if (restriction==value) return;
        restriction=value;
        Render();
    }
    void ShowNotice(bool sample,bool demoCode) {
        if(mode==NoticeMode.Off || quitting || locked || suspended || !Available()) return;
        UpdateNotificationMode();
        bool native=mode==NoticeMode.SystemToast;
        bool ok=native ? systemNotice.Show(sample,demoCode) : alert.Show(sample,demoCode);
        noticeWarning=ok ? null : native ? "系统通知不可用，可检查 Windows 设置或改用顶部横幅。" : "顶部横幅暂不可用。";
    }
    void PreviewAlert() {
        if(quitting || asking || locked || suspended || !Available()) return;
        ShowNotice(true,false);
        Render();
    }
    async void Demo() {
        if (quitting || asking || locked || suspended || clip==null) return;
        demo.IsEnabled=false;
        try {
            string value=OtpParser.FromToast(new[]{"信息","【测试】验证码 012345，5 分钟内有效。"});
            await Copy(value,true,generation,PrivateClipboard.Version);
        } catch { feedback="试复制失败，请关闭占用剪贴板的应用后重试。"; }
        finally { if (!quitting) { demo.IsEnabled=true; Render(); } }
    }
    async void ExtractOnce() {
        if (asking || locked || suspended || quitting || clip==null || !Available()) return;
        manual.IsEnabled=false;
        try {
            uint version;
            string code=clip.ExtractOnce(out version);
            if (code==null) {
                feedback=clip.Pending && clip.Remaining>0 ? "剪贴板中已有验证码，可直接按 Ctrl + V。" :
                    "未识别出唯一验证码。请先在手机连接里复制单条短信的正文。";
            } else {
                await Copy(code,false,generation,version,true);
            }
        } catch { feedback="剪贴板正忙，请再点一次提取。"; }
        finally { if(!quitting) { manual.IsEnabled=true; Render(); } }
    }
    async Task Copy(string value,bool isDemo,int gen,uint expected,bool isManual=false,bool fromPreview=false) {
        int ticket=++copyNumber;
        for (int i=0;i<16;i++) {
            if (quitting || gen!=generation || ticket!=copyNumber || locked || suspended || !Available()) return;
            if (!isDemo && !isManual) {
                if (!active) return;
                try {
                    if (!PhoneFeed.Permitted) { Stop("通知权限已关闭，助手已暂停。"); return; }
                } catch {
                    // A transient listener failure must not take down the local preview.
                    if(!fromPreview) return;
                }
            }
            ClipResult r=clip.Write(value,expected);
            if (r==ClipResult.Copied) {
                ShowNotice(false,isDemo);
                if (!isDemo && !isManual) lastResult="已自动复制";
                feedback=isDemo ? "测试码 012345 已复制，可在记事本中按 Ctrl + V 验证。" :
                    isManual ? "已从这条短信提取验证码并复制，可按 Ctrl + V 粘贴。" :
                    "验证码已复制。请确认输入框无误，再按 Ctrl + V 粘贴。";
                return;
            }
            if (r==ClipResult.Changed) { feedback="剪贴板刚刚更新，已保留你复制的内容。"; return; }
            if (r!=ClipResult.Busy) break;
            await Task.Delay(70);
        }
        if (ticket==copyNumber) feedback="剪贴板暂不可用，本次未复制。";
    }
    async Task Deliver(string code,bool fromPreview,int gen,uint expected) {
        DateTime now=DateTime.UtcNow;
        if(!gate.Accept(code,fromPreview,now)) return;
        if(fromPreview) previewTime=now;
        lastTime=now.ToLocalTime().ToString("HH:mm:ss");
        lastSource=fromPreview?"消息预览":"Windows 通知";
        lastResult="未能复制";
        try { await Copy(code,false,gen,expected,false,fromPreview); }
        catch { if (!quitting && gen==generation) feedback="剪贴板暂不可用，本次未复制。"; }
        if(!quitting && gen==generation) Render();
    }
    async void Tick(object sender,EventArgs args) {
        if (quitting || clip==null) return;
        DateTime now=DateTime.UtcNow;
        if ((now-lastTick).TotalSeconds>12 || now<lastTick.AddSeconds(-1)) ResetSession(true);
        lastTick=now;
        systemNotice.Maintain(now);
        if (w.IsVisible && now>=nextModeCheck) UpdateNotificationMode();
        bool pending=clip.Pending;
        clip.Maintain(false);
        if (pending && !clip.Pending) {
            ClearNotice();
            if (feedback!=null && (feedback.Contains("已复制") || feedback.Contains("并复制") || feedback.Contains("已有验证码") || feedback.Contains("上一条"))) feedback=null;
            Render();
        }
        if (clip.Pending) UpdateExpiry();
        if (!active || locked || suspended) return;
        bool away=!Available();
        if (away!=desktopAway) { ResetSession(true); return; }
        if (away) return;
        int gen=generation;
        // Read local updates even while a Windows notification request is pending.
        var before=cards.State;
        uint initial=PrivateClipboard.Version;
        string fresh=cards.Poll(now);
        if (cards.State!=before) Render();
        if (fresh!=null) {
            await Deliver(fresh,true,gen,initial);
            return;
        }
        if (busy || now<nextRead) return;
        nextRead=now.AddMilliseconds(500);
        busy=true;
        int ticket=copyNumber;
        try {
            if (!PhoneFeed.Permitted) { Stop("通知权限已关闭，助手已暂停。请检查 Windows 的通知权限。"); return; }
            var items=await PhoneFeed.Fetch();
            if (quitting || gen!=generation || !active || locked || suspended || !Available()) return;
            if (!PhoneFeed.Permitted) { Stop("通知权限已关闭，助手已暂停。"); return; }
            if (errors>0 || !fallbackReady) { errors=0; fallbackReady=true; Render(); }
            var outcome=filter.Scan(items,DateTime.UtcNow);
            if (!outcome.Received || ticket!=copyNumber) return;
            if (outcome.Code!=null) {
                if (outcome.At<=previewTime) return;
                // Allow the primary preview to win without delaying its own poll.
                if (cards.State==PreviewFeed.Status.Ready) await Task.Delay(420);
                if (quitting || gen!=generation || !active || locked || suspended || !Available()
                    || ticket!=copyNumber || !PhoneFeed.Permitted) return;
                await Deliver(outcome.Code,false,gen,initial);
            } else if (!outcome.Repeated && !clip.Pending) {
                lastTime=DateTime.Now.ToString("HH:mm:ss");
                lastSource="Windows 通知";
                lastResult=outcome.HasText ? "未识别到验证码" : "无可读正文";
                feedback="通知中未识别到唯一验证码，正在等待新消息预览。";
                Render();
            }
        } catch {
            if (quitting || gen!=generation) return;
            if (++errors>=3) {
                fallbackReady=false;
                nextRead=DateTime.UtcNow.AddSeconds(2);
                if (errors==3) Render();
            }
        } finally { busy=false; }
    }
    void UpdateExpiry() {
        expiry.Text=clip!=null && clip.Pending ? (clip.Remaining>0 ? clip.Remaining+" 秒后清除" : "等待剪贴板释放") : PrivateClipboard.LifetimeSeconds+" 秒后自动清除";
    }
    void Render() {
        bool paused=locked || suspended || desktopAway;
        state.Text=asking ? "检查权限中" : (active ? (paused ? "暂时停用" : "自动复制已开启") : "自动复制未开启");
        Find<System.Windows.Shapes.Ellipse>("Dot").Fill=new SolidColorBrush(active && !paused ? Color.FromRgb(89,234,187) : Color.FromRgb(188,210,212));
        string idle=!active?"未开启":paused?"已暂停":null;
        string p=idle ?? (cards.State==PreviewFeed.Status.Ready ? "就绪" :
            cards.State==PreviewFeed.Status.Empty ? "等待预览" : cards.State==PreviewFeed.Status.Unavailable ? "读取重试中" : "检查中");
        string n=idle ?? (fallbackReady?"就绪":errors>=3?"读取重试中":"检查中");
        Find<TextBlock>("CardStatus").Text=p;
        Find<TextBlock>("ToastStatus").Text=n;
        detail.Text=feedback ?? (paused ? "解锁后继续等待新短信。" : !active ? "开启后，收到新验证码就能在输入框按 Ctrl + V 粘贴。" :
            (errors>=3 && cards.State==PreviewFeed.Status.Unavailable) ? "两路均暂不可用，正在重试。可从已复制的短信手动提取。" :
            cards.State==PreviewFeed.Status.Unavailable ? "消息预览暂不可用，仍会检查 Windows 通知。" :
            "等待新验证码。即使没有通知弹窗，也会检查消息预览。");
        last.Text=lastTime!=null ? lastSource+"  "+lastTime+"  ·  "+lastResult : "手机连接  ·  尚未识别新验证码";
        UpdateExpiry();
        toggle.Content=active ? "暂停自动复制" : "开始自动复制";
        toggle.IsEnabled=change.Enabled=!asking;
        change.Text=toggle.Content.ToString();
        hint.Text=noticeWarning ?? restriction ?? (active || (clip!=null && clip.Pending) ? "关闭窗口会收起到托盘，点托盘图标可返回。" : "开启后，关闭窗口会收起到任务栏托盘。");
        if (!preview) tray.Text="验证码助手 · "+state.Text+(restriction==null?"":" · 系统限制弹窗");
    }

#if PREVIEW
    public static void Preview(string path) {
        var a=new Assistant(true);
        a.Render();
        var view=(FrameworkElement)a.w.Content;
        view.Measure(new Size(538,double.PositiveInfinity));
        int height=(int)Math.Ceiling(view.DesiredSize.Height);
        view.Arrange(new Rect(0,0,538,height)); view.UpdateLayout();
        var root=new DrawingVisual();
        using(var g=root.RenderOpen()) {
            g.DrawRectangle(a.w.Background,null,new Rect(0,0,538,height));
            g.DrawRectangle(new VisualBrush(view),null,new Rect(26,24,486,height-44));
        }
        var img=new System.Windows.Media.Imaging.RenderTargetBitmap(538,height,96,96,PixelFormats.Pbgra32);
        img.Render(root);
        var enc=new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(img));
        using (var file=System.IO.File.Create(path)) enc.Save(file);
    }
#endif
    [STAThread] public static void Main(string[] args) {
#if PREVIEW
        Preview("preview.png");
        var card=CopyBanner.LoadView();
        var size=new Size(card.Width,card.Height);
        card.Measure(size); card.Arrange(new Rect(size)); card.UpdateLayout();
        var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)size.Width*2,(int)size.Height*2,192,192,PixelFormats.Pbgra32);
        bitmap.Render(card);
        var png=new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using(var output=System.IO.File.Create("banner.png")) png.Save(output);
#else
        bool login=args.Length==1 && args[0]=="--login";
        using (var reopen=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\PhoneLinkCodeHelper.Open.483D5BDD"))
        using (var mutex=new Mutex(false,@"Local\PhoneLinkCodeHelper.v1.483D5BDD")) {
            bool first;
            try { first=mutex.WaitOne(0); } catch (AbandonedMutexException) {first=true;}
            if (!first) { if(!login)reopen.Set(); return; }
            try {
                var app=new Application();
                var helper=new Assistant(false);
                app.SessionEnding+=delegate { helper.quitting=true; helper.ClearNotice(); if (helper.clip!=null) helper.clip.Maintain(true); };
                var watch=ThreadPool.RegisterWaitForSingleObject(reopen,delegate {
                    if(!app.Dispatcher.HasShutdownStarted)
                        app.Dispatcher.BeginInvoke(new Action(helper.Show));
                },null,Timeout.Infinite,false);
                try {
                    if(login) {
                        app.MainWindow=helper.w;
                        app.Startup+=async delegate { await helper.BeginLogin(); };
                        app.Run();
                    } else app.Run(helper.w);
                } finally { watch.Unregister(null); }
            } catch (Exception e) {
                MessageBox.Show("无法运行助手。请在 Windows 11 的普通用户桌面下打开。错误代码 "+e.HResult.ToString("X8"),"验证码助手");
            } finally { mutex.ReleaseMutex(); }
        }
#endif
    }
}
