using Microsoft.UI.Xaml;
using System.Runtime.InteropServices;

namespace BattleAssistant;

public partial class App : Application
{
    private Window? main;
    private Mutex? instance;
    public App()
    {
        InitializeComponent();
        UnhandledException += (_,e)=>Log(e.Exception);
    }
    internal static void Log(Exception e)
    {
        try {Directory.CreateDirectory(Files.Data); File.AppendAllText(Path.Combine(Files.Data,"app.log"),$"{DateTime.Now:s} {e}\n");}catch{}
    }

    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern nint FindWindow(string? cls,string text);
    [DllImport("user32.dll")] static extern bool ShowWindow(nint hwnd,int cmd);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint hwnd);
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        bool smoke=Environment.GetCommandLineArgs().Contains("--smoke");
        instance=new Mutex(true,@"Local\BF4_BA.WinUI"+(smoke?".Smoke":""),out bool single);
        if(!single){
            var h=FindWindow(null,"BF4_BA");
            if(h!=0){ShowWindow(h,9);SetForegroundWindow(h);}
            Exit();return;
        }
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER",Path.Combine(Files.Data,smoke?"WebTest":"Web"));
        try {main=new MainWindow(smoke);main.Activate();}
        catch(Exception e){Log(e);throw;}
    }
}
