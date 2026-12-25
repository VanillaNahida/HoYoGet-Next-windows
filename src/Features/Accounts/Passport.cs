using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using static HoYoGet.Community;

namespace HoYoGet;

internal sealed record Challenge(string Session, string Gt, string Risk)
{
    static bool Enabled(string flag)=>flag=="1" || flag.Equals("true",StringComparison.OrdinalIgnoreCase);

    // Aigis.data can be an object or a JSON string inside the response header.
    static Challenge? Parse(string? raw)
    {
        if(string.IsNullOrWhiteSpace(raw))return null;
        try {
            var envelope=JsonSerializer.Deserialize<JsonElement>(raw);
            if(envelope.ValueKind==JsonValueKind.String)
                envelope=JsonSerializer.Deserialize<JsonElement>(envelope.GetString()!);
            if(envelope.ValueKind!=JsonValueKind.Object)return null;
            var session=Get(envelope,"session_id");
            if(string.IsNullOrWhiteSpace(session) || session.Any(c=>c<'!' || c>'~' || c==';'))return null;
            var data=envelope.TryGetProperty("data",out var inner)?inner:envelope;
            if(data.ValueKind==JsonValueKind.String)
                data=JsonSerializer.Deserialize<JsonElement>(data.GetString()!);
            if(data.ValueKind!=JsonValueKind.Object || !Enabled(Get(data,"use_v4")) ||
                (data.TryGetProperty("success",out _) && !Enabled(Get(data,"success"))))return null;
            if(!data.TryGetProperty("gt",out var gt) || gt.ValueKind!=JsonValueKind.String ||
                string.IsNullOrWhiteSpace(gt.GetString()))return null;
            return new(session,gt.GetString()!,Get(data,"risk_type"));
        } catch(JsonException) { return null; }
    }

    public static Challenge? Read(HttpResponseMessage response,JsonElement root)
    {
        foreach(var headers in new System.Net.Http.Headers.HttpHeaders[]{response.Headers,response.Content.Headers}){
            if(!headers.TryGetValues("X-Rpc-Aigis",out var values))continue;
            foreach(var value in values)
                if(Parse(value) is Challenge challenge)return challenge;
        }
        if(Parse(Get(root,"aigis")) is Challenge direct)return direct;
        if(!root.TryGetProperty("data",out var data))return null;
        if(data.ValueKind==JsonValueKind.Object && Parse(Get(data,"aigis")) is Challenge nested)return nested;
        return Parse(data.ToString());
    }

    public string Header(string json)
    {
        using var result=JsonDocument.Parse(json);
        if(result.RootElement.ValueKind!=JsonValueKind.Object ||
           new[]{"lot_number","captcha_output","pass_token","gen_time"}.Any(k=>Get(result.RootElement,k)==""))
            throw new CommunityError("验证结果不完整，请重新验证。");
        return Session+";"+Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
    }
}

internal sealed class Passport
{
    const string Api="https://passport-api.mihoyo.com/account/";
    const string Login="ma-cn-passport/app/";
    const string Sms="ma-cn-verifier/verifier/createLoginCaptcha";
    const string Exchange="ma-cn-session/app/exchange";
    const string PublicKey="MIGfMA0GCSqGSIb3DQEBAQUAA4GNADCBiQKBgQDDvekdPMHN3AYhm/vktJT+YJr7cI5DcsNKqdsx5DZX0gDuWFuIjzdwButrIYPNmRJ1G8ybDIF7oDW2eEpm5sMbL9zs9ExXCdvqrn51qELbqj0XxtMTIpaCHFSI50PfPpTFV9Xt/hmyVwokoOXFlAEgCn+QCgGs52bFoYMtyi+xEQIDAQAB";
    static readonly string Lifecycle=Guid.NewGuid().ToString();
    static readonly HttpClient DefaultClient=new(new HttpClientHandler { AllowAutoRedirect=false,UseCookies=false })
        { Timeout=TimeSpan.FromSeconds(18),MaxResponseContentBufferSize=1024*1024 };
    readonly HttpClient client;
    readonly string folder;
    readonly SemaphoreSlim preparing=new(1,1);
    string id="",fp="";
    DateTime retryFingerprint;
    public Passport(HttpClient? client=null,string? folder=null)
    {
        this.client=client??DefaultClient;
        this.folder=folder??Preferences.Root;
    }

    async Task Prepare(CancellationToken ct)
    {
        await preparing.WaitAsync(ct);
        try {
            if(id!="" && (fp!="" || DateTime.UtcNow<retryFingerprint))return;
            Directory.CreateDirectory(folder);
            var path=Path.Combine(folder,"device.json");
            var seed=Guid.NewGuid().ToString();
            var device=Guid.NewGuid().ToString();
            var time=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString();
            if(File.Exists(path)){
                using var doc=JsonDocument.Parse(await File.ReadAllBytesAsync(path,ct));
                var root=doc.RootElement;
                device=Get(root,"device");seed=Get(root,"seed");time=Get(root,"time");
                fp=Get(root,"fp");
                if(!Guid.TryParse(device,out _) || !Guid.TryParse(seed,out _))throw new InvalidDataException();
            }
            if(fp==""){
                // Register the installation with its actual platform. Never invent a fingerprint.
                var ext=JsonSerializer.Serialize(new {deviceName="Windows",model="PC",display=Environment.OSVersion.VersionString});
                var body=new {app_name="bbs_cn",device_fp="",seed_id=seed,device_id=device,
                    bbs_device_id=DeviceGuid(device+seed),
                    ext_fields=ext,platform="2",seed_time=time};
                using var req=new HttpRequestMessage(HttpMethod.Post,"https://public-data-api.mihoyo.com/device-fp/api/getFp");
                req.Content=new StringContent(JsonSerializer.Serialize(body),Encoding.UTF8,"application/json");
                req.Headers.Add("x-rpc-client_type","2");
                req.Headers.Add("x-rpc-app_version","2.111.0");
                req.Headers.Add("User-Agent",Agent);
                try{
                    using var response=await client.SendAsync(req,ct);
                    var root=await response.Content.ReadFromJsonAsync<JsonElement>(ct);
                    if(root.ValueKind==JsonValueKind.Object && root.TryGetProperty("data",out var data) && data.ValueKind==JsonValueKind.Object)
                        fp=Get(data,"device_fp");
                }catch(Exception ex) when(!ct.IsCancellationRequested && ex is HttpRequestException or JsonException or TaskCanceledException){}
                retryFingerprint=DateTime.UtcNow.AddMinutes(5);
                await File.WriteAllBytesAsync(path+".tmp",JsonSerializer.SerializeToUtf8Bytes(new {device,seed,time,fp}),ct);
                File.Move(path+".tmp",path,true);
            }
            id=device;
        } finally { preparing.Release(); }
    }

    static string DeviceGuid(string name)
    {
        var bytes=MD5.HashData(Encoding.UTF8.GetBytes(name));
        bytes[6]=(byte)((bytes[6]&15)|48);
        bytes[8]=(byte)((bytes[8]&63)|128);
        return new Guid(bytes,bigEndian:true).ToString();
    }

    static string Encrypt(string value)
    {
        using var rsa=RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(PublicKey),out _);
        var bytes=Encoding.UTF8.GetBytes(value);
        try {
            if(bytes.Length>rsa.KeySize/8-11)throw new CommunityError("输入内容过长，请检查后重试。");
            return Convert.ToBase64String(rsa.Encrypt(bytes,RSAEncryptionPadding.Pkcs1));
        } finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    // Matches the Android project's DsV2.sign; sign the exact UTF-8 payload sent.
    static string SignBody(string body)
    {
        long t=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var r=RandomNumberGenerator.GetString("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ1234567890",6);
        var raw=$"salt=JwYDpKvLj6MrMqqYU6jTKF17KNO2PXoS&t={t}&r={r}&b={body}&q=";
        return $"{t},{r},{Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(raw)))}";
    }

    public Func<Challenge,CancellationToken,Task<string>>? Verify { get; set; }

    async Task<JsonElement> Post(string path,object body,CancellationToken ct,bool qr=false)
    {
        await Prepare(ct);
        var json=JsonSerializer.Serialize(body);
        string verification="";
        while(true){
            using var req=new HttpRequestMessage(HttpMethod.Post,Api+path);
            req.Content=new StringContent(json,Encoding.UTF8,"application/json");
            var h=req.Headers;
            h.Add("User-Agent",Agent);
            h.Add("Accept","application/json");
            h.Add("x-rpc-device_id",id);
            if(fp!="")h.Add("x-rpc-device_fp",fp);
            h.Add("x-rpc-device_name","Windows");
            h.Add("x-rpc-device_model","PC");
            h.Add("x-rpc-client_type",qr?"3":"2");
            h.Add("x-rpc-app_id",qr?"ddxf5dufpuyo":"bll8iq97cem8");
            if(!qr){
                h.Add("x-rpc-sys_version",Environment.OSVersion.Version.ToString());
                h.Add("x-rpc-game_biz","bbs_cn");
                h.Add("x-rpc-app_version","2.120.0");
                h.Add("x-rpc-sdk_version","2.44.0");
                h.Add("x-rpc-account_version","2.44.0");
                h.Add("x-rpc-lifecycle_id",Lifecycle);
                h.Add("DS",SignBody(json));
                if(path==Sms || verification!="")h.Add("x-rpc-aigis",verification);
            }
            using var response=await client.SendAsync(req,ct);
            JsonElement root;
            try { root=await response.Content.ReadFromJsonAsync<JsonElement>(ct); }
            catch(JsonException) { throw new CommunityError($"米游社未返回有效数据（HTTP {(int)response.StatusCode}）。"); }
            if(root.ValueKind!=JsonValueKind.Object || !root.TryGetProperty("retcode",out var status) ||
               !int.TryParse(status.ToString(),out var code))
                throw new CommunityError("米游社登录响应缺少状态码。");
            if(code==0){
                response.EnsureSuccessStatusCode();
                return root.TryGetProperty("data",out var data)?data:default;
            }
            // Device verification and GT4 are separate. Only retry the *same*
            // login action once, after the user has completed a real challenge.
            if(!qr && path!=Exchange && code is -3101 or -3235 or -464){
                ct.ThrowIfCancellationRequested();
                if(verification=="" && Verify!=null && Challenge.Read(response,root) is Challenge challenge){
                    verification=challenge.Header(await Verify(challenge,ct));
                    ct.ThrowIfCancellationRequested();
                    continue;
                }
                if(code==-3101)
                    throw new CommunityError(verification==""
                        ?"米游社要求人机验证，但没有返回可用的 GT4 参数（-3101）。请重新发起请求。"
                        :"米游社未接受本次人机验证（-3101），请重新验证。",code);
            }
            var reason=Get(root,"message");
            throw new CommunityError(code switch {
                -3101=>"需要重新完成人机验证，请重试。",
                -3235 or -464=>$"米游社要求新设备验证（{code}）。",
                -3501=>"二维码已过期，请重新生成。",
                _ when Regex.IsMatch(reason,@"^[\p{IsCJKUnifiedIdeographs}，。！？、：；（） ]{2,72}$")=>$"{reason}（{code}）",
                _=>$"米游社请求未成功（{code}），请检查输入或换一种登录方式。"
            },code);
        }
    }

    public Task SendCode(string phone,CancellationToken ct)=>
        Post(Sms,new {mobile=Encrypt(phone),area_code=Encrypt("+86")},ct);
    public async Task<AccountData> BySms(string phone,string code,CancellationToken ct)=>
        ReadLogin(await Post(Login+"loginByMobileCaptcha",new {area_code=Encrypt("+86"),mobile=Encrypt(phone),
            action_type="login_by_mobile_captcha",captcha=code},ct));

    internal static AccountData ReadLogin(JsonElement data)
    {
        var info=data.GetProperty("user_info");
        var result=new AccountData{
            Session=Get(data.TryGetProperty("token",out var t)?t:data.GetProperty("tokens")[0],"token"),
            Uid=new[]{"uid","account_id","ltuid"}.Select(k=>Get(info,k)).FirstOrDefault(x=>x!="")??"",
            Mid=Get(info,"mid"),Nickname=Get(info,"nickname")
        };
        if(result.Session=="" || result.Mid=="")throw new CommunityError("未取得登录授权，请重新登录。");
        return result;
    }

    public async Task<AccountData> ByQr(Action<string> show,Action scanned,CancellationToken ct)
    {
        var data=await Post(Login+"createQRLogin",new {},ct,true);
        var ticket=Get(data,"ticket");
        if(ticket=="" || Get(data,"url")=="")throw new CommunityError("二维码生成失败。");
        ct.ThrowIfCancellationRequested();
        show(Get(data,"url"));
        for(int i=0;i<60;i++){
            await Task.Delay(2000,ct);
            var status=await Post(Login+"queryQRLoginStatus",new {ticket},ct,true);
            ct.ThrowIfCancellationRequested();
            switch(Get(status,"status")){
                case "Scanned": scanned();break;
                case "Confirmed": return ReadLogin(status);
                case "Expired": case "Cancelled": throw new CommunityError("二维码已失效，请重新生成。");
            }
        }
        throw new CommunityError("二维码已过期，请重新生成。");
    }

    public async Task AttachProfileToken(AccountData user,CancellationToken ct)
    {
        var data=await Post(Exchange,new {dst_token_type=2,mid=user.Mid,
            src_token=new {token=user.Session,token_type=1}},ct);
        var value=Get(data.GetProperty("token"),"token");
        if(value=="")throw new CommunityError("未能取得社区资料授权。");
        user.Cookies["ltmid_v2"]=user.Mid;
        user.Cookies["ltoken_v2"]=value;
        user.Cookies["_MHYUUID"]=id;
        if(fp!="")user.Cookies["DEVICEFP"]=fp;
    }
}
