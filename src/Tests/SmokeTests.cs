namespace HoYoGet;

public partial class App
{
    async System.Threading.Tasks.Task RunSelfTests(string[] args)
    {
        var window=new MainWindow();
        var temp=System.IO.Path.GetTempFileName();
        try{
            window.Show();
            var history=new CloudHistory();
            const string ys="https://webstatic.mihoyo.com/hk4e/event/e20190909gacha-v3/index.html?authkey=a%2Bb%3D&game_biz=hk4e_cn#/log";
            const string sr="https://public-operation-hkrpg.mihoyo.com/common/gacha_record/api/getGachaLog?authkey=";
            const string starRail="https://public-operation-hkrpg.mihoyo.com/common/hkrpg_gacha_record/api/getGachaLog";
            const string api=starRail+"?authkey=a%2Bb%3D&game_biz=hkrpg_cn&page=1";
            var rail=new CloudHistory();
            if(rail.Capture(starRail,1) || rail.Capture(api,0) || !rail.Capture(sr+"a%2Bb%3D",1)
                || !rail.Capture(api,1) || rail.Capture(api.Replace("page=1","page=2"),1)
                || rail.Items.Count!=1 || rail.Items[0].Url!=api
                || LinkCheck.Endpoint(api,1,0).GetLeftPart(System.UriPartial.Path)!=starRail)
                throw new System.Exception("Star Rail log capture failed");
            if(history.Capture(ys,1) || history.Capture(ys.Replace("mihoyo.com","mihoyo.com.example.org"),0)
                || history.Capture(sr,1) || !history.Capture(ys,0) || history.Items[0].Url!=ys
                || history.Items[0].Preview.Contains('?') || history.Capture(ys.Replace("#/log","&page=2"),0))
                throw new System.Exception("Cloud matching failed");
            for(int i=0;i<11;i++)history.Capture(sr+i,1);
            if(history.Items.Count!=10 || history.Items[0].Url!=sr+10 || history.Items[9].Url!=sr+1)
                throw new System.Exception("Cloud history failed");
            await ReleaseTests.Check(window,args);
            var rows=HoYoGet.MainWindow.Rows([new Role("hk4e_cn","1","test","60","cn_gf01","国服"),
                new Role("nap_cn","2","test","60","prod_gf_cn","国服")],"");
            await window.TestAccountFlow();
            window.Cards.ItemsSource=rows;
            window.Portrait.Source=new System.Windows.Media.Imaging.BitmapImage(new System.Uri("pack://application:,,,/assets/AppIcon.png"));
            window.UpdateLayout();
            window.Preview("account");
            if(window.Cards.Items.Count!=2)throw new System.Exception("Missing cards");
            foreach(var row in rows){
                var icon=new System.Windows.Media.Imaging.BitmapImage(new System.Uri(row.Icon));
                if(icon.PixelWidth<1 || !Cache.Valid(row.Link("test+/="),row.Biz=="hk4e_cn"?0:2,0))
                    throw new System.Exception("Role test failed");
            }
            if(!window.FullLink.IsReadOnly ||
                !LinkCheck.Inspect("""{"retcode":0,"data":{"list":[{"id":"1"}]}}""").StartsWith("验证通过") ||
                !LinkCheck.Inspect("""{"retcode":0,"data":{"list":[]}}""").StartsWith("验证通过") ||
                LinkCheck.Inspect("""{"retcode":0,"data":{}}""").StartsWith("验证通过") ||
                LinkCheck.Inspect("""{"retcode":0,"data":{"list":[{}]}}""").StartsWith("验证通过") ||
                !LinkCheck.Inspect("""{"retcode":-101,"message":"authkey timeout"}""").Contains("过期"))
                throw new System.Exception("Response check failed");
            for(int region=0;region<2;region++){
                var low=System.IO.Directory.CreateTempSubdirectory();
                try{
                    var log=low.CreateSubdirectory("miHoYo/"+(region==0?"原神":"Genshin Impact"));
                    var data=low.CreateSubdirectory("中文 游戏/"+(region==0?"YuanShen_Data":"GenshinImpact_Data"));
                    var folder=data.CreateSubdirectory("webCaches/2.58/Cache/Cache_Data");
                    var file=System.IO.Path.Combine(folder.FullName,"data_2");
                    var url="https://webstatic."+(region==0?"mihoyo.com":"hoyoverse.com")+"/hk4e/event/e20190909gacha-v3/index.html?auth_appid=webview_gacha&authkey=TEST&game_biz=";
                    System.IO.File.WriteAllText(file,"1/0/"+url+"\0");
                    System.IO.File.WriteAllText(System.IO.Path.Combine(log.FullName,"output_log.txt"),"Loading '"+data.FullName.Replace('\\','/')+"/Managed'");
                    var prefs=new Preferences();
                    if(!prefs.Save(low.FullName,0,region,file,true) ||
                       Preferences.Load(low.FullName).Recall(0,region,true)!=file ||
                       Preferences.Load(low.FullName).Recall(0,1-region)!=null)
                        throw new System.Exception("Settings test failed");
                    if(Locator.Detect(0,region,low.FullName)!=file || Cache.Find(file,0,region)!=url)
                        throw new System.Exception("Log detection failed");
                }finally{low.Delete(true);}
            }
            string[] codes=["hk4e","hkrpg","nap"];
            for(int game=0;game<3;game++)
            for(int region=0;region<2;region++){
                var url="https://public-operation-"+codes[game]+(region==0?".mihoyo.com":"-sg.hoyoverse.com")+"/gacha_info/api/getGachaLog?authkey=TEST";
                System.IO.File.WriteAllText(temp,new string('x',1048560)+"\0"+url+"\0");
                var endpoint=LinkCheck.Endpoint(url.Replace("TEST","a%2Bb%3D")+"#/log",game,region);
                if(endpoint.Host!=new System.Uri(url).Host || endpoint.Fragment!="" ||
                   System.Web.HttpUtility.ParseQueryString(endpoint.Query)["authkey"]!="a+b=" ||
                   Cache.Find(temp,game,region)!=url || Cache.Valid(url,game,1-region) ||
                   Cache.Valid(url,(game+1)%3,region) || Cache.Valid(url.Replace("https","http"),game,region))
                    throw new System.Exception("Cache test failed");
            }
            if(System.Array.Exists(args,a=>a=="--webview-test")){
                using var timeout=new System.Threading.CancellationTokenSource(System.TimeSpan.FromSeconds(20));
                await new AccountBrowser(window,BrowserPurpose.Verify).Open(timeout.Token);
            }
            if(System.Array.Exists(args,a=>a=="--community-test"))
                await new AccountBrowser(window,BrowserPurpose.Community).ProbeCommunity();
            Shutdown(0);
        }catch(System.Exception ex){
            System.Console.Error.WriteLine(ex);
            Shutdown(1);
        }finally{System.IO.File.Delete(temp);}
    }
}

