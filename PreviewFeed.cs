using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

// Fingerprints are useful only to the running instance. No message archive.
internal sealed class Fingerprints : IDisposable {
    readonly HMACSHA256 key=new HMACSHA256();
    public string Of(string text) {
        return Convert.ToBase64String(key.ComputeHash(Encoding.UTF8.GetBytes(text)));
    }
    public void Dispose() { key.Dispose(); }
}

internal sealed class DeliveryGate : IDisposable {
    readonly Fingerprints tokens=new Fingerprints();
    readonly Dictionary<string,Tuple<bool,DateTime>> recent=new Dictionary<string,Tuple<bool,DateTime>>();
    public bool Accept(string value,bool preview,DateTime now) {
        if (String.IsNullOrEmpty(value)) return false;
        foreach(var name in recent.Where(p=>(now-p.Value.Item2).TotalSeconds>=180).Select(p=>p.Key).ToList())
            recent.Remove(name);
        string id=tokens.Of(value);
        Tuple<bool,DateTime> prev;
        if (recent.TryGetValue(id,out prev) && (prev.Item1!=preview || (now-prev.Item2).TotalSeconds<8))
            return false;
        recent[id]=Tuple.Create(preview,now);
        return true;
    }
    public void Reset(){ recent.Clear(); }
    public void Dispose(){ Reset(); tokens.Dispose(); }
}

internal sealed class PreviewFeed : IDisposable {
    public enum Status { Waiting, Ready, Empty, Unavailable }
    public Status State { get; private set; }
    public bool HasBaseline { get; private set; }
    readonly string source;
    const int Limit=2*1024*1024;
    readonly JavaScriptSerializer serializer=new JavaScriptSerializer { MaxJsonLength=Limit,RecursionLimit=80 };
    readonly Fingerprints tokens=new Fingerprints();
    readonly HashSet<string> known=new HashSet<string>();
    readonly Queue<string> order=new Queue<string>();
    DateTime stamp, start, retry;
    long length;
    int failures;
    public PreviewFeed() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        @"Packages\Microsoft.YourPhone_8wekyb3d8bbwe\LocalState\StartMenu\StartMenuCompanion.json")) {}
    internal PreviewFeed(string path) { source=path; Reset(DateTime.UtcNow); }
    public void Reset(DateTime now) {
        known.Clear(); order.Clear(); failures=0;
        start=now; retry=stamp=DateTime.MinValue; length=-1;
        HasBaseline=false; State=Status.Waiting;
    }
    public void Dispose() { Reset(DateTime.UtcNow); tokens.Dispose(); }
    static object Get(Map m,string key) {object v;return m!=null && m.TryGetValue(key,out v)?v:null;}
    static string S(Map m,string key) {return Get(m,key) as string??"";}
    static IEnumerable<Map> Walk(object n) {
        Map m=n as Map;
        if (m!=null) {
            yield return m;
            foreach(var field in new[]{"columns","items","body"})
                foreach(var entry in Walk(Get(m,field))) yield return entry;
        } else {
            var a=n as object[];
            if(a!=null)foreach(var x in a) foreach(var child in Walk(x)) yield return child;
        }
    }
    // A grouped message may append a page indicator (e.g. 1/2) after
    // the time. Never treat a sender name or a page number as the time.
    internal static string AgeHeading(string[] headings) {
        if (headings==null) return null;
        int first=Array.FindIndex(headings,h=>!String.IsNullOrWhiteSpace(h));
        if(first<0) return null;
        for(int i=headings.Length-1;i>first;--i) {
            var value=Regex.Replace(headings[i]??"", @"[\u200e\u200f\u200b\u2066-\u2069]","").Trim();
            if(value.Length==0 || Regex.IsMatch(value,@"\A\d{1,4}\s*[/／⁄]\s*\d{1,4}\z")) continue;
            return value;
        }
        return null;
    }
    static bool Fresh(string age) {
        var x=Regex.Replace(age,@"[\s\u200e\u200f]","").ToLowerInvariant();
        return Regex.IsMatch(x,@"^(?:现在|刚刚|刚才|刚收到|刚刚收到|justnow|now|momentsago|<1min|0分钟前|[0-5]?\d(?:秒前|seconds?ago|sago))$");
    }
    // A valid snapshot establishes a baseline even when there are no message cards.
    // A partial write does not advance the baseline or mark anything as read.
    internal string Scan(string json,DateTime written,DateTime now) {
        var root=serializer.DeserializeObject(json) as Map;
        if(root==null || !(Get(root,"body") is object[])) throw new InvalidDataException();
        bool eligible=HasBaseline && written>start && written>=stamp &&
            written>=now.AddSeconds(-30) && written<=now.AddSeconds(2);
        var incoming=new List<string>();
        string code=null;
        foreach(var node in Walk(root)) {
            var pv=Get(node,"preview") as Map;
            if(pv==null)continue;
            string url=S(Get(node,"selectAction") as Map,"url");
            if(!url.StartsWith("ms-phone:",StringComparison.OrdinalIgnoreCase)
                || url.Split('?')[0].IndexOf("messages",StringComparison.OrdinalIgnoreCase)<0)continue;
            var parts=Walk(pv).Where(x=>S(x,"customStyle")=="previewBody" && S(x,"type")=="TextBlock")
                .Select(x=>S(x,"text").Trim()).Where(x=>x.Length>0).ToArray();
            if(parts.Length==0) continue;
            string id=tokens.Of(String.Join("\n",parts));
            incoming.Add(id);
            if (!eligible || code!=null || known.Contains(id)) continue;
            var heading=AgeHeading(Walk(pv).Where(x=>S(x,"customStyle")=="previewHeading")
                .Select(x=>S(x,"text")).ToArray());
            if (heading!=null && Fresh(heading)) code=OtpParser.FromToast(parts);
        }
        foreach(var id in incoming) {
            if (known.Add(id)) order.Enqueue(id);
            while(order.Count>256) known.Remove(order.Dequeue());
        }
        HasBaseline=true;
        State=incoming.Count>0 ? Status.Ready : Status.Empty;
        return code;
    }
    public string Poll(DateTime now) {
        if(now<retry) return null;
        try {
            var stat=new FileInfo(source);
            if(!stat.Exists || stat.Length<2 || stat.Length>Limit || (stat.Attributes & FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException();
            var updated=stat.LastWriteTimeUtc;
            long size=stat.Length;
            if(failures==0 && updated==stamp && size==length) return null;
            byte[] bytes=new byte[(int)size];
            using(var f=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
                int off=0;
                while(off<bytes.Length) {
                    int n=f.Read(bytes,off,bytes.Length-off);
                    if(n<=0)throw new EndOfStreamException();
                    off+=n;
                }
                if(f.Length!=size)throw new InvalidDataException();
            }
            stat.Refresh();
            if(!stat.Exists || stat.Length!=size || stat.LastWriteTimeUtc!=updated) throw new InvalidDataException();
            string json=new UTF8Encoding(false,true).GetString(bytes).TrimStart('\ufeff');
            string code=Scan(json,updated,now);
            stamp=updated; length=size; failures=0;
            return code;
        } catch (Exception) {
            // Phone Link may replace its file or write it in stages. Don't log inputs.
            if(++failures>=3) {
                State=Status.Unavailable;
                retry=now.AddMilliseconds(750);
            }
            return null;
        }
    }
}
