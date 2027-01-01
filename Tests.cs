using System;
using System.Linq;
using System.Web.Script.Serialization;
using System.Collections.Generic;

internal class Tests {
    static int total, failed;
    static void Check(bool value,string title) {
        ++total;
        if (!value) { ++failed; Console.WriteLine("FAIL "+title); }
    }
    static void Example(string text,string expected=null) {
        var actual=OtpParser.Extract(text);
        Check(actual==expected,text+" => "+(actual??"<skip>")+" expected "+(expected??"<skip>"));
    }
    static string Json(string age, string[] messages, bool asMessage=true, string style="previewBody", string page=null) {
        var js = new JavaScriptSerializer();
        var entries=messages.Select(x=>new {
            type="ColumnSet", selectAction=new { url=asMessage?"ms-phone://open/recent/messages?item=a":"ms-phone://open/recent/calls?item=a" },
            preview=new { body=new object[] {
                new {columns=new object[]{new {items=new object[]{new {type="TextBlock",customStyle="previewHeading",text="测试账号"}}}}},
                new {columns=new object[]{new {items=new object[]{new {type="TextBlock",customStyle=style,text=x}}}}},
                new {columns=new object[]{new {items=new object[]{new {type="TextBlock",customStyle="previewHeading",text=age}}}}},
                page==null ? null : new { columns=new object[]{new {items=new object[]{new {type="TextBlock",customStyle="previewHeading",horizontalAlignment="Right",text=page}}}}}
            }}
        }).ToArray();
        return js.Serialize(new {body=new object[]{new {items=entries}}});
    }
    static void TestHeadings() {
        Func<string[],string> age=PreviewFeed.AgeHeading;
        Check(age(new[] { "CardA", "2h" }) == "2h", "classic heading");
        Check(age(new[] { "CardA", "2h", "1/2" }) == "2h", "ascii page suffix ignored");
        Check(age(new[] { "CardA", "2h", "1／2" }) == "2h", "fullwidth page suffix ignored");
        Check(age(new[] { "CardA", "2h", "", "" }) == "2h", "empty tails ignored");
        Check(age(new[] { "CardA", "2h", "1/2", "" }) == "2h", "page suffix before empty tail ignored");
        Check(age(new[] { "现在" })==null, "name alone cannot be time");
        Check(age(new[] { "现在", "1/2" })==null, "name with counter but no age");
        Check(age(new[] { "CardA","" })==null, "empty time slot");
        Check(age(new[] { "CardA","现在","unknown" })=="unknown", "unrecognized tail preserved");
        Check(age(new[] { "CardA","现在","\u200e 1 / 3 \u200f" })=="现在", "direction marks");
        Check(age(new[] { "CardA","现在","２ ／ ４" })=="现在", "wide digits");
        Check(age(null)==null && age(new string[0])==null, "empty heading list");
        var t=DateTime.UtcNow;
        using(var feed=new PreviewFeed("test")) {
            feed.Reset(t);
            var n=t.AddSeconds(1);
            Func<string,string> scan=json=>feed.Scan(json,n,n);
            Check(scan(Json("现在",new[]{"验证码 006071"},page:"1/2"))==null,"grouped history skipped");
            Check(scan(Json("现在",new[]{"验证码 006072"},page:"1/2"))=="006072","grouped hot message");
            Check(scan(Json("现在",new[]{"验证码 006072"},page:"2/2"))==null,"changing page does not duplicate");
            Check(scan(Json("昨天",new[]{"验证码 006073"},page:"2/3"))==null,"stale page ignored");
            Check(scan(Json("3 分钟前",new[]{"验证码 006074"},page:"1/3").Replace("测试账号","现在"))==null,"sender spoof ignored");
            Check(scan(Json("未知",new[]{"验证码 006075"},page:"1/4"))==null,"unknown time ignored");
            Check(scan(Json("现在",new[]{"订单号 006076"},page:"1/3"))==null,"other number ignored");
            Check(scan(Json("现在",new[]{"验证码 006077"},false,page:"1/3"))==null,"other type ignored");
            Check(scan(Json("现在",new[]{"验证码 006078，验证码 006079"},page:"2/3"))==null,"ambiguous ignored");
            Check(scan(Json("10 秒前",new[]{"验证码 006080"},page:"1／3"))=="006080","wide slash with seconds");
        }
    }
    static void TestGroupedBatches() {
        var t=DateTime.UtcNow;
        string[] ages={"现在","just now","刚刚","1 秒前","now","刚才","2 seconds ago","刚收到"};
        string[] pages={null,"1/2"," 2 / 3 ","1／4","\u200e2/5\u200f","９ ／ １０","1⁄3","12/23","\u20661/3\u2069",""};
        string[] stale={"1 分钟前","5 minutes ago","未知","昨天","08:12","过期","60 秒前",""};
        using(var f=new PreviewFeed("test")) {
            for(int batch=0; batch<10;batch++) {
                f.Reset(t);
                var n=t.AddSeconds(1);
                Func<string,string> scan=json=>f.Scan(json,n,n);
                Check(scan(Json("现在",new[]{"验证码 398821"},page:"1/4"))==null,"batch baseline");
                for(int i=0;i<100;i++) {
                    string textID="simulation-"+batch+"-"+i+" ";
                    string value=(batch*100+i).ToString("D"+(4+(i/10)%5));
                    string msg=textID+(i%2==0 ? "登录验证码为 " : "Your verification code is ")+value;
                    string page=pages[(i+batch)%pages.Length], when=ages[i%ages.Length];
                    string label=" batch "+batch+" case "+i;
                    Check(scan(Json(when,new[]{msg},page:page))==value,"new"+label);
                    Check(scan(Json("现在",new[]{msg},page:"3/5"))==null,"redraw"+label);
                    Check(scan(Json(stale[i%stale.Length],new[]{textID+"校验码 155811"},page:page))==null,"old"+label);
                    Check(scan(Json(when,new[]{textID+"订单号 991012"},page:page))==null,"order"+label);
                    n=n.AddMilliseconds(250);
                }
            }
        }
    }
    static void PreviewTests() {
        var t=DateTime.UtcNow;
        using(var gate = new DeliveryGate()) {
            Check(gate.Accept("EVT-A", true, t), "first preview accepted");
            Check(!gate.Accept("EVT-A", false, t), "simultaneous cross source suppressed");
            Check(gate.Accept("EVT-B", true, t), "different value immediately accepted");
            Check(!gate.Accept("EVT-B", true, t.AddSeconds(7)), "same source suppressed within 8s");
            Check(gate.Accept("EVT-B", true, t.AddSeconds(8)), "same source accepted at 8s");
            Check(gate.Accept("EVT-C", false, t.AddSeconds(16)), "second source first accepted");
            Check(!gate.Accept("EVT-C", true, t.AddSeconds(195)), "cross source suppressed within 180s");
            Check(gate.Accept("EVT-C", true, t.AddSeconds(196)), "cross source accepted at 180s");
            Check(gate.Accept("EVT-D", true, t.AddSeconds(196)), "cross source baseline accepted");
            Check(gate.Accept("EVT-D", false, t.AddSeconds(377)), "cross source accepted after 180s");
            gate.Reset();
            Check(gate.Accept("EVT-D", false, t.AddSeconds(377)), "reset clears dedup state");
            Check(!gate.Accept(null,true,t.AddSeconds(377)), "null ignored");
        }
        using (var feed=new PreviewFeed("test")) {
            feed.Reset(t);
            var n=t.AddSeconds(1);
            Func<string,string> scan=json=>feed.Scan(json,n,n);
            var a="【甲】验证码 000071";
            var b="【乙】验证码 007281";
            var c="【丙】验证码 004287";
            Check(scan(Json("现在",new[]{a}))==null && feed.HasBaseline,"baseline ignored");
            Check(scan(Json("1 秒前",new[]{a}))==null,"age-only update ignored");
            Check(scan(Json("现在",new[]{b,a}))=="007281","hot card including leading zeros");
            Check(scan(Json("刚刚",new[]{a,b}))==null,"card reordering ignored");
            Check(scan(Json("现在",new string[0]))==null && feed.State==PreviewFeed.Status.Empty,"empty update");
            Check(scan(Json("现在",new[]{b}))==null,"reappearing text ignored");
            Check(scan(Json("现在",new[]{c},false))==null,"call ignored");
            Check(scan(Json("现在",new[]{c},true,"previewHeading"))==null,"header ignored");
            Check(scan(Json("just now",new[]{c}))=="004287","English label");
            Check(scan(Json("3 分钟前",new[]{"验证码 876122"}))==null,"stale ignored");
            Check(scan(Json("现在",new[]{"验证码 876122"}))==null,"age change on stale card");
            Check(scan(Json("未知",new[]{"验证码 258144"}))==null,"unrecognized age");
            Check(scan(Json("现在",new[]{"订单号 815426"}))==null,"plain number");
            Check(scan(Json("现在",new[]{"验证码 015522，验证码 038852"}))==null,"ambiguous");
            Check(scan(Json("2 秒前",new[]{"验证码 098327","验证码 998111"}))=="098327","first recent card");
            Check(scan(Json("现在",new[]{"验证码 998111"}))==null,"other card not replayed");
            Check(feed.Scan(Json("现在",new[]{"验证码 661224"}),t,n)==null,"written before activation");
            Check(feed.Scan(Json("现在",new[]{"验证码 631997"}),n,n.AddSeconds(80))==null,"stale file");
            feed.Reset(t);
            Check(!feed.HasBaseline && feed.State==PreviewFeed.Status.Waiting,"reset");
            Check(scan(Json("现在",new[]{c}))==null,"unlock ignores existing");
            Check(scan(Json("现在",new[]{b,c}))=="007281","new after unlock");
        }
    }
    static void TestNotices() {
        Check(NoticeOptions.Parse(null)==NoticeMode.SystemToast,"default system notification");
        Check(NoticeOptions.Parse(" ")==NoticeMode.SystemToast,"empty default");
        Check(NoticeOptions.Parse("invalid")==NoticeMode.SystemToast,"invalid default");
        Check(NoticeOptions.Parse("banner")==NoticeMode.Banner,"banner parsed");
        Check(NoticeOptions.Parse("\t BANNER\n")==NoticeMode.Banner,"banner whitespace");
        Check(NoticeOptions.Parse(" Off ")==NoticeMode.Off,"off parsed");
        Check(NoticeOptions.Parse(" System ")==NoticeMode.SystemToast,"system parsed");
        Check(NoticeOptions.SaveName(NoticeMode.SystemToast)=="system","system written");
        Check(NoticeOptions.SaveName(NoticeMode.Banner)=="banner","banner written");
        Check(NoticeOptions.SaveName(NoticeMode.Off)=="off","off written");
        foreach (NoticeMode mode in Enum.GetValues(typeof(NoticeMode))) {
            Check(NoticeOptions.Parse(NoticeOptions.SaveName(mode))==mode,"round-trip "+mode);
        }
        foreach (bool sample in new[]{false,true}) foreach (bool test in new[]{false,true}) {
            var doc=new System.Xml.XmlDocument();
            doc.LoadXml(SystemNotice.Template(sample,test));
            Check(doc.SelectNodes("/toast/visual/binding[@template='ToastGeneric']/text").Count==2,"valid toast layout");
            Check(doc.SelectSingleNode("/toast/audio[@silent='true']")!=null,"silent");
            Check(doc.SelectNodes("//actions|//input|//@launch").Count==0,"no input or command");
            Check(!System.Text.RegularExpressions.Regex.IsMatch(doc.InnerText,@"\d{4,}"),"no codes in system notification");
            Check(doc.InnerText.Contains(sample?"系统通知预览":test?"测试码已复制":"验证码已复制"),"accurate toast title");
        }
    }
    static int Main() {
        Example("【星云云盘】您尾号3921的账号正在登录，验证码：007419，5分钟内有效。如非本人操作请致电400-000-0123。","007419");
        Example("【北极星支付】尾号8804卡消费1280.00元，0392为您的动态验证码，请勿向他人泄露。","0392");
        Example("【蓝海商城】订单904812736510支付4599元待确认，您的安全校验码是00814279，10分钟内有效。","00814279");
        Example("【青藤银行】您尾号5510账户于本月转账2500.00元，订单号84920173，详询202-555-0198。");
        Example("【云杉测试】您的登录验证码为847，请在页面输入完成校验。");
        Example("【白桦系统】您的登录验证码为629405813，请在页面输入完成校验。");
        Example("【海风邮件】您的验证码是AB472905，请勿转发给他人。");
        Example("【松果账号】登录验证码：583920，换绑验证码：741068，请按当前页面提示填写。");
        Example("[Northwind Shop] Order #74920183 for $1299.00. Your verification code is 004819. Do not share it.","004819");
        Example("0074 is your one-time passcode to verify card ending in 6192. Expires in 5 minutes.","0074");
        Example("Use security code 3948102 to confirm sign-in. Order 58201947. Call 12025550199 if this was not you.","3948102");
        Example("Card ending in 4821 was charged USD 2450.00 for Order 9031482. Questions? Call 202-555-0142.");
        Example("[Maple Books] Your promo code is 361748 for your next order of $1200.00 or more.");
        Example("Your login OTP is 614829 and your transfer OTP is 930417. Enter the code matching your screen.");
        Example("Order 275914: your verification code is 05318, call 202-555-0166.","05318");
        Example("【测试】验证码 012345，5 分钟内有效。","012345");
        Example("【示例】验证码为：０４８６。","0486");
        Example("您的验证码是【100089】请勿告诉他人。","100089");
        Example("【示例】12025550123，验证码为0098","0098");
        Example("123456是您的登录验证码","123456");
        Example("59999 是你的 Apple ID 验证码。","59999");
        Example("您的驗證碼為 01987。","01987");
        Example("Your Example code is: 024600","024600");
        Example("080080 is your Example verification code.","080080");
        Example("Your OTP: 007740.","007740");
        Example("Your OTP is 202-555-0177");
        Example("验证码：12345-6789");
        Example("短信验证码 12025550124");
        Example("验证码 4399.00元");
        Example("验证码：1984元");
        Example("请勿泄露验证码。客服电话 202-555-0165");
        Example("验证码 1234 或 5678");
        Example("验证码：123456/987654");
        Example("你的验证码是 3486，有效期600秒","3486");
        Example("【示例】验证码：0000。验证码 0000。","0000");
        Example("验证码：b234567");
        Example("123456 is your discount code");
        Example("Your order code is 193439");
        Example("验证码已发给尾号7745，请注意查收。");
        Example("账户余额123456，操作完成");
        Example("快递取件码 8129");
        Example("https://example.invalid/otp/123456");
        Example("000044");
        Example(null);
        Example(new string('z',2500));
        Check(OtpParser.FromToast(new[]{"10086","验证码：012345，30 秒内有效"})=="012345","sender");
        Check(OtpParser.FromToast(new[]{"信息","106999","【模拟】验证码为 0009"})=="0009","mirrored");
        Check(OtpParser.FromToast(new[]{"验证码","0076"})=="0076","split");
        Check(OtpParser.FromToast(new[]{"99999","验证码已发送"})==null,"sender ignored");
        Check(OtpParser.FromToast(new[]{"验证码 111111","验证码 222222"})==null,"fields disagree");
        Console.WriteLine("Parser: "+(total-failed)+"/"+total);
        Check(PhoneEvent.FromPhone("Microsoft.YourPhone_8wekyb3d8bbwe",""),"correct family");
        Check(PhoneEvent.FromPhone(null,"Microsoft.YourPhone_8wekyb3d8bbwe!App"),"correct AUMID");
        Check(!PhoneEvent.FromPhone("Other","Microsoft.YourPhone_8wekyb3d8bbwe!App"),"package mismatch");
        Check(!PhoneEvent.FromPhone(null,"Microsoft.YourPhone_8wekyb3d8bbwe_fake!App"),"imitation");
        Check(!PhoneEvent.FromPhone(null,null),"unknown source");
        var t=DateTime.UtcNow;
        var f = new FreshEvents();
        f.Reset(t);
        int reads=0;
        Func<uint,int,string,PhoneEvent> evt = (i,dt,s) => new PhoneEvent { At=t.AddSeconds(dt),Id=i,Read=delegate{++reads;return new[]{s};}};
        var one=evt(1,1,"验证码 9999");
        Check(!f.Scan(new[]{evt(0,-2,"验证码 4567"),evt(0,0,"验证码 5555")},t).Received && reads==0,"ignore history");
        Check(f.Scan(new[]{one},t.AddSeconds(2)).Code=="9999","first");
        Check(!f.Scan(new[]{one},t.AddSeconds(3)).Received,"same event");
        Check(f.Scan(new[]{evt(2,2,"验证码 9999")},t.AddSeconds(3)).Code==null,"redelivery");
        Check(f.Scan(new[]{evt(4,4,"OTP: 000099"),evt(3,3,"验证码 000088")},t.AddSeconds(5)).Code=="000099","latest");
        Check(f.Scan(new[]{evt(5,3,"验证码 7777")},t.AddSeconds(5)).Code==null,"late older event");
        Check(f.Scan(new[]{evt(4,6,"验证码 8888")},t.AddSeconds(7)).Code=="8888","reused ID");
        Check(!f.Scan(new[]{evt(8,7,"验证码 2323")},t.AddSeconds(60)).Received,"stale");
        Check(!f.Scan(new[]{evt(8,77,"验证码 0123")},t.AddSeconds(60)).Received,"future");
        f.Reset(t.AddSeconds(90));
        Check(!f.Scan(new[]{evt(9,87,"验证码 4567")},t.AddSeconds(91)).Received,"unlock baseline");
        Check(f.Scan(new[]{evt(10,91,null)},t.AddSeconds(92)).HasText==false,"hidden");
        Check(f.Scan(new[]{evt(11,92,"OTP 9999")},t.AddSeconds(93)).Code=="9999","valid later repeat");
        Check(f.Scan(new[]{evt(12,93,"订单 555555")},t.AddSeconds(94)).Code==null,"no keyword");
        f.Reset(t);
        Check(f.Scan(new[]{evt(40,1,null)},t.AddSeconds(1)).Code==null,"empty toast");
        Check(f.Scan(new[]{evt(40,1,"验证码 012345")},t.AddSeconds(2)).Code=="012345","late text same ID and time");
        Check(f.Scan(new[]{evt(40,1,"验证码 654321")},t.AddSeconds(4)).Code=="654321","updated toast same ID/time");
        Check(!f.Scan(new[]{evt(40,1,"验证码 012345")},t.AddSeconds(15)).Received,"same toast cannot replay");
        Check(f.Scan(new[]{evt(41,16,"验证码 012345")},t.AddSeconds(16)).Code=="012345","legitimate resend after 8s");
        Check(f.Scan(new[]{evt(42,17,"验证码 012345")},t.AddSeconds(17)).Repeated,"cross-toast immediate duplicate");
        Check(f.Scan(new[]{evt(43,18,"信息")},t.AddSeconds(18)).Code==null,"header only");
        Check(f.Scan(new[]{evt(43,18,"验证码：0042")},t.AddSeconds(19)).Code=="0042","body after header");
        PreviewTests();
        TestHeadings();
        TestNotices();
        TestGroupedBatches();
        Console.WriteLine("Overall: "+(total-failed)+"/"+total);
        return failed==0?0:1;
    }
}
