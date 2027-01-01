using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using System.Text;
using System.Text.Json;

namespace BattleAssistant;
public sealed partial class MainWindow
{
    WebView2? web;
    string? origin;
    bool webReady,creating;
    static bool IsManagement(string key)=>key is "overview" or "players" or "profiles" or "maps" or "settings" or "loadout" or "sound" or "materials" or "aim" or "activity";

    // Build the embedded view in memory. The verified 0.8.6 files on disk and
    // the standalone panel stay untouched. Fail visibly on a different layout.
    static Dictionary<string,string> PanelResources(string root){
        string Panel(string file)=>File.ReadAllText(Path.Combine(Files.Package,"panel","dist",file));
        string Bridge(string file)=>File.ReadAllText(Path.Combine(Files.Base,"Bridge",file));
        string Extend(string file,string marker,string code){
            string source=Panel(file);
            int pos=source.IndexOf(marker,StringComparison.Ordinal);
            if(pos<0||pos!=source.LastIndexOf(marker,StringComparison.Ordinal))
                throw new InvalidDataException($"无法识别 {file}，请检查 0.8.6 面板文件。");
            return source.Insert(pos,code);
        }
        return new(){
            [root+"style.css"]=Panel("style.css")+"\n"+Bridge("fluent.css"),
            [root+"app.js"]=Extend("app.js","try{token=(await api(",Bridge("management.js")+"\n"),
            // Let the shared Save bar read the existing editors' draft and
            // acknowledge only successful writes, without duplicating controls.
            [root+"loadout.js"]=Extend("loadout.js","show:async()=>", "draft:()=>data?.policy,accept:()=>{dirty=false;},reload:load,"),
            [root+"bot-damage.js"]=Extend("bot-damage.js","show:async()=>", "draft:()=>data,accept:next=>{dirty=false;setState(next);},reload:load,")
        };
    }
    void ShowGate(){
        WebContainer.Visibility=Visibility.Collapsed;Gate.Visibility=Visibility.Visible;
        var name=pages[page].Content;
        GateTitle.Text=$"{name}";
        GateDetail.Text=installation==null?"首次使用需要复制 Server 文件并启动管理服务。此操作不会启动游戏服。":
            "连接管理服务即可读取这套安装的配置。"+
            (connectionError==""?"":"\n"+connectionError);
        ConnectButton.Content=installation==null?"部署并打开管理页":"启动管理服务";
        ConnectButton.IsEnabled=!busy;
    }
    void ResetWeb(){
        webReady=false;origin=null;web?.Close();web=null;
        WebContainer.Children.Clear();WebContainer.Visibility=Visibility.Collapsed;
    }
    bool Allowed(string uri)=>origin!=null && Uri.TryCreate(uri,UriKind.Absolute,out var u)
        && u.GetLeftPart(UriPartial.Authority)+"/"==origin && u.AbsolutePath is "/" or "/index.html";
    string ThemeScript(){
        var theme=opt.Theme switch{1=>"light",2=>"dark",_=>"system"};
        return "(()=>{const t=document.getElementById('theme-choice');if(t){t.value='"+theme+"';t.dispatchEvent(new Event('change'));}})()";
    }
    async void SyncTheme(){
        if(webReady&&web!=null)try{await web.ExecuteScriptAsync(ThemeScript());}catch(Exception e){App.Log(e);}
    }
    async Task SelectEmbeddedPage(){
        if(!webReady||web==null||!IsManagement(page)||!connected)return;
        string js="document.querySelector('.nav[data-page=\""+page+"\"]')?.click()";
        await web.ExecuteScriptAsync(js);
        if(IsManagement(page)&&connected){
            WebContainer.Visibility=Visibility.Visible;Gate.Visibility=Visibility.Collapsed;
        }
    }
    async Task ShowManagement(){
        if(!IsManagement(page))return;
        if(!connected||installation==null){ShowGate();return;}
        try{
            if(webReady){await SelectEmbeddedPage();return;}
            if(creating||web!=null)return;
            creating=true;
            var target=installation;
            await api.Session(target);
            if(!connected||target.InstallationId!=installation?.InstallationId||closing)return;
            origin=target.Url;
            var w=new WebView2 { DefaultBackgroundColor=Root.ActualTheme==ElementTheme.Light?Windows.UI.Color.FromArgb(255,245,245,245):Windows.UI.Color.FromArgb(255,39,39,39) };
            web=w;WebContainer.Children.Add(w);
            if(IsManagement(page))WebContainer.Visibility=Visibility.Visible;
            await w.EnsureCoreWebView2Async();
            if(w!=web)return;
            var core=w.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled=false;
            core.Settings.IsStatusBarEnabled=false;
            core.Settings.AreDevToolsEnabled=false;
            core.Settings.IsZoomControlEnabled=false;
            core.Settings.AreBrowserAcceleratorKeysEnabled=false;
            core.NavigationStarting+=(_,args)=>{if(!Allowed(args.Uri))args.Cancel=true;};
            core.NewWindowRequested+=(_,args)=>{
                args.Handled=true;
                if(args.Uri=="http://127.0.0.1/bf4/")Open(args.Uri);
            };
            core.WebMessageReceived+=(_,args)=>{
                if(w!=web||!Allowed(args.Source))return;
                string message;
                try{message=args.TryGetWebMessageAsString();}catch{return;}
                if(message=="client")Go("client");
                else if(message=="battlelog")Open("http://127.0.0.1/bf4/");
                else if(message.StartsWith("page:")&&IsManagement(page)&&IsManagement(message[5..])&&message[5..]!=page)Go(message[5..]);
            };
            var resources=PanelResources(origin);
            var protocol=origin+"bf4-ba/check-protocol";
            foreach(var uri in resources.Keys)
                core.AddWebResourceRequestedFilter(uri,CoreWebView2WebResourceContext.All);
            core.AddWebResourceRequestedFilter(protocol,CoreWebView2WebResourceContext.All);
            core.WebResourceRequested+=async (_,args)=>{
                if(resources.TryGetValue(args.Request.Uri,out var content)){
                    var mime=args.Request.Uri.EndsWith(".css")?"text/css":"text/javascript";
                    args.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(content)).AsRandomAccessStream(),200,"OK",$"Content-Type: {mime}; charset=utf-8\r\nCache-Control: no-store");
                    return;
                }
                if(args.Request.Uri!=protocol)return;
                var pending=args.GetDeferral();
                try{
                    bool ok=w==web && Allowed(core.Source) && args.Request.Method=="POST"
                        && target.InstallationId==installation?.InstallationId && await Execute("Protocol");
                    if(w==web)args.Response=core.Environment.CreateWebResourceResponse(
                        new MemoryStream(Encoding.UTF8.GetBytes(ok?"OK":"Blocked")).AsRandomAccessStream(),
                        ok?200:409,ok?"OK":"Conflict","Content-Type: text/plain\r\nCache-Control: no-store");
                }catch(Exception ex){App.Log(ex);}
                finally{pending.Complete();}
            };
            await core.AddScriptToExecuteOnDocumentCreatedAsync(File.ReadAllText(Path.Combine(Files.Base,"Bridge","embed.js")));
            core.NavigationCompleted+=async(_,args)=>{
                if(w!=web)return;
                try{
                    if(!args.IsSuccess||!Allowed(core.Source))throw new Exception("管理页未能加载，请重连管理服务。");
                    webReady=true;
                    await w.ExecuteScriptAsync(ThemeScript());
                    await SelectEmbeddedPage();
                }catch(Exception ex){Notify(ex.Message,InfoBarSeverity.Error);ResetWeb();}
            };
            if(origin!=null&&w==web)core.Navigate(origin);
        }catch(Exception e){App.Log(e);Notify("无法打开管理页",InfoBarSeverity.Error,e.Message);ResetWeb();if(IsManagement(page))ShowGate();}
        finally{creating=false;}
    }
}
