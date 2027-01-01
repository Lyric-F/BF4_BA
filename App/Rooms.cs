using System.Diagnostics;
using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace BattleAssistant;
public sealed partial class MainWindow
{
    record LinkChoice(string Label,IPAddress Local,string Kind);
    readonly List<LinkChoice> lines=[];
    NamedPipeServerStream? roomPipe;
    RoomCode? roomCode;
    RoomUpdate? roomStatus;
    bool roomHosting,roomLeaving;
    string roomPassword="";
    [DllImport("kernel32.dll")]
    static extern bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe,out uint pid);

    void LoadRoomLines(){
        lines.Clear();
        RoomLine.Items.Clear();
        foreach(var a in RoomAddress.Available()){
            if(RoomCode.IsPrivate(a.Address)){
                lines.Add(new("自动映射 · "+a.Name,a.Address,"auto"));
                lines.Add(new("手动映射 · "+a.Name,a.Address,"manual"));
                lines.Add(new("仅局域网 · "+a.Name,a.Address,"lan"));
            }else lines.Add(new((a.Address.AddressFamily==AddressFamily.InterNetwork?"公网 IPv4":"公网 IPv6")+" · "+a.Name,a.Address,"direct"));
        }
        foreach(var choice in lines)RoomLine.Items.Add(choice.Label);
        if(lines.Count>0)RoomLine.SelectedIndex=0;
        else RoomNote.Text="未检测到可用网络，请连接 Wi-Fi 或有线网络后刷新。";
        RenderRoom();
    }
    void RoomRefresh(object sender,RoutedEventArgs args)=>LoadRoomLines();
    void RoomLineChanged(object sender,SelectionChangedEventArgs args){
        if(RoomLine.SelectedIndex<0||RoomLine.SelectedIndex>=lines.Count)return;
        var line=lines[RoomLine.SelectedIndex];
        RoomPublic.Visibility=Show(line.Kind=="manual");
        RoomNote.Text=line.Local+"\n"+(line.Kind switch{
            "lan"=>"仅同一局域网中的好友可用，不修改路由器。",
            "manual"=>"请先把路由器的 UDP 24901 转发到上面这台电脑的同一端口。",
            "auto"=>"建房时请求路由器通过 UPnP 映射 UDP 24901，关闭房间时移除。需要路由器拥有公网 IPv4。",
            _=>line.Local.AddressFamily==AddressFamily.InterNetworkV6?"好友也需要 IPv6。请确保路由器允许该地址接收 UDP 24901。":"将使用这个公网地址接收 UDP 24901。"
        });
    }
    void InvitationChanged(object sender,TextChangedEventArgs args){
        var match=Regex.Match(JoinCode.Text,@"(BA1-[A-Za-z0-9_-]+)\s+([A-Za-z0-9]{20})\s*$");
        if(!match.Success)return;
        JoinSecret.Password=match.Groups[2].Value;
        JoinCode.Text=match.Groups[1].Value;
    }
    void RenderRoom(){
        bool active=roomPipe!=null,host=active&&roomHosting;
        bool joined=roomStatus?.State=="joined",online=roomStatus?.State=="hosting";
        bool serving=online&&live?.Online==true&&installation?.AdvertiseAddress==roomCode?.Host;
        bool readyToPlay=joined||serving&&live?.GameState=="IN_GAME";
        RoomForms.Visibility=Show(!active);RoomSession.Visibility=Show(active);
        RoomMode.Visibility=Show(active);Mode.Visibility=Show(!active);
        RoomMode.Content=host?"好友联机 · 服主":"好友联机 · 成员";
        LocalAddress.Visibility=Show(active||Mode.SelectedIndex==0);
        LocalAddress.Text=active?roomCode?.Host??"连接中":"127.0.0.1";
        Adapter.Visibility=Show(!active&&Mode.SelectedIndex!=0);
        Remote.IsEnabled=!active;
        RoomForms.IsHitTestVisible=!busy;
        CreateRoomButton.IsEnabled=RoomLine.SelectedIndex>=0&&!busy;
        RoomState.Text=!active?"未连接":roomLeaving?"正在断开":readyToPlay?"已就绪":online||roomStatus?.State=="linked"?"已连接":"连接中";
        RoomLight.Fill=new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255,
            (byte)(readyToPlay?32:active?235:146),(byte)(readyToPlay?179:active?162:146),(byte)(readyToPlay?112:active?58:146)));
        if(!active)return;
        RoomHeading.Text=roomLeaving?"正在关闭房间…":serving&&readyToPlay?"服务器已就绪，可以邀请好友":
            roomStatus?.Text??"正在准备房间…";
        RoomDetails.Text=roomCode==null?"正在启动内置 EasyTier，请允许 Windows 管理员授权。":
            (host?$"已连接 {roomStatus!.Members} 位好友    ·    "+(serving?live!.GameState:busy?"正在开服":"尚未开服"):
             $"我的地址  {roomStatus!.LocalIp}")+$"    ·    服主地址  {roomCode.Host}"+
             (roomCode.IsLan?"\n这是局域网房间，异地好友无法通过此邀请连接。":"")+
             (joined?"\n启动游戏后，在游戏内的多人服务器列表选择服主的房间。":"");
        RoomInvite.Visibility=Show(host&&roomCode!=null);
        ShareCode.Text=host?roomCode?.Encode()??"":"";
        RoomWait.Visibility=Show(!online&&!joined||busy||roomLeaving);
        RoomPlay.Content=host&&!serving?"一键开服":"启动游戏";
        RoomPlay.IsEnabled=!busy&&!roomLeaving&&(readyToPlay||online&&!serving&&live?.BlazeReachable!=true);
        RoomExit.IsEnabled=!busy&&!roomLeaving;
        RoomExit.Content=host?"关闭房间并停服":"离开房间";
    }
    async void CreateRoom(object sender,RoutedEventArgs args){
        if(smoke||busy||roomPipe!=null||RoomLine.SelectedIndex<0)return;
        try{
            var selected=lines[RoomLine.SelectedIndex];
            var current=Installation.Load(opt.Install);
            if(current==null&&!File.Exists(Path.Combine(opt.Source,"BF4BlazeServer.exe"))){
                Go("setup");throw new Exception("请先在「部署与偏好」中选择完整的 V2 Server。");
            }
            string external=selected.Kind=="manual"?RoomPublic.Text.Trim():"";
            if(selected.Kind=="manual"&&(!IPAddress.TryParse(external,out var ip)||ip.AddressFamily!=AddressFamily.InterNetwork||
                !RoomCode.Valid(ip)||RoomCode.IsPrivate(ip)))throw new Exception("请填写路由器的公网 IPv4 地址。");
            if(selected.Kind=="auto"&&!await Confirm("允许路由器端口映射？","BF4_BA 将请求本地路由器把 UDP 24901 映射到 "+selected.Local+"。正常关闭房间时会移除此映射。若电脑意外关机，请检查路由器是否残留映射。","允许并建房"))return;
            await RunRoom(new(true,external,RoomCode.Password(),selected.Local.ToString(),selected.Kind=="auto",current?.GamePort??25205));
        }catch(Exception ex){Notify("未能创建房间",InfoBarSeverity.Error,ex.Message);}
    }
    async void JoinRoom(object sender,RoutedEventArgs args){
        if(smoke||busy||roomPipe!=null)return;
        try{
            if(live?.Online==true||live?.BlazeReachable==true)throw new Exception("请先关闭本机服务器，再加入好友房间。");
            var invite=RoomCode.Parse(JoinCode.Text);
            var secret=JoinSecret.Password.Trim();
            RoomCode.CheckPassword(secret);
            if(invite.Conflict())throw new Exception("虚拟网段与本机已有网络冲突。");
            JoinSecret.Password="";
            await RunRoom(new(false,invite.Encode(),secret,"",false,invite.GamePort));
        }catch(Exception ex){Notify("未能加入房间",InfoBarSeverity.Error,ex.Message);}
    }
    async Task RunRoom(RoomRequest request){
        var id=Guid.NewGuid().ToString("N");
        using var pipe=new NamedPipeServerStream("BF4-BA-Room-"+id,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        roomPipe=pipe;roomHosting=request.Hosting;roomLeaving=false;roomPassword=request.Secret;
        Render();
        try{
            var info=new ProcessStartInfo(Path.Combine(Files.Base,"BF4_BA.Service.exe")){
                UseShellExecute=true,WorkingDirectory=Files.Base,WindowStyle=ProcessWindowStyle.Hidden,
                Verb="runas",Arguments="--room "+id
            };
            using var proc=Process.Start(info)??throw new Exception("房间服务未能启动。");
            using var timeout=new CancellationTokenSource(18000);
            await pipe.WaitForConnectionAsync(timeout.Token);
            if(!GetNamedPipeClientProcessId(pipe.SafePipeHandle,out uint pid)||pid!=proc.Id)throw new IOException("房间服务身份不匹配。");
            using var reader=new StreamReader(pipe,Encoding.UTF8,false,1024,true);
            var bytes=Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request)+"\n");
            await pipe.WriteAsync(bytes);
            bool first=true;
            while(!closing&&await reader.ReadLineAsync() is string json){
                var state=JsonSerializer.Deserialize<RoomUpdate>(json)??throw new Exception("房间服务状态异常。");
                if(state.State=="error")throw new Exception(state.Text);
                if(state.State=="closed"){Notify("已断开房间。");return;}
                roomStatus=state;
                if(state.State is "hosting" or "linked" or "joined")roomCode=RoomCode.Parse(state.Code);
                Render();
                if(!roomLeaving&&first&&state.State=="hosting"){
                    first=false;
                    await Execute("Start");
                    RenderRoom();
                }
            }
            if(!closing)throw new IOException("房间服务已停止。");
        }catch(System.ComponentModel.Win32Exception e)when(e.NativeErrorCode==1223){Notify("已取消房间管理员授权。");}
        catch(OperationCanceledException){Notify("房间服务连接超时。",InfoBarSeverity.Error);}
        finally{
            roomPipe=null;roomPassword="";roomStatus=null;roomCode=null;roomHosting=roomLeaving=false;
            ShareCode.Text="";
            if(!closing){UpdateAdapters();Render();}
        }
    }
    async void RoomLeave(object sender,RoutedEventArgs args){
        if(busy||roomPipe==null||roomLeaving)return;
        var pipe=roomPipe;
        try{
            if(roomHosting&&roomCode!=null&&Installation.Load(opt.Install)?.AdvertiseAddress==roomCode.Host){
                var state=Files.Read<JsonElement>(Path.Combine(opt.Install,"runtime","processes.json"));
                bool tracked=state.ValueKind==JsonValueKind.Object&&state.TryGetProperty("processes",out var rows)&&
                    rows.ValueKind==JsonValueKind.Array&&rows.GetArrayLength()>0;
                if((tracked||connected||live?.Online==true||live?.BlazeReachable==true)&&!await Execute("Stop"))return;
            }
            if(roomPipe!=pipe)return;
            roomLeaving=true;RenderRoom();
            if(pipe.IsConnected)await pipe.WriteAsync(new byte[]{10});
            else pipe.Dispose();
        }catch(Exception ex){roomLeaving=false;Notify("无法关闭房间",InfoBarSeverity.Error,ex.Message);RenderRoom();}
    }
    async void RoomPlayClick(object sender,RoutedEventArgs args){
        if(roomHosting&&live?.Online!=true){await Execute("Start");RenderRoom();}
        else LaunchClick(sender,args);
    }
    void CopyInvite(object sender,RoutedEventArgs e){
        if(roomCode==null||!roomHosting)return;
        var code=roomCode.Encode();
        var value=((Button)sender).Tag switch{"code"=>code,"password"=>roomPassword,_=>code+" "+roomPassword};
        try{
            var data=new DataPackage();data.SetText(value);
            if(!Clipboard.SetContentWithOptions(data,new ClipboardContentOptions{IsAllowedInHistory=false,IsRoamable=false}))
                throw new IOException("剪贴板正忙，请稍后重试。");
            Notify("已复制，请私发给好友。",InfoBarSeverity.Success);
        }catch(Exception ex){Notify("复制失败",InfoBarSeverity.Error,ex.Message);}
    }
}
