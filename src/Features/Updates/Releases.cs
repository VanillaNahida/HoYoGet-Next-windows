using System;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace HoYoGet;

internal static class Releases
{
    const string Repo="VanillaNahida/HoYoGet-Next-windows";
    public const string Project="https://github.com/"+Repo;
    public static readonly string Local=typeof(App).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
    public static string Sidebar=>"Windows   /   "+Local;
    public static string About=>"HoYoGet Next for Windows   ·   v"+Local;

    static readonly HttpClient Client=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false})
        {Timeout=TimeSpan.FromSeconds(12),MaxResponseContentBufferSize=1024*1024};

    // Keep the version baked into the running binary separate from GitHub's latest published tag.
    static (Version Core,string Suffix) Parse(string value)
    {
        var m=Regex.Match(value.Trim(),@"^[vV]?(\d+\.\d+(?:\.\d+){0,2})(?:-([a-zA-Z0-9.-]+))?(?:\+[a-zA-Z0-9.-]+)?$");
        if(!m.Success || !Version.TryParse(m.Groups[1].Value,out var v))throw new FormatException();
        return (new Version(v.Major,v.Minor,Math.Max(0,v.Build),Math.Max(0,v.Revision)),m.Groups[2].Value);
    }

    internal static int Compare(string left,string right)
    {
        var a=Parse(left);
        var b=Parse(right);
        var core=a.Core.CompareTo(b.Core);
        if(core!=0)return core;
        if(a.Suffix=="" || b.Suffix=="")return b.Suffix.Length.CompareTo(a.Suffix.Length);
        var x=a.Suffix.Split('.');
        var y=b.Suffix.Split('.');
        for(int i=0;i<Math.Min(x.Length,y.Length);i++){
            bool nx=int.TryParse(x[i],out var l), ny=int.TryParse(y[i],out var r);
            int cmp=nx && ny?l.CompareTo(r):nx!=ny?(nx?-1:1):string.CompareOrdinal(x[i],y[i]);
            if(cmp!=0)return cmp;
        }
        return x.Length.CompareTo(y.Length);
    }

    internal static async Task<string?> Latest(HttpClient? http=null)
    {
        http??=Client;
        using var req=new HttpRequestMessage(HttpMethod.Get,Project+"/releases/latest");
        req.Headers.UserAgent.ParseAdd("HoYoGet/"+Local);
        try{
            using var response=await http.SendAsync(req,HttpCompletionOption.ResponseHeadersRead);
            const string prefix="/"+Repo+"/releases/tag/";
            if(response.Headers.Location is Uri location){
                var target=new Uri(req.RequestUri!,location);
                if(target.Host=="github.com" && target.AbsolutePath.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))
                    return Uri.UnescapeDataString(target.AbsolutePath[prefix.Length..]);
            }
        }catch(Exception ex) when(ex is HttpRequestException or TaskCanceledException){
            // The API host may remain accessible when the website is unavailable.
        }
        using var api=new HttpRequestMessage(HttpMethod.Get,"https://api.github.com/repos/"+Repo+"/releases/latest");
        api.Headers.UserAgent.ParseAdd("HoYoGet/"+Local);
        using var result=await http.SendAsync(api);
        if(result.StatusCode==HttpStatusCode.NotFound)return null;
        using var doc=JsonDocument.Parse(await result.EnsureSuccessStatusCode().Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("tag_name").GetString();
    }
}
