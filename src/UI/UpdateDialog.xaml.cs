using System.Windows;

namespace HoYoGet;

public partial class UpdateDialog : Window
{
    internal UpdateDialog(string channel,Releases.Release release)
    {
        InitializeComponent();
        VersionTitle.Text=$"HoYoGet Next {release.Tag}";
        CurrentVersion.Text=$"当前版本 v{Releases.Local}   ·   {channel}";
        Notes.Text=string.IsNullOrWhiteSpace(release.Notes)?"此版本未提供更新说明，请查看发布页。":release.Notes;
    }

    void Download(object sender,RoutedEventArgs e)=>DialogResult=true;
}
