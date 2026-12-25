using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;

namespace HoYoGet;

public partial class MainWindow
{
    record AccountRow(string Uid, string Name, BitmapImage? Photo, BitmapImage? Frame, bool Active);
    bool returnToManager;

    AccountRow[] AccountRows() => vault!.Users.Select(user =>
        new AccountRow(user.Uid, user.Nickname, Picture(user.Avatar), Picture(user.Pendant),
            user.Uid == vault.Selected)).ToArray();

    ContextMenu AccountMenu()
    {
        var menu=new ContextMenu {
            FontFamily=FontFamily,
            PlacementTarget=SwitchButton, Placement=PlacementMode.Bottom,
            VerticalOffset=4, MinWidth=245, MaxWidth=335
        };
        foreach(var row in AccountRows()){
            var item=new MenuItem {
                Header=row, HeaderTemplate=(DataTemplate)FindResource("accountMenuRow"),
                IsChecked=row.Active
            };
            item.Click+=(_,_)=>PickUser(row.Uid);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var add=new MenuItem { Header="＋ 添加账号" };
        add.Click+=AddAccount;
        menu.Items.Add(add);
        return menu;
    }

    void SwitchAccount(object sender,RoutedEventArgs e) => AccountMenu().IsOpen=true;

    void PickUser(string uid)
    {
        if(account?.User.Uid==uid)return;
        var user=vault?.Users.FirstOrDefault(u=>u.Uid==uid);
        if(user==null)return;
        vault!.Select(user);
        Activate(user);
    }

    void ManageAccounts(object sender,RoutedEventArgs e)
    {
        StopLogin();
        Heading.Text="账号管理";
        Status.Text="";
        SignIn.Visibility=Dashboard.Visibility=AccountBar.Visibility=Visibility.Collapsed;
        ManagedAccounts.ItemsSource=AccountRows();
        Manager.Visibility=Visibility.Visible;
    }

    void AddAccount(object sender,RoutedEventArgs e)
    {
        returnToManager=Manager.IsVisible;
        Manager.Visibility=Dashboard.Visibility=AccountBar.Visibility=Visibility.Collapsed;
        ManagedAccounts.ItemsSource=null;
        SignIn.Visibility=Visibility.Visible;
        Heading.Text=account==null?"账号登录":"添加账号";
        ReturnButton.Visibility=account==null?Visibility.Collapsed:Visibility.Visible;
        ReturnButton.Content=returnToManager?"返回账号管理":"返回当前账号";
        LoginTitle.Text=account==null?"选择登录方式":"添加账号或重新登录";
        SetMode("Sms");
        SignIn.ScrollToTop();
    }

    void BackFromLogin(object sender,RoutedEventArgs e)
    {
        if(returnToManager)ManageAccounts(sender,e);
        else ReturnAccount(sender,e);
    }

    void ReturnAccount(object sender,RoutedEventArgs e)
    {
        StopLogin();
        Heading.Text="账号登录";
        SignIn.Visibility=Manager.Visibility=Visibility.Collapsed;
        ManagedAccounts.ItemsSource=null;
        Dashboard.Visibility=AccountBar.Visibility=Visibility.Visible;
        Status.Text=dashboardMessage;
    }

    void Logout(object sender,RoutedEventArgs e)
    {
        if(account!=null)ConfirmRemoval(account.User.Uid,"退出登录");
    }

    void DeleteAccount(object sender,RoutedEventArgs e)
    {
        if(((FrameworkElement)sender).DataContext is AccountRow row)
            ConfirmRemoval(row.Uid,"删除账号记录");
    }

    void ConfirmRemoval(string uid,string title)
    {
        var target=vault?.Users.FirstOrDefault(u=>u.Uid==uid);
        if(target==null)return;
        if(MessageBox.Show(this,$"从本机移除「{target.Nickname}」的登录记录？\n米游社 UID {uid}\n\n再次使用需要重新登录，不影响游戏数据。",
            title,MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)==MessageBoxResult.OK)
            RemoveAccount(uid);
    }

    void RemoveAccount(string uid)
    {
        if(vault==null)return;
        var target=vault.Users.FirstOrDefault(u=>u.Uid==uid);
        if(target==null)return;
        var inManager=Manager.IsVisible;
        var current=vault.Selected==uid;

        // Stage the change so a failed disk write cannot remove or reorder the active list.
        var updated=vault.Without(uid);
        if(!vaultLocked){
            try{updated.Save(accountFolder);}
            catch{
                Status.Text="无法更新本地账号文件，未删除记录。请检查 data 目录权限。";
                return;
            }
        }
        vault=updated;
        pictures.Remove(target.Avatar);
        pictures.Remove(target.Pendant);
        if(current){
            if(updated.Current is not AccountData next){
                ClearAccount();
                AddAccount(this,new());
                return;
            }
            Activate(next);
        }
        if(inManager)ManageAccounts(this,new());
    }
}
