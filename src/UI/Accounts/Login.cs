using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Text.RegularExpressions;
using QRCoder;
using Wpf.Ui.Controls;

namespace HoYoGet;

public partial class MainWindow
{
    readonly Passport passport=new();
    Func<CancellationToken,Task> openDevicePage;
    CancellationTokenSource? loginWork;
    readonly DispatcherTimer cooldown=new(){Interval=TimeSpan.FromSeconds(1)};
    DateTime nextSms;
    string loginMode="Sms";

    async Task<string> VerifyChallenge(Challenge challenge,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Status.Text="请在弹出的窗口中完成 GT4 人机验证。";
        var result=await new AccountBrowser(this,BrowserPurpose.Verify,challenge).Verify(ct);
        Status.Text="正在提交人机验证结果…";
        return result;
    }

    void ModeClick(object sender,RoutedEventArgs e)
    {
        SetMode((string)((FrameworkElement)sender).Tag);
        if(loginMode is "Qr" or "Web")SubmitLogin(sender,e);
    }
    void SetMode(string mode)
    {
        StopLogin();
        loginMode=mode;
        Status.Text="";
        foreach(var tab in new[]{SmsTab,QrTab,WebTab,CookieTab})
            tab.Appearance=(string)tab.Tag==mode?ControlAppearance.Primary:ControlAppearance.Secondary;
        SmsPanel.Visibility=mode=="Sms"?Visibility.Visible:Visibility.Collapsed;
        QrHint.Visibility=mode=="Qr"?Visibility.Visible:Visibility.Collapsed;
        WebHint.Visibility=mode=="Web"?Visibility.Visible:Visibility.Collapsed;
        CookiePanel.Visibility=mode=="Cookie"?Visibility.Visible:Visibility.Collapsed;
        Submit.Content=mode switch{"Qr"=>"生成二维码","Web"=>"打开米游社","Cookie"=>"使用 Cookie 登录",_=>"登录"};
        DeviceCheck.Visibility=Visibility.Collapsed;
        UpdateCooldown();
    }

    void StopLogin()
    {
        loginWork?.Cancel();
        loginWork=null;
        CookieInput.Clear();
        SmsCode.Clear();
        Phone.Clear();
        SetBusy(false);
    }

    void SetBusy(bool busy)
    {
        Form.IsEnabled=!busy;
        CancelLogin.Visibility=busy?Visibility.Visible:Visibility.Collapsed;
        if(!busy){Qr.Source=null;Qr.Visibility=Visibility.Collapsed;}
    }

    void AbortLogin(object sender,RoutedEventArgs e)
    {
        StopLogin();
        Status.Text="已取消。";
    }

    async Task RunLogin(Func<CancellationToken,Task> action)
    {
        if(loginWork!=null)return;
        using var job=new CancellationTokenSource();
        loginWork=job;
        SetBusy(true);
        DeviceCheck.Visibility=Visibility.Collapsed;
        try{
            try{
                await action(job.Token);
            }catch(CommunityError error) when(error.RequiresDevice && !job.IsCancellationRequested){
                Status.Text=$"米游社要求新设备验证（{error.Code}），正在打开账号中心…";
                await ShowDevicePage(job.Token);
            }
        }catch(Exception ex){
            if(job.IsCancellationRequested)return;
            if(ex is CommunityError error){
                Status.Text=error.Message;
            }else Status.Text=ex switch {
                OperationCanceledException=>"请求超时，请检查网络后重试。",
                IOException or UnauthorizedAccessException=>"无法访问程序目录下的 data 文件夹。",
                System.Net.Http.HttpRequestException=>"无法连接米游社，请检查网络。",
                _=>"无法完成登录，请检查输入或更换登录方式。"
            };
        }finally{
            if(loginWork==job){loginWork=null;SetBusy(false);}
        }
    }

    void UpdateCooldown()
    {
        var remaining=(int)Math.Ceiling((nextSms-DateTime.UtcNow).TotalSeconds);
        SendSms.IsEnabled=remaining<=0;
        SendSms.Content=remaining<=0?"获取验证码":$"{remaining} 秒后重发";
        if(remaining<=0)cooldown.Stop();
    }
    string Mobile()
    {
        var phone=Phone.Text.Trim();
        if(!Regex.IsMatch(phone,"^1[0-9]{10}$"))throw new CommunityError("请输入 11 位中国大陆手机号。");
        return phone;
    }
    async void SendCode(object sender,RoutedEventArgs e)
    {
        if(nextSms>DateTime.UtcNow)return;
        await RunLogin(async ct=>{
            var phone=Mobile();
            Status.Text="正在请求短信验证码…";
            await passport.SendCode(phone,ct);
            ct.ThrowIfCancellationRequested();
            nextSms=DateTime.UtcNow.AddSeconds(60);
            cooldown.Start();
            UpdateCooldown();
            Status.Text="验证码已发送，请查收短信。";
        });
    }

    void ShowQr(string url)
    {
        using var data=QRCodeGenerator.GenerateQrCode(url,QRCodeGenerator.ECCLevel.M);
        using var png=new PngByteQRCode(data);
        using var stream=new MemoryStream(png.GetGraphic(6));
        var image=new BitmapImage();
        image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=stream;image.EndInit();
        Qr.Source=image;
        Qr.Visibility=Visibility.Visible;
        Qr.BringIntoView();
        Status.Text="请使用米游社 App 扫码。";
    }

    async void SubmitLogin(object sender,RoutedEventArgs e)
    {
        await RunLogin(async ct=>{
            Status.Text="正在登录米游社…";
            AccountData? data;
            switch(loginMode){
                case "Sms":
                    var phone=Mobile();
                    var code=SmsCode.Text.Trim();
                    if(!Regex.IsMatch(code,"^[0-9]{4,8}$"))throw new CommunityError("请填写短信验证码。");
                    SmsCode.Clear();
                    data=await passport.BySms(phone,code,ct);
                    break;
                case "Qr":
                    Status.Text="正在生成米游社二维码…";
                    data=await passport.ByQr(ShowQr,()=>Status.Text="已扫码，请在手机上确认登录。",ct);
                    break;
                case "Web":
                    data=await new AccountBrowser(this,BrowserPurpose.Community).Open(ct);
                    if(data==null){Status.Text="已关闭网页登录。";return;}
                    break;
                case "Cookie":
                    try{data=Community.FromCookie(CookieInput.Password);}
                    finally{CookieInput.Clear();}
                    break;
                default:return;
            }
            ct.ThrowIfCancellationRequested();
            Qr.Visibility=Visibility.Collapsed;
            Status.Text="正在同步米游社资料…";
            await CompleteLogin(data,ct);
        });
    }

    async Task CompleteLogin(AccountData data,CancellationToken ct)
    {
        var session=new Community(data);
        try {
            if(session.Authorized && data.Cookies.Count==0)
                await passport.AttachProfileToken(data,ct);
            var info=await new Community(data).Profile(ct);
            var uid=Community.Get(info,"uid");
            if(string.IsNullOrWhiteSpace(uid))throw new CommunityError("米游社没有返回用户资料。");
            if(data.Uid!="" && data.Uid!=uid)throw new InvalidOperationException("Account mismatch");
            data.Uid=uid;
            data.Nickname=Community.Get(info,"nickname");
            data.Avatar=Community.Get(info,"avatar_url");
            data.Pendant=Community.Get(info,"pendant");
        }catch(Exception ex) when(ex is CommunityError or System.Net.Http.HttpRequestException &&
                                   session.Authorized && data.Uid!="" && !ct.IsCancellationRequested){
            if(ex is CommunityError {RequiresDevice:true}){
                Status.Text="登录成功，读取账号资料需要新设备验证。";
                await ShowDevicePage(ct);
                ct.ThrowIfCancellationRequested();
            }
            // A successful passport login can still read roles during a BBS outage.
            var old=vault!.Users.Find(u=>u.SameUser(data));
            if(old!=null){data.Nickname=old.Nickname;data.Avatar=old.Avatar;data.Pendant=old.Pendant;}
        }
        ct.ThrowIfCancellationRequested();
        if(data.Nickname=="")data.Nickname="米游社用户";
        vault!.Select(data);
        Activate(data);
    }

    async Task ShowDevicePage(CancellationToken ct)
    {
        try{
            await openDevicePage(ct);
            ct.ThrowIfCancellationRequested();
            Status.Text="已关闭账号中心。完成设备验证后，请重新提交登录或短信请求。";
        }finally{
            if(!ct.IsCancellationRequested)DeviceCheck.Visibility=Visibility.Visible;
        }
    }
    async void VerifyDevice(object sender,RoutedEventArgs e)=>await RunLogin(ShowDevicePage);
    async void GlobalSite(object sender,RoutedEventArgs e)
    {
        await RunLogin(async ct=>{
            await new AccountBrowser(this,BrowserPurpose.Global).Open(ct);
            Status.Text="已关闭 HoYoLAB。";
        });
    }
}
