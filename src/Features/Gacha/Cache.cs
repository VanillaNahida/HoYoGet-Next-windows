using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;
namespace HoYoGet;

internal static class Cache
{
    public static bool Valid(string s,int game,int region)
    {
        if (!Uri.TryCreate(s, UriKind.Absolute,out var u) || u.Scheme!="https" ||
            !u.IsDefaultPort || u.UserInfo.Length>0 || s.Any(char.IsWhiteSpace)) return false;
        string[] codes=["hk4e","hkrpg","nap"];
        var domain=region==0?"mihoyo.com":"hoyoverse.com";
        var code=codes[game];
        if (u.Host!="public-operation-"+code+(region==0?"":"-sg")+"."+domain &&
            u.Host!="webstatic."+domain && u.Host!="webstatic-sea."+domain &&
            u.Host!="gs."+domain && u.Host!="gs.hoyoverse.com" && u.Host!="act."+domain) return false;
        if (!u.Host.EndsWith("."+domain)) return false;
        var q=HttpUtility.ParseQueryString(u.Query);
        var biz=q["game_biz"];
        if (!string.IsNullOrEmpty(biz) && biz!=code+(region==0?"_cn":"_global")) return false;
        return !string.IsNullOrWhiteSpace(q["authkey"]) &&
            (!string.IsNullOrEmpty(biz) || u.Host.StartsWith("public-operation-"+code) || u.AbsolutePath.Contains(code)) &&
            (u.AbsolutePath.Contains("gacha",StringComparison.OrdinalIgnoreCase) || u.AbsolutePath.Contains("event/e20190909gacha"));
    }

    public static string? Find(string path,int game,int region)
    {
        var files=Directory.Exists(path)?Directory.EnumerateFiles(path,"data_2",new EnumerationOptions {
            RecurseSubdirectories=true,MaxRecursionDepth=9,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint
        }).Where(f=>Path.GetFileName(Path.GetDirectoryName(f))=="Cache_Data").OrderByDescending(File.GetLastWriteTimeUtc).Take(1):new[]{path}.AsEnumerable();
        foreach(var f in files)
        {
            using var stream=new FileStream(f,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            byte[] buffer=new byte[1024*1024];
            string tail="";
            string? hit=null;
            int count;
            long limit=stream.Length;
            while(limit>0 && (count=stream.Read(buffer,0,(int)Math.Min(buffer.Length,limit)))>0)
            {
                limit-=count;
                var text=tail+Encoding.Latin1.GetString(buffer,0,count);
                foreach(Match m in Regex.Matches(text,@"https://[^\s\x00-\x20\x7f-\xff""'<>\\]{1,16384}"))
                    if ((limit==0 || m.Index+m.Length<text.Length) && Valid(m.Value,game,region)) hit=m.Value;
                tail=text[Math.Max(0,text.Length-16400)..];
            }
            if(hit!=null) return hit;
        }
        return null;
    }
}

