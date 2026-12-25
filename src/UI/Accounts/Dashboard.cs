using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;

namespace HoYoGet;
public partial class MainWindow
{
    Community? account;
    CancellationTokenSource? accountWork;
    AccountVault? vault;
    string accountFolder=Preferences.Root;
    Func<Community,CancellationToken,Task<Role[]>> readRoles=(community,ct)=>community.Roles(ct);
    bool vaultLocked;
    string dashboardMessage="";
    readonly Dictionary<string,BitmapImage> pictures=new();

    void AccountStatus(string message)
    {
        dashboardMessage=message;
        if(Nav.SelectedIndex==1 && Dashboard.Visibility==Visibility.Visible)Status.Text=message;
    }

    // Hiding AccountPage during navigation leaves the existing controls and image
    // sources intact. Only an identity change or explicit login rebuilds the page.
    void ShowAccounts()
    {
        if(vault==null){
            try{vault=AccountVault.Load(accountFolder);}
            catch{vault=new();vaultLocked=true;}
        }
        if(account!=null){
            ReturnAccount(this,new());
        }else if(vault.Current is AccountData saved){
            Activate(saved);
        }else{
            AddAccount(this,new());
            if(vaultLocked)Status.Text="无法读取 data/accounts.dat，当前会话仅在内存中保留，已有文件不会被覆盖。";
        }
    }

    bool Persist()
    {
        if(vault==null || vaultLocked)return false;
        try{vault.Save(accountFolder);return true;}
        catch{return false;}
    }

    void ClearAccount()
    {
        accountWork?.Cancel();
        account=null;
        AccountLink.Clear();
        AccountOutput.Visibility=Visibility.Collapsed;
        Nickname.Text=AccountId.Text="";
        Cards.ItemsSource=null;
        Portrait.Source=Pendant.Source=null;
        dashboardMessage="";
    }

    BitmapImage? Picture(string url)
    {
        if(!Uri.TryCreate(url,UriKind.Absolute,out var uri) || uri.Scheme!="https")return null;
        if(pictures.TryGetValue(url,out var cached))return cached;
        try{
            var image=new BitmapImage(uri);
            image.DownloadFailed+=(_,_)=>pictures.Remove(url);
            return pictures[url]=image;
        }catch{return null;}
    }

    internal static IEnumerable<Role> Rows(Role[] roles,string empty)
    {
        foreach(var biz in new[]{"hk4e_cn","nap_cn"}){
            var group=roles.Where(r=>r.Biz==biz);
            foreach(var row in group.DefaultIfEmpty(new Role(biz,"",empty,"","","")))yield return row;
        }
    }

    void Activate(AccountData user)
    {
        ClearAccount();
        account=new Community(user);
        ReturnAccount(this,new());
        Dashboard.ScrollToTop();
        Nickname.Text=user.Nickname==""?"米游社用户":user.Nickname;
        AccountId.Text="米游社 UID  "+user.Uid;
        Portrait.Source=Picture(user.Avatar);
        Pendant.Source=Picture(user.Pendant);
        Cards.ItemsSource=Rows([],"正在读取角色…");
        var saved=Persist();
        accountWork=new();
        _=LoadRoles(account,accountWork.Token,saved);
    }

    async Task LoadRoles(Community user,CancellationToken ct,bool saved)
    {
        var warning=saved?"":"账号未保存到磁盘。";
        AccountStatus(warning+"正在同步角色…");
        try{
            var roles=await readRoles(user,ct);
            if(ct.IsCancellationRequested)return;
            Cards.ItemsSource=Rows(roles,"当前账号暂无绑定角色");
            AccountStatus(warning+(user.Authorized?"已授权，请选择角色。":"网页会话仅可查看角色。可在「账号管理」中添加有抽卡权限的账号。"));
        }catch(Exception ex){
            if(ct.IsCancellationRequested)return;
            Cards.ItemsSource=Rows([],"角色读取失败");
            AccountStatus(warning+(ex is CommunityError?ex.Message:"无法读取角色，请检查网络。")+" 可通过「添加账号」重新登录。");
        }
    }

    async void Generate(object sender,RoutedEventArgs e)
    {
        if(account is not Community user)return;
        if(!user.Authorized){
            AddAccount(sender,e);
            Status.Text="网页会话缺少抽卡授权，请选择短信、扫码或含 stoken 的 Cookie 登录。";
            return;
        }
        var role=(Role)((FrameworkElement)sender).DataContext;
        accountWork?.Cancel();
        accountWork=new();
        var ct=accountWork.Token;
        AccountLink.Clear();
        AccountOutput.Visibility=Visibility.Collapsed;
        try{
            AccountStatus("正在获取"+role.Title+"抽卡链接…");
            var result=await user.Generate(role,ct);
            if(ct.IsCancellationRequested)return;
            AccountLink.Text=result;
            AccountOutput.Visibility=Visibility.Visible;
            AccountOutput.BringIntoView();
            AccountStatus("正在验证链接…");
            var message=await LinkCheck.Verify(result,role.Biz=="hk4e_cn"?0:2,0,ct);
            if(!ct.IsCancellationRequested)AccountStatus(message);
        }catch(Exception ex){
            if(!ct.IsCancellationRequested)AccountStatus(ex is CommunityError?ex.Message:"请求失败，请检查网络或重新登录。");
        }
    }

    void CopyAccount(object sender,RoutedEventArgs e)
    {
        try{Clipboard.SetText(AccountLink.Text);AccountStatus("已复制，请妥善保管。");}
        catch{AccountStatus("剪贴板忙，请重试。");}
    }
}

