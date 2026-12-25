using System;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using Microsoft.Web.WebView2.Core;

namespace HoYoGet;

internal record Role(string Biz,string Uid,string Name,string Level,string Region,string Server)
{
    public string Title => Biz=="hk4e_cn"?"原神":"绝区零";
    public string Icon => $"pack://application:,,,/assets/{Biz}.ico";
    public string Detail => Uid==""?Name:$"{Name}   ·   Lv.{Level}   ·   {Server}   ·   UID {Uid}";
    public bool Available => Uid!="" && Region!="";
    public string Link(string key)
    {
        var k=Uri.EscapeDataString(key);
        var region=Uri.EscapeDataString(Region);
        const string common="authkey_ver=1&sign_type=2&auth_appid=webview_gacha&win_mode=fullscreen&no_joypad_close=1&plat_type=android&lang=zh-cn";
        return Biz=="hk4e_cn"
            ? $"https://public-operation-hk4e.mihoyo.com/gacha_info/api/getGachaLog?{common}&init_type=301&device_type=mobile&region={region}&authkey={k}&game_biz=hk4e_cn&gacha_type=301&page=1&size=5&end_id=0"
            : $"https://public-operation-nap.mihoyo.com/common/gacha_record/api/getGachaLog?{common}&font_thickness_mode=1&init_log_gacha_type=2001&init_log_gacha_base_type=2&ui_layout=&button_mode=default&is_gacha=1&authkey={k}&region={region}&game_biz=nap_cn&page=1&size=5&gacha_type=2001&real_gacha_type=2&end_id=";
    }
}

internal sealed class Community
{
    static readonly HttpClient Client=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){Timeout=TimeSpan.FromSeconds(15)};
    public const string Agent="Mozilla/5.0 miHoYoBBS/2.111.0 HoYoGet/2.4.1";
    public AccountData User {get;}
    public bool Authorized=>User.Session!="" && User.Mid!="";
    readonly string device;
    public Community(AccountData user)
    {
        User=user;
        device=user.Cookies.GetValueOrDefault("_MHYUUID")??Guid.NewGuid().ToString();
    }

    public static AccountData FromWeb(IEnumerable<CoreWebView2Cookie> cookies)
    {
        var input=cookies.GroupBy(c=>c.Name).ToDictionary(g=>g.Key,g=>g.First().Value);
        var user=new AccountData();
        foreach(var name in new[]{"ltmid_v2","ltmid","account_mid_v2","ltuid","ltuid_v2","account_id","account_id_v2",
                                  "cookie_token","cookie_token_v2","ltoken","ltoken_v2","_MHYUUID","DEVICEFP"})
            if(input.TryGetValue(name,out var value))user.Cookies[name]=value;
        string Field(params string[] keys)=>keys.Select(k=>input.GetValueOrDefault(k,"")).FirstOrDefault(x=>x!="")??"";
        user.Uid=Field("ltuid_v2","ltuid","account_id_v2","account_id");
        user.Mid=Field("ltmid_v2","ltmid","account_mid_v2","mid","stmid_v2","stmid");
        if(user.Mid!="")user.Session=Field("stoken","stoken_v2");
        return user;
    }

    public static AccountData FromCookie(string raw)
    {
        var fields=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var piece in raw.Replace("\n",";").Split(';')){
            var parts=piece.Split('=',2);
            if(parts.Length==2)fields[parts[0].Trim()]=parts[1].Trim();
        }
        string Field(params string[] keys)=>keys.Select(k=>fields.GetValueOrDefault(k,"")).FirstOrDefault(x=>x!="")??"";
        var mid=Field("mid","stmid","ltmid","stmid_v2","ltmid_v2","account_mid_v2");
        var session=Field("stoken","stoken_v2");
        if(mid=="" || session=="" || (mid+session).Any(c=>c<'!' || c>'~'))
            throw new CommunityError("请使用包含 mid 和 stoken 的本人 Cookie。普通网页 Cookie 请用网页登录。");
        return new AccountData {Mid=mid,Session=session};
    }
    public static string Get(JsonElement obj,string key)=>obj.TryGetProperty(key,out var v)?v.ToString():"";
    // Same request format as Android net/Ds.kt.
    static string Sign(int type)
    {
        var prefix=Convert.FromBase64String(type==5?"5/X44Kn38azw8KKhpK328qakpq2i8vfx9q2go62n96z3paT28LLgqQ==":"5/X44Kn2o/emrfGi8fCl8qCk8fGiofalpPKlpqyh8qSspaanprLgqQ==");
        for(int i=0;i<prefix.Length;i++)prefix[i]^=148;
        var t=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var r=RandomNumberGenerator.GetString("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789",6);
        var hash=MD5.HashData(Encoding.UTF8.GetBytes(Encoding.ASCII.GetString(prefix)+t+"&r="+r));
        return $"{t},{r},{Convert.ToHexStringLower(hash)}";
    }
    async Task<JsonElement> Send(string url,int type,CancellationToken ct,object? body=null)
    {
        using var request=new HttpRequestMessage(body==null?HttpMethod.Get:HttpMethod.Post,url);
        if(body!=null)request.Content=JsonContent.Create(body);
        var h=request.Headers;
        h.Add("x-rpc-client_type",type.ToString());
        h.Add("User-Agent",type==4?"Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/131.0.0.0 Safari/537.36":Agent);
        h.Add("x-rpc-app_version",type==4?"2.102.0":"2.111.0");
        if(type==4){
            h.Add("x-rpc-device_id",device);
            if(User.Cookies.TryGetValue("DEVICEFP",out var fp))h.Add("x-rpc-device_fp",fp);
            h.Add("Origin","https://www.miyoushe.com");
            h.Referrer=new Uri("https://www.miyoushe.com/");
            h.Add("Cookie",string.Join("; ",User.Cookies.Select(c=>c.Key+"="+c.Value)));
        }else{
            h.Add("Cookie",$"mid={User.Mid}; stoken={User.Session}");
            h.Add("DS",Sign(type));
            if(type==2)h.Add("x-rpc-verify_key","bll8iq97cem8");
        }
        using var response=await Client.SendAsync(request,ct);
        var root=await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(ct);
        var code=root.GetProperty("retcode").GetInt32();
        if(code!=0)throw new CommunityError(code==-3501?"二维码已过期，请重新登录。":$"米游社接口返回 {code}，请刷新或重新授权。",code);
        return root.GetProperty("data");
    }
    public async Task<JsonElement> Profile(CancellationToken ct)=>
        (await Send("https://bbs-api.miyoushe.com/user/wapi/getUserFullInfo?gids=2",4,ct)).GetProperty("user_info");
    public async Task<Role[]> Roles(CancellationToken ct)
    {
        var data=Authorized?await Send("https://api-takumi.miyoushe.com/binding/api/getUserGameRolesByStoken",2,ct):
            await Send("https://api-takumi.miyoushe.com/binding/api/getUserGameRolesByCookie",4,ct);
        return data.GetProperty("list").EnumerateArray().Where(x=>Get(x,"game_biz") is "hk4e_cn" or "nap_cn")
            .Select(x=>new Role(Get(x,"game_biz"),Get(x,"game_uid"),Get(x,"nickname"),Get(x,"level"),Get(x,"region"),Get(x,"region_name"))).ToArray();
    }
    public async Task<string> Generate(Role role,CancellationToken ct)
    {
        if(!Authorized || !role.Available)throw new CommunityError("请使用有抽卡权限的账号登录。");
        var data=await Send("https://api-takumi.mihoyo.com/binding/api/genAuthKey",5,ct,
            new {auth_appid="webview_gacha",game_biz=role.Biz,game_uid=role.Uid,region=role.Region});
        var key=Get(data,"authkey");
        if(key=="")throw new CommunityError("没有返回抽卡授权，请重新扫码。");
        return role.Link(key);
    }
}
internal class CommunityError(string message,int code=0):Exception(message)
{
    public int Code { get; }=code;
    public bool RequiresDevice=>Code is -3235 or -464;
}
