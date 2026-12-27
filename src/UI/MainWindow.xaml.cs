using System;
using System.IO;
using System.Diagnostics;
using System.Net.Http;

using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
namespace HoYoGet;
public partial class MainWindow : Window
{
    string? path,link;
    int revision;
    System.Threading.CancellationTokenSource? pending;
    WebView2? view;
    static readonly HttpClient http=new(){Timeout=TimeSpan.FromSeconds(15)};
    static readonly string[] urls=["https://ys.mihoyo.com/cloud/#/","https://sr.mihoyo.com/cloud/#/"];
    public MainWindow()
    {
        InitializeComponent();
        HistoryCards.ItemsSource=history.Items;
        toastTimer.Tick+=(_,_)=>{toastTimer.Stop();Toast.IsOpen=false;};
        Nav.SelectedIndex=0;
        Game.SelectedIndex=prefs.Game;
        Region.SelectedIndex=prefs.Region;
        UpdateChannel.SelectedIndex=prefs.UseGitHubUpdates?1:0;
        ready=true;
        if(Array.IndexOf(Environment.GetCommandLineArgs(),"--self-test")<0){
            Loaded+=(_,_)=>Restore();
            ContentRendered+=StartupCheck;
        }
        passport.Verify=VerifyChallenge;
        openDevicePage=ct=>new AccountBrowser(this,BrowserPurpose.Device).Open(ct);
        cooldown.Tick+=(_,_)=>UpdateCooldown();
        Closed+=(_,_)=>{revision++;pending?.Cancel();accountWork?.Cancel();StopLogin();cooldown.Stop();toastTimer.Stop();var old=view;view=null;old?.Dispose();};
    }
    void Clear(object s,RoutedEventArgs e)
    {
        revision++;
        pending?.Cancel();
        FullLink.Clear();
        FullLink.Visibility=Visibility.Collapsed;
        link=null;
        Result.Text=Status.Text="";
    }
    void Reset(object s,SelectionChangedEventArgs e)
    {
        if(ready)Restore();
    }
    readonly Preferences prefs=Preferences.Load(Preferences.Root);
    bool ready,manual;
    void Remember(string? selected)
    {
        if(!prefs.Save(Preferences.Root,Game.SelectedIndex,Region.SelectedIndex,selected,manual))
            Status.Text="无法保存配置，请确认程序目录下的 data 文件夹可写。";
    }
    void Restore()
    {
        var saved=prefs.Recall(Game.SelectedIndex,Region.SelectedIndex,true);
        if(saved!=null)Choose(saved);
        else Auto(this,new());
    }
    async void Auto(object s,RoutedEventArgs e)
    {
        Choose(null);
        int id=revision,g=Game.SelectedIndex,r=Region.SelectedIndex;
        PathLabel.Text="正在检测…";
        var fallback=prefs.Recall(g,r);
        var found=await Task.Run(()=>Locator.Detect(g,r))??fallback;
        if(id==revision && found!=null)Remember(found);
        if(id==revision)PathLabel.Text=found??"未检测到缓存，请打开游戏历史记录后重试或手动选择。";
    }
    void Choose(string? p)
    {
        Clear(this,new());
        path=p;
        manual=p!=null;
        Remember(p);
        ReadButton.Content=manual?"读取缓存":"自动获取";
        PathLabel.Text=p??"尚未选择目录";
    }
    void Folder(object s,RoutedEventArgs e)
    {
        var d=new OpenFolderDialog();
        if(d.ShowDialog()==true)Choose(d.FolderName);
    }
    void FilePick(object s,RoutedEventArgs e)
    {
        var d=new OpenFileDialog{Filter="游戏缓存或日志|data_2;*.log;*.txt|所有文件|*.*"};
        if(d.ShowDialog()==true)Choose(d.FileName);
    }
    async void Read(object s,RoutedEventArgs e)
    {
        var selected=manual?path:null;
        Clear(s,e);
        int id=revision,g=Game.SelectedIndex,r=Region.SelectedIndex;
        ReadButton.IsEnabled=false;
        Result.Text="正在读取…";
        try{
            var p=selected??await Task.Run(()=>Locator.Detect(g,r))??prefs.Recall(g,r);
            if(id!=revision)return;
            if(p==null){Result.Text="未检测到游戏缓存，请先打开历史记录或手动选择目录。";return;}
            Remember(p);
            PathLabel.Text=p;
            var value=await Task.Run(()=>Cache.Find(p,g,r));
            if(id!=revision)return;
            if(value==null){Result.Text="未找到匹配链接，请检查区服并重新打开游戏历史记录。";return;}
            link=value;
            FullLink.Text=value;
            FullLink.Visibility=Visibility.Visible;
            FullLink.ScrollToHome();
            Result.Text="正在向官方接口验证链接…";
            Result.BringIntoView();
            using var check=new System.Threading.CancellationTokenSource();
            pending=check;
            try{
                var message=await LinkCheck.Verify(value,g,r,check.Token);
                if(id==revision)Result.Text=message;
            }finally{pending=null;}
        }catch(Exception){if(id==revision)Result.Text="无法读取，请检查文件权限或换一个目录。";}
        finally{ReadButton.IsEnabled=true;}
    }
    void Copy(object s,RoutedEventArgs e)
    {
        if(link==null){Status.Text="请先获取链接。";return;}
        try{Clipboard.SetText(link);Status.Text="已复制，请妥善保管。";}catch{Status.Text="剪贴板忙，请重试。";}
    }
    async void Navigate(object s,SelectionChangedEventArgs e)
    {
        int n=Nav.SelectedIndex;
        if(n<0)return;
        CloseWeb(s,e);
        if(n!=1)StopLogin();
        Heading.Text=((ListBoxItem)Nav.SelectedItem).Content.ToString();
        Local.Visibility=n==0?Visibility.Visible:Visibility.Collapsed;
        AccountPage.Visibility=n==1?Visibility.Visible:Visibility.Collapsed;
        Online.Visibility=n==2?Visibility.Visible:Visibility.Collapsed;
        About.Visibility=n==3?Visibility.Visible:Visibility.Collapsed;
        Status.Text="";
        if(n==1)ShowAccounts();
        if(n==2){
            Site.ItemsSource=new[]{"云·原神","云·星穹铁道"};
            Site.SelectedIndex=0;
        }
        if(n==3)await LoadAvatar();
    }
    void DisplayAvatar(byte[] bytes)
    {
        using var data=new MemoryStream(bytes);
        var b=new BitmapImage();
        b.BeginInit();
        b.CacheOption=BitmapCacheOption.OnLoad;
        b.StreamSource=data;
        b.EndInit();
        Avatar.Source=b;
    }
    async Task LoadAvatar()
    {
        var file=Preferences.Avatar;
        try{
            DisplayAvatar(await File.ReadAllBytesAsync(file));
            if(File.GetLastWriteTimeUtc(file)>DateTime.UtcNow.AddDays(-1))return;
        }catch{ /* Missing or unreadable image: refresh from the original source. */ }
        try{
            var bytes=await http.GetByteArrayAsync("https://q1.qlogo.cn/g?b=qq&nk=3051979160&s=640");
            DisplayAvatar(bytes);
            Directory.CreateDirectory(Preferences.Root);
            await File.WriteAllBytesAsync(file,bytes);
        }catch{ /* Keep the cached image or bundled icon when offline. */ }
    }
    void CloseWeb(object s,RoutedEventArgs e)
    {
        toastTimer.Stop();
        Toast.IsOpen=HistoryPopup.IsOpen=false;
        var old=view;
        view=null;
        Host.Children.Clear();
        old?.Dispose();
        Status.Text="网页已关闭，登录状态由本地浏览器配置保存。";
    }
    void Refresh(object s,RoutedEventArgs e)
    {
        if(view?.CoreWebView2!=null)view.Reload();else LoadSite();
    }
    void OpenSite(object s,SelectionChangedEventArgs e)=>LoadSite();
    async void LoadSite()
    {
        if(Nav.SelectedIndex!=2 || Site.SelectedIndex<0)return;
        CloseWeb(this,new());
        var url=urls[Site.SelectedIndex];
        var w=view=new WebView2();
        Status.Text="正在启动 Edge WebView2…";
        try{
            Directory.CreateDirectory(Preferences.Profile);
            Host.Children.Add(w);
            var env=await CoreWebView2Environment.CreateAsync(null,Preferences.Profile);
            if(view!=w)return;
            await w.EnsureCoreWebView2Async(env);
            if(view!=w)return;
            WatchCloud(w,Site.SelectedIndex);
            w.NavigationCompleted+=(_,a)=>{if(view!=w)return;
                Status.Text=a.IsSuccess?"打开抽卡历史后将自动复制匹配链接，请勿分享  ·  切换页面将关闭网页":"加载失败，请检查网络后刷新。"+a.WebErrorStatus;};
            w.Source=new Uri(url);
        }catch{if(view==w){CloseWeb(this,new());Status.Text="启动失败，请检查 data 目录写入权限和 Edge WebView2 Runtime 后刷新。";}}
    }
    void Source(object s,RoutedEventArgs e)=>Process.Start(new ProcessStartInfo(Releases.Project){UseShellExecute=true});
    int updateRequest;
    async void StartupCheck(object? sender,EventArgs e)
    {
        ContentRendered-=StartupCheck;
        await CheckUpdate(false);
    }

    void ChannelChanged(object sender,SelectionChangedEventArgs e)
    {
        if(!ready)return;
        updateRequest++;
        UpdateButton.IsEnabled=true;
        prefs.UseGitHubUpdates=UpdateChannel.SelectedIndex==1;
        Status.Text=prefs.Save(Preferences.Root)?"":"更新渠道未能保存，请检查 data 目录权限。";
    }

    async void Update(object sender,RoutedEventArgs e)=>await CheckUpdate(true);

    internal async Task CheckUpdate(bool manualCheck,HttpClient? client=null)
    {
        int request=++updateRequest;
        bool github=prefs.UseGitHubUpdates;
        string channel=github?"GitHub":"CNB";
        bool Current()=>request==updateRequest && IsVisible && (!manualCheck || Nav.SelectedIndex==3);
        if(manualCheck){
            UpdateButton.IsEnabled=false;
            Status.Text=$"正在通过 {channel} 检查更新…";
        }
        try{
            var release=await Releases.Latest(github,client);
            if(!Current())return;
            if(release==null){
                if(manualCheck)Status.Text="未找到公开发布的版本。";
                return;
            }
            bool newer=Releases.Compare(release.Tag,Releases.Local)>0;
            if(manualCheck)Status.Text=$"当前 v{Releases.Local}   ·   {channel} {release.Tag}   ·   "+
                (newer?"发现新版本":"暂无更新");
            if(!newer)return;
            var dialog=new UpdateDialog(channel,release){Owner=this};
            if(dialog.ShowDialog()!=true)return;
            var url=Releases.LatestUrl(github);
            try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
            catch{MessageBox.Show(this,"无法打开浏览器，请访问 "+url,"前往下载");}
        }catch(Exception){
            if(manualCheck && Current())Status.Text=$"{channel} 检查更新失败，请稍后重试。";
        }finally{
            if(manualCheck && request==updateRequest)UpdateButton.IsEnabled=true;
        }
    }
}
