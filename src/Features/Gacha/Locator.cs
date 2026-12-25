using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
namespace HoYoGet;

internal static class Locator
{
    public static string? Detect(int game,int region,string? low=null)
    {
        low??=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"AppData","LocalLow");
        string data=game switch{0=>region==0?"YuanShen_Data":"GenshinImpact_Data",1=>"StarRail_Data",_=>"ZenlessZoneZero_Data"};
        string title=game switch{0=>region==0?"原神":"Genshin Impact",1=>"Star Rail",_=>"ZenlessZoneZero"};
        foreach(var company in new[]{"miHoYo","HoYoverse","Cognosphere"})
        foreach(var filename in new[]{"output_log.txt","Player.log"})
        {
            var log=Path.Combine(low,company,title,filename);
            if(!File.Exists(log))continue;
            try{
                using var reader=new StreamReader(File.Open(log,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete));
                var pattern=new Regex(@"[A-Z]:[\\/][^""<>|:*?\r\n]*?[\\/]"+data+@"\b",RegexOptions.IgnoreCase);
                while(reader.ReadLine() is string line)
                {
                    var m=pattern.Match(line);
                    if(!m.Success)continue;
                    var file=Latest(m.Value.Replace('/','\\'));
                    if(file!=null)return file;
                }
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException){}
        }
        return null;
    }

    public static string? Latest(string data)
    {
        var root=Path.Combine(data,"webCaches");
        if(!Directory.Exists(root))return null;
        return Directory.EnumerateDirectories(root)
            .Select(v=>Path.Combine(v,"Cache","Cache_Data","data_2"))
            .Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
    }
}
