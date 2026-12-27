using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace HoYoGet;

internal static class ReleaseTests
{
    sealed class Fixture(bool redirect) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            var reply=new HttpResponseMessage(HttpStatusCode.NotFound);
            if(request.RequestUri!.Host=="api.github.com"){
                reply.StatusCode=HttpStatusCode.OK;
                reply.Content=new StringContent("""{"tag_name":"v3.0.0"}""");
            }else if(redirect){
                reply.StatusCode=HttpStatusCode.OK;
                reply.RequestMessage=new(HttpMethod.Get,new Uri(request.RequestUri,"tag/v2.0.0"));
                reply.Content=new StringContent("<h2>更新内容</h2><ul><li>A &amp; B</li></ul><h2>Windows x64 下载</h2>");
            }
            return Task.FromResult(reply);
        }
    }

    sealed class PendingRelease : HttpMessageHandler
    {
        public readonly TaskCompletionSource<HttpResponseMessage> Pending=new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
            =>Pending.Task;
    }

    internal static async Task Check(MainWindow window,string[] args)
    {
        foreach(var weight in new[]{FontWeights.Normal,FontWeights.Bold}){
            var face=new Typeface(window.FontFamily,FontStyles.Normal,weight,FontStretches.Normal);
            if(!face.TryGetGlyphTypeface(out var glyph) || !glyph.FontUri.AbsoluteUri.StartsWith("pack://application:,,,/assets/fonts/MiSans-",StringComparison.OrdinalIgnoreCase)
                || !glyph.CharacterToGlyphMap.ContainsKey('原'))
                throw new Exception("MiSans package font resolution failed: "+glyph?.FontUri);
        }
        if(window.SmsTab.FontFamily.Source!=window.FontFamily.Source)throw new Exception("Button font: "+window.SmsTab.FontFamily.Source);
        if(!File.Exists(Path.Combine(AppContext.BaseDirectory,"assets/gt4/index.html")))throw new Exception("Missing GT4 resources");
        int index=Array.IndexOf(args,"--expect-tag");
        if(index>=0 && "v"+Releases.Local!=args[index+1])throw new Exception("Unexpected local version "+Releases.Local);
        if(Releases.Compare("v1.10.0","v1.9.9")<=0 || Releases.Compare("1.0.0","1.0.0-BETA")<=0 ||
           Releases.Compare("v1.0.0-rc.2","1.0.0-rc.10")>=0 || Releases.Compare("1.1","1.1.0")!=0 ||
           Releases.Compare("v0.1.0","1.0.0")>=0)throw new Exception("Version comparison failed");
        using var redirect=new HttpClient(new Fixture(true));
        using var api=new HttpClient(new Fixture(false));
        if((await Releases.Latest(true,api))?.Tag!="v3.0.0" || await Releases.Latest(false,api)!=null)
            throw new Exception("Release fallback failed");
        foreach(bool github in new[]{false,true}){
            var version=await Releases.Latest(github,redirect);
            if(version is not {Tag:"v2.0.0",Notes:"• A & B"})throw new Exception("Release parsing failed");
            var dialog=new UpdateDialog(github?"GitHub":"CNB",version);
            if(dialog.Notes.Text!=version.Notes)throw new Exception("Missing notes");
            dialog.Close();
            if(Array.IndexOf(args,"--release-live")>=0){
                var live=await Releases.Latest(github);
                if(string.IsNullOrWhiteSpace(live?.Notes))throw new Exception("Missing live notes");
            }
        }
        var pending=new PendingRelease();
        using var client=new HttpClient(pending);
        var startup=window.CheckUpdate(false,client);
        // A newer check supersedes the in-flight request, just like changing channels.
        var status=window.Status.Text;
        var unavailable=new PendingRelease();
        unavailable.Pending.SetException(new HttpRequestException());
        using var offline=new HttpClient(unavailable);
        await window.CheckUpdate(false,offline);
        pending.Pending.SetResult(new HttpResponseMessage(HttpStatusCode.OK){
            RequestMessage=new(HttpMethod.Get,Releases.LatestUrl(window.UpdateChannel.SelectedIndex==1).Replace("/latest","/tag/v999.0.0")),
            Content=new StringContent("<h2>更新内容</h2>test")
        });
        await startup;
        if(window.Status.Text!=status)throw new Exception("Background update changed status");
        var folder=Directory.CreateTempSubdirectory();
        try{
            var prefs=Preferences.Load(folder.FullName);
            if(prefs.UseGitHubUpdates)throw new Exception("Expected CNB");
            prefs.UseGitHubUpdates=true;
            if(!prefs.Save(folder.FullName) || !Preferences.Load(folder.FullName).UseGitHubUpdates)
                throw new Exception("Channel persistence failed");
        }finally{folder.Delete(true);}
    }
}
