using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Windows.Forms;
using System.IO;

class PasteCheck : Form {
    [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint id);
    [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr h);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint f);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr p);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr p);
    [DllImport("kernel32.dll")] static extern UIntPtr GlobalSize(IntPtr p);
    Label first,second,tip;
    bool passed;
    static Color ink=Color.FromArgb(23,46,50),grey=Color.FromArgb(77,99,104),green=Color.FromArgb(0,110,96);
    Label Line(string txt,int y,int height,int size,Color fg,bool bold) {
        Label l=new Label { AutoSize=false,Text=txt,Location=new Point(24,y),Size=new Size(486,height),
          TextAlign=ContentAlignment.MiddleLeft, Font=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel), ForeColor=fg };
        Controls.Add(l);return l;
    }
    public PasteCheck(){
        Text="验证码助手 · 粘贴测试";
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition=FormStartPosition.CenterScreen;
        FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
        AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);
        ClientSize=new Size(538,366); BackColor=Color.FromArgb(245,248,249);
        Line("验证码粘贴测试",17,34,22,ink,true);
        Line("把这个窗口放在前台，在收到测试码后 180 秒内按 Ctrl + V。",55,26,14,grey,false);
        first=Line("1   电脑端     等待试复制",99,30,16,ink,true);
        Line("在验证码助手中点「试复制 012345」，再回到这里粘贴。",129,27,14,grey,false);
        second=Line("2   手机端     等待新的测试短信",173,30,16,ink,true);
        Line("请用另一部手机向已配对的 iPhone 发送普通短信",203,26,14,grey,false);
        Line("【测试】验证码 006391，5 分钟内有效。",230,30,16,green,true);
        tip=Line("  等待粘贴     Ctrl + V",276,41,14,Color.White,true);
        tip.BackColor=Color.FromArgb(18,62,64);
        Line("仅核对助手写入的两组测试数字，不显示其他内容，不保存数据。",324,25,12,grey,false);
    }
    static bool Match(IntPtr p,string s) {
        for(int i=0;i<6;i++) if (Marshal.ReadInt16(p,i*2)!=s[i]) return false;
        return Marshal.ReadInt16(p,12)==0;
    }
    int Verify(){
        if(!OpenClipboard(Handle))return -1;
        try {
            uint id;
            if(GetWindowThreadProcessId(GetClipboardOwner(),out id)==0 || id==0) return 0;
            using(var proc=Process.GetProcessById((int)id)){
                if(!String.Equals(proc.MainModule.FileName,Path.Combine(Application.StartupPath,"CodeHelper.exe"),StringComparison.OrdinalIgnoreCase)) return 0;
            }
            IntPtr h=GetClipboardData(13);
            if(h==IntPtr.Zero || GlobalSize(h).ToUInt64()<14) return 0;
            IntPtr p=GlobalLock(h);
            if(p==IntPtr.Zero) return -1;
            try {return Match(p,"012345")?1:(Match(p,"006391")?2:0);} finally {GlobalUnlock(h);}
        } catch {return -1;} finally {CloseClipboard();}
    }
    protected override bool ProcessCmdKey(ref Message m,Keys keys){
        if(keys!=(Keys.Control|Keys.V)) return base.ProcessCmdKey(ref m,keys);
        int result=Verify();
        if(result==1) {
            first.ForeColor=green;first.Text="1   电脑端     已通过  ✓";passed=true;
            tip.Text="  电脑端已通过。收到新测试短信后，回到这里按 Ctrl + V。";
        } else if(result==2) {
            second.ForeColor=green;second.Text="2   手机端     测试码匹配  ✓";
            tip.Text=passed?"  两次粘贴均已通过。可关闭此窗口。":"  已确认助手写入手机端测试码。可关闭此窗口。";
        } else tip.Text=result<0?"  剪贴板正忙，请稍后按 Ctrl + V。":"  未匹配到助手写入的测试码，请确认通知内容和时限。";
        return true;
    }
    [STAThread] static void Main(){
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new PasteCheck());
    }
}
