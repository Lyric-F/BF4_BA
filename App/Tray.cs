using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Runtime.InteropServices;
using WinRT.Interop;
using Microsoft.UI.Windowing;

namespace BattleAssistant;
public sealed partial class MainWindow
{
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct NotifyIconData {
        public uint Size; public nint Hwnd; public uint Id,Flags,Message; public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string Tip;
        public uint State, Mask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=64)] public string InfoTitle;
        public uint InfoFlags; public Guid Guid; public nint BalloonIcon;
    }
    delegate nint Subclass(nint window,uint msg,nint w,nint l,nuint id,nuint data);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern bool Shell_NotifyIcon(uint action,ref NotifyIconData data);
    [DllImport("comctl32.dll")] static extern bool SetWindowSubclass(nint hwnd,Subclass callback,nuint id,nuint data);
    [DllImport("comctl32.dll")] static extern bool RemoveWindowSubclass(nint hwnd,Subclass callback,nuint id);
    [DllImport("comctl32.dll")] static extern nint DefSubclassProc(nint hwnd,uint msg,nint wp,nint lp);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern nint LoadImage(nint instance,string path,uint type,int w,int h,uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll")] static extern nint CreatePopupMenu();
    [DllImport("user32.dll")] static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool AppendMenu(nint menu,uint flags,nuint id,string? label);
    [DllImport("user32.dll")] static extern int TrackPopupMenu(nint menu,uint flags,int x,int y,int reserved,nint owner,nint rect);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Windows.Graphics.PointInt32 point);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
    Subclass? callback;
    NotifyIconData icon;
    bool added,exiting,asking;
    uint taskbarRestarted;
    void RegisterTray(){
        callback=WindowMessage;
        var handle=WindowNative.GetWindowHandle(this);
        icon=new(){Size=(uint)Marshal.SizeOf<NotifyIconData>(),Hwnd=handle,Id=1,Flags=7,Message=0x8061,Tip="BF4_BA",Info="",InfoTitle="",
            Icon=LoadImage(0,Path.Combine(Files.Base,"Assets","BF4_BA.ico"),1,24,24,16)};
        taskbarRestarted=RegisterWindowMessage("TaskbarCreated");
        if(SetWindowSubclass(handle,callback,17,0))added=Shell_NotifyIcon(0,ref icon);
        AppWindow.Closing+=OnClosing;
        Closed+=(_,_)=>{
            if(added)Shell_NotifyIcon(2,ref icon);
            if(icon.Icon!=0)DestroyIcon(icon.Icon);
            RemoveWindowSubclass(handle,callback,17);
        };
    }
    nint WindowMessage(nint hwnd,uint msg,nint w,nint l,nuint id,nuint data){
        if(msg==icon.Message){
            if(l==0x203)DispatcherQueue.TryEnqueue(Restore);
            if(l==0x205)DispatcherQueue.TryEnqueue(TrayMenu);
            return 0;
        }
        if(msg==taskbarRestarted){
            added=Shell_NotifyIcon(0,ref icon);
            if(!added)DispatcherQueue.TryEnqueue(Restore);
        }
        if(msg==0x18 && w!=0)timer.Interval=TimeSpan.FromSeconds(4);
        return DefSubclassProc(hwnd,msg,w,l);
    }
    void Restore(){
        AppWindow.Show();
        if(AppWindow.Presenter is OverlappedPresenter p && p.State==OverlappedPresenterState.Minimized)p.Restore();
        Activate();SetForegroundWindow(icon.Hwnd);
        timer.Interval=TimeSpan.FromSeconds(4);
    }
    void MinimizeTray(object? sender=null,RoutedEventArgs? args=null){
        if(!added){Notify("无法注册通知区域图标。",InfoBarSeverity.Warning);return;}
        AppWindow.Hide();timer.Interval=TimeSpan.FromSeconds(12);
    }
    async void TrayMenu(){
        var menu=CreatePopupMenu();
        int choice;
        try{
            AppendMenu(menu,0,1,"显示 BF4_BA");AppendMenu(menu,0,2,"服务概览");
            AppendMenu(menu,busy||installation==null?1u:0u,3,"关闭全部服务");
            AppendMenu(menu,0x800,0,null);AppendMenu(menu,busy?1u:0u,4,roomPipe==null?"退出 BF4_BA（保留服务）":"管理联机房间");
            SetForegroundWindow(icon.Hwnd);GetCursorPos(out var pt);
            choice=TrackPopupMenu(menu,0x102,pt.X,pt.Y,0,icon.Hwnd,0);
        }finally{DestroyMenu(menu);}
        if(choice==4&&!busy){if(roomPipe!=null){Restore();Go("room");return;}exiting=true;Close();return;}
        if(choice==0)return;
        Restore();
        if(choice==2)Go("overview");if(choice==3)await Execute("Stop");
    }
    async void OnClosing(AppWindow sender,AppWindowClosingEventArgs args){
        if(exiting)return;
        if(roomPipe!=null){args.Cancel=true;if(added)MinimizeTray();else Go("room");return;}
        if(busy){args.Cancel=true;MinimizeTray();return;}
        if(!connected||opt.CloseMode==2)return;
        args.Cancel=true;
        if(opt.CloseMode==1&&added){MinimizeTray();return;}
        if(asking)return;
        asking=true;
        try{
            var box=new ContentDialog{XamlRoot=Root.XamlRoot,RequestedTheme=Root.RequestedTheme,Title="服务仍在运行",
                Content="收起到托盘后双击图标可重新打开。退出 BF4_BA 也会保留后台服务。可在「部署与偏好」中更改此选项。",
                PrimaryButtonText="收起到托盘",SecondaryButtonText="退出并保留服务",CloseButtonText="取消"};
            var result=await box.ShowAsync();
            if(result==ContentDialogResult.None)return;
            CloseChoice.SelectedIndex=result==ContentDialogResult.Primary?1:2;
            if(result==ContentDialogResult.Primary)MinimizeTray();else{exiting=true;Close();}
        }catch(Exception e){App.Log(e);}finally{asking=false;}
    }
    void CloseChanged(object sender,SelectionChangedEventArgs args){
        if(!ready)return;opt.CloseMode=CloseChoice.SelectedIndex;Save();
    }
}
