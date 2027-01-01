using System;
using System.Runtime.InteropServices;
using System.Threading;

internal class ClipTests {
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr CreateWindowStation(string name, uint flags,uint access, IntPtr sec);
    [DllImport("user32.dll",SetLastError=true)] static extern bool SetProcessWindowStation(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetProcessWindowStation();
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr CreateDesktop(string name,IntPtr dev,IntPtr dm,uint flags,uint access,IntPtr sec);
    [DllImport("user32.dll")] static extern bool SetThreadDesktop(IntPtr handle);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr CreateWindowEx(uint ex,string cls,string caption,uint style,int x,int y,int w,int h,IntPtr parent,IntPtr menu,IntPtr instance,IntPtr param);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterClipboardFormat(string fmt);
    [DllImport("user32.dll")] static extern bool IsClipboardFormatAvailable(uint fmt);
    [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint fmt);
    [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint fmt,IntPtr data);
    [DllImport("user32.dll")] static extern bool EmptyClipboard();
    [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags,UIntPtr bytes);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr h);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr h);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool GetUserObjectInformation(IntPtr h,int i, System.Text.StringBuilder buf,uint size,out uint need);
    static string Name(IntPtr h) {
        var b = new System.Text.StringBuilder(260); uint n;
        if (!GetUserObjectInformation(h,2,b,520,out n)) throw new Exception("name");
        return b.ToString();
    }
    [DllImport("user32.dll")] static extern int CountClipboardFormats();
    static void Assert(bool ok,string name) {
        if (!ok) throw new Exception(name+" error "+Marshal.GetLastWin32Error());
        Console.WriteLine("PASS "+name);
    }
    static string Read() {
        if (!OpenClipboard(IntPtr.Zero)) throw new Exception("Open");
        try {
            IntPtr mem = GetClipboardData(13);
            if(mem == IntPtr.Zero) return null;
            IntPtr p = GlobalLock(mem);
            try { return Marshal.PtrToStringUni(p); } finally {GlobalUnlock(mem);}
        } finally {CloseClipboard();}
    }
    static void MockText(IntPtr window,string s) {
        if(!OpenClipboard(window)) throw new Exception("test open");
        try {
            byte[] bytes=System.Text.Encoding.Unicode.GetBytes(s+"\0");
            IntPtr h=GlobalAlloc(0x42,(UIntPtr)(uint)bytes.Length);
            if(h==IntPtr.Zero) throw new Exception("test alloc");
            try {
                IntPtr p=GlobalLock(h);
                if(p==IntPtr.Zero) throw new Exception("test lock");
                try { Marshal.Copy(bytes,0,p,bytes.Length); }finally{GlobalUnlock(h);}
                if(!EmptyClipboard() || SetClipboardData(13,h)==IntPtr.Zero)throw new Exception("test write");
                h=IntPtr.Zero;
            }finally{if(h!=IntPtr.Zero) GlobalFree(h);}
        }finally{CloseClipboard();}
    }
    static int Main(string[] args) {
        try {
            // Test in an isolated window station. Never fall back to the user's clipboard.
            IntPtr old = GetProcessWindowStation();
            IntPtr station=CreateWindowStation(null,0,0x02000000,IntPtr.Zero);
            Assert(station!=IntPtr.Zero && station!=old,"create station"); Assert(!String.Equals(Name(station), Name(old), StringComparison.OrdinalIgnoreCase) && Name(station).StartsWith("Service-",StringComparison.OrdinalIgnoreCase),"separate station"); Assert(SetProcessWindowStation(station),"set station"); Assert(GetProcessWindowStation()!=old,"private station");
            IntPtr desktop=CreateDesktop("Test",IntPtr.Zero,IntPtr.Zero,0,0x02000000,IntPtr.Zero);
            Assert(desktop!=IntPtr.Zero && SetThreadDesktop(desktop),"private desktop");
            IntPtr hwnd = CreateWindowEx(0, "STATIC", "test",0,0,0,1,1,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
            Assert(hwnd!=IntPtr.Zero,"owner window"); Assert(Name(GetProcessWindowStation())==Name(station),"isolated"); Assert(CountClipboardFormats()==0, "empty isolated clipboard");
            var clip=new PrivateClipboard(hwnd);
            var sender=CreateWindowEx(0,"STATIC","sender",0,0,0,1,1,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
            Assert(sender!=IntPtr.Zero && sender!=hwnd,"different clipboard source");
            uint ver;
            MockText(sender,"订单 508127");
            Assert(clip.ExtractOnce(out ver)==null && Read()=="订单 508127","unmatched clipboard left alone");
            MockText(sender,"【测试】验证码 006391，5 分钟内有效。");
            string manual=clip.ExtractOnce(out ver);
            Assert(manual=="006391" && clip.Write(manual,ver)==PrivateClipboard.Result.Copied && Read()=="006391","manual extraction");
            Assert(clip.Remaining>175 && clip.Remaining<=180 && clip.Maintain(true),"manual lifetime");
            MockText(sender,"验证码 001234");
            manual=clip.ExtractOnce(out ver);
            MockText(sender,"later");
            Assert(clip.Write(manual,ver)==PrivateClipboard.Result.Changed && Read()=="later","manual race");
            var oldSeq=PrivateClipboard.Version;
            Assert(clip.Write("012345",oldSeq)==PrivateClipboard.Result.Copied,"write mock");
            Assert(Read()=="012345","pasted text");
            foreach(string name in new string[]{"ExcludeClipboardContentFromMonitorProcessing","CanIncludeInClipboardHistory","CanUploadToCloudClipboard"}) {
                uint f=RegisterClipboardFormat(name);
                Assert(IsClipboardFormatAvailable(f),name);
                Assert(OpenClipboard(IntPtr.Zero),"get flag");
                try {
                    var mem=GetClipboardData(f);
                    var val=GlobalLock(mem);
                    Assert(val!=IntPtr.Zero && Marshal.ReadInt32(val)==0,"DWORD 0");
                    GlobalUnlock(mem);
                } finally {CloseClipboard();}
            }
            Assert(clip.Maintain(false) && clip.Pending && clip.Remaining>0,"not expired");
            Assert(clip.Write("556677",oldSeq)==PrivateClipboard.Result.Changed && Read()=="012345","cancel stale retry");
            Assert(clip.Maintain(true) && Read()==null,"pause cleans");
            var other=new PrivateClipboard(hwnd);
            foreach(string s in new string[]{"1234","887766"}) {
                Assert(clip.Write("1234",PrivateClipboard.Version)==PrivateClipboard.Result.Copied,"initial");
                Assert(other.Write(s,PrivateClipboard.Version)==PrivateClipboard.Result.Copied,"user recopy");
                Assert(clip.Maintain(true) && !clip.Pending && Read()==s,"preserve later copy");
            }
            Assert(clip.Write("untrusted",PrivateClipboard.Version)==PrivateClipboard.Result.Failed && Read()=="887766","refuse non-code");
            if (args.Length>0 && args[0]=="--expiry") {
                Assert(clip.Write("000099",PrivateClipboard.Version)==PrivateClipboard.Result.Copied,"expiry setup");
                var clock=System.Diagnostics.Stopwatch.StartNew();
                Thread.Sleep(62000);
                Assert(clip.Maintain(false) && clip.Pending && Read()=="000099","kept past 60 seconds");
                Thread.Sleep(Math.Max(0,175000-(int)clock.ElapsedMilliseconds));
                Assert(clip.Maintain(false) && clip.Pending && Read()=="000099","still present after 175 seconds");
                Thread.Sleep(Math.Max(0,180500-(int)clock.ElapsedMilliseconds));
                Assert(clip.Maintain(false) && !clip.Pending && Read()==null,"180 second expiry");
            }
            other.Maintain(true);
            return 0;
        } catch(Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
