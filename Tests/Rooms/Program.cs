using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Principal;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using System.Text;
using BattleAssistant;

var elevated=args is ["--adapter"];
var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../"));
var dir=Path.Combine(root,"release/BF4_BA/EasyTier");
var temp=Path.Combine(root,".checks");
Directory.CreateDirectory(temp);
var report=Path.Combine(temp,elevated?"adapter-test.txt":"room-test.txt");
File.WriteAllText(report,"");
void Report(string s){File.AppendAllText(report,s+"\n");Console.WriteLine(s);}
void Check(bool b,string what){if(!b)throw new Exception(what);Report("OK "+what);}
var secret=RoomCode.Password();
var id=new RoomCode(IPAddress.Loopback,25205,123,49);
EasyTier Start(bool isHost,bool tun,string key){
    var node=new EasyTier(dir,temp);
    try{
        node.Verify();
        string text=EasyTier.Config(id,isHost,isHost?id.Address:null);
        if(!tun)text=text.Replace("[flags]","[flags]\nno_tun = true");
        if(text.Contains(secret)||!text.Contains("stun_servers = []")||!text.Contains("private_mode = true"))throw new Exception("config");
        node.Start(text,key);
        return node;
    }catch{node.Dispose();throw;}
}
async Task Wait(Func<Task<bool>> check,int seconds=16){
    using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
    while(!cts.IsCancellationRequested){
        if(await check())return;
        await Task.Delay(450);
    }
    throw new TimeoutException("Did not reach expected state");
}
static string? Adapter(string ip)=>NetworkInterface.GetAllNetworkInterfaces()
    .FirstOrDefault(n=>n.OperationalStatus==OperationalStatus.Up&&n.GetIPProperties().UnicastAddresses
        .Any(a=>a.Address.ToString()==ip&&a.DuplicateAddressDetectionState==DuplicateAddressDetectionState.Preferred))?.Name;

async Task TestPorts(string source){
    using var tcp=new TcpListener(IPAddress.Loopback,42127);
    tcp.Start();
    using var udp=new UdpClient(new IPEndPoint(IPAddress.Loopback,id.GamePort));
    using var cts=new CancellationTokenSource(6500);
    using var client=new TcpClient(new IPEndPoint(IPAddress.Parse(source),0));
    try{
        await client.ConnectAsync(IPAddress.Parse(id.Host),42127,cts.Token);
        using var accepted=await tcp.AcceptTcpClientAsync(cts.Token);
        await accepted.GetStream().WriteAsync(new byte[]{41},cts.Token);
        var buf=new byte[1];var n=await client.GetStream().ReadAsync(buf,cts.Token);
        Check(n==1&&buf[0]==41,"TCP 42127 echo via EasyTier");
    }catch(Exception e){Report("TCP error "+e.Message);}
    using var from=new UdpClient(new IPEndPoint(IPAddress.Parse(source),0));
    using var deadline=new CancellationTokenSource(6000);
    try{
        await from.SendAsync(new byte[]{42},new IPEndPoint(IPAddress.Parse(id.Host),id.GamePort),deadline.Token);
        var packet=await udp.ReceiveAsync(deadline.Token);
        await udp.SendAsync(packet.Buffer,packet.RemoteEndPoint,deadline.Token);
        var reply=await from.ReceiveAsync(deadline.Token);
        Check(reply.Buffer is [42],"UDP 25205 echo via EasyTier");
    }catch(Exception e){Report("UDP error "+e.Message);}
}
try{
    Check(!IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners().Any(x=>x.Port==RoomCode.Port),"loopback test port free");
    if(elevated){
        Check(new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator),"adapter test authorized");
        Check(!id.Conflict()&&!NetworkInterface.GetAllNetworkInterfaces().Any(n=>n.Name==EasyTier.Device),"test subnet and adapter free");
        using(var host=Start(true,true,secret)){
            await Wait(async()=> (await host.Peers(id)).Local==id.Host&&Adapter(id.Host)!=null,25);
            Report("Host interface "+Adapter(id.Host));
            Check(Adapter(id.Host)==EasyTier.Device,"host adapter and static address");
            Check(IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners().Any(x=>x.Port==RoomCode.Port&&x.Address.Equals(IPAddress.Loopback)),"loopback listener");
        }
        await Wait(()=>Task.FromResult(Adapter(id.Host)==null));
        await Task.Delay(1300);
        using(var host=Start(true,false,secret))
        using(var guest=Start(false,true,secret)){
            string guestIp="";
            await Wait(async()=>{
                var state=await guest.Peers(id);
                guestIp=state.Local;
                return state.HasHost&&guestIp!=""&&guestIp!=id.Host&&Adapter(guestIp)!=null;
            },25);
            Check(Adapter(guestIp)==EasyTier.Device,"guest adapter with DHCP and authenticated peer");
            await TestPorts(guestIp);
        }
        await Wait(()=>Task.FromResult(!id.Conflict()));
        Report("OK adapter cleanup");
        var result=File.ReadAllText(report);
        Check(!result.Contains("error"),"both loopback probes");
    }else{
        // Exercise the actual worker pipe. A malformed invitation must fail before
        // starting a VPN, asking for a virtual adapter or changing any firewall rule.
        var nonce=Guid.NewGuid().ToString("N");
        using(var pipe=new NamedPipeServerStream("BF4-BA-Room-"+nonce,PipeDirection.InOut,1,
            PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly))
        using(var timeout=new CancellationTokenSource(10000))
        using(var worker=Process.Start(new ProcessStartInfo(Path.Combine(root,"release/BF4_BA/BF4_BA.Service.exe"),
                "--room "+nonce){UseShellExecute=false,CreateNoWindow=true})!){
            await pipe.WaitForConnectionAsync(timeout.Token);
            var req=new RoomRequest(false,"invalid",secret,"",false,25205);
            await pipe.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(req)+"\n"),timeout.Token);
            using var reader=new StreamReader(pipe);
            var msg=JsonSerializer.Deserialize<RoomUpdate>((await reader.ReadLineAsync(timeout.Token))!);
            await worker.WaitForExitAsync(timeout.Token);
            Check(msg?.State=="error"&&msg.Text.Contains("房间号")&&worker.ExitCode==1,"worker identity and malformed invitation");
        }
        foreach(var ip in new[]{"192.168.8.9","240e:1234:abcd::1"}){
            var r=RoomCode.Create(IPAddress.Parse(ip),25205);
            Check(RoomCode.Parse(r.Encode())==r,"invitation round-trip "+r.Address.AddressFamily);
            try{RoomCode.Parse(r.Encode()[..^1]);throw new Exception("Bad code accepted");}catch(FormatException){}
        }
        Check(!RoomCode.Valid(IPAddress.Loopback)&&!RoomCode.Valid(IPAddress.Parse("100.64.1.1")),"invalid endpoint rejected");
        foreach(var addr in new[]{IPAddress.Loopback,IPAddress.IPv6Loopback}){
            id=id with {Address=addr};
            using var host=Start(true,false,secret);
            await Wait(async()=> (await host.Peers(id)).Local==id.Host);
            using(var wrong=Start(false,false,RoomCode.Password())){
                await Task.Delay(4000);
                Check(wrong.Running&&!(await wrong.Peers(id)).HasHost&&(await host.Peers(id)).Members==0,"wrong password blocked");
            }
            for(int i=0;i<2;i++){
                using var guest=Start(false,false,secret);
                await Wait(async()=>{var peer=await guest.Peers(id);return peer.HasHost&&peer.Local!=""&&peer.Local!=id.Host&&(await host.Peers(id)).Members==1;});
                Report("OK UDP direct handshake and DHCP "+addr.AddressFamily+" attempt "+(i+1));
                if(i==1&&addr.Equals(IPAddress.Loopback)){
                    using var extra=Start(false,false,secret);
                    await Wait(async()=>{
                        var peer=await extra.Peers(id);
                        return peer.HasHost&&peer.Local!=""&&peer.Local!=id.Host&&peer.Local!=(await guest.Peers(id)).Local&&
                            (await host.Peers(id)).Members==2;
                    },25);
                    Report("OK two concurrent members with distinct addresses");
                }
            }
            Check((await host.Query("acl")).Contains("Blaze"),"game ACL installed");
        }
    }
    Report("OK complete");return 0;
}catch(Exception e){Report("FAIL "+e);return 1;}
