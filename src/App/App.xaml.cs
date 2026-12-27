using System.Threading;
using System.Windows;

namespace HoYoGet;
public partial class App : Application
{
    EventWaitHandle? activate;
    RegisteredWaitHandle? listener;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if(System.Array.Exists(e.Args,a=>a=="--self-test")){
            await System.Windows.Threading.Dispatcher.Yield();
            await RunSelfTests(e.Args);
            return;
        }
        activate=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\HoYoGet.Next.Activate",out bool first);
        if(!first){
            activate.Set();
            Shutdown();
            return;
        }
        var window=new MainWindow();
        window.Show();
        listener=ThreadPool.RegisterWaitForSingleObject(activate,(_,_)=>Dispatcher.InvokeAsync(()=>{
            if(!window.IsVisible)return;
            if(window.WindowState==WindowState.Minimized)window.WindowState=WindowState.Normal;
            window.Activate();
        }),null,Timeout.Infinite,false);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        listener?.Unregister(null);
        activate?.Dispose();
        base.OnExit(e);
    }
}
