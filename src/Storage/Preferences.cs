using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace HoYoGet;

internal sealed class Preferences
{
    // A self-extracting bundle runs from a temporary directory. Keep user files next to the EXE.
    internal static readonly string ProgramDirectory = Environment.ProcessPath is string exe &&
        !string.Equals(Path.GetFileNameWithoutExtension(exe),"dotnet",StringComparison.OrdinalIgnoreCase)
        ? Path.GetDirectoryName(exe)! : AppContext.BaseDirectory;
    internal static readonly string Root = Path.Combine(ProgramDirectory,"data");
    internal static readonly string Profile = Path.Combine(Root,"WebView2");
    internal static readonly string Avatar = Path.Combine(Root,"avatar.jpg");
    static string Key(int g,int r) => new[]{"ys","sr","zzz"}[g] + (r==0?"-china":"-global");
    public bool UseGitHubUpdates { get; set; }
    public int Game { get; set; }
    public int Region { get; set; }
    public Dictionary<string,string> Paths { get; set; } = new();
    public HashSet<string> Manual { get; set; } = new();

    public static Preferences Load(string folder)
    {
        try {
            var p=JsonSerializer.Deserialize<Preferences>(File.ReadAllText(Path.Combine(folder,"settings.json")));
            if(p is { Game: >=0 and <3, Region: >=0 and <2, Paths:not null, Manual:not null }) return p;
        } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException){}
        return new();
    }

    public string? Recall(int game,int region,bool manualOnly=false)
    {
        var key=Key(game,region);
        if(manualOnly && !Manual.Contains(key)) return null;
        if(!Paths.TryGetValue(key,out var path) || !Path.IsPathFullyQualified(path))return null;
        return File.Exists(path)||Directory.Exists(path)?path:null;
    }

    public bool Save(string folder,int game,int region,string? path,bool manual)
    {
        Game=game;
        Region=region;
        string key=Key(game,region);
        if(manual)Manual.Add(key);else Manual.Remove(key);
        if(path!=null)Paths[key]=path;
        return Save(folder);
    }

    public bool Save(string folder)
    {
        try {
            Directory.CreateDirectory(folder);
            var file=Path.Combine(folder,"settings.json");
            File.WriteAllText(file+".tmp",JsonSerializer.Serialize(this,new JsonSerializerOptions{WriteIndented=true}));
            File.Move(file+".tmp",file,true);
            return true;
        } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){return false;}
    }
}
