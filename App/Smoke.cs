using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Windows.Graphics.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;

namespace BattleAssistant;
public sealed partial class MainWindow
{
    string CheckDir=>Path.GetFullPath(Path.Combine(Files.Base,"..","..",".checks"));
    Options SmokeOptions()=>new(){Install=Path.Combine(CheckDir,"Server"),Name="BF4 本地服务器",Player="TestPlayer",Theme=1};
    async Task Snapshot(string name){
        var image=new RenderTargetBitmap();
        await image.RenderAsync(Root,(int)Root.ActualWidth,(int)Root.ActualHeight);
        var bytes=await image.GetPixelsAsync();
        using var stream=File.Create(Path.Combine(CheckDir,name+".png"));
        var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,stream.AsRandomAccessStream());
        encoder.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Premultiplied,(uint)image.PixelWidth,(uint)image.PixelHeight,96,96,bytes.ToArray());
        await encoder.FlushAsync();
    }
    async Task SmokeRun(){
        Directory.CreateDirectory(CheckDir);
        var lines=new List<string>();
        void Check(bool value,string name){
            lines.Add((value?"OK ":"FAIL ")+name);
            File.WriteAllLines(Path.Combine(CheckDir,"ui-test.txt"),lines);
            if(!value)throw new Exception(name);
        }
        async Task Expect(string expression,string name){
            for(int attempt=0;attempt<80;attempt++){
                if(await web!.ExecuteScriptAsync("Boolean("+expression+")")=="true"){Check(true,name);return;}
                await Task.Delay(100);
            }
            string error=await web!.ExecuteScriptAsync("document.querySelector('#global-error')?.textContent+' '+document.querySelector('#toast')?.textContent");
            Check(false,name+" "+error);
        }
        async Task Preview(string key){
            using var image=File.Create(Path.Combine(CheckDir,key+".png"));
            await web!.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,image.AsRandomAccessStream());
        }
        void CheckClientFields(string scenario){
            var id=Player.TransformToVisual(Client).TransformPoint(default);
            var ip=Remote.TransformToVisual(Client).TransformPoint(default);
            Check(Player.ActualWidth>0 && Remote.ActualWidth>0 &&
                id.X+Player.ActualWidth < ip.X && ip.X+Remote.ActualWidth <= Client.ActualWidth+1,
                "client fields separated "+scenario);
        }
        try{
            Root.Background=new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255,242,244,248));
            await Task.Delay(700);
            Check(Cards.Children.Count==4,"map cards");
            await Snapshot("home");
            NextMap(this,null!);Check(first==4,"next maps");
            PreviousMap(this,null!);Check(first==0,"previous maps");
            foreach(string key in new[]{"client","room","setup","tools","home"}){
                Go(key);await Task.Delay(320);Check(page==key,key);if(key!="home")await Snapshot(key);
                if(key=="client"){
                    CheckClientFields("default");
                    Client.MaxWidth=680;
                    Remote.Text="192.168.1.9";
                    await Task.Delay(150);
                    CheckClientFields("narrow");
                    Remote.Text="";
                    Client.ClearValue(FrameworkElement.MaxWidthProperty);
                }
                if(key=="room"){
                    var code=new RoomCode(System.Net.IPAddress.Parse("192.168.1.9"),25205,44,49);
                    var pw=RoomCode.Password();
                    JoinCode.Text=code.Encode()+" "+pw;
                    await Task.Delay(200);
                    Check(JoinCode.Text==code.Encode()&&JoinSecret.Password==pw,"paste room invitation");
                    JoinCode.Text=JoinSecret.Password="";
                }
            }
            ThemeChoice.SelectedIndex=2;
            Root.Background=new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255,31,33,38));
            await Task.Delay(450);await Snapshot("dark");
            Go("client");await Task.Delay(320);
            CheckClientFields("dark");
            await Snapshot("client-dark");
            if(installation!=null){
                Check(connected && live!=null,"installation identity and state "+connectionError);
                if(live!.Online)Check(live.Maps?.Count==13 && live.MapRevision!=null,"live map revision");
                Go("overview");
                for(int delay=0;delay<120&&!webReady;delay++)await Task.Delay(150);
                Check(webReady,"WebView2 connection "+Notice.Message);
                await Expect("document.querySelector('#ba-count #field-initialBots')","bot editor ready");
                await web!.ExecuteScriptAsync("window.protocolTest='waiting';fetch('/bf4-ba/check-protocol',{method:'POST'}).then(r=>r.text()).then(t=>window.protocolTest=t).catch(()=>window.protocolTest='failed')");
                for(int delay=0;delay<100&&await web.ExecuteScriptAsync("window.protocolTest")=="\"waiting\"";delay++)await Task.Delay(100);
                Check(await web.ExecuteScriptAsync("window.protocolTest")=="\"OK\"","embedded protocol check");
                foreach(var key in pages.Keys.Where(IsManagement)){
                    Go(key);await Task.Delay(500);
                    var selected=await web!.ExecuteScriptAsync("document.querySelector('.nav.active')?.dataset.page");
                    Check(selected==JsonSerializer.Serialize(key),"navigation "+key);
                    Check(await web.ExecuteScriptAsync("getComputedStyle(document.querySelector('.sidebar')).display")==@"""none""","embedded layout "+key);
                    Check(await web.ExecuteScriptAsync("document.documentElement.scrollWidth <= window.innerWidth+2")=="true","no horizontal overflow "+key);
                    if(key is "overview" or "maps" or "sound" or "players" or "loadout" or "materials" or "settings")await Preview(key);
                }
                Go("maps");await Task.Delay(300);
                await web!.ExecuteScriptAsync("document.querySelector('#edit-rotation').click()");
                await Task.Delay(400);
                Check(page=="maps" && (await web.ExecuteScriptAsync("document.querySelectorAll('#page-maps #rotation-editor .rotation-row').length"))=="13","edit rotation in maps");
                await Expect("!document.querySelector('#page-settings [data-field^=bot], #page-settings #field-initialBots, #page-settings #settings-rotation, #page-players #fill-card')","no duplicate controls");
                await Expect("document.querySelector('#ba-behavior').querySelectorAll('[data-field]').length===6 && document.querySelector('#page-loadout #loadout-vehicles') && document.querySelector('#page-loadout #fill-card')","bot controls together");
                Go("players");await Task.Delay(300);
                await web.ExecuteScriptAsync("document.querySelector('#manage-bots').click()");
                await Task.Delay(500);
                Check(page=="loadout","player shortcut");
                await Expect("document.querySelector('#weapon-groups input[data-id]')","weapon controls");
                foreach(var mode in new[]{"fixed","auto","teams"}){
                    await web.ExecuteScriptAsync($"document.querySelector('#ba-modes [value={mode}]').click()");
                    await Task.Delay(100);
                    var fields=mode switch{"fixed"=>"#ba-fill","teams"=>"#fill-team-fields",_=>"#fill-auto-fields"};
                    await Expect($"document.querySelector('{fields}').getClientRects().length{(mode=="fixed"?"===0":">0")}","mode "+mode);
                    await Preview("bots-"+mode);
                }
                await web.ExecuteScriptAsync("document.querySelector('#ba-clear').click()");
                await Expect("document.querySelector('#field-initialBots').value==='0' && !document.querySelector('#bots-save').disabled","bot draft");
                Go("settings");await Task.Delay(300);
                Go("loadout");await Task.Delay(450);
                await Expect("document.querySelector('#field-initialBots').value==='0' && document.querySelector('#ba-modes [value=teams]').checked","draft preserved on navigation");
                ThemeChoice.SelectedIndex=1;
                await Task.Delay(350);await Preview("bots-light");
                if(!live.Online && !live.BlazeReachable && live.GameProcess!="running" &&
                    installation.ServerName=="BF4 BA Test" && installation.AdvertiseAddress=="127.0.0.1"){
                    using var test=new StreamReader(typeof(MainWindow).Assembly.GetManifestResourceStream("Tests.Editors.js")!);
                    await web.ExecuteScriptAsync(await test.ReadToEndAsync());
                    for(int i=0;i<220 && await web.ExecuteScriptAsync("window.editorTest")=="\"running\"";i++)
                        await Task.Delay(100);
                    string result=await web.ExecuteScriptAsync("window.editorTest");
                    Check(result=="\"passed\"","isolated editor saves "+result);
                }
                Go("materials");await Task.Delay(300);
                await web!.ExecuteScriptAsync("document.querySelector('.client-card .material-section > button')?.click()");
                await Task.Delay(300);Check(page=="client","native launch link");
            }
            Check(true,"complete");
        }catch(Exception e){File.AppendAllText(Path.Combine(CheckDir,"ui-test.txt"),"\n"+e);}
        finally{Close();}
    }
}
