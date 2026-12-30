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
        try{
            Root.Background=new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255,242,244,248));
            await Task.Delay(700);
            Check(Cards.Children.Count==4,"map cards");
            await Snapshot("home");
            NextMap(this,null!);Check(first==4,"next maps");
            PreviousMap(this,null!);Check(first==0,"previous maps");
            foreach(string key in new[]{"client","room","setup","tools","home"}){
                Go(key);await Task.Delay(320);Check(page==key,key);if(key!="home")await Snapshot(key);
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
            if(installation!=null){
                Check(connected && live!=null,"installation identity and state "+connectionError);
                if(live!.Online)Check(live.Maps?.Count==13 && live.MapRevision!=null,"live map revision");
                Go("overview");
                for(int delay=0;delay<120&&!webReady;delay++)await Task.Delay(150);
                Check(webReady,"WebView2 connection "+Notice.Message);
                await web!.ExecuteScriptAsync("window.protocolTest='waiting';fetch('/bf4-ba/check-protocol',{method:'POST'}).then(r=>r.text()).then(t=>window.protocolTest=t).catch(()=>window.protocolTest='failed')");
                for(int delay=0;delay<100&&await web.ExecuteScriptAsync("window.protocolTest")=="\"waiting\"";delay++)await Task.Delay(100);
                Check(await web.ExecuteScriptAsync("window.protocolTest")=="\"OK\"","embedded protocol check");
                foreach(var key in pages.Keys.Where(IsManagement)){
                    Go(key);await Task.Delay(500);
                    var selected=await web!.ExecuteScriptAsync("document.querySelector('.nav.active')?.dataset.page");
                    Check(selected==JsonSerializer.Serialize(key),"navigation "+key);
                    Check(await web.ExecuteScriptAsync("getComputedStyle(document.querySelector('.sidebar')).display")==@"""none""","embedded layout "+key);
                    Check(await web.ExecuteScriptAsync("document.documentElement.scrollWidth <= window.innerWidth+2")=="true","no horizontal overflow "+key);
                    if(key is "overview" or "maps" or "sound" or "players"){
                        using var image=File.Create(Path.Combine(CheckDir,key+".png"));
                        await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,image.AsRandomAccessStream());
                    }
                }
                Go("maps");await Task.Delay(300);
                await web!.ExecuteScriptAsync("document.querySelector('#page-maps .header-actions .primary')?.click()");
                await Task.Delay(400);
                Check(page=="settings" && (await web.ExecuteScriptAsync("document.querySelectorAll('#rotation-editor .rotation-row').length"))=="13","edit rotation");
                await web!.ExecuteScriptAsync("document.querySelector('.client-card .material-section > button')?.click()");
                await Task.Delay(300);Check(page=="client","native launch link");
            }
            Check(true,"complete");
        }catch(Exception e){File.AppendAllText(Path.Combine(CheckDir,"ui-test.txt"),"\n"+e);}
        finally{Close();}
    }
}
