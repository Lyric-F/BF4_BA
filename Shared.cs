using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BattleAssistant;

internal static class Files
{
    internal static string Base => AppContext.BaseDirectory;
    internal static string Package => Path.Combine(Base,"Engine");
    internal static string Data => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BF4_BA");
    internal static string Jobs => Path.Combine(Data,"Diagnostics");
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented=true };
    internal static T? Read<T>(string path)
    {
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(path),Json); }
        catch(Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return default; }
    }
    internal static void Write(string path,object value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            File.WriteAllText(tmp,JsonSerializer.Serialize(value,Json));
            File.Move(tmp,path,true);
        } finally { File.Delete(tmp); }
    }
    internal static bool Equal(string a,string b) => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),StringComparison.OrdinalIgnoreCase);
    internal static bool IsIPv4(string s) => Regex.IsMatch(s,@"^\d{1,3}(\.\d{1,3}){3}$") && IPAddress.TryParse(s,out var ip)
        && ip.ToString()==s && ip.GetAddressBytes()[0] is >0 and <224;
}

internal sealed record Installation(string InstallationId,string Version,string ServerName,string AdvertiseAddress,
    int PanelPort,int GamePort,int RconPort,string ServerDirectory,string GameServerDirectory)
{
    public string Url => $"http://127.0.0.1:{PanelPort}/";
    public static Installation? Load(string root)
    {
        var file=Path.Combine(root,"managed-install.json");
        if(!File.Exists(file))return null;
        var mark=Files.Read<Installation>(file);
        var info=Files.Read<Installation>(Path.Combine(root,"settings","host-settings.json"));
        if(info is null || mark is null || !Guid.TryParse(mark.InstallationId,out _) || info.InstallationId!=mark.InstallationId
            || info.PanelPort is <1024 or >65535 || !Files.IsIPv4(info.AdvertiseAddress??"")
            || !Files.Equal(info.ServerDirectory,Path.Combine(root,"runtime","Blaze"))
            || !Files.Equal(info.GameServerDirectory,Path.Combine(root,"runtime","GameServer")))
            throw new InvalidDataException("安装记录与目录不匹配。请选回原安装目录，或选择一个新目录。");
        return info with { Version=mark.Version };
    }
}

internal sealed record Job(string Mode,string InstallRoot,string Source,string ServerName,string PlayMode,string Address,
    string? InstallationId,string Directory,string PlayerId,string ExtraArguments,bool AllowAddressRestart=false,bool AcceptVersion=false,string? Procon=null)
{
    // A fresh loopback instance has no inbound firewall rules. Legacy installations and
    // any instance that has used LAN keep the original administrator workflow.
    internal bool LocalOnly(){
        if(Mode is "Launch" or "Verify")return false;
        var info=Installation.Load(InstallRoot);
        if(info==null)return Mode is "Start" or "Manage" && PlayMode=="local" && Address=="127.0.0.1";
        if(info.AdvertiseAddress!="127.0.0.1" || info.Version!="0.8.6" || Mode=="Start" && PlayMode!="local")return false;
        var marker=Path.Combine(InstallRoot,"settings","ba-local.id");
        return File.Exists(marker)&&File.ReadAllText(marker).Trim()==info.InstallationId;
    }
}
internal sealed record Progress(string State,string Title,string Detail="",int Percent=0);
internal sealed record ClientConfig(string PlayerId="",string Address="",string ExtraArguments="")
{
    internal static bool Complete(string path) =>
        new[]{"BF4Launcher.exe","bf4_no_drm.exe","dinput8.dll"}.All(f=>File.Exists(Path.Combine(path,f)));
    internal static string? Build(string dir)
    {
        var root=Files.Read<JsonElement>(Path.Combine(dir,"version.json"));
        return root.ValueKind==JsonValueKind.Object && root.TryGetProperty("build",out var v)?v.ToString():null;
    }
    internal static ClientConfig Read(string dir)
    {
        var path=Path.Combine(dir,"config.txt");
        if(!File.Exists(path))return new();
        var text=File.ReadAllText(path);
        string Get(string k) => Regex.Match(text,@"(?im)^[ \t]*"+k+@"[ \t]*=([^\r\n]*)").Groups[1].Value.Trim();
        return new(Get("UserId") is {Length:>0} id ? id : Get("AuthCode"),Get("BlazeIP"),Get("ExtraArguments"));
    }
    internal void Validate()
    {
        if(!Files.IsIPv4(Address)) throw new ArgumentException("请输入有效的 Blaze IPv4 地址。");
        if(string.IsNullOrWhiteSpace(PlayerId)||PlayerId.Length>64||PlayerId.Contains('=')||PlayerId.Any(char.IsControl))
            throw new ArgumentException("玩家 ID 须为 1–64 个字符，不能含等号或控制字符。");
        if(ExtraArguments.Length>2048||ExtraArguments.Any(char.IsControl))throw new ArgumentException("附加参数不能含换行或控制字符。");
    }
    internal void Save(string dir)
    {
        Validate();
        var path=Path.Combine(dir,"config.txt");
        if(File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))throw new IOException("请使用普通的 config.txt 文件。");
        var old=File.Exists(path)?File.ReadAllText(path):"";
        var kept=Regex.Replace(old,@"(?im)^[ \t]*(BlazeIP|UserId|AuthCode|ExtraArguments)[ \t]*=[^\r\n]*(\r?\n|$)","").TrimEnd('\r','\n');
        var text=(kept.Length>0?kept+"\r\n":"")+$"BlazeIP={Address}\r\nUserId={PlayerId}\r\nAuthCode={PlayerId}\r\nExtraArguments={ExtraArguments}\r\n";
        if(old==text)return;
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            File.WriteAllText(temp,text,new UTF8Encoding(false));
            if(File.Exists(path))File.Replace(temp,path,path+".before-BA-"+DateTime.Now.ToString("yyyyMMdd-HHmmssfff")+".bak");
            else File.Move(temp,path);
        } finally {File.Delete(temp);}
    }
}
