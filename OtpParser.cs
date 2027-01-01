using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

internal static class OtpParser {
    const string Cn = @"(?:驗證碼|验证码|校验码|校驗碼|动态码|动态密码|一次性密码|安全码|登录码|登入碼|确认码|認證碼|认证码)";
    const string En = @"(?<![a-z])(?:(?:verification|security|authentication|confirmation|sign[ -]?in|login|access|one[ -]?time|pass|reset|auth|2fa|validation|temporary)[ -]?(?:code|password|passcode)|otp|2fa)(?![a-z])";
    const string Hint = @"(?:" + Cn + "|" + En + ")";
    const string Gap = @"[\s:：,，#=“”'""【】\[\]()（）<>《》\-]{0,10}";
    const string Number = @"(?<![a-z0-9_])(?<n>[0-9]{4,8})(?![a-z0-9_])";
    const string Brand = @"(?:[a-z][a-z0-9.'_-]{0,18}\s+){0,4}";
    const string ZhLead = @"(?:是|为|為)\s*(?:您|你)?的?\s*(?:[\p{L}][\p{L}0-9 ._-]{0,20}?)?";
    const string Generic = @"(?<![a-z])your\s+(?!(?:promo|discount|coupon|gift|postal|zip|order|invite|referral|tracking|pickup|area|product)\b)" + Brand + @"code\s+is\b";
    static Regex Make(string s) {
        return new Regex(s, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(80));
    }
    static readonly Regex Before = Make(@"(?:" + Hint + Gap + @"(?:(?:为|為|是|is\b|is your\b)" + Gap + @")?|" + Generic + Gap + ")" + Number);
    static readonly Regex After = Make(Number + Gap + @"(?:" + ZhLead + Cn + @"|(?:is|as)\s+(?:(?:your|the|a)\s+)?" + Brand + @"(?:" + En + @"|code\b)|" + Hint + @")");
    static readonly Regex InvalidLeft = Make(@"(?:[\d][.,\-:/]|[￥$¥€£+]|订单号?|尾号|金额|客服|电话|拨打|取件码|快递码|订单编号|order|ending in|call|promo|coupon|tracking|zip|uid|usd|cny|rmb|https?://[^\s]*)\s*[:#]?\s*$");
    static readonly Regex InvalidRight = Make(@"^\s*(?:[./:\-]\s*[0-9]|,\d{3}\b|元|块|美元|[￥$¥€£%]|分钟|小时|秒|年|月|日|(?:或|和|or\b|及|、|,|/)?\s*[0-9]{4,8}(?!\d))");
    static readonly Regex Other = Make(@"(?:优惠码|折扣码|邮编|取件码|提货码|快递码|取餐码|邀请码|promo|discount|coupon|postal|zip|gift|pickup|referral|invite)\s*(?:code)?\s*(?:is|为|是)?[\s#:=]*$");
    public static string Extract(string s) {
        if (String.IsNullOrWhiteSpace(s) || s.Length > 2048) return null;
        try {
            s = s.Normalize(NormalizationForm.FormKC).Replace("\u200B","").Replace("\u200E","").Replace("\u200F","");
            var found = new HashSet<string>();
            foreach (var re in new[] {Before, After}) {
                foreach (Match m in re.Matches(s)) {
                    Group g = m.Groups["n"];
                    string left = s.Substring(0,g.Index);
                    string right = s.Substring(g.Index+g.Length);
                    if (InvalidLeft.IsMatch(left) || Other.IsMatch(left) || InvalidRight.IsMatch(right)) continue;
                    if (m.Index == g.Index && Regex.IsMatch(m.Value, @"(?i)\b(promo|discount|coupon|gift|postal|zip|order|invite|referral|tracking|area|pickup|product)\b")) continue;
                    found.Add(g.Value);
                }
            }
            if (found.Count == 1) foreach (var value in found) return value;
        } catch (ArgumentException) {} catch (RegexMatchTimeoutException) {}
        return null;
    }

    // Title and body are separate fields. Do not join a sender/short number
    // from the title to a keyword at the beginning of a message.
    public static string FromToast(IList<string> parts) {
        string result = null;
        for (int i = 0; i < parts.Count; ++i) {
            string t = parts[i] ?? "";
            string v = Extract(t);
            if (v == null && i+1 < parts.Count && t.Length < 90 && Regex.IsMatch(t, @"(?:验证码|驗證碼|校验码|动态码|verification code|security code|OTP)\s*[:：]?\s*$", RegexOptions.IgnoreCase))
                v = Extract(t + " " + parts[i+1]);
            if (v == null) continue;
            if (result != null && result != v) return null;
            result = v;
        }
        return result;
    }
}
