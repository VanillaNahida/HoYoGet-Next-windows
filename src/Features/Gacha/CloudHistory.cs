using System;
using System.Collections.ObjectModel;
using System.Web;

namespace HoYoGet;

internal sealed record CloudLink(int Game,string Url,string Key,DateTime Time)
{
    public string Title => (Game==0?"云·原神":"云·星穹铁道")+"   ·   "+Time.ToString("MM-dd HH:mm:ss");
    public string Preview => new Uri(Url).GetLeftPart(UriPartial.Path);
    public override string ToString()=>Title;
}

internal sealed class CloudHistory
{
    public ObservableCollection<CloudLink> Items { get; } = new();

    public bool Capture(string url,int game)
    {
        if(url.Length>16384 || !url.Contains("authkey=",StringComparison.OrdinalIgnoreCase)
            || !Cache.Valid(url,game,0))return false;
        var uri=new Uri(url);
        var query=HttpUtility.ParseQueryString(uri.Query);
        var key=query["authkey"]!;
        if(query.GetValues("authkey")?.Length!=1)return false;
        for(int i=0;i<Items.Count;i++){
            var item=Items[i];
            if(item.Game!=game || item.Key!=key)continue;
            // A page or legacy request can arrive before the Star Rail log API.
            if(game!=1 || !LinkCheck.IsStarRailLog(uri) || LinkCheck.IsStarRailLog(new Uri(item.Url)))return false;
            Items.RemoveAt(i);
            break;
        }
        Items.Insert(0,new(game,url,key,DateTime.Now));
        if(Items.Count>10)Items.RemoveAt(10);
        return true;
    }
}
