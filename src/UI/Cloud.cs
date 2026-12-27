using System;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace HoYoGet;

public partial class MainWindow
{
    readonly CloudHistory history=new();
    readonly DispatcherTimer toastTimer=new(){Interval=TimeSpan.FromSeconds(3)};

    void WatchCloud(WebView2 browser,int game)
    {
        void Observe(string url)
        {
            if(view!=browser || !history.Capture(url,game))return;
            HistoryButton.Visibility=Visibility.Visible;
            CopyCapture(url,true);
        }
        var core=browser.CoreWebView2;
        core.NavigationStarting+=(_,e)=>Observe(e.Uri);
        core.FrameNavigationStarting+=(_,e)=>Observe(e.Uri);
        core.NewWindowRequested+=(_,e)=>Observe(e.Uri);
        core.SourceChanged+=(_,_)=>Observe(core.Source);
        core.AddWebResourceRequestedFilter("https://*.mihoyo.com/*",CoreWebView2WebResourceContext.All,
            CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested+=(_,e)=>Observe(e.Request.Uri);
    }

    void ShowHistory(object sender,RoutedEventArgs e)=>HistoryPopup.IsOpen=true;

    void CopyCard(object sender,RoutedEventArgs e)
    {
        if(sender is FrameworkElement { DataContext: CloudLink item }){
            HistoryPopup.IsOpen=false;
            CopyCapture(item.Url,false);
        }
    }

    void CopyCapture(string url,bool automatic)
    {
        var prefix=automatic?"抽卡链接已获取，":"";
        try{
            Clipboard.SetText(url);
            ToastText.Text=prefix+"已复制到剪贴板";
        }catch(System.Runtime.InteropServices.ExternalException){
            ToastText.Text=prefix+"剪贴板忙，请在近期链接中重试";
        }
        Toast.IsOpen=true;
        toastTimer.Stop();
        toastTimer.Start();
    }
}
