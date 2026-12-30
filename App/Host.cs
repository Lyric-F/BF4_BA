using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Win32;

namespace BattleAssistant;

internal sealed record Options
{
    public string Install {get;set;}=Path.Combine(Files.Data,"Server");
    public string Source {get;set;}="";
    public string Name {get;set;}="BF4 本地服务器";
    public int Mode {get;set;}
    public string Address {get;set;}="127.0.0.1";
    public string Game {get;set;}="";
    public string Player {get;set;}="";
    public string Extra {get;set;}="";
    public string Friend {get;set;}="";
    public int Theme {get;set;}
    public int CloseMode {get;set;}
    public string Existing {get;set;}="";
    public string LastLog {get;set;}="";
    public static string FileName=>Path.Combine(Files.Data,"preferences.json");
    public static Options Load()
    {
        var o=Files.Read<Options>(FileName)??new();
        var games=new List<string>();
        for(var d=new DirectoryInfo(Files.Base);d!=null;d=d.Parent){
            string source=Path.Combine(d.FullName,"BF4_offline","Server");
            if(o.Source==""&&File.Exists(Path.Combine(source,"BF4BlazeServer.exe")))o.Source=source;
            var state=Files.Read<JsonElement>(Path.Combine(d.FullName,"BF4-Host-Panel-0.8.6","launcher-state.json"));
            if(state.ValueKind==JsonValueKind.Object && state.TryGetProperty("installRoot",out var path) && Directory.Exists(path.GetString()))
                o.Existing=path.GetString()!;
        }
        if(o.Game.Length>0)return o;
        if(o.Existing.Length>0){
            var c=Files.Read<JsonElement>(Path.Combine(o.Existing,"settings","client-game.json"));
            if(c.ValueKind==JsonValueKind.Object&&c.TryGetProperty("directory",out var dir))games.Add(dir.GetString()??"");
        }
        try{
            if(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath",null) is string steam)
                games.Add(Path.Combine(steam,"steamapps","common","Battlefield 4"));
        }catch{}
        foreach(var drive in DriveInfo.GetDrives().Where(d=>d.DriveType==DriveType.Fixed))
            foreach(var p in new[]{@"Steam\steamapps\common\Battlefield 4",@"SteamLibrary\steamapps\common\Battlefield 4",@"Program Files (x86)\Steam\steamapps\common\Battlefield 4"})
                games.Add(Path.Combine(drive.Name,p));
        o.Game=games.FirstOrDefault(ClientConfig.Complete)??"";
        if(o.Game.Length>0){
            var cfg=ClientConfig.Read(o.Game);
            o.Player=cfg.PlayerId;o.Extra=cfg.ExtraArguments;
        }
        return o;
    }
}
internal record AdapterIp(string Name,string Address,bool Radmin)
{
    public static List<AdapterIp> Read() => NetworkInterface.GetAllNetworkInterfaces()
      .Where(a=>a.OperationalStatus==OperationalStatus.Up&&a.NetworkInterfaceType!=NetworkInterfaceType.Loopback)
      .SelectMany(a=>a.GetIPProperties().UnicastAddresses
        .Where(p=>p.Address.AddressFamily==AddressFamily.InterNetwork && !p.Address.ToString().StartsWith("169.254."))
        .Select(p=>new AdapterIp(a.Name,p.Address.ToString(),new[]{"radmin","famatech"}
            .Any(s=>(a.Name+a.Description).Contains(s,StringComparison.OrdinalIgnoreCase))))).ToList();
}
internal record MapRow(string Map,string Mode,int Index,int Rounds=1)
{
    public string Name=>Map switch {
        "MP_Prison"=>"极地监狱","XP0_Metro"=>"地铁行动","MP_Abandoned"=>"废弃工厂","MP_Resort"=>"度假胜地",
        "MP_Siege"=>"上海之围","XP5_Night_01"=>"废弃工厂夜战","XP3_Prpganda"=>"政宣口号","XP3_MarketPl"=>"虹桥市场",
        "MP_Tremors"=>"破晓行动","XP1_003"=>"桂林群山","XP3_UrbanGdn"=>"隆披尼花园","MP_TheDish"=>"广播中心","MP_Naval"=>"西沙风暴",
        "XP1_001"=>"丝绸之路","XP1_002"=>"阿尔泰山脉","XP1_004"=>"龙之关隘","XP7_Valley"=>"龙谷 2015",_=>Map};
    public string ModeName=>Mode switch {"ConquestLarge0"=>"大型征服","AirSuperiority0"=>"空域优势",_=>Mode};
    public static List<MapRow> Read(Installation? install){
        var file=install==null?Path.Combine(Files.Package,"templates","MapList.txt"):Path.Combine(install.GameServerDirectory,"Instance","Admin","MapList.txt");
        if(!File.Exists(file))return [];
        return File.ReadLines(file).Select(s=>s.Split(' ',StringSplitOptions.RemoveEmptyEntries)).Where(cols=>cols.Length>=3)
            .Select((cols,i)=>new MapRow(cols[0],cols[1],i,int.TryParse(cols[2],out var n)?n:1)).ToList();
    }
}
internal record Live(bool Online,bool BlazeReachable,string? GameState,string? Map,string? Mode,
    int PlayersReported,int MaxPlayers,List<MapRow>? Maps,int? CurrentMapIndex,int? NextMapIndex,string? MapRevision,
    string? Name,string? Busy,string? GameProcess);
internal sealed class PanelApi
{
    readonly HttpClient http=new(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(8)};
    public async Task<string> Session(Installation i)
    {
        using var abort=new CancellationTokenSource(2000);
        var boot=await http.GetFromJsonAsync<JsonElement>(i.Url+"api/bootstrap",abort.Token);
        if(boot.GetProperty("app").GetString()!="bf4-host-panel"||boot.GetProperty("installationId").GetString()!=i.InstallationId)
            throw new InvalidDataException("管理端口属于其他安装，请重新启动管理服务。");
        return boot.GetProperty("csrf").GetString()!;
    }
    public async Task<Live?> Read(Installation i)=>await http.GetFromJsonAsync<Live>(i.Url+"api/state");
    public async Task<string> ChangeMap(Installation i,string action,int index,string revision)
    {
        using var req=new HttpRequestMessage(HttpMethod.Post,i.Url+"api/map"){Content=JsonContent.Create(new{action,index,revision})};
        req.Headers.Add("Origin",i.Url.TrimEnd('/'));
        req.Headers.Add("X-Panel-Token",await Session(i));
        using var result=await http.SendAsync(req);
        var value=await result.Content.ReadFromJsonAsync<JsonElement>();
        if(!result.IsSuccessStatusCode)throw new Exception(value.GetProperty("error").GetString());
        return value.GetProperty("message").GetString()!;
    }
}
