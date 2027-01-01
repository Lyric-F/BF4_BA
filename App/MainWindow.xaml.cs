using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Storage.Pickers;
using WinRT.Interop;
using Visibility=Microsoft.UI.Xaml.Visibility;

namespace BattleAssistant;
public sealed partial class MainWindow : Window
{
    readonly bool smoke;
    readonly PanelApi api=new();
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(4)};
    readonly Dictionary<string,NavigationViewItem> pages=new();
    Options opt;
    Installation? installation;
    Live? live;
    List<AdapterIp> adapters=[];
    List<MapRow> maps=[];
    int first;
    bool ready,busy,polling,connected,closing;
    string page="home",mapKey="",connectionError="";
    string Address=>roomCode?.Host??(Mode.SelectedIndex==0?"127.0.0.1":Adapter.SelectedItem as string??"");
    static Visibility Show(bool value)=>value?Visibility.Visible:Visibility.Collapsed;
    static readonly string[] Modes=["local","lan","custom"];
    static string Clean(string s)=>s.Trim().Trim('"');
    public MainWindow(bool smoke)
    {
        this.smoke=smoke;
        InitializeComponent();
        ExtendsContentIntoTitleBar=true;
        SetTitleBar(DragBar);
        AppWindow.SetIcon(Path.Combine(Files.Base,"Assets","BF4_BA.ico"));
        var area=Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(AppWindow.Id,Microsoft.UI.Windowing.DisplayAreaFallback.Primary).WorkArea;
        double scale=GetDpiForWindow(WindowNative.GetWindowHandle(this))/96d;
        var width=Math.Min((int)(1190*scale),area.Width-24);var height=Math.Min((int)(820*scale),area.Height-24);
        AppWindow.MoveAndResize(new RectInt32(area.X+(area.Width-width)/2,area.Y+(area.Height-height)/2,width,height));
        if(AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter){
            presenter.PreferredMinimumWidth=Math.Min(width,(int)(905*scale));
            presenter.PreferredMinimumHeight=Math.Min(height,(int)(580*scale));
        }
        opt=smoke?SmokeOptions():Options.Load();
        void Add(string key,string label,string icon,bool foot=false){
            var item=new NavigationViewItem{Content=label,Tag=key,Icon=new FontIcon{Glyph=icon}};
            pages[key]=item;
            if(foot)Navigation.FooterMenuItems.Add(item);else Navigation.MenuItems.Add(item);
        }
        Add("home","作战大厅","\uE80F");Add("room","好友联机","\uE902");Add("client","游戏启动","\uE7FC");
        Navigation.MenuItems.Add(new NavigationViewItemHeader{Content="对局管理"});
        Add("loadout","人机设置","\uE99A");Add("maps","地图轮换","\uE707");
        Add("players","玩家管理","\uE716");Add("profiles","玩家存档","\uE8B7");
        Navigation.MenuItems.Add(new NavigationViewItemHeader{Content="服务器"});
        Add("overview","服务概览","\uE9D9");Add("settings","服务器设置","\uE9E9");Add("activity","操作日志","\uE81C");
        Navigation.MenuItems.Add(new NavigationViewItemHeader{Content="游戏体验"});
        Add("sound","音效设置","\uE995");Add("materials","自定义材质","\uE91B");Add("aim","本地娱乐","\uE7FC");
        Add("tools","高级工具","\uE90F",true);Add("setup","部署与偏好","\uE713",true);
        GameDir.Text=opt.Game;Player.Text=opt.Player;Extra.Text=opt.Extra;Remote.Text=opt.Friend;
        Source.Text=opt.Source;Install.Text=opt.Install;NewName.Text=opt.Name;
        Existing.Visibility=Show(Directory.Exists(opt.Existing));
        ThemeChoice.SelectedIndex=opt.Theme;
        CloseChoice.SelectedIndex=opt.CloseMode;
        SetTheme();
        Mode.SelectedIndex=opt.Mode;
        UpdateAdapters();
        UpdateClientHint();
        Install.TextChanged+=(_,_)=>UpdateSetupHint();
        UpdateSetupHint();
        ready=true;Navigation.SelectedItem=pages["home"];
        if(!smoke)RegisterTray();
        Root.Loaded+=async(_,_)=>{
            await Refresh();
            if(smoke)await SmokeRun();else timer.Start();
        };
        timer.Tick+=async(_,_)=>await Refresh();
        Closed+=(_,_)=>{closing=true;timer.Stop();roomPipe?.Dispose();web?.Close();};
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetDpiForWindow(nint hwnd);
    void Save(){if(!smoke)Files.Write(Options.FileName,opt);}
    void SetTheme(){Root.RequestedTheme=opt.Theme switch{1=>ElementTheme.Light,2=>ElementTheme.Dark,_=>ElementTheme.Default};}
    void ThemeChanged(object sender,SelectionChangedEventArgs args){
        if(!ready)return;
        opt.Theme=ThemeChoice.SelectedIndex;SetTheme();Save();SyncTheme();
    }
    void UpdateAdapters()
    {
        adapters=AdapterIp.Read();
        bool local=Mode.SelectedIndex==0||roomCode!=null;
        LocalAddress.Visibility=Show(local);Adapter.Visibility=Show(!local);
        var addresses=adapters.Where(a=>Mode.SelectedIndex!=1||a.Radmin).Select(a=>a.Address).Distinct().ToList();
        var selected=opt.Address;
        Adapter.ItemsSource=addresses;Adapter.PlaceholderText="未检测到";
        Adapter.SelectedItem=addresses.Contains(selected)?selected:addresses.FirstOrDefault();
        Report.Text="本机回环    127.0.0.1\n"+string.Join("\n",adapters.Select(a=>$"{a.Name}    {a.Address}"))+
            (adapters.Any(a=>a.Radmin)?"":"\n\n未检测到在线 Radmin 网卡。仅本机游玩无需 VPN。");
    }
    void ModeChanged(object sender,SelectionChangedEventArgs args){
        if(!ready)return;
        opt.Mode=Mode.SelectedIndex;UpdateAdapters();AddressChanged(sender,args);
    }
    void AddressChanged(object sender,SelectionChangedEventArgs args){
        if(!ready||roomPipe!=null)return;
        opt.Address=Address;Save();Render();
    }
    async Task Refresh(bool explicitCheck=false){
        if(polling||closing)return;
        polling=true;
        var root=opt.Install;
        try{
            var i=Installation.Load(root);
            Live? state=null;bool online=false;
            string error="";
            if(i!=null)try{
                await api.Session(i);
                online=true;state=await api.Read(i);
            }catch(Exception e){error=e is HttpRequestException?"管理服务未连接":e.Message;}
            if(root!=opt.Install||closing)return;
            if(installation?.InstallationId!=i?.InstallationId || i?.PanelPort!=installation?.PanelPort || connected&&!online){
                ResetWeb();mapKey="";
            }
            installation=i;live=state;connected=online;connectionError=error;
            if(explicitCheck && error!="" && i!=null)Notify(error,InfoBarSeverity.Warning);
            Render();
            if(IsManagement(page)){
                if(connected && web is null)await ShowManagement();
                else if(!connected)ShowGate();
            }
        }catch(Exception e){
            installation=null;live=null;connected=false;connectionError=e.Message;Render();
            if(explicitCheck)Notify(e.Message,InfoBarSeverity.Error);
        }finally{polling=false;}
    }
    void Render(){
        if(!ready)return;
        bool on=live?.Online==true;
        bool active=on||live?.BlazeReachable==true||live?.GameProcess=="running";
        var rows=on&&live!.Maps?.Count>0?live.Maps:MapRow.Read(installation);
        string key=string.Join(',',rows.Select(r=>r.Map+r.Mode+r.Rounds))+"|"+live?.CurrentMapIndex+"|"+live?.NextMapIndex+"|"+live?.MapRevision;
        if(key!=mapKey){mapKey=key;maps=rows;first=0;RenderCards();}
        ServiceStatus.Text=on?live!.GameState??"在线":active?"服务启动中":connected?"管理服务已连接":"服务未启动";
        StatusDot.Fill=new SolidColorBrush(on?Windows.UI.Color.FromArgb(255,34,180,104):connected?Windows.UI.Color.FromArgb(255,34,143,217):Windows.UI.Color.FromArgb(255,142,147,153));
        HostName.Text=live?.Name??installation?.ServerName??opt.Name;
        var map=on?new MapRow(live!.Map??"—",live.Mode??"",0):maps.FirstOrDefault();
        HostDetail.Text=(map==null?"尚未配置地图":$"{map.Name}    ·    {map.ModeName}")+"    ·    "+
            (on?$"{live!.PlayersReported} / {live.MaxPlayers} 人":$"{(installation==null?64:ReadCapacity())} 人上限");
        HostButtonLabel.Text=active?"关闭服务器":"一键开服";HostGlyph.Glyph=active?"\uE71A":"\uE7E8";
        HostButton.IsEnabled=!busy&&live?.Busy==null&&(roomPipe==null||roomHosting&&roomCode!=null);
        if(roomPipe!=null&&!roomHosting){
            bool guestReady=roomStatus?.State=="joined";
            ServiceStatus.Text=guestReady?"已连接好友":roomStatus?.State=="linked"?"等待服主开服":"连接房间中";
            StatusDot.Fill=new SolidColorBrush(guestReady?Windows.UI.Color.FromArgb(255,29,183,106):Windows.UI.Color.FromArgb(255,39,140,217));
            HostName.Text="好友房间";
            HostDetail.Text=roomStatus?.Text??"正在连接服主…";
            HostButtonLabel.Text="查看房间";HostGlyph.Glyph="\uE902";HostButton.IsEnabled=!busy;
        }
        PlayButton.IsEnabled=LaunchClient.IsEnabled=!busy&&(roomPipe==null||roomStatus?.State=="joined"||
            roomHosting&&roomStatus?.State=="hosting"&&installation?.AdvertiseAddress==roomCode?.Host&&on);
        UserLabel.Text=opt.Player==""?"设置玩家 ID":opt.Player;
        HomeHint.Text=roomCode!=null?(roomHosting?"好友联机中。可前往「好友联机」复制邀请。":"启动游戏将自动连接当前房间的服主。"):
            Address==""?"没有可用的网卡地址，请检查网络后点击刷新。":
            installation!=null&&Address!=installation.AdvertiseAddress?$"服务器当前地址为 {installation.AdvertiseAddress}，下次开服时应用新地址。":
            opt.Friend!=""?$"启动游戏将连接好友主机 {opt.Friend}。":
            on?"选择地图可立即切换或设为下一张。":installation==null?"首次开服会自动部署到独立目录。":"开服后可在大厅直接切换地图。";
        ToolHint.Text=(installation==null?"尚未部署服务器":$"{installation.Url}     ·     {opt.Install}")+"\n关闭 BF4_BA 后服务器会继续运行。完整停服会先检查存档。";
        if(roomPipe!=null)ToolHint.Text="联机期间请保持 BF4_BA 运行。关闭窗口会收起到托盘，请从「好友联机」离开房间。";
        RenderRoom();
        UpdateSetupHint();
    }
    int ReadCapacity(){
        var json=Files.Read<System.Text.Json.JsonElement>(Path.Combine(opt.Install,"settings","host-settings.json"));
        return json.ValueKind==System.Text.Json.JsonValueKind.Object && json.TryGetProperty("maxSoldiers",out var n)&&n.TryGetInt32(out var value)?value:64;
    }
    void RenderCards(){
        Cards.Children.Clear();
        MapCount.Text=$"{maps.Count} 张";
        for(int j=0;j<Math.Min(4,maps.Count);j++){
            var row=maps[(first+j)%maps.Count];
            var grid=new Grid{Height=122,CornerRadius=new CornerRadius(7),Background=new SolidColorBrush(Windows.UI.Color.FromArgb(255,30,44,58))};
            if(row.Map.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_')&&File.Exists(Path.Combine(Files.Base,"Assets",row.Map+".jpg")))
                grid.Children.Add(new Image{Source=new BitmapImage(new Uri("ms-appx:///Assets/"+row.Map+".jpg")),Stretch=Stretch.UniformToFill});
            var gradient=new LinearGradientBrush{EndPoint=new Windows.Foundation.Point(0,1)};
            gradient.GradientStops.Add(new GradientStop{Offset=0.08,Color=Windows.UI.Color.FromArgb(0,6,13,22)});
            gradient.GradientStops.Add(new GradientStop{Offset=1,Color=Windows.UI.Color.FromArgb(235,6,13,22)});
            grid.Children.Add(new Border{Background=gradient});
            var title=new StackPanel{VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(13,0,9,11),Spacing=3};
            title.Children.Add(new TextBlock{Text=row.Name,FontSize=16,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,Foreground=new SolidColorBrush(Microsoft.UI.Colors.White),TextTrimming=TextTrimming.CharacterEllipsis});
            title.Children.Add(new TextBlock{Text=row.ModeName,FontSize=12,Foreground=new SolidColorBrush(Windows.UI.Color.FromArgb(255,220,230,242))});
            grid.Children.Add(title);
            if(live?.CurrentMapIndex==row.Index||live?.NextMapIndex==row.Index)
                grid.Children.Add(new Border{HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,
                    Margin=new Thickness(10),Padding=new Thickness(8,3,8,3),CornerRadius=new CornerRadius(4),Background=new SolidColorBrush(Windows.UI.Color.FromArgb(240,0,96,166)),
                    Child=new TextBlock{Text=live?.CurrentMapIndex==row.Index?"当前":"下一张",FontSize=12,Foreground=new SolidColorBrush(Microsoft.UI.Colors.White)}});
            var b=new Button{Content=grid,HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(0),BorderThickness=new Thickness(0),CornerRadius=new CornerRadius(8)};
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b,row.Name);
            ToolTipService.SetToolTip(b,live?.Online==true?"切换或设置下一张":"打开地图轮换设置");
            var revision=live?.MapRevision;
            b.Click+=async(_,_)=>await ChooseMap(row,revision);
            Grid.SetColumn(b,j);Cards.Children.Add(b);
        }
    }
    void NextMap(object s,RoutedEventArgs args){if(maps.Count>0){first=(first+4)%maps.Count;RenderCards();}}
    void PreviousMap(object s,RoutedEventArgs args){if(maps.Count>0){first=(first+maps.Count-4%maps.Count)%maps.Count;RenderCards();}}
    async Task ChooseMap(MapRow row,string? revision){
        if(live?.Online!=true||revision==null||installation==null){Go("maps");return;}
        var i=installation;
        try{
            var box=new ContentDialog{XamlRoot=Root.XamlRoot,Title=row.Name,Content="立即切换会结束当前回合。设为下一张会保留当前回合。",PrimaryButtonText="立即切换",SecondaryButtonText="设为下一张",CloseButtonText="取消"};
            var result=await box.ShowAsync();if(result==ContentDialogResult.None)return;
            Notify(await api.ChangeMap(i,result==ContentDialogResult.Primary?"switch":"queue",row.Index,revision),InfoBarSeverity.Success);
        }catch(Exception e){Notify(e.Message,InfoBarSeverity.Error);}
    }
    void Go(string key){if(pages.TryGetValue(key,out var item))Navigation.SelectedItem=item;}
    void OpenPage(object s,RoutedEventArgs e)=>Go((string)((Button)s).Tag);
    async void SelectionChanged(NavigationView s,NavigationViewSelectionChangedEventArgs args){
        if(!ready||args.SelectedItem is not NavigationViewItem item)return;
        page=(string)item.Tag;
        RoomPage.Visibility=Show(page=="room");
        if(page=="room"&&roomPipe==null&&RoomLine.Items.Count==0)LoadRoomLines();
        Home.Visibility=Show(page=="home");Tools.Visibility=Show(page=="tools");Setup.Visibility=Show(page=="setup");Client.Visibility=Show(page=="client");
        Gate.Visibility=WebContainer.Visibility=Visibility.Collapsed;
        if(IsManagement(page))await ShowManagement();
    }
    void BattlelogClick(object s,RoutedEventArgs e)=>Open("http://127.0.0.1/bf4/");
    void Open(string path){
        try{Process.Start(new ProcessStartInfo(path){UseShellExecute=true});}catch(Exception e){Notify(e.Message,InfoBarSeverity.Error);}
    }
    void GuestSoundClick(object s,RoutedEventArgs e)=>Open(Path.Combine(Files.Package,"客机音效工具","BF4LocalKillSound.exe"));
    void OpenDirectory(object s,RoutedEventArgs e){
        var path=((Button)s).Tag switch{"install"=>opt.Install,"save"=>Path.Combine(opt.Install,"saves"),"guide"=>Path.Combine(Files.Package,"简明使用教程.txt"),_=>opt.LastLog};
        if(!Directory.Exists(path)&&!File.Exists(path)){Notify("尚未生成相应文件。");return;}Open(path);
    }
    async void RefreshClick(object s,RoutedEventArgs e){UpdateAdapters();await Refresh(true);}
    void CopyRecord(object s,RoutedEventArgs e){
        try{
            var item=new DataPackage();item.SetText(ToolHint.Text+"\n"+Report.Text+"\n"+History.Text);
            Clipboard.SetContent(item);Notify("已复制诊断记录。",InfoBarSeverity.Success);
        }catch(Exception ex){Notify(ex.Message,InfoBarSeverity.Error);}
    }
    void CopyAddress(object s,RoutedEventArgs e){
        if(Address==""){Notify("未检测到可用地址。",InfoBarSeverity.Warning);return;}
        try{var item=new DataPackage();item.SetText(Address);Clipboard.SetContent(item);Notify("已复制  "+Address,InfoBarSeverity.Success);}catch(Exception ex){Notify(ex.Message,InfoBarSeverity.Error);}
    }
}
