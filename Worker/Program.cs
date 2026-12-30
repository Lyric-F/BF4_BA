using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BattleAssistant;

internal static class Program
{
    static string folder="";
    internal static void Trace(string text)
    {
        try{File.AppendAllText(Path.Combine(folder,"launcher.log"),$"{DateTime.Now:HH:mm:ss.fff} {text}{Environment.NewLine}");}
        catch(IOException){}
        catch(UnauthorizedAccessException){}
    }
    public static void Report(string state,string title,string detail="",int percent=0)
        =>Files.Write(Path.Combine(folder,"progress.json"),new Progress(state,title,detail,percent));

    static int Main(string[] args)
    {
        if(args.Length==2 && args[0]=="--room" && Guid.TryParseExact(args[1],"N",out _))
            return RoomService.Run(args[1]).GetAwaiter().GetResult();
        if(args.Length!=1 || !Guid.TryParseExact(args[0],"N",out _))return 2;
        folder=Path.Combine(Files.Jobs,args[0]);
        if(!Directory.Exists(folder)||File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint))return 2;
        try{
            var job=Files.Read<Job>(Path.Combine(folder,"request.json"))??throw new Exception("无法读取任务。");
            if(!Path.IsPathFullyQualified(job.InstallRoot))throw new ArgumentException("请选择安装目录的完整路径。");
            using var gate=new Mutex(true,job.Mode=="Launch"?@"Local\BF4_BA.Client":
                @"Global\BF4DesktopOperation-"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(Path.GetFullPath(job.InstallRoot)).ToLowerInvariant())))[..24].ToLowerInvariant(),out var acquired);
            if(!acquired)throw new Exception("已有任务在运行，请稍后重试。");
            if(job.Mode!="Verify" && Installation.Load(job.InstallRoot)?.InstallationId!=job.InstallationId)
                throw new Exception("安装已改变，请重新载入。");
            if(job.Mode=="Launch"){
                var client=new ClientConfig(job.PlayerId,job.Address,job.ExtraArguments);
                client.Validate();
                if(!Path.IsPathFullyQualified(job.Directory)||!ClientConfig.Complete(job.Directory))throw new Exception("请选择包含启动器和 V2 补丁的游戏目录。");
                string dir=job.Directory;
                int unverified=0;
                Launcher.CheckIdle();
                if(job.InstallationId!=null){
                    Report("running","正在检查材质设置","",18);
                    RunBridge(false);
                    var material=Files.Read<JsonElement>(Path.Combine(folder,"material.json"));
                    dir=material.GetProperty("directory").GetString()!;
                    unverified=material.GetProperty("unverified").GetInt32();
                    if(!Files.Equal(dir,job.Directory) && !Files.Equal(Path.GetDirectoryName(dir)!,Path.Combine(job.InstallRoot,"runtime","material-packs","clients")))
                        throw new Exception("材质工作目录不正确。");
                }
                Launcher.Run(dir,client,job.AcceptVersion,unverified);
            }
            else RunBridge(job.LocalOnly());
            return 0;
        }catch(Exception e){
            File.AppendAllText(Path.Combine(folder,"service.log"),e.ToString());
            var previous=Files.Read<Progress>(Path.Combine(folder,"progress.json"));
            if(previous?.State!="error")Report("error","操作未完成",e.Message);
            return 1;
        }
    }
    static void RunBridge(bool local)
    {
        string manifest=Path.Combine(Files.Package,"manifest.json");
        if(!File.Exists(manifest)||Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(manifest)))!="9F7B8DB58C0193A7C9BA097A1CC7951CE9E50A152D25D26D05731E653B09DB0B")
            throw new Exception("找不到匹配的 0.8.6 组件清单。请使用完整的 BF4_BA 发布目录。");
        using var doc=JsonDocument.Parse(File.ReadAllBytes(manifest));
        foreach(var file in doc.RootElement.GetProperty("files").EnumerateArray()){
            var rel=file.GetProperty("file").GetString()!;
            if(!rel.EndsWith(".mjs")&&!rel.EndsWith(".ps1")&&rel!="node/node.exe")continue;
            using var stream=File.OpenRead(Path.Combine(Files.Package,rel));
            if(!string.Equals(Convert.ToHexString(SHA256.HashData(stream)),file.GetProperty("sha256").GetString(),StringComparison.OrdinalIgnoreCase))
                throw new Exception("组件校验失败  "+rel);
        }
        var info=new ProcessStartInfo(Path.Combine(Files.Package,"node","node.exe")){
            WorkingDirectory=Files.Package, UseShellExecute=false, CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
            RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
        };
        info.ArgumentList.Add(Path.Combine(Files.Base,"Bridge","host.mjs"));
        info.ArgumentList.Add(folder);
        info.Environment["TEMP"]=info.Environment["TMP"]=folder;
        info.Environment.Remove("NODE_OPTIONS");
        info.Environment["BF4_BA_LOCAL"]=local?"1":"0";
        // A parent PowerShell 7 session may prepend modules that Windows PowerShell cannot load.
        info.Environment["PSModulePath"]=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\Modules")
            +";"+Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"WindowsPowerShell\Modules");
        using var p=Process.Start(info)??throw new Exception("无法启动服务组件。");
        var stdout=p.StandardOutput.ReadToEndAsync();
        var stderr=p.StandardError.ReadToEndAsync();
        p.WaitForExit();
        var log=stdout.Result+stderr.Result;
        if(log.Length>0)File.WriteAllText(Path.Combine(folder,"node.log"),log);
        if(p.ExitCode!=0)throw new Exception("管理服务执行失败，请查看本次诊断记录。");
    }
}
