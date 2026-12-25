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
                reply.StatusCode=HttpStatusCode.Found;
                reply.Headers.Location=new Uri(Releases.Project+"/releases/tag/v2.0.0");
            }
            return Task.FromResult(reply);
        }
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
        if(await Releases.Latest(redirect)!="v2.0.0" || await Releases.Latest(api)!="v3.0.0")
            throw new Exception("Release tag parsing failed");
    }
}
