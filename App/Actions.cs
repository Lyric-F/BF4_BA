using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Diagnostics;
using System.Text.RegularExpressions;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace BattleAssistant;
public sealed partial class MainWindow
{
    void NoticeClosed(InfoBar bar,InfoBarClosedEventArgs e){
        if(!busy)Messages.Visibility=Visibility.Collapsed;
    }
    void Notify(string title,InfoBarSeverity severity=InfoBarSeverity.Informational,string detail=""){
        History.Text=string.Join("\n",new[]{$"{DateTime.Now:HH:mm:ss}   {title}  {detail}".TrimEnd()}.Concat(History.Text.Split('\n')).Take(20));
        Messages.Visibility=Visibility.Visible;
        Notice.Title=title;Notice.Message=detail;Notice.Severity=severity;Notice.IsOpen=true;
    }
    async Task<bool> Confirm(string title,string message,string button){
        var dlg=new ContentDialog{XamlRoot=Root.XamlRoot,RequestedTheme=Root.RequestedTheme,Title=title,Content=message,PrimaryButtonText=button,CloseButtonText="取消",DefaultButton=ContentDialogButton.Close};
        return await dlg.ShowAsync()==ContentDialogResult.Primary;
    }
    void UpdateSetupHint(){
        try{
            var found=Installation.Load(Clean(Install.Text));
            NewName.IsReadOnly=found!=null;
            if(found!=null)NewName.Text=found.ServerName;
            SetupHint.Text=found==null?"部署后可在“服务器设置”中修改名称和对局规则。":
                $"已识别 {found.Version} 安装    ·    {found.AdvertiseAddress}    ·    名称可在服务器设置中修改。";
        }catch(Exception e){SetupHint.Text=e.Message;}
    }
    void UpdateClientHint(){
        var dir=Clean(GameDir.Text);
        var v=ClientConfig.Build(dir);
        ClientHint.Text=!ClientConfig.Complete(dir)?"目录需包含 BF4Launcher.exe、bf4_no_drm.exe 和 dinput8.dll。":
            v!=null&&v!="179547"?$"当前版本 {v}，离线版建议 179547。启动前将再次确认兼容性。":"已找到 V2 启动文件。启动前会备份有改动的 config.txt。";
    }
    void ReadIdClick(object s,RoutedEventArgs e){
        try{
            var dir=Clean(GameDir.Text);
            if(!ClientConfig.Complete(dir))throw new Exception("未找到完整的启动器和 V2 补丁。");
            var c=ClientConfig.Read(dir);
            Player.Text=c.PlayerId;Extra.Text=c.ExtraArguments;
            UpdateClientHint();
            Notify(c.PlayerId.Length>0?"已读取玩家 ID 和附加参数。":"配置中没有玩家 ID，请手动填写。");
        }catch(Exception ex){Notify(ex.Message,InfoBarSeverity.Error);}
    }
    void SaveClient(){
        string dir=Clean(GameDir.Text);
        if(!Path.IsPathFullyQualified(dir)||!ClientConfig.Complete(dir))throw new Exception("请选择包含 V2 补丁的游戏根目录。");
        var remote=Remote.Text.Trim();
        var cfg=new ClientConfig(Player.Text.Trim(),remote==""?"127.0.0.1":remote,Extra.Text.Trim());
        cfg.Validate();
        opt.Game=dir;opt.Player=cfg.PlayerId;opt.Friend=remote;opt.Extra=cfg.ExtraArguments;
        Save();UpdateClientHint();Render();
    }
    void SaveClientClick(object s,RoutedEventArgs e){
        try{SaveClient();Notify("游戏设置已保存。",InfoBarSeverity.Success);}catch(Exception ex){Notify(ex.Message,InfoBarSeverity.Error);}
    }
    async Task SaveSetup(){
        if(busy)throw new Exception("请等待当前操作完成。");
        var root=Clean(Install.Text);
        if(!Regex.IsMatch(root,@"^[A-Za-z]:\\[a-zA-Z0-9_ .\\-]+$")||root.Length<6)
            throw new Exception("请使用专门的英文安装目录，例如 D:\\BF4_BA_Server。");
        root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var target=Installation.Load(root);
        if(target==null&&Directory.Exists(root)&&Directory.EnumerateFileSystemEntries(root).Any())throw new Exception("请选择空目录或受支持的旧安装目录，现有文件不会被覆盖。");
        var src=Clean(Source.Text);
        if(!File.Exists(Path.Combine(src,"BF4BlazeServer.exe"))&&File.Exists(Path.Combine(src,"Server","BF4BlazeServer.exe")))src=Path.Combine(src,"Server");
        if(target==null&&(!Path.IsPathFullyQualified(src)||!File.Exists(Path.Combine(src,"BF4BlazeServer.exe"))))throw new Exception("请先选择完整的 V2 Server 源目录。");
        if(target==null && (NewName.Text.Trim()==""||NewName.Text.IndexOfAny(['"','\\','\r','\n'])>=0))throw new Exception("请输入有效的服务器名称。");
        bool changed=!Files.Equal(root,opt.Install);
            if(changed&&roomPipe!=null)throw new Exception("切换安装前请先离开联机房间。");
        if(changed && (live?.Online==true||connected))throw new Exception("请先完整停止当前安装的服务，再切换目录。");
        if(changed){
            ResetWeb();live=null;installation=target;connected=false;mapKey="";
            if(target!=null){
                opt.Address=target.AdvertiseAddress;
                opt.Mode=opt.Address=="127.0.0.1"?0:adapters.Any(x=>x.Address==opt.Address&&x.Radmin)?1:2;
                Mode.SelectedIndex=opt.Mode;UpdateAdapters();
                if(opt.Mode!=0&&adapters.Any(a=>a.Address==target.AdvertiseAddress))Adapter.SelectedItem=target.AdvertiseAddress;
            }
        }
        opt.Install=root;opt.Source=src;opt.Name=target?.ServerName??NewName.Text.Trim();
        Install.Text=root;Source.Text=src;Save();Render();await Refresh();
    }
    async void SaveSetupClick(object s,RoutedEventArgs e){
        try{await SaveSetup();Notify("开服配置已保存。",InfoBarSeverity.Success);Go("home");}
        catch(Exception ex){Notify(ex.Message,InfoBarSeverity.Error);}
    }
    void ExistingClick(object s,RoutedEventArgs e)=>Install.Text=opt.Existing;
    void CreateNew(object sender,RoutedEventArgs e){
        var parent=Path.Combine(Files.Data,"Server");
        var path=parent;
        for(int index=2;Directory.Exists(path)||File.Exists(path);index++)path=parent+"-"+index;
        Install.Text=path;NewName.Text="BF4 本地服务器";
    }
    async void Browse(object s,RoutedEventArgs e){
        try{
            var picker=new FolderPicker();picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker,WindowNative.GetWindowHandle(this));
            var f=await picker.PickSingleFolderAsync();if(f==null)return;
            switch(((Button)s).Tag){
                case "source":Source.Text=f.Path;break;
                case "install":Install.Text=f.Path;break;
                case "game":GameDir.Text=f.Path;UpdateClientHint();ReadIdClick(s,e);break;
                case "procon":await Execute("Procon",f.Path);break;
            }
        }catch(Exception ex){Notify(ex.Message,InfoBarSeverity.Error);}
    }
    async void PrepareClick(object s,RoutedEventArgs e){
        try{
            if(page=="setup")await SaveSetup();
            if(await Execute("Manage") && !IsManagement(page))Go("overview");
        }catch(Exception ex){Notify(ex.Message,InfoBarSeverity.Error);}
    }
    async void VerifyClick(object s,RoutedEventArgs e){
        try{await SaveSetup();await Execute("Verify");}catch(Exception ex){Notify(ex.Message,InfoBarSeverity.Error);}
    }
    async void HostClick(object s,RoutedEventArgs e){
        if(roomPipe!=null&&!roomHosting){Go("room");return;}
        await Execute(HostButtonLabel.Text=="一键开服"?"Start":"Stop");
    }
    async void ControlClick(object s,RoutedEventArgs e)=>await Execute((string)((Button)s).Tag);
    async void LaunchClick(object s,RoutedEventArgs e){
        try{
            if(page=="client")SaveClient();
            if(!ClientConfig.Complete(opt.Game)||opt.Player.Length==0){Go("client");Notify("请先设置本机游戏目录和玩家 ID。");return;}
            await Execute("Launch");
        }catch(Exception ex){Notify(ex.Message,InfoBarSeverity.Error);}
    }
    async Task<bool> Execute(string mode,string? procon=null){
        if(busy||(smoke&&mode!="Protocol"))return false;
        try{
            var i=Installation.Load(opt.Install);
            if(i==null && mode is "Start" or "Manage" && !File.Exists(Path.Combine(opt.Source,"BF4BlazeServer.exe"))){
                Go("setup");Notify("请先选择 V2 Server 源目录。",InfoBarSeverity.Warning);return false;
            }
            if(roomPipe!=null && mode is "Start" or "Protocol" or "Launch"){
                if(roomLeaving)throw new Exception("房间正在关闭。");
                if(roomCode==null||roomStatus?.State is "waiting" or "retry" or "error")
                    throw new Exception("房间还未连接，请在「好友联机」中查看状态。");
                if(!roomHosting&&mode!="Launch")throw new Exception("你已加入好友房间，无需在本机开服。");
                if(!roomHosting&&roomStatus?.State!="joined")throw new Exception("服主登录服务尚未就绪。");
                if(roomHosting&&mode=="Protocol"&&i?.AdvertiseAddress!=roomCode.Host)
                    throw new Exception("请在好友联机页面开服，以便切换到房间地址。");
                if(roomHosting&&mode=="Launch"&&(i?.AdvertiseAddress!=roomCode.Host||live?.Online!=true))
                    throw new Exception("请先在好友联机页面完成开服。");
                if(roomHosting&&i!=null&&i.GamePort!=roomCode.GamePort)
                    throw new Exception("游戏端口已变化，请关闭房间后重新建房。");
            }
            string ip=roomCode?.Host??(mode=="Launch"?opt.Friend!=""?opt.Friend:i?.AdvertiseAddress??Address:Address);
            if((mode is "Launch" or "Start"||mode=="Manage" && i==null)&&!Files.IsIPv4(ip))
                throw new Exception("没有检测到可用的 IPv4 地址。请检查 Radmin 或更换游玩方式。");
            if(mode=="Stop"&&!await Confirm("完整停服？","真人玩家将退出，后台会先检查存档，再停止游戏服、登录服务和管理服务。","确认停服"))return false;
            if((mode is "RestartPanel" or "StopPanel")&&!await Confirm("更改管理服务？","实时补位、音效和本地娱乐将会中断，未保存的修改会丢失。游戏服保持原状态。","继续"))return false;
            bool restart=mode=="Start"&&i!=null&&i.AdvertiseAddress!=ip;
            if(restart&&!await Confirm("切换主机地址？",$"将从 {i!.AdvertiseAddress} 切换到 {ip}，重启服务并使用对应地址的存档分区。","切换并开服"))return false;
            if(mode=="Start"&&i!=null&&i.Version!="0.8.6"&&!await Confirm("升级已有安装？","将由 0.8.6 升级流程备份旧配置并更新该安装。","备份并升级"))return false;
            bool version=false;
            if(mode=="Launch"){
                if(ClientConfig.Build(opt.Game) is string v&&v!="179547"){
                    version=await Confirm("游戏版本不同",$"检测到 {v}，离线版说明要求 179547。继续可能无法进入游戏。是否仍使用所选启动器？","仍然启动");
                    if(!version)return false;
                }
                if((roomCode==null?opt.Friend=="":roomHosting)&&live?.GameState!="IN_GAME"&&!await Confirm("尚未确认对局就绪",$"尚未检测到 IN_GAME。若通过其他方式开服，可以直接连接 {ip}。","继续启动"))return false;
            }
            var job=new Job(mode,opt.Install,opt.Source,opt.Name,roomCode!=null?"custom":Modes[opt.Mode],ip,i?.InstallationId,opt.Game,opt.Player,opt.Extra,restart,version,procon);
            busy=true;Mode.IsEnabled=Adapter.IsEnabled=PlayButton.IsEnabled=LaunchClient.IsEnabled=HostButton.IsEnabled=false;
            Notice.IsClosable=false;BusyBar.Visibility=Visibility.Visible;BusyBar.Value=2;
            Notify("正在准备操作…");
            var id=Guid.NewGuid().ToString("N");
            string log=Path.Combine(Files.Jobs,id);
            opt.LastLog=log;Save();
            var file=Path.Combine(log,"request.json");
            Files.Write(file,job);
            try{
                var info=new ProcessStartInfo(Path.Combine(Files.Base,"BF4_BA.Service.exe")){
                    UseShellExecute=true,WorkingDirectory=Files.Base,WindowStyle=ProcessWindowStyle.Hidden,Arguments=id
                };
                if(mode is not ("Verify" or "Protocol")&&!job.LocalOnly())info.Verb="runas";
                using var proc=Process.Start(info)??throw new Exception("无法启动服务组件。");
                var exit=proc.WaitForExitAsync();
                Progress? last=null;
                while(true){
                    var progress=Files.Read<Progress>(Path.Combine(log,"progress.json"));
                    if(progress!=null && progress!=last){
                        last=progress;BusyBar.Value=progress.Percent;
                        Notify(progress.Title,progress.State switch{"error"=>InfoBarSeverity.Error,"done"=>InfoBarSeverity.Success,"waiting"=>InfoBarSeverity.Warning,_=>InfoBarSeverity.Informational},progress.Detail);
                    }
                    if(progress?.State is "error" or "done" or "waiting"){
                        if(mode!="Launch")await exit;
                        if(progress.State=="error")return false;
                        if(mode is "Stop" or "StopPanel" or "RestartPanel")ResetWeb();
                        return true;
                    }
                    if(exit.IsCompleted){
                        await Task.Delay(100);
                        if(Files.Read<Progress>(Path.Combine(log,"progress.json"))!=last)continue;
                        throw new Exception("后台进程提前退出，请在高级工具中查看本次诊断记录。");
                    }
                    await Task.Delay(230);
                }
            }finally{File.Delete(file);}
        }catch(System.ComponentModel.Win32Exception ex)when(ex.NativeErrorCode==1223){Notify("已取消管理员权限请求。");return false;}
        catch(Exception ex){Notify(ex.Message,InfoBarSeverity.Error);return false;}
        finally{
            busy=false;BusyBar.Visibility=Visibility.Collapsed;Notice.IsClosable=true;
            Mode.IsEnabled=Adapter.IsEnabled=PlayButton.IsEnabled=LaunchClient.IsEnabled=HostButton.IsEnabled=true;
            await Refresh();
        }
    }
    async void PortsClick(object s,RoutedEventArgs e){
        try{
            var ports=new[]{80,443,10040,10041,4217,42127,42230,8787,installation?.RconPort??25210,installation?.PanelPort??8788,32170,42190};
            int udp=installation?.GamePort??25205;
            Report.Text="正在检查本机监听端口…";
            Report.Text=await Task.Run(()=>{
                var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"netstat.exe"),"-ano"){
                    CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true
                };
                using var proc=Process.Start(info)!;
                var rows=proc.StandardOutput.ReadToEnd().Split('\n').Select(x=>Regex.Split(x.Trim(),@"\s+")).Where(x=>x.Length>=4).ToList();
                proc.WaitForExit();
                if(proc.ExitCode!=0)throw new Exception("无法读取系统端口列表。");
                string Line(int port,string proto){
                    var pids=rows.Where(x=>x[0]==proto&&x[1].EndsWith(":"+port)&&(proto=="UDP"||x[2].EndsWith(":0")))
                        .Select(x=>x[^1]).Distinct().Select(id=>{try{using var p=Process.GetProcessById(int.Parse(id));return p.ProcessName+"  PID "+id;}catch{return "PID "+id;}});
                    return $"{proto}  {port,-6}  "+string.Join("，",pids.DefaultIfEmpty("未占用"));
                }
                return string.Join("\n",ports.Distinct().Select(p=>Line(p,"TCP")))+"\n"+Line(udp,"UDP")+"\n\n运行中的本机服务会占用对应端口。检测不会结束任何进程。";
            });
        }catch(Exception ex){Report.Text=ex.Message;}
    }
}
