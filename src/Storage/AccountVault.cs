using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace HoYoGet;

internal sealed class AccountData
{
    public string Mid { get; set; } = "";
    public string Uid { get; set; } = "";
    public string Nickname { get; set; } = "";
    public string Avatar { get; set; } = "";
    public string Pendant { get; set; } = "";
    public string Session { get; set; } = "";
    public Dictionary<string,string> Cookies { get; set; } = new();
    public bool SameUser(AccountData other) =>
        Uid.Length > 0 && Uid == other.Uid && (Mid=="" || other.Mid=="" || Mid==other.Mid);
}

// This file is bound to the current Windows user. Passwords and SMS codes never enter it.
internal sealed class AccountVault
{
    public List<AccountData> Users { get; set; } = new();
    public string Selected { get; set; } = "";
    public AccountData? Current => Users.FirstOrDefault(u=>u.Uid==Selected);
    static string FileName(string folder) => Path.Combine(folder,"accounts.dat");

    public static AccountVault Load(string folder)
    {
        var file=FileName(folder);
        if(!File.Exists(file))return new();
        var bytes=ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser);
        try {
            var vault=JsonSerializer.Deserialize<AccountVault>(bytes) ?? throw new InvalidDataException();
            if(vault.Users==null || vault.Users.Any(u=>string.IsNullOrWhiteSpace(u.Uid) || u.Cookies==null))
                throw new InvalidDataException();
            return vault;
        } finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public void Save(string folder)
    {
        Directory.CreateDirectory(folder);
        var file=FileName(folder);
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new { Users, Selected });
        try {
            var encrypted=ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser);
            File.WriteAllBytes(file+".tmp",encrypted);
            File.Move(file+".tmp",file,true);
        } finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public void Select(AccountData user)
    {
        if(string.IsNullOrWhiteSpace(user.Uid))throw new CommunityError("没有取得米游社 UID，请重新登录。");
        var old=Users.FirstOrDefault(u=>u.Uid==user.Uid);
        if(old!=null && old.SameUser(user) && old.Mid!="" && user.Session==""){
            user.Mid=old.Mid;
            user.Session=old.Session;
        }
        Users.RemoveAll(u=>u.Uid==user.Uid);
        Users.Insert(0,user);
        Selected=user.Uid;
    }

    public AccountVault Without(string uid)
    {
        var remaining=Users.Where(u=>u.Uid!=uid).ToList();
        return new AccountVault {
            Users=remaining,
            Selected=Selected==uid ? remaining.FirstOrDefault()?.Uid??"" : Selected
        };
    }
}
