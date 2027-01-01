using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

internal sealed class PhoneEvent {
    internal DateTime At;
    internal uint Id;
    internal Func<IList<string>> Read;
    internal const string Family = "Microsoft.YourPhone_8wekyb3d8bbwe";
    internal static bool FromPhone(string family, string id) {
        if (!String.IsNullOrEmpty(family)) return String.Equals(family, Family, StringComparison.OrdinalIgnoreCase);
        return id != null && id.StartsWith(Family+"!", StringComparison.OrdinalIgnoreCase);
    }
}

internal sealed class FreshEvents : IDisposable {
    readonly Fingerprints tokens=new Fingerprints();
    public void Dispose() { seen.Clear(); recent.Clear(); tokens.Dispose(); }
    sealed class Observation {
        public DateTime Until, Next;
        public bool HasText;
        public readonly HashSet<string> Handled = new HashSet<string>();
    }
    readonly Dictionary<Tuple<uint,DateTime>,Observation> seen = new Dictionary<Tuple<uint,DateTime>,Observation>();
    readonly Dictionary<string,DateTime> recent = new Dictionary<string,DateTime>();
    DateTime start, newest;
    public void Reset(DateTime time) { start = newest = time; seen.Clear(); recent.Clear(); }
    internal sealed class Outcome { public DateTime At; public bool Received, HasText, Repeated; public string Code; }
    public Outcome Scan(IEnumerable<PhoneEvent> events, DateTime now) {
        var result = new Outcome();
        foreach (var key in seen.Where(k => k.Value.Until <= now).Select(k => k.Key).ToList()) seen.Remove(key);
        foreach (var key in recent.Where(k => k.Value <= now).Select(k => k.Key).ToList()) recent.Remove(key);
        foreach (var item in events.OrderBy(e=>e.At).ThenBy(e=>e.Id)) {
            if (item.At <= start || item.At < newest || item.At > now.AddSeconds(2) || item.At < now.AddSeconds(-30)) continue;
            var key=Tuple.Create(item.Id,item.At);
            Observation sample;
            bool fresh=!seen.TryGetValue(key,out sample);
            if (fresh) {
                sample = new Observation {Until=now.AddSeconds(40)};
                seen.Add(key,sample);
            } else if (sample.Next>now) continue;
            // An iPhone notification may initially have only a header. The same
            // notification can later gain text or a new code under the same ID.
            IList<string> text = item.Read();
            bool hasText = text!=null && text.Any(t=>!String.IsNullOrWhiteSpace(t));
            string code = hasText ? OtpParser.FromToast(text) : null;
            sample.Next=now.AddMilliseconds(code==null ? 500 : 1500);
            bool changed=hasText && !sample.HasText;
            sample.HasText=hasText;
            if (code==null && !fresh && !changed) continue;
            string token=code==null?null:tokens.Of(code);
            if (token!=null && !sample.Handled.Add(token)) continue;
            result.Received=true;
            result.HasText=hasText;
            if (code==null) continue;
            if (recent.ContainsKey(token)) {result.Repeated=true;continue;}
            newest = item.At;
            // Suppress immediate duplicate deliveries only. A resend can carry
            // the same number. Keep the clipboard's 180 s lifetime independent.
            recent[token] = now.AddSeconds(8);
            result.At = item.At;
            result.Code = code;
        }
        return result;
    }
}

internal static class PhoneFeed {
    static UserNotificationListener Listener { get { return UserNotificationListener.Current; } }
    internal static bool Permitted { get { return Listener.GetAccessStatus()==UserNotificationListenerAccessStatus.Allowed; } }
    internal static async Task<bool> Request() {
        if (Permitted) return true;
        var status = await Finish(Listener.RequestAccessAsync(), 90);
        return status==UserNotificationListenerAccessStatus.Allowed;
    }
    static async Task<T> Finish<T>(IAsyncOperation<T> op,int seconds) {
        try {
            DateTime until=DateTime.UtcNow.AddSeconds(seconds);
            while(op.Status==AsyncStatus.Started) {
                if (DateTime.UtcNow>until) { op.Cancel(); throw new TimeoutException(); }
                await Task.Delay(35);
            }
            return op.GetResults();
        } finally { try { op.Close(); } catch {} }
    }
    // No access to notification text until the package AND timestamp checks pass.
    internal static async Task<List<PhoneEvent>> Fetch() {
        var all = await Finish(Listener.GetNotificationsAsync(NotificationKinds.Toast), 6);
        var result = new List<PhoneEvent>();
        foreach (UserNotification n in all) {
            try {
                var a=n.AppInfo;
                if (a==null) continue;
                string family=null;
                try { family=a.PackageFamilyName; } catch {}
                if (!PhoneEvent.FromPhone(family,String.IsNullOrEmpty(family) ? a.AppUserModelId : null)) continue;
                var entry=n;
                result.Add(new PhoneEvent { Id=n.Id, At=n.CreationTime.UtcDateTime, Read=delegate {
                    try {
                        var visual=entry.Notification.Visual;
                        var binding=visual.GetBinding(KnownNotificationBindings.ToastGeneric) ?? visual.Bindings.FirstOrDefault();
                        return binding==null ? null : binding.GetTextElements().Select(x=>x.Text).ToArray();
                    } catch { return null; }
                }});
            } catch (Exception) { /* a dismissed toast may no longer have metadata */ }
        }
        return result;
    }
}
