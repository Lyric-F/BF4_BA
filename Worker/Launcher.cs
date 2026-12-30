using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using BattleAssistant;

// Keep a handle to the launcher we created. Never hide or close the game or an existing launcher.
internal static class Launcher
{
    delegate bool Visitor(nint window,nint param);
    [DllImport("user32.dll")] static extern bool EnumWindows(Visitor callback,nint param);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(nint window,Visitor callback,nint param);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint window,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(nint window,StringBuilder name,int size);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern nint SendMessageTimeout(nint hwnd,uint msg,nint wp,StringBuilder lp,uint flags,uint timeout,out nint result);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool PostMessage(nint hwnd,uint msg,nint w,nint l);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(nint hwnd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(nint hwnd,int command);
    [DllImport("user32.dll")] static extern int GetDlgCtrlID(nint hwnd);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint hwnd,int attribute,ref int value,int size);
    static string Class(nint hwnd){var sb=new StringBuilder(128);GetClassName(hwnd,sb,128);return sb.ToString();}
    // WM_GETTEXT works across processes, including child controls that GetWindowText skips.
    static string Caption(nint hwnd){
        var sb=new StringBuilder(1024);
        SendMessageTimeout(hwnd,0xD,1024,sb,2,250,out _);
        return sb.ToString().Replace("&","").Trim();
    }
    // The launcher can show the warning during initialization and again at game launch.
    // Only carry over the user's approval for this specific build/continue question.
    static bool IsVersionQuestion(string text) =>
        text.Contains("179547") &&
        ((text.Contains("游戏版本") && text.Contains("是否继续启动")) ||
         (text.Contains("version",StringComparison.OrdinalIgnoreCase) &&
          text.Contains("continue",StringComparison.OrdinalIgnoreCase) &&
          (text.Contains("launch",StringComparison.OrdinalIgnoreCase) || text.Contains("start",StringComparison.OrdinalIgnoreCase))));

    sealed class PendingDialog
    {
        public long FirstSeen;
        public long NextAttempt;
        public int Attempts;
    }
    static void AnswerVersion(nint dialog,List<nint> buttons,PendingDialog pending,long now)
    {
        // Prefer the real IDYES child. An unrelated OK-only message is not a question.
        var yes=buttons.FirstOrDefault(h=>GetDlgCtrlID(h)==6);
        if(yes==0)yes=buttons.FirstOrDefault(h=>Caption(h).ToLowerInvariant() is "是" or "是(y)" or "yes" or "继续启动" or "continue");
        if(now-pending.FirstSeen>6500)
            throw new Exception(yes==0?"启动器版本提示中未找到可用的“是”按钮。":"启动器没有关闭版本确认框，请查看本次诊断记录。");
        if(yes==0 || now<pending.NextAttempt || !IsWindowEnabled(dialog))return;
        int id=GetDlgCtrlID(yes);
        // The Win32 dialog is hidden and inactive. Route BN_CLICKED to the dialog
        // itself, then wait for the window to disappear before considering it handled.
        const uint WM_COMMAND=0x0111,BM_CLICK=0x00F5;
        bool notify=pending.Attempts%2==0 && id>0;
        bool sent=notify?PostMessage(dialog,WM_COMMAND,id,yes):PostMessage(yes,BM_CLICK,0,0);
        int error=sent?0:Marshal.GetLastWin32Error();
        pending.Attempts++;
        pending.NextAttempt=now+Math.Min(1800,550*pending.Attempts);
        Program.Trace($"version dialog={dialog:X} button={id} attempt={pending.Attempts} method={(notify?"command":"click")} error={error}");
    }
    static IEnumerable<nint> Windows(int pid)
    {
        var list=new List<nint>();
        EnumWindows((h,_)=>{GetWindowThreadProcessId(h,out var owner);if(owner==pid)list.Add(h);return true;},0);
        foreach(var h in list){
            int cloak=1;
            DwmSetWindowAttribute(h,13,ref cloak,sizeof(int));
            if(IsWindowVisible(h))ShowWindowAsync(h,0);
        }
        return list;
    }
    internal static void CheckIdle()
    {
        foreach(string name in new[]{"bf4","bf4_no_drm","BF4Launcher"}){
            var found=Process.GetProcessesByName(name);
            foreach(var p in found)p.Dispose();
            if(found.Length!=0)throw new Exception(name=="BF4Launcher"?"已有启动器在运行，请先从托盘退出。":"游戏已在运行。");
        }
    }
    static Process? FindClient(string dir)
    {
        var list=Process.GetProcessesByName("bf4_no_drm");
        Process? result=null;
        foreach(var item in list){
            try{if(result==null && Files.Equal(item.MainModule!.FileName,Path.Combine(dir,"bf4_no_drm.exe")))result=item;}catch{}
            if(result!=item)item.Dispose();
        }
        return result;
    }
    internal static void Run(string dir,ClientConfig config,bool acceptVersion,int unverified)
    {
        CheckIdle();
        if(!ClientConfig.Complete(dir))throw new Exception("请检查游戏目录中的 BF4Launcher.exe、bf4_no_drm.exe 和 dinput8.dll。");
        if(ClientConfig.Build(dir) is string build && build!="179547" && !acceptVersion)
            throw new Exception($"游戏版本为 {build}，离线版建议使用 179547。请确认后再启动。");
        config.Save(dir);
        Program.Report("running","正在连接 BF4Launcher","",38);
        using var launcher=Process.Start(new ProcessStartInfo(Path.Combine(dir,"BF4Launcher.exe")){
            WorkingDirectory=dir,UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden
        })??throw new Exception("启动器无法运行。");
        var watch=Stopwatch.StartNew();
        Process? game=null;
        bool clicked=false;
        var dialogs=new Dictionary<nint,PendingDialog>();
        Program.Trace($"launcher pid={launcher.Id} versionConsent={acceptVersion}");
        var nextPoll=TimeSpan.Zero;
        try{
            while(watch.Elapsed.TotalSeconds<50){
                if(launcher.HasExited)throw new Exception("BF4Launcher 已退出，请检查本机 32170 和 42190 端口。");
                var windows=Windows(launcher.Id).ToHashSet();
                foreach(var closed in dialogs.Keys.Where(h=>!windows.Contains(h)).ToArray()){
                    Program.Trace($"dialog={closed:X} closed attempts={dialogs[closed].Attempts}");
                    dialogs.Remove(closed);
                }
                foreach(var window in windows){
                    bool dialog=Class(window)=="#32770";
                    if(!dialog && clicked)continue;
                    var buttons=new List<nint>();
                    var labels=new List<string>();
                    EnumChildWindows(window,(h,_)=>{
                        var cls=Class(h);
                        if(cls.Equals("Button",StringComparison.OrdinalIgnoreCase)&&IsWindowEnabled(h))buttons.Add(h);
                        if(dialog && cls=="Static")labels.Add(Caption(h));
                        return true;
                    },0);
                    if(dialog){
                        if(!dialogs.TryGetValue(window,out var pending))
                            dialogs[window]=pending=new PendingDialog{FirstSeen=watch.ElapsedMilliseconds};
                        var msg=string.Join(" ",labels.Where(x=>x.Length>0));
                        if(buttons.Count==0 || msg.Length==0){
                            if(watch.ElapsedMilliseconds-pending.FirstSeen<2000)continue;
                        }
                        if(acceptVersion && IsVersionQuestion(msg)){
                            AnswerVersion(window,buttons,pending,watch.ElapsedMilliseconds);
                            continue;
                        }
                        throw new Exception("BF4Launcher 提示  "+(msg.Length>0?msg:Caption(window)));
                    }
                    var launch=buttons.FirstOrDefault(h=>Caption(h).ToLowerInvariant() is "启动游戏" or "launch game" or "start game");
                    if(launch!=0 && IsWindowEnabled(window) && watch.ElapsedMilliseconds>450){
                        if(!PostMessage(launch,0xF5,0,0))throw new Exception("启动器未接受启动请求。");
                        clicked=true;
                        Program.Trace("launch requested");
                        Program.Report("running","等待游戏进程","",70);
                    }
                }
                if(clicked && watch.Elapsed>=nextPoll){
                    nextPoll=watch.Elapsed+TimeSpan.FromMilliseconds(170);
                    game=FindClient(dir);
                    if(game!=null)break;
                }
                Thread.Sleep(watch.ElapsedMilliseconds<2000?8:45);
            }
            if(game==null)throw new Exception(clicked?"未检测到对应目录的游戏进程，请检查版本、补丁和游戏日志。":"未找到启动按钮，请检查是否为 V2 启动器。");
            Program.Trace($"client detected pid={game.Id}");
            Program.Report("done","游戏已启动",unverified>0?$"当前材质在 {unverified} 张轮换地图上尚未验证。":"启动器会在游戏退出后自动关闭。",100);
            while(!game.WaitForExit(200) && !launcher.HasExited)Windows(launcher.Id);
        }finally{
            game?.Dispose();
            if(!launcher.HasExited){
                foreach(var h in Windows(launcher.Id))PostMessage(h,0x10,0,0);
                if(!launcher.WaitForExit(2500) && FindClient(dir)==null)launcher.Kill(false);
            }
        }
    }
}
