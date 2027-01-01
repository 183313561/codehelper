using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

// The automatic path never reads clipboard contents. Only a deliberate click
// on the manual extraction button can invoke ExtractOnce.
internal sealed class PrivateClipboard {
    internal const int LifetimeSeconds = 180;
    const uint Unicode = 13;
    readonly IntPtr window;
    uint sequence;
    DateTime expiry;
    readonly uint exclude = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    readonly uint history = RegisterClipboardFormat("CanIncludeInClipboardHistory");
    readonly uint sync = RegisterClipboardFormat("CanUploadToCloudClipboard");

    public PrivateClipboard(IntPtr owner) {
        if (owner == IntPtr.Zero) throw new ArgumentException("owner");
        window = owner;
    }
    public bool Pending { get { return sequence != 0; } }
    public int Remaining { get { return Math.Max(0, (int)Math.Ceiling((expiry - DateTime.UtcNow).TotalSeconds)); } }
    public static uint Version { get { return GetClipboardSequenceNumber(); } }
    public string ExtractOnce(out uint version) {
        version=Version;
        if (!OpenClipboard(window)) throw new InvalidOperationException();
        try {
            if (version!=Version || GetClipboardOwner()==window) return null;
            IntPtr data=GetClipboardData(Unicode);
            if(data==IntPtr.Zero) return null;
            int limit=(int)Math.Min(2049UL,GlobalSize(data).ToUInt64()/2);
            IntPtr p=GlobalLock(data);
            if(p==IntPtr.Zero) return null;
            try {
                int length=0;
                while(length<limit && Marshal.ReadInt16(p,2*length)!=0) ++length;
                if(length==0 || length==limit) return null;
                return OtpParser.Extract(Marshal.PtrToStringUni(p,length));
            } finally {GlobalUnlock(data);}
        } finally {CloseClipboard();}
    }

    static IntPtr Allocate(byte[] bytes) {
        IntPtr handle = GlobalAlloc(0x0042, new UIntPtr((uint)bytes.Length));
        if (handle == IntPtr.Zero) throw new OutOfMemoryException();
        IntPtr ptr = GlobalLock(handle);
        if (ptr == IntPtr.Zero) { GlobalFree(handle); throw new OutOfMemoryException(); }
        try { Marshal.Copy(bytes, 0, ptr, bytes.Length); }
        finally { GlobalUnlock(handle); }
        return handle;
    }
    public enum Result { Copied, Busy, Changed, Failed }
    public Result Write(string code, uint expected) {
        if (!Regex.IsMatch(code ?? "", @"\A[0-9]{4,8}\z")) return Result.Failed;
        uint[] formats = { exclude, history, sync, Unicode };
        if (Array.IndexOf(formats, 0u) >= 0) return Result.Failed;
        IntPtr[] blocks = new IntPtr[4];
        try {
            for (int i = 0; i < 3; i++) blocks[i] = Allocate(new byte[4]);
            blocks[3] = Allocate(Encoding.Unicode.GetBytes(code + "\0"));
            bool wrote = false;
            if (!OpenClipboard(window)) return Result.Busy;
            try {
                if (Version != expected) return Result.Changed;
                if (!EmptyClipboard()) return Result.Failed;
                sequence = 0;
                // Install privacy markers BEFORE the text. Abort if any marker fails.
                for (int i = 0; i < formats.Length; i++) {
                    if (SetClipboardData(formats[i], blocks[i]) == IntPtr.Zero) {
                        EmptyClipboard();
                        return Result.Failed;
                    }
                    blocks[i] = IntPtr.Zero;
                }
                wrote = true;
                expiry = DateTime.UtcNow.AddSeconds(LifetimeSeconds);
                return Result.Copied;
            } finally {
                CloseClipboard();
                // Windows can add synthesized text formats at CloseClipboard.
                if (wrote) sequence = Version;
            }
        } finally {
            foreach (IntPtr ptr in blocks) if (ptr != IntPtr.Zero) GlobalFree(ptr);
        }
    }
    // false means the clipboard is busy and cleanup should be retried.
    public bool Maintain(bool now) {
        if (!Pending) return true;
        if (Version != sequence || GetClipboardOwner() != window) { sequence = 0; return true; }
        if (!now && DateTime.UtcNow < expiry) return true;
        expiry = DateTime.MinValue;
        if (!OpenClipboard(window)) return false;
        try {
            if (Version == sequence && GetClipboardOwner() == window && !EmptyClipboard()) return false;
            sequence = 0;
            return true;
        } finally { CloseClipboard(); }
    }

    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern uint RegisterClipboardFormat(string fmt);
    [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern bool EmptyClipboard();
    [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
    [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint format, IntPtr data);
    [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint format);
    [DllImport("kernel32.dll")] static extern UIntPtr GlobalSize(IntPtr handle);
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr handle);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr handle);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr handle);
}
