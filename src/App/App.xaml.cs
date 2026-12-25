namespace HoYoGet;
public partial class App : System.Windows.Application
{
    protected override async void OnStartup(System.Windows.StartupEventArgs e)
    {
        base.OnStartup(e);
        if(!System.Array.Exists(e.Args,a=>a=="--self-test")){new MainWindow().Show();return;}
        await RunSelfTests(e.Args);
    }
}
