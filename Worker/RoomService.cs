using System.Diagnostics;
using System.IO.Pipes;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using BattleAssistant;

internal static class RoomService
{
    internal static async Task<int> Run(string id){
        try{
            using var pipe=new NamedPipeClientStream(".","BF4-BA-Room-"+id,PipeDirection.InOut,
                PipeOptions.Asynchronous,TokenImpersonationLevel.Identification);
            await pipe.ConnectAsync(15000);
            using var reader=new StreamReader(pipe,Encoding.UTF8,false,1024,true);
            using var writer=new StreamWriter(pipe,new UTF8Encoding(false),1024,true){AutoFlush=true};
            try{
                using var limit=new CancellationTokenSource(15000);
                string data=await reader.ReadLineAsync(limit.Token)??"";
                var req=JsonSerializer.Deserialize<RoomRequest>(data)??throw new InvalidDataException("房间参数无效。");
                RoomCode.CheckPassword(req.Secret);
                using var guard=new Mutex(false,@"Local\BF4_BA.Room",out bool first);
                if(!first)throw new IOException("另一个房间还在运行，请稍后重试。");
                var stop=reader.ReadLineAsync();
                await Serve(req,writer,stop);
                await writer.WriteLineAsync(JsonSerializer.Serialize(new RoomUpdate("closed","已断开房间。")));
                return 0;
            }catch(Exception e){
                await writer.WriteLineAsync(JsonSerializer.Serialize(new RoomUpdate("error",e.Message)));
                return 1;
            }
        }catch{return 2;}
    }

    static bool InterfaceReady(string ip)=>NetworkInterface.GetAllNetworkInterfaces()
        .Any(n=>n.OperationalStatus==OperationalStatus.Up && n.Name.Equals(EasyTier.Device,StringComparison.OrdinalIgnoreCase)
          && n.GetIPProperties().UnicastAddresses.Any(a=>a.Address.ToString()==ip &&
              a.DuplicateAddressDetectionState==DuplicateAddressDetectionState.Preferred));
    static async Task<bool> LoginReady(string local,string address){
        using var timeout=new CancellationTokenSource(1200);
        try{
            using var tcp=new TcpClient(new IPEndPoint(IPAddress.Parse(local),0));
            await tcp.ConnectAsync(IPAddress.Parse(address),42127,timeout.Token);
            return true;
        }
        catch(Exception e)when(e is SocketException or OperationCanceledException){return false;}
    }
    static async Task Serve(RoomRequest req,StreamWriter writer,Task stop){
        using var network=new HostNetwork();
        Directory.CreateDirectory(Files.Data);
        using var engine=new EasyTier(Path.Combine(Files.Base,"EasyTier"),Files.Data);
        engine.Verify();
        IPAddress? bind=null;
        RoomCode code;
        if(req.Hosting){
            bind=RoomAddress.Available().FirstOrDefault(a=>a.Address.ToString()==req.LocalAddress)?.Address
                ??throw new IOException("所选网卡已断开，请重新检测。");
            if(IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners().Any(p=>p.Port==RoomCode.Port))
                throw new IOException("UDP 24901 已被占用，请先关闭占用该端口的程序。");
            IPAddress external=bind;
            if(req.MapRouter)external=network.Map(bind);
            else if(req.Code.Length>0){
                if(!RoomCode.IsPrivate(bind)||!IPAddress.TryParse(req.Code,out var ip)||!RoomCode.Valid(ip)||
                    RoomCode.IsPrivate(ip)||ip.AddressFamily!=AddressFamily.InterNetwork)
                    throw new ArgumentException("请输入手动映射所用的公网 IPv4 地址。");
                external=ip;
            }
            code=RoomCode.Create(external,req.GamePort);
            if(stop.IsCompleted)return;
            network.Allow(engine.Core,bind);
        }else{
            code=RoomCode.Parse(req.Code);
            if(code.Conflict())throw new IOException("房间虚拟地址段与本机网卡冲突，请先断开冲突的网络。");
        }
        if(stop.IsCompleted)return;
        engine.Start(EasyTier.Config(code,req.Hosting,bind),req.Secret);
        var clock=Stopwatch.StartNew();
        RoomUpdate? last=null;
        bool connected=false,login=false;
        long nextLogin=0;
        while(!stop.IsCompleted){
            if(!engine.Running)throw new IOException("EasyTier 已退出。请检查虚拟网卡权限和 UDP 端口。");
            var (local,count,hasHost)=await engine.Peers(code);
            bool ready=local!=""&&InterfaceReady(local)&&(req.Hosting?local==code.Host:hasHost&&local!=code.Host);
            if(req.Hosting && ready)ready=IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners()
                .Any(p=>p.Port==RoomCode.Port&&p.Address.Equals(bind));
            if(!ready&&!connected&&clock.Elapsed.TotalSeconds>40)
                throw new IOException(req.Hosting?"虚拟网卡或监听端口未就绪，请检查管理员权限和网卡名称 BF4_BA。":
                    "未能连接服主。请核对房间号、密码、服主是否在线及 UDP 24901 是否可达。局域网房间只适用于同一局域网。");
            if(!ready)login=false;
            if(ready&&!req.Hosting&&clock.ElapsedMilliseconds>=nextLogin){
                login=await LoginReady(local,code.Host);
                nextLogin=clock.ElapsedMilliseconds+(login?30000:4500);
            }
            if(ready)connected=true;
            var status=new RoomUpdate(!ready?(connected?"retry":"waiting"):req.Hosting?"hosting":login?"joined":"linked",
                !ready?(connected?"连接中断，正在重连…":req.Hosting?"正在准备虚拟网卡…":"正在验证房间并等待服主响应…"):
                req.Hosting?"房间已创建":login?"已连接服主，登录服务可用":"房间已连接，等待服主启动登录服务…",
                code.Encode(),local,count);
            if(last!=status){await writer.WriteLineAsync(JsonSerializer.Serialize(status));last=status;}
            await Task.WhenAny(stop,Task.Delay(ready?3500:900));
        }
    }
}

// Only the host opens a physical port. Never overwrite an existing router rule.
internal sealed class HostNetwork : IDisposable
{
    readonly string name="BF4_BA Room "+Guid.NewGuid().ToString("N");
    dynamic? rules,mappings;
    bool mapped,allowed;
    static dynamic Com(string id)=>Activator.CreateInstance(Type.GetTypeFromProgID(id,true)!)!;
    public IPAddress Map(IPAddress bind){
        if(!RoomCode.IsPrivate(bind))throw new ArgumentException("自动映射需要局域网 IPv4。");
        try{
            mappings=Com("HNetCfg.NATUPnP").StaticPortMappingCollection;
            if(mappings==null)throw new IOException("未发现支持 UPnP 的路由器。可换用公网 IPv6，或手动将 UDP 24901 映射到这台电脑。");
            foreach(dynamic existing in mappings)
                if(existing.ExternalPort==RoomCode.Port&&existing.Protocol=="UDP")throw new IOException("路由器的 UDP 24901 已有映射，无法自动创建。");
            var entry=mappings.Add(RoomCode.Port,"UDP",RoomCode.Port,bind.ToString(),true,name);
            mapped=true;
            string address=entry.ExternalIPAddress;
            if(!IPAddress.TryParse(address,out var ip)||!RoomCode.Valid(ip)||RoomCode.IsPrivate(ip)||ip.AddressFamily!=AddressFamily.InterNetwork)
                throw new IOException("路由器没有可直连的公网 IPv4。请尝试公网 IPv6，或由网络可达的好友建房。");
            return ip;
        }catch(COMException){throw new IOException("路由器未接受 UPnP 映射。请检查路由器设置或选用其他连接方式。");}
    }
    public void Allow(string program,IPAddress bind){
        rules=Com("HNetCfg.FwPolicy2").Rules;
        var rule=Com("HNetCfg.FWRule");
        rule.Name=name;rule.Description="BF4_BA EasyTier UDP";rule.ApplicationName=program;
        rule.Protocol=17;rule.LocalPorts=RoomCode.Port.ToString();rule.LocalAddresses=bind.ToString();
        rule.Direction=1;rule.Action=1;rule.Profiles=int.MaxValue;rule.Enabled=true;
        rules.Add(rule);
        allowed=true;
    }
    public void Dispose(){
        bool failed=false;
        try{if(allowed)rules!.Remove(name);}catch{failed=true;}
        try{
            if(mapped){
                var current=mappings![RoomCode.Port,"UDP"];
                if(current.Description==name)mappings.Remove(RoomCode.Port,"UDP");
            }
        }catch{failed=true;}
        if(failed)throw new IOException("房间已关闭，但无法确认规则清理结果。请检查 Windows 防火墙和路由器上的 UDP 24901 映射。");
    }
}
