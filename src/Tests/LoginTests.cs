using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;

namespace HoYoGet;

public partial class MainWindow
{
    sealed class PassportFixture:HttpMessageHandler
    {
        public int Calls;
        public int? VerificationCode;
        public string? ChallengeHeader;
        public object? ResponseData;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
        {
            var body=await req.Content!.ReadAsStringAsync(ct);
            if(req.RequestUri!.Scheme!="https" || body.Contains("10000000000"))
                throw new Exception("Login request was not encrypted");
            Calls++;
            if(VerificationCode!=null){
                var response=new HttpResponseMessage(HttpStatusCode.Forbidden){
                    Content=new StringContent(JsonSerializer.Serialize(new {retcode=VerificationCode,data=ResponseData}))
                };
                if(ChallengeHeader!=null)response.Headers.Add("x-rpc-aigis",ChallengeHeader);
                return response;
            }
            var value=Path.GetFileName(req.RequestUri.AbsolutePath) switch {
                "getFp"=>"""{"data":{"device_fp":"test-install"}}""",
                "createLoginCaptcha"=>"""{"retcode":0,"data":null}""",
                "loginByMobileCaptcha"=>"""{"retcode":0,"data":{"token":{"token":"test-session"},"user_info":{"mid":"sample","uid":"1"}}}""",
                "exchange"=>"""{"retcode":0,"data":{"token":{"token":"profile-session"}}}""",
                _=>throw new Exception("Unexpected endpoint")
            };
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(value)};
        }
    }

    async Task TestLoginVerification(Passport api,PassportFixture transport)
    {
        var originalDevice=openDevicePage;
        int devices=0,challenges=0;
        var gt=new {success=1,use_v4=true,gt="example",risk_type="slide"};
        var envelope=new {session_id="test",data=gt};
        var encoded=JsonSerializer.Serialize(new {session_id="test",data=JsonSerializer.Serialize(gt)});
        openDevicePage=_=>{devices++;return Task.CompletedTask;};
        api.Verify=(c,_)=>{
            if(c.Risk!="slide" || c.Session!="test" || c.Gt!="example")throw new Exception("Wrong challenge");
            challenges++;
            throw new CommunityError("已取消人机验证。");
        };
        try {
            Func<CancellationToken,Task>[] actions=[
                ct=>api.SendCode("10000000000",ct),
                ct=>api.BySms("10000000000","123456",ct)
            ];
            foreach(var action in actions){
                int before=transport.Calls;
                devices=challenges=0;
                transport.VerificationCode=-3101;
                transport.ChallengeHeader=encoded;
                await RunLogin(action);
                if(challenges!=1 || devices!=0 || transport.Calls!=before+1 || !Status.Text.Contains("取消"))
                    throw new Exception("GT4 cancellation or duplicate request");
                transport.VerificationCode=-3235;
                transport.ChallengeHeader=JsonSerializer.Serialize(envelope);
                await RunLogin(action);
                if(challenges!=2 || devices!=0)throw new Exception("Device response with GT4");
                transport.ChallengeHeader=null;
                await RunLogin(action);
                if(challenges!=2 || devices!=1 || DeviceCheck.Visibility!=Visibility.Visible)
                    throw new Exception("Missing device page");
                transport.VerificationCode=-464;
                await RunLogin(action);
                if(devices!=2)throw new Exception("Device verification -464");
                transport.VerificationCode=-3101;
                transport.ChallengeHeader="{broken";
                await RunLogin(action);
                if(!Status.Text.Contains("-3101") || devices!=2 || challenges!=2)
                    throw new Exception("Malformed GT4 response");
                transport.ResponseData=new {aigis=envelope};
                await RunLogin(action);
                transport.ResponseData=null;
                if(devices!=2 || challenges!=3 || transport.Calls!=before+6)
                    throw new Exception("GT4 response routing");
            }
        } finally {
            openDevicePage=originalDevice;
            transport.VerificationCode=null;
            api.Verify=null;
        }
    }

    internal async Task TestAccountFlow()
    {
        var folder=Directory.CreateTempSubdirectory();
        accountFolder=folder.FullName;
        try{
            var transport=new PassportFixture();
            using var client=new HttpClient(transport);
            var api=new Passport(client,accountFolder);
            var ct=CancellationToken.None;
            await api.SendCode("10000000000",ct);
            var first=await api.BySms("10000000000","123456",ct);
            await api.AttachProfileToken(first,ct);
            if(first.Uid!="1" || first.Cookies["ltoken_v2"]!="profile-session" || transport.Calls!=4)
                throw new Exception("Login/session exchange");
            await TestLoginVerification(api,transport);
            using var qr=JsonDocument.Parse("""{"tokens":[{"token":"test-session-2"}],"user_info":{"mid":"other","uid":"2"}}""");
            var second=Passport.ReadLogin(qr.RootElement);
            if(Community.FromCookie("stmid_v2=demo; stoken_v2=sample==").Session!="sample==")
                throw new Exception("Cookie parsing");
            try{
                Community.FromCookie("mid=demo; ltoken=sample");
                throw new Exception("Incomplete cookie accepted");
            }catch(CommunityError){}
            var calls=0;
            readRoles=(_,_)=>{calls++;return Task.FromResult(Array.Empty<Role>());};
            Nav.SelectedIndex=1;
            if(SignIn.Visibility!=Visibility.Visible)throw new Exception("Missing login chooser");
            if(WebTab.Content.ToString()!="米游社网页登录（推荐）")throw new Exception("Missing recommended login");
            foreach(var mode in new[]{"Qr","Cookie","Web","Sms"})SetMode(mode);
            UpdateLayout();
            Preview("signin");
            first.Nickname="测试用户";
            second.Nickname="另一位用户";
            vault!.Select(first);
            Activate(first);
            Portrait.Source=new BitmapImage(new Uri("pack://application:,,,/assets/AppIcon.png"));
            var pic=Portrait.Source;
            Pendant.Source=pic;
            var cards=Cards.ItemsSource;
            Nav.SelectedIndex=0;
            Nav.SelectedIndex=1;
            if(account?.User!=first || calls!=1 || Nickname.Text!=first.Nickname || Portrait.Source!=pic || Pendant.Source!=pic ||
                cards!=Cards.ItemsSource || Online.IsVisible || AccountBar.Visibility!=Visibility.Visible)
                throw new Exception("Account reloaded while navigating");
            if(SignIn.IsVisible || !AccountBar.IsVisible)throw new Exception("Dashboard toolbar");
            ManageAccounts(this,new());
            if(ManagedAccounts.Items.Count!=1 || !Manager.IsVisible)throw new Exception("Account manager");
            AddAccount(this,new());
            if(!SignIn.IsVisible || !ReturnButton.IsVisible || Manager.IsVisible)throw new Exception("Add login");
            BackFromLogin(this,new());
            if(!Manager.IsVisible || SignIn.IsVisible)throw new Exception("Return to manager");
            ReturnAccount(this,new());
            AccountLink.Text="test-only";
            vault.Select(second);
            Activate(second);
            if(Nickname.Text!=second.Nickname || Portrait.Source!=null || AccountLink.Text!="" || calls!=2)
                throw new Exception("Stale account data");
            var restored=AccountVault.Load(accountFolder);
            account=new Community(new AccountData {Uid="2",Mid="other"});
            Generate(new System.Windows.Controls.Button{DataContext=new Role("hk4e_cn","1","test","10","cn_gf01","国服")},new());
            if(!SignIn.IsVisible || Qr.IsVisible || loginWork!=null)throw new Exception("Unexpected second scan");
            ReturnAccount(this,new());
            if(restored.Users.Count!=2 || restored.Current?.Uid!=second.Uid ||
                File.ReadAllText(Path.Combine(accountFolder,"accounts.dat")).Contains("test-session"))
                throw new Exception("Account persistence");
            restored=restored.Without(second.Uid);
            if(restored.Users.Count!=1 || restored.Current?.Uid!=first.Uid)
                throw new Exception("Logout affected another user");
            var web=new AccountData {Uid=first.Uid,Mid=first.Mid};
            restored.Select(web);
            if(web.Session!=first.Session)throw new Exception("Lost same-account authorization");
            restored.Select(new AccountData {Uid="3",Mid="sample"});
            if(restored.Current!.Session!="")throw new Exception("Cross-account session reuse");
            var menu=AccountMenu();
            if(menu.Items.Count!=4 || !((System.Windows.Controls.MenuItem)menu.Items[0]).IsChecked)
                throw new Exception("Missing switch menu or current account marker");
            menu.IsOpen=true;
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            if(Environment.GetCommandLineArgs().Contains("--preview-ui"))await Task.Delay(300);
            if(!menu.IsVisible || menu.ActualHeight<=0)throw new Exception("Account menu failed to open");
            Preview("switch-menu",menu);
            menu.IsOpen=false;
            var other=(System.Windows.Controls.MenuItem)menu.Items[1];
            other.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
            if(account?.User!=first || AccountVault.Load(accountFolder).Selected!=first.Uid)
                throw new Exception("Menu account switch");
            ManageAccounts(this,new());
            Preview("management");
            var reads=calls;
            AccountLink.Text="selected-link";
            RemoveAccount(second.Uid);
            if(account?.User!=first || !Manager.IsVisible || ManagedAccounts.Items.Count!=1 ||
               calls!=reads || AccountLink.Text!="selected-link" || AccountVault.Load(accountFolder).Users.Count!=1)
                throw new Exception("Removing another account disturbed the current account");
            vault.Select(second);
            Activate(second);
            ManageAccounts(this,new());
            AccountLink.Text="test-link";
            RemoveAccount(second.Uid);
            if(account?.User!=first || !Manager.IsVisible || AccountLink.Text!="" ||
               AccountVault.Load(accountFolder).Selected!=first.Uid)throw new Exception("Delete selected account");
            RemoveAccount(first.Uid);
            if(account!=null || !SignIn.IsVisible || Manager.IsVisible || ReturnButton.IsVisible ||
               AccountVault.Load(accountFolder).Users.Count!=0)throw new Exception("Last account deletion");
            vault!.Select(first);
            Activate(first);
        }finally{folder.Delete(true);}
    }

    internal void Preview(string name,FrameworkElement? target=null)
    {
        if(!Environment.GetCommandLineArgs().Contains("--preview-ui"))return;
        target??=this;
        target.UpdateLayout();
        var image=new RenderTargetBitmap((int)target.ActualWidth,(int)target.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);
        image.Render(target);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream=File.Create(Path.Combine(AppContext.BaseDirectory,name+".png"));
        encoder.Save(stream);
    }
}


