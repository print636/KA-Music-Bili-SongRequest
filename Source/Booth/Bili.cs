using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
namespace KADesk;

internal sealed partial class Bili:IDisposable {
    public string Id="",Real="",Status="未连接",Info="填好房间号，点「连接弹幕」";
    public int Received,Reconnects;
    public bool Fresh {get;private set;}
    string alias="";
    public void SetAlias(string word){
        alias=Options.ValidAlias(word)?word:"";
        if(Online&&view?.CoreWebView2 is { } core)_=InjectAlias(core);
    }
    async Task InjectAlias(CoreWebView2 core){
        try{await core.ExecuteScriptAsync("window.__kaAlias="+JsonSerializer.Serialize(alias));}catch{}
    }
    public string LastText="",TestPhrase="",TestResult="";
    public bool AutoReconnect=true;
    public Func<string,bool>? BindRoom;
    public int TestSeconds=>(int)Math.Max(0,Math.Ceiling((testUntil-Environment.TickCount64)/1000d));
    public bool Testing=>TestPhrase!=""&&TestSeconds>0;
    public int RetrySeconds=>(int)Math.Max(0,Math.Ceiling((retryDue-Environment.TickCount64)/1000d));
    public string Pulse=>lastBeat==0?"":DateTime.Now.AddMilliseconds(lastBeat-Environment.TickCount64).ToString("HH:mm:ss");
    long lastBeat,retryDue,testUntil;
    int errors;
    bool probing;
    readonly HashSet<string> known=new();
    readonly Queue<string> order=new();
    public string BeginTest(){
        if(!Online)return "等直播页打开后再测";
        ArmReplies(false,"弹幕测试期间已关闭回复");
        pageEcho=0;TestPhrase="点歌测试 "+Random.Shared.Next(100000,1000000);
        testUntil=Environment.TickCount64+60000;TestResult="请把上面的测试词发到直播间";
        Changed?.Invoke();return "";
    }
    public void StopTest(string reason){
        if(TestPhrase=="")return;
        pageEcho=0;TestPhrase="";testUntil=0;TestResult=reason;Changed?.Invoke();
    }
    public static int Backoff(int n)=>Math.Min(45,3<<Math.Clamp(n,0,4));
    public bool Online=>Status=="监听中";
    public Action<string,string,string>? OnSong;
    public Action? Changed;
    private WebView2? view;
    private Window? win;
    private int version;
    private bool closing;
    private readonly DispatcherTimer watch=new(){Interval=TimeSpan.FromSeconds(5)};
    private long start;
    static readonly HttpClient client=new(){Timeout=TimeSpan.FromSeconds(5)};
    void Set(string state,string hint){Status=state;Info=hint;Changed?.Invoke();}
    public Bili(){watch.Interval=TimeSpan.FromSeconds(2);watch.Tick+=async (_,_)=>await Health();}
    void Failure(string detail){
        if(Id.Length==0)return;
        ArmReplies(false,"页面连接中断");StopTest("连接中断，重新连接后再测");
        if(retryDue>0)return;
        if(AutoReconnect && win?.IsVisible!=true){
            retryDue=Environment.TickCount64+Backoff(errors++)*1000;
            Set("等待重连",detail);
        }else Set("请重连",detail);
    }
    long nextLiveCheck;
    async Task PollLive(int v,int signal){
        try{
            using var req=new HttpRequestMessage(HttpMethod.Get,"https://api.live.bilibili.com/room/v1/Room/room_init?id="+Real);
            req.Headers.Referrer=new Uri("https://live.bilibili.com/"+Real);
            using var rsp=await client.SendAsync(req);
            if(!rsp.IsSuccessStatusCode)return;
            using var doc=JsonDocument.Parse(await rsp.Content.ReadAsStringAsync());
            if(v!=version||signal!=liveSignal||!Online)return;
            var d=doc.RootElement.GetProperty("data");
            if(d.GetProperty("room_id").ToString()!=Real)return;
            var info=d.GetProperty("live_status").ToString();
            if(info is "1" or "0" or "2"&&Live!=(info=="1"))ReportBroadcast(info=="1","房间复核");
            if(d.TryGetProperty("uid",out var uid)&&Options.Uid(uid.ToString()))Anchor=uid.ToString();
        }catch{ /* No inference from an unavailable status API. */ }
    }
    async Task Health(){
        if(Id.Length==0)return;
        CheckWire(Environment.TickCount64);
        if(Replies)_=SendDue();
        if(Online&&!Program.IsCheck&&Environment.TickCount64>=nextLiveCheck){
            nextLiveCheck=Environment.TickCount64+90000;
            _=PollLive(version,liveSignal);
        }
        if(TestPhrase!=""&&!Testing)StopTest("60 秒内没收到测试词。请核对房间号，打开「直播页」检查登录状态和聊天栏");
        long now=Environment.TickCount64;
        if(retryDue>0){
            if(!AutoReconnect||win?.IsVisible==true){retryDue=0;Set("请重连","请打开「直播页」检查网络和登录状态，再点「手动重连」");return;}
            if(now>=retryDue)await Retry();
            return;
        }
        if((Status is "连接中" or "加载页面")&&now-start>32000){Failure("长时间没有找到聊天栏");return;}
        if(!Online||probing||lastBeat==0||now-lastBeat<45000||view?.CoreWebView2==null)return;
        int v=version;probing=true;
        try{
            // No chat can be normal. Ask the document, not a chat inactivity timer.
            var ok=await view.CoreWebView2.ExecuteScriptAsync("window.__kaCheckRoom?.()===true").WaitAsync(TimeSpan.FromSeconds(5));
            if(v==version&&Online){if(ok=="true")lastBeat=Environment.TickCount64;else Failure("聊天栏未响应");}
        }catch{if(v==version)Failure("直播页无响应");}
        finally{probing=false;}
    }
    public async Task Retry(){if(Id!=""){Reconnects++;await Open(Id,true);}}
    public Task Connect(string id)=>Open(id,false);
    async Task Open(string id,bool retry){
        if(Options.RoomNumber(id)!=id)throw new InvalidDataException();
        string picked=Real;
        ClosePage();Fresh=false;
        if(!retry){Anchor="";Received=0;LastText="";TestResult="";Reconnects=errors=0;}else TestResult="正在重连，连上后请重新测试";
        int v=version;Id=id;Real=retry&&picked!=""?picked:id;start=Environment.TickCount64;watch.Start();
        Set("连接中","正在打开 B 站直播间");
        try{
            try{
                using var req=new HttpRequestMessage(HttpMethod.Get,"https://api.live.bilibili.com/room/v1/Room/room_init?id="+id);
                req.Headers.Referrer=new Uri("https://live.bilibili.com/"+id);
                using var rsp=await client.SendAsync(req);
                using var reply=JsonDocument.Parse(await rsp.Content.ReadAsStringAsync());
                if(v!=version)return;
                if(reply.RootElement.TryGetProperty("data",out var data) && data.ValueKind==JsonValueKind.Object &&
                   data.TryGetProperty("room_id",out var room) && Options.RoomNumber(room.ToString()) is string full)
                {
                    Real=full;
                    if(data.TryGetProperty("uid",out var anchor)&&Options.Uid(anchor.ToString()))Anchor=anchor.ToString();
                    if(data.TryGetProperty("live_status",out var ls)&&int.TryParse(ls.ToString(),out var status)&&status is 0 or 1 or 2)Live=status==1;
                }
            }catch{ /* A room URL can still be usable if the public room-info request is unavailable. */ }
            if(v!=version)return;
            if(BindRoom!=null&&!BindRoom(Real)){watch.Stop();Set("请检查","请先确认原直播间的队列已保存");return;}
            var w=new Window{Title="B 站直播间 "+id+"  ·  直播页，已静音",Width=1210,Height=805,MinWidth=840,MinHeight=580,
                ShowActivated=false,ShowInTaskbar=false,Opacity=0,WindowStartupLocation=WindowStartupLocation.CenterScreen};
            win=w;
            w.Closing+=(_,e)=>{if(!closing){e.Cancel=true;w.Hide();}};
            var b=new WebView2();view=b;w.Content=b;w.Show();
            var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Program.Home,"BiliWeb"));
            if(v!=version)return;
            await b.EnsureCoreWebView2Async(env);
            if(v!=version)return;
            w.Hide();w.Opacity=1;w.ShowInTaskbar=true;w.ShowActivated=true;
            var web=b.CoreWebView2;
            web.IsMuted=true;web.Settings.IsStatusBarEnabled=false;
            web.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
            web.NewWindowRequested+=(_,e)=>e.Handled=true;
            web.DownloadStarting+=(_,e)=>e.Cancel=true;
            web.ProcessFailed+=(_,_)=>{if(v==version)Failure("直播页意外关闭");};
            web.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
            web.WebResourceRequested+=(_,e)=>{
                if(e.ResourceContext==CoreWebView2WebResourceContext.Media ||
                   Regex.IsMatch(e.Request.Uri,@"\.(?:m3u8|flv|m4s|mp4|ts)(?:[?#]|$)",RegexOptions.IgnoreCase)||
                   (Uri.TryCreate(e.Request.Uri,UriKind.Absolute,out var u)&&u.Host.Contains("bilivideo.",StringComparison.OrdinalIgnoreCase)))
                   e.Response=env.CreateWebResourceResponse(null,204,"No Content","");
            };
            web.NavigationStarting+=(_,e)=>{
                if(!Uri.TryCreate(e.Uri,UriKind.Absolute,out var u)||u.Scheme!="https"||
                   !(u.Host=="live.bilibili.com"||u.Host=="passport.bilibili.com"||u.Host=="www.bilibili.com")){e.Cancel=true;return;}
                if(v==version){roomSockets.Clear();lastWire=witnessed=pageEcho=0;SignalWarning="";wire=false;ArmReplies(false,"直播页已切换，请重新开启自动回复");Fresh=false;StopTest("页面已切换，请重新测试");start=Environment.TickCount64;Set("加载页面","正在加载聊天栏");}
            };
            web.WebMessageReceived+=(_,e)=>{
                if(v!=version||!RoomPage(e.Source))return;
                try{Accept(e.WebMessageAsJson);}catch{}
            };
            web.NavigationCompleted+=async (_,e)=>{
                if(v!=version)return;
                if(!e.IsSuccess){Failure("房间加载失败："+e.WebErrorStatus);return;}
                if(!RoomPage(web.Source)){Set("请检查","当前页不是指定房间，请登录后重新连接");return;}
                try{await InjectAlias(web);if(v==version)await web.ExecuteScriptAsync(Program.Asset("watch.js"));}
                catch{if(v==version)Failure("未能读取聊天栏");}
            };
            await Listen(web,v);if(v!=version)return;
            web.Navigate("https://live.bilibili.com/"+Real);
        }catch(Exception ex){if(v==version)Failure("请检查网络和 WebView2："+ex.GetType().Name);}
    }
    bool RoomPage(string source){
        if(!Uri.TryCreate(source,UriKind.Absolute,out var u)||u.Host!="live.bilibili.com"||u.Scheme!="https")return false;
        var n=Options.RoomNumber(u.GetLeftPart(UriPartial.Path));
        return n!=null&&(n==Real||n==Id);
    }
    internal void Accept(string json,bool fromWire=false){
        if(json.Length>3000)return;
        using var d=JsonDocument.Parse(json);
        var x=d.RootElement;
        if(!x.TryGetProperty("kaWatch",out var k))return;
        string Read(string key)=>x.TryGetProperty(key,out var y)?y.ToString():"";
        switch(k.GetString()){
            case "ready":
                retryDue=0;Fresh=false;lastBeat=Environment.TickCount64;start=lastBeat;
                Set("监听中","已连接，等待弹幕");nextLiveCheck=start+90000;ReportBroadcast(Live,"房间就绪");break;
            case "pulse":
                if(Online){lastBeat=Environment.TickCount64;if(lastBeat-start>=30000)errors=0;}break;
            case "offline":Failure("网络已断开");break;
            case "network":
                if(AutoReconnect&&retryDue>0&&win?.IsVisible!=true)retryDue=Environment.TickCount64+1000;
                break;
            case "gone":Failure("找不到聊天栏");break;
            case "count":
                if(AdvancedMode){if(Online)Witness(false);break;}
                if(Online&&x.TryGetProperty("n",out var n)&&n.TryGetInt32(out var num)&&num>0){
                    Fresh=true;Received+=Math.Clamp(num,0,5000);LastText=DateTime.Now.ToString("HH:mm:ss");lastBeat=Environment.TickCount64;
                    Changed?.Invoke();
                }
                break;
            case "song":{
                if(!Online)return;
                if(!fromWire&&AdvancedMode){
                    Witness(Testing&&Read("text").Trim()==TestPhrase);
                    return;
                }
                var mid=Read("id");
                if(mid.Length>0){
                    var key=Real+":"+mid;
                    if(!known.Add(key))return;
                    order.Enqueue(key);if(order.Count>3000)known.Remove(order.Dequeue());
                }
                var msg=Line.Clean(Read("text"),600);if(msg.StartsWith("【回】",StringComparison.Ordinal))return;
                if(TestPhrase!=""){
                    if(!Testing)StopTest("测试超时，没收到相同的测试词");
                    else if(Read("text").Trim()==TestPhrase)StopTest("通过 · "+DateTime.Now.ToString("HH:mm:ss")+" 已收到房间 "+Real+" 的测试词，没有加歌");
                    return;
                }
                if(msg.TrimStart('#','＃','!','！').StartsWith("点歌测试",StringComparison.Ordinal))return;
                OnSong?.Invoke(Line.Clean(Read("uid"),22),Line.Clean(Read("name"),32),msg);break;
            }
        }
    }
    internal Task<string> Counts()=>view?.CoreWebView2?.ExecuteScriptAsync("""
        JSON.stringify({container:document.querySelectorAll('.chat-items').length,rows:document.querySelectorAll('.danmaku-item').length,
        text:document.querySelectorAll('[data-danmaku]').length,chat:document.querySelectorAll('.chat-item').length,
        pageHidden:document.hidden,loginPrompt:document.body.innerText.includes('登录后')})
    """)??Task.FromResult("no page");
    public bool Show(){
        if(win==null||win.Opacity==0)return false;
        win.Show();win.WindowState=WindowState.Normal;win.Activate();return true;
    }
    void ClosePage(){
        version++;ResetWire();ArmReplies(false);watch.Stop();retryDue=lastBeat=0;StopTest("测试已中止");
        closing=true;
        try{view?.Dispose();}catch{}finally{view=null;}
        try{win?.Close();}catch{}finally{win=null;closing=false;}
    }
    public void Disconnect(){
        ClosePage();Fresh=false;Reconnects=errors=0;LastText="";TestResult="";
        Id=Real="";Received=0;Set("未连接","填好房间号，点「连接弹幕」");
    }
    public void Dispose(){Changed=null;BindRoom=null;OnSong=null;OnPresent=null;OnLabel=null;OnBroadcast=null;Disconnect();}
}
