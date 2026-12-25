using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace HoYoGet;

internal enum BrowserPurpose { Community, Verify, Device, Global }

// Separate from the cloud player. A fresh private profile prevents automatically
// re-selecting the previous user while adding another account.
internal sealed class AccountBrowser : Window
{
    const string CommunityUrl="https://www.miyoushe.com/ys/";
    const string VerifyUrl="https://verify.hoyoget.invalid/index.html";
    readonly WebView2 web=new();
    readonly TextBlock hint=new(){Margin=new Thickness(16,10,16,10),TextWrapping=TextWrapping.Wrap};
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(2)};
    readonly DispatcherTimer startupTimeout=new(){Interval=TimeSpan.FromSeconds(35)};
    readonly BrowserPurpose purpose;
    readonly Challenge? challenge;
    readonly TaskCompletionSource<bool> done=new(TaskCreationOptions.RunContinuationsAsynchronously);
    bool checking,closed,started,loginTriggered,waitingForLogin;
    AccountData? session;
    string? result;
    string? error;

    public AccountBrowser(Window owner,BrowserPurpose purpose,Challenge? challenge=null)
    {
        this.purpose=purpose;
        this.challenge=challenge;
        Owner=owner;
        FontFamily=owner.FontFamily;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Title=purpose switch {
            BrowserPurpose.Verify=>"GT4 · 人机验证",
            BrowserPurpose.Device=>"米哈游新设备验证",
            BrowserPurpose.Global=>"HoYoLAB",
            _=>"米游社 · 原神社区"
        };
        Width=Math.Min(SystemParameters.WorkArea.Width,purpose==BrowserPurpose.Verify?490:1100);
        Height=Math.Min(SystemParameters.WorkArea.Height,purpose==BrowserPurpose.Verify?550:780);
        var panel=new DockPanel();
        DockPanel.SetDock(hint,Dock.Bottom);
        panel.Children.Add(hint);
        panel.Children.Add(web);
        Content=panel;
        hint.Text="正在加载 Edge WebView2…";
        timer.Tick+=CheckLogin;
        startupTimeout.Tick+=(_,_)=>Finish("极验加载超时，请检查网络后重试。");
        Loaded+=Start;
        Closed+=(_,_)=>{
            closed=true;
            timer.Stop();
            startupTimeout.Stop();
            web.Dispose();
            done.TrySetResult(true);
        };
    }

    void Finish(string? message=null)
    {
        if(closed)return;
        error=message;
        Dispatcher.BeginInvoke(()=>{if(!closed)Close();});
    }

    public async Task<AccountData?> Open(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var registration=ct.Register(()=>Dispatcher.BeginInvoke(()=>{if(!closed)Close();}));
        var parent=Owner;
        parent.IsEnabled=false;
        try {
            Show();
            Activate();
            if(purpose==BrowserPurpose.Verify)startupTimeout.Start();
            await done.Task;
            ct.ThrowIfCancellationRequested();
            if(error!=null)throw new CommunityError(error);
            return session;
        } finally {
            if(parent.IsVisible){parent.IsEnabled=true;parent.Activate();}
        }
    }

    public async Task<string> Verify(CancellationToken ct)
    {
        await Open(ct);
        return result??throw new CommunityError("已取消人机验证。");
    }

    async void Start(object sender,RoutedEventArgs e)
    {
        try{
            var path=Path.Combine(Preferences.Root,"AccountWebView2");
            Directory.CreateDirectory(path);
            var env=await CoreWebView2Environment.CreateAsync(null,path);
            if(closed)return;
            var options=env.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled=true;
            options.ProfileName=purpose.ToString();
            await web.EnsureCoreWebView2Async(env,options);
            if(closed)return;
            var core=web.CoreWebView2;
            core.Settings.IsPasswordAutosaveEnabled=false;
            core.Settings.IsGeneralAutofillEnabled=false;
            core.Settings.AreHostObjectsAllowed=false;
            core.Settings.IsWebMessageEnabled=purpose==BrowserPurpose.Verify;
            core.NewWindowRequested+=(_,a)=>a.Handled=true;
            if(purpose==BrowserPurpose.Community)
                core.DOMContentLoaded+=(_,_)=>_=TriggerCommunityLogin(core);
            core.NavigationStarting+=(_,a)=>{
                if(!Uri.TryCreate(a.Uri,UriKind.Absolute,out var uri) || uri.Scheme!="https" ||
                    (purpose==BrowserPurpose.Verify && a.Uri!=VerifyUrl))a.Cancel=true;
            };
            core.NavigationCompleted+=(_,a)=>{
                if(!a.IsSuccess){
                    hint.Text="页面加载失败，请检查网络。";
                    if(purpose==BrowserPurpose.Verify)Finish("极验页面加载失败，请重试。");
                    return;
                }
                if(purpose==BrowserPurpose.Community){
                    hint.Text="请登录米游社，检测到会话后窗口会自动关闭。";
                    timer.Start();
                    CheckLogin(null,EventArgs.Empty);
                }else if(purpose==BrowserPurpose.Device){
                    hint.Text="请在米哈游账号中心完成新设备验证。关闭窗口后回到客户端重新提交。";
                }else if(purpose!=BrowserPurpose.Verify)hint.Text="完成后可关闭此窗口。";
            };
            if(purpose==BrowserPurpose.Verify){
                core.SetVirtualHostNameToFolderMapping("verify.hoyoget.invalid",
                    Path.Combine(AppContext.BaseDirectory,"assets","gt4"),CoreWebView2HostResourceAccessKind.Deny);
                core.WebMessageReceived+=Message;
                hint.Text="请按提示完成验证，关闭窗口可取消。";
            }
            core.Navigate(purpose switch{
                BrowserPurpose.Verify=>VerifyUrl,
                BrowserPurpose.Device=>"https://user.mihoyo.com/",
                BrowserPurpose.Global=>"https://www.hoyolab.com/",
                _=>CommunityUrl
            });
        }catch{if(!closed)Finish("无法启动账号浏览器，请检查 WebView2 Runtime 和 data 目录权限。");}
    }

    // The community header is rendered asynchronously. Stop after the first
    // click, even if the user dismisses the dialog or the page navigates.
    const string ClickCommunityLogin = """
        (() => {
            if (location.origin !== 'https://www.miyoushe.com' ||
                !(location.pathname === '/ys' || location.pathname.startsWith('/ys/'))) return false;
            const target = document.querySelector('#__layout > div > div.header.header-bar > div > div.header__right > div > div');
            if (!target || !target.getClientRects().length || getComputedStyle(target).visibility !== 'visible') return false;
            if ([...document.querySelectorAll('[role="dialog"], iframe[src*="passport"]')].some(
                el => el.getClientRects().length && getComputedStyle(el).visibility === 'visible')) return true;
            target.click();
            return true;
        })()
        """;

    async Task TriggerCommunityLogin(CoreWebView2 core)
    {
        if(waitingForLogin || loginTriggered || closed)return;
        waitingForLogin=true;
        try{
            for(int attempt=0;attempt<60;attempt++){
                await Task.Delay(250);
                if(closed || session!=null)return;
                if(await core.ExecuteScriptAsync(ClickCommunityLogin)=="true"){
                    loginTriggered=true;
                    return;
                }
            }
            if(!closed)hint.Text="未找到登录入口，请手动点击米游社页面右上角登录。";
        }catch(Exception){
            if(!closed)hint.Text="请手动点击米游社页面右上角登录。";
        }finally{waitingForLogin=false;}
    }

    internal async Task ProbeCommunity()
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var browser=Open(timeout.Token);
        try{
            for(int i=0;i<60 && !closed;i++){
                await Task.Delay(500);
                if(closed || !loginTriggered)continue;
                var found=await web.CoreWebView2.ExecuteScriptAsync("""
                    (() => /密码登录|验证码登录|短信登录|扫码登录|获取验证码/.test(document.body.innerText) ||
                        [...document.querySelectorAll('iframe')].some(e =>
                           /passport|account|login/.test(e.src) && e.clientWidth>150 && e.clientHeight>150))()
                    """);
                if(found=="true")return;
            }
            throw new Exception($"Community login dialog not detected. Triggered: {loginTriggered}. {hint.Text}");
        }finally{
            if(!closed)Close();
            await browser;
        }
    }

    void Message(object? sender,CoreWebView2WebMessageReceivedEventArgs e)
    {
        if(closed || e.Source!=VerifyUrl)return;
        try{
            using var doc=JsonDocument.Parse(e.WebMessageAsJson);
            var msg=doc.RootElement;
            if(challenge==null){
                if(Community.Get(msg,"type")=="ready")Finish();
                else Finish("GT4 scripts unavailable.");
                return;
            }
            switch(Community.Get(msg,"type")){
                case "ready" when !started:
                    started=true;
                    web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(
                        new {gt=challenge.Gt,risk=challenge.Risk,session=challenge.Session}));
                    break;
                case "shown" when started:
                    startupTimeout.Stop();
                    break;
                case "success" when started:
                    result=msg.GetProperty("value").GetString();
                    Finish();
                    break;
                case "cancel": Finish();break;
                case "error": Finish("极验加载或验证失败，请检查网络后重试。");break;
            }
        }catch{Finish("无法读取验证结果，请重试。");}
    }

    async void CheckLogin(object? sender,EventArgs e)
    {
        if(checking || closed)return;
        checking=true;
        try {
            var cookies=await web.CoreWebView2.CookieManager.GetCookiesAsync(CommunityUrl);
            if(closed)return;
            var data=Community.FromWeb(cookies);
            if(data.Uid!="" && (data.Session!="" || cookies.Exists(c=>c.Value!="" &&
                c.Name is "cookie_token" or "cookie_token_v2" or "ltoken" or "ltoken_v2"))){
                session=data;
                timer.Stop();
                Finish();
            }
        }catch{if(!closed)hint.Text="正在等待米游社会话…";}
        finally{checking=false;}
    }
}
