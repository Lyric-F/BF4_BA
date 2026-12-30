using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using System.Runtime.InteropServices;

// Ordinary Win32 controls, independent of any game process or account.
static class Fixture
{
    class LauncherForm:Form
    {
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern IntPtr CreateWindowEx(int ex,string cls,string text,int style,int x,int y,int w,int h,IntPtr parent,IntPtr menu,IntPtr instance,IntPtr param);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        protected override void OnHandleCreated(EventArgs args){
            base.OnHandleCreated(args);
            CreateWindowEx(0,"BUTTON","Launch game",0x50000000,0,0,180,50,Handle,(IntPtr)7,IntPtr.Zero,IntPtr.Zero);
        }
        protected override void WndProc(ref Message m){
            if(m.Msg==0x111 && m.WParam==(IntPtr)7 && !File.Exists("game-seen.txt")){
                File.WriteAllText("clicked.txt",IsWindowVisible(Handle)?"visible":"hidden");
                string scenario=File.Exists("scenario.txt")?File.ReadAllText("scenario.txt").Trim():"plain";
                if(scenario!="plain"){
                    string warning="游戏版本过老，可能无法启动。请使用build为179547的游戏版本。\r\n\r\n是否继续启动？";
                    if(scenario=="other")warning="版本 179547。是否清空设置？";
                    int count=scenario=="repeat"?2:1;
                    for(int n=0;n<count;n++){
                        if(MessageBox.Show(this,warning,"BF4Launcher",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                        File.AppendAllText("accepted.txt","Y");
                    }
                }
                Process.Start(new ProcessStartInfo(Path.GetFullPath("bf4_no_drm.exe")){UseShellExecute=false});
            }
            base.WndProc(ref m);
        }
    }
    [STAThread]
    static void Main()
    {
        if(Path.GetFileNameWithoutExtension(Application.ExecutablePath)=="bf4_no_drm"){
            File.WriteAllText("game-seen.txt","ok");
            System.Threading.Thread.Sleep(1700);
            return;
        }
        var form=new LauncherForm{Text="BF4_BA fixture",ShowInTaskbar=false};
        Application.Run(form);
    }
}
