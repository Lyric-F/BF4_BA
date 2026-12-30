using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BattleAssistant;

internal sealed class EasyTier : IDisposable
{
    static readonly Dictionary<string,string> binaries=new(){
        ["easytier-core.exe"]="E0B4C1FDB1041E179235451AD6433D691E4B2978E87E8C762DB48CB7BAA747A9",
        ["easytier-cli.exe"]="2FE5D84768FA6E9942715310306F6759FC108A8F7715A446AC9E75EB6D3AC611",
        ["Packet.dll"]="0446C74F9ADED524447583867645E1CB89EDA1F5237C2B1C54E2692F141FD653",
        ["wintun.dll"]="E5DA8447DC2C320EDC0FC52FA01885C103DE8C118481F683643CACC3220DAFCE"
    };
    internal const string Device="BF4_BA";
    readonly string folder;
    readonly string rpc;
    readonly string configFile;
    readonly List<FileStream> locks=[];
    Process? process;
    public string Core=>Path.Combine(folder,"easytier-core.exe");
    public bool Running=>process is {HasExited:false};
    public EasyTier(string folder,string temp){
        this.folder=folder;
        configFile=Path.Combine(temp,"bf4-room-"+Guid.NewGuid().ToString("N")+".toml");
        using var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        rpc=listener.LocalEndpoint.ToString()!;
    }
    internal void Verify(){
        foreach(var (name,digest) in binaries){
            var f=File.Open(Path.Combine(folder,name),FileMode.Open,FileAccess.Read,FileShare.Read);
            locks.Add(f);
            if(Convert.ToHexString(SHA256.HashData(f))!=digest)
                throw new InvalidDataException("房间组件校验失败，请重新解压完整的 BF4_BA。"+name);
        }
    }
    // Only numeric local addresses or a decoded endpoint enter the TOML. EasyTier
    // expands the password from a child-only variable, never from a command line.
    internal static string Config(RoomCode code,bool host,IPAddress? bind){
        var address=bind?.AddressFamily==AddressFamily.InterNetworkV6?$"[{bind}]":bind?.ToString();
        var listen=host?$"\"udp://{address}:{RoomCode.Port}\"":"";
        var ip=host?$"ipv4 = \"{code.Host}/24\"":$"dhcp = \"{code.Prefix}0/24\"";
        var peer=host?"":$"[[peer]]\nuri = \"udp://{code.Endpoint}:{RoomCode.Port}\"";
        var subnet=code.Prefix+"0/24";
        var source=host?subnet:code.Host+"/32";
        var destination=host?code.Host+"/32":subnet;
        var portKey=host?"ports":"source_ports";
        return $$"""
            instance_name = "BF4_BA"
            hostname = "{{(host?"Host":"Player")}}"
            {{ip}}
            listeners = [{{listen}}]
            stun_servers = []
            tcp_stun_servers = []
            stun_servers_v6 = []
            routes = []
            {{peer}}

            [network_identity]
            network_name = "{{code.Network}}"
            network_secret = "${BF4_BA_ROOM_KEY}"

            [secure_mode]
            enabled = true

            [flags]
            dev_name = "{{Device}}"
            default_protocol = "udp"
            bind_device = false
            private_mode = true
            enable_encryption = true
            enable_ipv6 = {{(code.Address.AddressFamily==AddressFamily.InterNetworkV6?"true":"false")}}
            disable_upnp = true
            disable_p2p = true
            disable_udp_hole_punching = true
            disable_tcp_hole_punching = true
            disable_relay_data = true
            relay_network_whitelist = ""
            disable_quic_input = true
            disable_kcp_input = true
            accept_dns = false
            enable_exit_node = false

            [[acl.acl_v1.chains]]
            name = "BF4"
            chain_type = 1
            enabled = true
            default_action = 2

            [[acl.acl_v1.chains.rules]]
            name = "Blaze"
            enabled = true
            priority = 100
            protocol = 1
            source_ips = ["{{source}}"]
            destination_ips = ["{{destination}}"]
            {{portKey}} = ["80", "443", "10040", "4217", "42127", "42230"]
            action = 1

            [[acl.acl_v1.chains.rules]]
            name = "Game"
            enabled = true
            priority = 100
            protocol = 2
            source_ips = ["{{source}}"]
            destination_ips = ["{{destination}}"]
            {{portKey}} = ["{{code.GamePort}}"]
            action = 1
            """;
    }
    ProcessStartInfo Info(string file,params string[] args){
        var info=new ProcessStartInfo(Path.Combine(folder,file)){
            WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
            RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
        };
        foreach(var key in info.Environment.Keys.Where(k=>k.StartsWith("ET_",StringComparison.OrdinalIgnoreCase)).ToArray())
            info.Environment.Remove(key);
        foreach(var arg in args)info.ArgumentList.Add(arg);
        return info;
    }
    public void Start(string config,string secret){
        RoomCode.CheckPassword(secret);
        using(var f=new FileStream(configFile,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            f.Write(Encoding.UTF8.GetBytes(config));
        locks.Add(File.Open(configFile,FileMode.Open,FileAccess.Read,FileShare.Read));
        var info=Info("easytier-core.exe","--rpc-portal",rpc,"--rpc-portal-whitelist","127.0.0.1/32","-c",configFile);
        info.Environment["BF4_BA_ROOM_KEY"]=secret;
        process=Process.Start(info)??throw new IOException("无法启动 EasyTier。");
        // Never copy core output or secrets into user diagnostics.
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
    }
    internal async Task<string> Query(string command){
        using var cli=Process.Start(Info("easytier-cli.exe","-p",rpc,"-o","json",command))!;
        var output=cli.StandardOutput.ReadToEndAsync();
        cli.BeginErrorReadLine();
        using var timeout=new CancellationTokenSource(2500);
        try{await cli.WaitForExitAsync(timeout.Token);}
        catch(OperationCanceledException){if(!cli.HasExited)cli.Kill();return "";}
        return cli.ExitCode==0?await output:"";
    }
    internal async Task<(string Local,int Members,bool HasHost)> Peers(RoomCode room){
        var json=await Query("peer");
        if(string.IsNullOrWhiteSpace(json))return ("",0,false);
        using var doc=JsonDocument.Parse(json);
        string local="";int count=0;bool host=false;
        foreach(var row in doc.RootElement.EnumerateArray()){
            if(!row.TryGetProperty("ipv4",out var addr)||addr.GetString() is not string ip||!ip.StartsWith(room.Prefix,StringComparison.Ordinal))continue;
            if(row.GetProperty("cost").GetString()=="Local")local=ip;
            else if(row.GetProperty("cost").GetString()=="p2p"){
                if(ip==room.Host)host=true;
                count++;
            }
        }
        return (local,count,host);
    }
    public void Dispose(){
        try{
            if(Running){process!.Kill();process.WaitForExit(3000);}
        }finally{
            process?.Dispose();
            foreach(var f in locks)f.Dispose();
            try{File.Delete(configFile);}catch(IOException){}
        }
    }
}
