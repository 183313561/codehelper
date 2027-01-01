using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

// This window receives no clipboard text, SMS body, phone number or verification code.
internal sealed class CopyBanner : IDisposable {
    internal const int DurationMs=4000;
    const int ExtendedStyle=-20, ToolWindow=0x80, NoActivate=0x08000000, Transparent=0x20;
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int Style(IntPtr hwnd,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongW")] static extern int SetStyle(IntPtr hwnd,int index,int value);
    readonly DispatcherTimer clock=new DispatcherTimer(DispatcherPriority.Normal);
    Window popup;
    FrameworkElement view;
    TextBlock title, caption;
    TranslateTransform offset;
    bool disposed;
    public CopyBanner() {
        clock.Interval=TimeSpan.FromMilliseconds(DurationMs);
        clock.Tick+=delegate { Dismiss(); };
    }
    internal static FrameworkElement LoadView() {
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Banner.xaml"))
            return (FrameworkElement)XamlReader.Load(stream);
    }
    void Create() {
        view=LoadView();
        title=(TextBlock)view.FindName("TitleText");
        caption=(TextBlock)view.FindName("Caption");
        offset=new TranslateTransform();
        view.RenderTransform=offset;
        popup=new Window {
            Width=view.Width, Height=view.Height,
            WindowStyle=WindowStyle.None, ResizeMode=ResizeMode.NoResize, AllowsTransparency=true,
            Background=Brushes.Transparent, WindowStartupLocation=WindowStartupLocation.Manual,
            ShowInTaskbar=false, ShowActivated=false, Topmost=true, Focusable=false,
            IsHitTestVisible=false, Content=view, Title="验证码助手 · 顶部提醒"
        };
        var hwnd=new WindowInteropHelper(popup).EnsureHandle();
        // No activation, task-switcher entry or mouse interception, including during fade.
        int flags=NoActivate|Transparent|ToolWindow;
        SetStyle(hwnd,ExtendedStyle,Style(hwnd,ExtendedStyle)|flags);
        if((Style(hwnd,ExtendedStyle)&flags)!=flags) throw new InvalidOperationException();
    }
    void Place() {
        var active=GetForegroundWindow();
        var screen=active==IntPtr.Zero ? Forms.Screen.PrimaryScreen : Forms.Screen.FromHandle(active);
        var target=HwndSource.FromHwnd(new WindowInteropHelper(popup).Handle);
        var area=SystemParameters.WorkArea;
        var top=new Point(area.Left+area.Width/2.0,area.Top);
        if(screen!=null && target!=null && target.CompositionTarget!=null) {
            var bounds=screen.WorkingArea;
            top=target.CompositionTarget.TransformFromDevice.Transform(new Point(bounds.Left+bounds.Width/2.0,bounds.Top));
        }
        popup.Left=Math.Round(top.X-popup.Width/2.0);
        popup.Top=Math.Round(top.Y+4);
    }
    void Animate() {
        view.BeginAnimation(UIElement.OpacityProperty,null);
        offset.BeginAnimation(TranslateTransform.YProperty,null);
        if(!SystemParameters.ClientAreaAnimation) return;
        var fade=new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0,KeyTime.FromTimeSpan(TimeSpan.Zero)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1,KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(165))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1,KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(DurationMs-220))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0,KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(DurationMs))));
        view.BeginAnimation(UIElement.OpacityProperty,fade);
        var slide=new DoubleAnimation(-10,0,TimeSpan.FromMilliseconds(230));
        slide.EasingFunction=new CubicEase { EasingMode=EasingMode.EaseOut };
        offset.BeginAnimation(TranslateTransform.YProperty,slide);
    }
    public bool Show(bool sample,bool demonstration) {
        if(disposed) return false;
        try {
            clock.Stop();
            if(popup==null) Create();
            title.Text=sample ? "提醒预览" : demonstration ? "测试码已复制" : "验证码已复制";
            caption.Text=sample ? "预览不会更改剪贴板" : "在验证码输入框粘贴";
            Place();
            Animate();
            if(!popup.IsVisible) popup.Show();
            clock.Start();
            return true;
        } catch {
            // A UI failure must never retry a clipboard operation or interrupt the feed.
            Release();
            return false;
        }
    }
    public void Dismiss() {
        clock.Stop();
        try { if(popup!=null && popup.IsVisible) popup.Hide(); } catch { Release(); }
    }
    void Release() {
        clock.Stop();
        var old=popup; popup=null;
        if(old!=null) try { old.Close(); } catch {}
    }
    public void Dispose() { disposed=true; Release(); }
}
