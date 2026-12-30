using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
namespace KADesk;

internal static class Program {
    public static bool IsCheck {get;private set;}
    public static string Home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"KADeskSong");
    public static string Asset(string name){
        using var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Booth."+name)??throw new FileNotFoundException(name);
        using var r=new StreamReader(s,Encoding.UTF8);return r.ReadToEnd();
    }
    static string WithCard(string file)=>Asset(file).Replace("<!-- MUSIC_CARD -->",
        Asset("card.html").Replace("/* STYLE_DEFAULTS */",JsonSerializer.Serialize(new WidgetStyle(),Json)));
    public static readonly string Version=typeof(Program).Assembly.GetName().Version!.ToString(3);
    public static string OverlayHtml()=>WithCard("overlay.html").Replace("/* BUILD */",Version);
    public static string Html()=>WithCard("panel.html")
        .Replace("/* PANELCSS */",Asset("panel.css")+"\n"+Asset("editor.css"))
        .Replace("/* PANELJS */",Asset("panel.js").Replace("/* WIDGET_EDITOR */",Asset("editor.js").Replace("/* FEEDBACK_MS */",Line.FeedbackMs.ToString())));
    public static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    [STAThread]
    public static int Main(string[] args){
        if(args is ["--offline-check"]) { IsCheck=true; Home=Path.Combine(Path.GetTempPath(),"KADesk-Checks",Guid.NewGuid().ToString("N")); Directory.CreateDirectory(Home); return Checks.Offline(); }
        bool test=args.Length>=1&&args[0]=="--check";
        IsCheck=test;
        if(test)Home=Path.Combine(Path.GetTempPath(),"KADesk-Checks",Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Home);
        using var guard=new Mutex(true,test?Guid.NewGuid().ToString():"Local\\KA-Diange-Desk",out bool created);
        if(!created){MessageBox.Show("点歌姬已经启动，请从任务栏打开。","KA 点歌姬");return 0;}
        var app=new Application(){ShutdownMode=ShutdownMode.OnMainWindowClose};
        if(test)return Checks.Start(app,args);
        try{
            var w=new Desk();app.MainWindow=w;
            return app.Run(w);
        }catch(Exception ex){
            MessageBox.Show("点歌姬启动失败，请确认已安装 WebView2 和 .NET 10 桌面运行时。\n"+ex.Message,"KA 点歌姬");return 1;
        }
    }
}
// Read-only overlay. There is no HTTP endpoint for player commands or management.
internal sealed class Output:IDisposable {
    // Keep the isolated diagnostic away from an operator's active overlay.
    static readonly string Host=Program.IsCheck?"127.0.0.1:"+Random.Shared.Next(19000,26000):"127.0.0.1:17862";
    public static readonly string Url="http://"+Host+"/";
    public static readonly string WidgetUrl=Url+"?v="+Program.Version;
    readonly HttpListener listener=new();

    // Page receipts are local and transient. No identity, player input or saved history.
    sealed record Receipt(int Width,int Height,long At);
    sealed class Layout {
        public readonly string Id=Guid.NewGuid().ToString("N");
        public readonly TaskCompletionSource Changed=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public volatile Receipt? Last;
    }
    sealed record Frame(string Json,Layout Style);
    volatile Frame current=new("{}",new());
    public object? Applied {
        get {
            var seen=current.Style.Last;
            return seen!=null&&Environment.TickCount64-seen.At<5000?new{seen.Width,seen.Height}:null;
        }
    }
    public void Publish(string json,bool restyle=false,bool feedbackChanged=false){
        var before=current;
        // Wake the browser on notice changes without losing the last viewport receipt.
        var style=restyle?new Layout():feedbackChanged?new Layout{Last=before.Style.Last}:before.Style;
        current=new(json,style);
        if(style!=before.Style)before.Style.Changed.TrySetResult();
    }
    public bool Start(){
        try{listener.Prefixes.Add(Url);listener.Start();_=Task.Run(Serve);return true;}
        catch{return false;}
    }
    async Task Serve(){
        byte[] template=Encoding.UTF8.GetBytes(Program.OverlayHtml());
        while(listener.IsListening){
            HttpListenerContext context;
            try{context=await listener.GetContextAsync();}catch{return;}
            _=Send(context,template);
        }
    }
    async Task Send(HttpListenerContext c,byte[] page){
        try{
            using var res=c.Response;
            var path=c.Request.Url?.AbsolutePath;
            if(c.Request.HttpMethod!="GET"||c.Request.UserHostName!=Host||path is not ("/" or "/state" or "/lyrics")){
                res.StatusCode=404;return;
            }
            var frame=current;
            if(path=="/state"){
                var query=c.Request.QueryString;
                if(query["watch"]==frame.Style.Id){
                    // Only a page that already drew this layout reports its viewport.
                    // The editor's "saved preview" deliberately omits the dimensions.
                    if(int.TryParse(query["w"],out int width)&&width is >0 and <=32768&&
                       int.TryParse(query["h"],out int height)&&height is >0 and <=32768)
                        frame.Style.Last=new(width,height,Environment.TickCount64);
                    // Wake a waiting source when the style, room or feedback changes.
                    await Task.WhenAny(frame.Style.Changed.Task,Task.Delay(1050));
                    frame=current;
                }
                res.Headers.Set("X-KA-Style",frame.Style.Id);
                res.Headers.Set("X-KA-Build",Program.Version);
            }
            var data=path=="/"?page:Encoding.UTF8.GetBytes(path=="/lyrics"?Program.Asset("lyrics.html"):frame.Json);
            res.ContentType=path!="/state"?"text/html; charset=utf-8":"application/json; charset=utf-8";
            res.Headers.Set("X-Content-Type-Options","nosniff");
            res.Headers.Set("Cache-Control","no-store, no-cache, must-revalidate");
            res.Headers.Set("Content-Security-Policy","default-src 'none'; connect-src 'self'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; frame-ancestors 'none'");
            res.ContentLength64=data.Length;
            using var timeout=new CancellationTokenSource(2000);
            await res.OutputStream.WriteAsync(data,timeout.Token);
        }catch{}
    }
    public void Dispose(){listener.Close();current.Style.Changed.TrySetResult();}
}

internal sealed partial class Desk:Window {
    readonly WebView2 view=new();
    readonly Bili room=new();
    readonly Shelf shelf=new(Program.Home);
    readonly Output output=new();
    readonly DispatcherTimer feedbackEnd=new();
    string publishedFeedback="";
    readonly DispatcherTimer tick=new(){Interval=TimeSpan.FromMilliseconds(1050)};
    Line q;
    Options defaults=new();
    string[] keys=[];
    bool panelReady,overlay,running,remoteActive;
    int removing;
    (string Scope,WidgetStyle Style,string Alias,bool Feedback)? published;
    volatile bool closed;
    CancellationTokenSource permit=new();
    string currentNotice="",diskError="";
    long noticeId,lastSkip=-60000,nextWrite;
    int saved=-1;
    static long Clock=>Environment.TickCount64;
    static string IntroFile=>Path.Combine(Program.Home,"skip-welcome");
    bool skipIntro=File.Exists(IntroFile);
    public Desk(){
        Width=1120;Height=798;MinWidth=710;MinHeight=580;
        Height=Math.Min(Height,SystemParameters.WorkArea.Height-38);
        Width=Math.Min(Width,SystemParameters.WorkArea.Width-32);
        Title="KA 点歌姬  ·  B 站直播点歌  "+Program.Version;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;Content=view;
        try{
            string legacy=Path.Combine(Program.Home,"settings.json");
            if(File.Exists(legacy))defaults=(JsonSerializer.Deserialize<Options>(File.ReadAllText(legacy),Program.Json)??new()).Valid();
        }catch{}
        var local=shelf.Load("local",defaults);
        defaults=local.Rules with {Staff="",RemoteSkip=false,Room=""};
        var key=shelf.Last();
        q=key=="local"?local:shelf.Load(key,defaults with{Room=key});
        keys=shelf.Keys();room.AutoReconnect=q.Rules.Reconnect;room.SetAlias(q.Rules.Alias);
        q.Log("连上直播间后，观众发「点歌 歌名」就能点歌");
        room.BindRoom=SwitchRoom;
        room.OnSong=Chat;
        room.OnPresent=p=>{
            if(closed||!room.Online||room.Testing||room.Real!=q.Scope)return;
            int before=q.Revision;q.Gift(p);if(q.Revision!=before)Push();
        };
        room.OnLabel=(name,id)=>{
            if(!closed&&room.Online&&!room.Testing&&room.Real==q.Scope&&q.Features.LearnGifts){q.LearnOnly(name,id);Push();}
        };
        room.OnBroadcast=BroadcastChanged;
        RecoverRun(q);
        BindExtra();
        room.Changed=Push;
        Loaded+=async (_,_)=>{
            try{
                await view.EnsureCoreWebView2Async(await CoreWebView2Environment.CreateAsync(null,Path.Combine(Program.Home,"PanelWeb")));
                var web=view.CoreWebView2;
                web.Settings.AreDefaultContextMenusEnabled=false;web.Settings.AreDevToolsEnabled=false;web.Settings.IsStatusBarEnabled=false;
                // NavigateToString reports a data: URI on some Edge builds, even though the
                // completed document origin is about:blank. Allow only our initial navigation.
                bool initial=true;
                web.NavigationStarting+=(_,e)=>{
                    if(!initial || !(e.Uri=="about:blank"||e.Uri.StartsWith("data:text/html",StringComparison.OrdinalIgnoreCase))) e.Cancel=true;
                    else initial=false;
                };
                web.NewWindowRequested+=(_,e)=>e.Handled=true;
                web.WebMessageReceived+=async (_,e)=>{
                    if(e.Source!="about:blank"||closed)return;
                    try{await Cmd(e.WebMessageAsJson);}catch(Exception ex){Notice("操作失败："+Line.Clean(ex.Message,70));}
                };
                web.NavigationCompleted+=(_,e)=>{panelReady=e.IsSuccess;Push();};
                overlay=output.Start();
                view.NavigateToString(Program.Html());
                tick.Tick+=async (_,_)=>await Refresh(); tick.Start();
                await Refresh();
            }catch(Exception ex){MessageBox.Show(ex.Message,"WebView2 加载失败");Close();}
        };
        Closing+=(_,e)=>{
            q.EndFromSignal("退出点歌姬",true);
            if(!Persist(true)&&MessageBox.Show("队列没保存成功，仍要退出吗？","保存失败",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)e.Cancel=true;
        };
        feedbackEnd.Tick+=(_,_)=>Push();
        Closed+=(_,_)=>{closed=true;permit.Cancel();tick.Stop();feedbackEnd.Stop();room.Dispose();output.Dispose();view.Dispose();};
    }
    void Notice(string message){currentNotice=message;noticeId++;Push();}
    bool Persist(bool force=false){
        if(saved==q.Revision&&diskError=="")return true;
        if(!force && diskError!="" && Clock<nextWrite)return false;
        try{
            shelf.Save(q);saved=q.Revision;
            if(diskError!="")q.Log("队列已保存，可以点「继续排歌」");
            diskError="";return true;
        }catch(Exception ex){
            if(diskError==""){permit.Cancel();room.ArmReplies(false,"队列没能保存，已关闭自动回复");Auto(false);q.Log("保存失败："+ex.GetType().Name,"warn");}
            diskError="队列没能保存，已暂停排歌。5 秒后重试";
            nextWrite=Clock+5000;return false;
        }
    }
    bool SwitchRoom(string key){
        if(key==q.Scope)return true;
        if(removing!=0||q.Busy!=0||q.Sent!=null||q.Unsafe||remoteActive||!Persist(true)){
            Notice("暂时不能换房，请检查 KA 的下一首和队列保存状态");return false;
        }
        Auto(false);
        try{
            var incoming=shelf.Load(key,defaults with{Room=key=="local"?"":key});
            q.EndFromSignal("切换直播间",true);if(!Persist(true))return false;
            shelf.Select(key);
            q=incoming;offlineAt=0;RecoverRun(q);playlistFile="";BindExtra();keys=shelf.Keys().Append(key).Distinct().ToArray();saved=-1;
            room.AutoReconnect=q.Rules.Reconnect;room.SetAlias(q.Rules.Alias);
            q.Log("已打开"+(key=="local"?"本地":key)+"队列");
            Push();return true;
        }catch(Exception ex){Notice("切换失败："+Line.Clean(ex.Message,110));return false;}
    }
    void Auto(bool value){
        permit.Cancel();permit.Dispose();permit=new();q.Arm(value);
    }
    async void Chat(string uid,string name,string msg){
        if(closed||!room.Online||q.Scope!=room.Real||room.Testing)return;
        try{
            var action=StaffCommands.Run(q,uid,msg);
            switch(action){
                case StaffAction.Stop:startWhenConnected=false;Auto(false);break;
                case StaffAction.Skip:
                    if(Program.IsCheck||removing!=0||remoteActive||Clock-lastSkip<10000||!Persist())return;
                    remoteActive=true;lastSkip=Clock;
                    try{if(!await KaPlayer.Transport(true))q.Log("房管请求切歌，但 KA 没有响应","warn");}
                    finally{remoteActive=false;}
                    break;
                case StaffAction.Ignored:
                    int before=q.Responses;
                    int serial=q.Newest;
                    q.Chat(uid,name,msg,room.Real,Clock,room.CurrentProof);
                    if(before!=q.Responses&&Persist())room.EnqueueReply(q.Response);
                    Push();
                    if(q.NeedsSearch&&q.Newest!=serial)await Refresh();
                    return;
            }
            q.Log("授权房管 "+Line.Clean(name,24)+"："+msg);Push();
        }catch(Exception ex){if(!closed)Notice("弹幕处理异常："+ex.GetType().Name);}
    }
    void Push(){
        if(closed)return;
        Persist();
        var t=q.Now;var sent=q.Sent;
        var items=q.Visible.Select(x=>new{x.Id,Text=x.Display,x.From,at=x.At.ToString("HH:mm"),state=q.LockedId==x.Id?"提交中":q.Busy==x.Id?"搜索中":x.AwaitingPriority?"待查重":"待送",ready=x.Ready&&!x.AwaitingPriority}).ToList();
        foreach(var slot in q.Queued.Reverse())items.Insert(0,new{slot.Item.Id,Text=slot.Song.Title+" · "+slot.Song.Artist,slot.Item.From,at=slot.Item.At.ToString("HH:mm"),state=slot==sent?"等候换曲":"已排好",ready=true});
        string from=t.Song==null?"":q.Playing?.From??"";
        // Schedule the remaining time, not another full five seconds on each playback update.
        feedbackEnd.Stop();
        long tick=Clock;
        var remaining=q.ResponseUntil-tick;
        string feedback=q.WidgetFeedback(tick),resultFeedback=q.WidgetFeedback(tick,false);
        if(feedback.Length>0){
            feedbackEnd.Interval=TimeSpan.FromMilliseconds(remaining);
            feedbackEnd.Start();
        }
        var lyric=lyrics.Frame(t,q.Features);
        var widget=q.Plus.Widget;
        if(overlay){
            var layout=(q.Scope,widget,q.Rules.Alias,q.Rules.Feedback);
            var data=widget.PublicState(q.Rules,t,from,feedback,lyric,items.Count,
                items.Take(widget.Rows).Select(x=>new WidgetRow(x.Id,q.Auto&&x.ready&&x.state=="待送"?"等 KA 加歌":q.Auto&&!x.ready?x.state=="待送"?"等待搜歌":x.state=="待查重"?"正在检查是否重复…":x.state=="提交中"?"正在加到 KA…":x.state+"…":x.Text,x.From)),q.Receiving,resultFeedback);
            string visibleFeedback=q.Rules.Feedback?(widget.Names?feedback:resultFeedback):"";
            output.Publish(data,published!=layout,visibleFeedback!=publishedFeedback);
            publishedFeedback=visibleFeedback;
            published=layout;
        }
        if(!panelReady)return;
        string BanLabel(int id)=>q.TicketById(id) is Ticket order?q.BanText(order):"";
        var history=q.History.Select(x=>new{x.Item.Id,x.Item.Text,x.Item.From,ban=BanLabel(x.Item.Id),uid=Line.UidOf(x.Item),State=Line.StateLabel(x.State),x.Why,song=x.Song?.Title,at=x.At.ToString("MM-dd HH:mm:ss")});
        // UIDs are visible to the local operator only, never embedded in the overlay.
        var localItems=items.Select(x=>new{x.Id,x.Text,x.From,x.at,x.state,x.ready,order=q.TicketById(x.Id)?.Order,removing,ban=BanLabel(x.Id),uid=q.TicketById(x.Id) is Ticket item?Line.UidOf(item):""});
        var state=new{show=new{lyric,from,feedback,resultFeedback},widget,advanced=ExtraState(),media=t,items=localItems,history,logs=q.Logs.Take(30),q.Auto,q.Receiving,q.Rules,q.Played,q.Busy,q.Checking,
            q.Scope,keys,q.Unsafe,banner=diskError!=""?diskError:q.Banner!=""?q.Banner:room.SignalWarning,retry=q.RetryIn(Clock),diskError,
            room=new{room.Id,room.Real,room.Received,room.Status,room.Online,room.Fresh,room.Info,room.LastText,room.Pulse,room.Reconnects,
             room.TestPhrase,room.TestResult,room.TestSeconds,room.Testing,room.RetrySeconds},
            skipIntro,obs=overlay?Output.WidgetUrl:"",applied=output.Applied,notice=currentNotice,noticeId};
        view.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(state,Program.Json));
    }
    async Task DeletePending(int id,Guid order){
        if(removing!=0||remoteActive){Notice("请等上一次操作完成");return;}
        if(id<=0||order==Guid.Empty||q.LockedId==id){Notice("正在加歌，请稍后再试");return;}
        if(!Persist(true)){Notice("队列没能保存，暂时不能删除");return;}
        if(q.RemoveLocal(id,order)){
            Notice(Persist(true)?"已删除":"已删除，队列保存失败");return;
        }
        var slot=q.Queued.FirstOrDefault(x=>x.Item.Id==id&&x.Item.Order==order);
        if(slot==null){Notice("这首歌已不在待播列表");return;}
        if(slot.Entry==Guid.Empty||Program.IsCheck){Notice("无法核对 KA 里的歌曲，未删除");return;}
        removing=id;Push();
        try{
            // Wait out an in-flight append/status read, then block fresh ones until confirmed.
            while(running&&!closed)await Task.Delay(40);
            if(closed)return;
            if(!q.Queued.Contains(slot)){Notice("这首歌已不在待播列表");return;}
            var reply=await KaPlayer.Remove(order,slot.Entry);
            if(reply.Code=="ok"&&reply.Removed!=null&&q.ConfirmRemoval(reply.Removed,Clock)){
                Notice(Persist(true)?"已从点歌姬和 KA 删除":"KA 已删除，队列保存失败");
            }else Notice(reply.Code switch{
                "invalid"=>"请更新配套的 KA 补丁后再删除",
                "playing"=>"这首歌已经开始播放，未删除",
                "changed"=>"KA 的播放列表变了，未删除",
                _=>"没收到删除确认，请检查 KA 的播放列表"
            });
        }finally{
            removing=0;
            if(!closed){Push();await Refresh();}
        }
    }
    async Task Cmd(string json){
        using var doc=JsonDocument.Parse(json);var obj=doc.RootElement;
        string Field(string name)=>obj.TryGetProperty(name,out var v)?v.ToString():"";
        int.TryParse(Field("id"),out int id);
        string action=Field("action");
        if(removing!=0&&action is "next" or "toggle" or "startTest"){Notice("正在删除待播歌曲");return;}
        if(remoteActive&&action is "next" or "toggle" or "startTest"){Notice("正在处理切歌请求");return;}
        if(Field("scope")!=""&&Field("scope")!=q.Scope){Notice("房间已切换，请重新操作");return;}
        if(Program.IsCheck&&action is "launch" or "next" or "toggle" or "resume" or "test" or "connect" or "previewObs" or "obs" or "copyTest")return;
        switch(action){
            case "ready":panelReady=true;break;
            case "welcome":
                bool skip=obj.GetProperty("skip").GetBoolean();
                if(skip!=skipIntro){
                    try{
                        if(skip)File.WriteAllText(IntroFile,"1");else File.Delete(IntroFile);
                        skipIntro=skip;
                    }catch{Notice("没能保存启动提示设置，请检查文件夹权限");return;}
                }
                break;
            case "saveWidget":SaveWidget(obj);return;
            case "listSource":case "readList":case "readVisible":await ImportCmd(action,obj);break;
            case "startRun":case "resumeRun":case "settleRun":case "exportRun":
            case "getExtras":case "extras":case "replies":case "importLrc":case "copyLyrics":case "exportStats":case "resetStats":
                await ExtraCmd(action,obj);break;
            case "launch":KaPlayer.Launch();break;
            case "obs":if(overlay){Clipboard.SetText(Output.WidgetUrl);Notice("已复制挂件地址，粘贴到直播姬或 OBS 的网页源");}break;
            case "previewObs":if(overlay)Process.Start(new ProcessStartInfo(Output.WidgetUrl+"&preview=1"){UseShellExecute=true});break;
            case "add":{
                var error=q.Add("host","主播",Field("text"),Clock);
                if(error==null&&!q.Auto&&room.Id==""&&q.Banner==""&&!Program.IsCheck&&Persist(true))Auto(true);
                Notice(error!=null?q.WidgetFeedback(Clock,false):q.Auto?"正在找歌":"已加入队列，排歌已暂停");
                if(error==null&&q.Auto)await Refresh();break;
            }
            case "test":{
                string word=Line.Clean(Field("text"),600);
                if(word.Length==0)word="茉莉花";
                if(!q.Index.Resolve(ref word,out var pin,out var problem)||word.Length>60){Notice(problem??"歌名和歌手合计不能超过 60 个字");break;}
                if(!q.BeginPreview()){Notice("KA 正忙，请稍后再试");break;}
                q.Log("只测试搜歌，不会加歌");Push();
                var result=await Task.Run(()=>KaPlayer.Search(word,q.Rules,null,null,null,pin));
                if(closed)return;q.Finish(null,null,result,Clock);Notice(result.Note);break;
            }
            case "restrict":{
                var result=q.Restrict(id,Field("kind")=="user");
                if(q.Scope=="local")defaults=q.Rules with{Staff="",RemoteSkip=false,Room=""};
                Notice(Persist(true)?result:"保存失败，请检查磁盘空间");break;
            }
            case "deletePending":
                if(Field("scope")==q.Scope&&Guid.TryParse(Field("order"),out var order))await DeletePending(id,order);
                else Notice("列表已更新，请重新选择");
                return;
            case "clearHistory":q.ClearHistory();break;
            case "resume":
                if(q.Auto||room.Testing||q.Busy!=0||!Persist(true)||room.Id!=""&&(!room.Online||q.Scope!=room.Real)){
                    Notice("请等连接或搜索完成");break;
                }
                if(q.Unsafe){
                    q.ArchiveInterrupted();
                    if(!Persist(true))break;
                }
                Auto(true);await Refresh();break;
            case "receive":q.SetReceive(!q.Receiving);break;
            case "config":{
                if(q.Busy!=0){Notice("请在搜索完成后再保存规则");break;}
                var rule=obj.GetProperty("data").Deserialize<Options>(Program.Json)??new Options();
                if(!Options.ValidAlias(rule.Alias)){Notice("点歌口令与内置指令冲突");break;}
                if(new[]{rule.Staff,rule.DenyIds,rule.AllowIds}.Any(s=>Options.Tokens(s).Length>200||Options.Tokens(s).Any(x=>!Options.Uid(x)))){
                    Notice("UID 只能填正整数，每个名单最多 200 人");break;
                }
                q.Rules=(rule with{Room=q.Rules.Room}).Valid();
                if(q.Scope=="local")defaults=q.Rules with{Staff="",RemoteSkip=false,Room=""};
                room.AutoReconnect=q.Rules.Reconnect;room.SetAlias(q.Rules.Alias);
                q.Touch();Notice(Persist(true)?"已保存点歌规则":"保存失败，请检查磁盘空间");break;
            }
            case "select":
                if(room.Id!=""){Notice("请先断开弹幕，再切换队列");break;}
                if(keys.Contains(Field("key")))SwitchRoom(Field("key"));break;
            case "connect":{
                var num=Options.RoomNumber(Field("room"));
                if(num==null){Notice("请输入正确的 B 站房间号或网址");break;}
                if(q.Busy!=0||!Persist(true)){Notice("操作或保存未完成，稍后再试");break;}
                Auto(false);startWhenConnected=true;q.Log("正在连接直播间 "+num);
                await room.Connect(num);break;
            }
            case "disconnect":startWhenConnected=false;Auto(false);q.EndFromSignal("手动断开",true);offlineAt=0;room.Disconnect();q.Log("已断开，保留当前房间队列");break;
            case "reconnect":if(room.Id!=""){startWhenConnected=true;await room.Retry();}break;
            case "view":if(!room.Show())Notice("先点「连接弹幕」，等直播页打开");break;
            case "startTest":
                if(q.Busy!=0||q.Sent!=null||room.Real!=q.Scope){Notice("请等 KA 换歌或搜索结束");break;}
                string warning=room.BeginTest();if(warning!="")Notice(warning);break;
            case "stopTest":room.StopTest("测试已结束");break;
            case "copyTest":if(room.Testing)Clipboard.SetText(room.TestPhrase);break;
            case "next":case "toggle":
                if(q.Busy!=0){Notice("请等待当前搜索完成");break;}
                if(!await KaPlayer.Transport(action=="next"))Notice("KA 没有响应，请检查播放器");break;
        }
        Push();
    }
    async Task Refresh(){
        if(running||closed||removing!=0)return;running=true;
        var target=q;
        try{
            UpdateRun(Clock);
            var next=await KaPlayer.Read().WaitAsync(TimeSpan.FromSeconds(4));
            if(closed||target!=q)return;
            q.Observe(next,Clock);Push();
            if(Program.IsCheck||room.Testing||removing!=0||remoteActive||importing||diskError!="")return;
            q.Standby(Clock);
            var task=q.BeginWork(Clock);
            if(task==null){if(q.Revision!=saved)Push();return;}
            // Save the editable request now; journal a possible delivery only at the final gate.
            if(!Persist(true)){q.Finish(task,next.Song,new(Delivery.Cancelled,"保存失败，未操作 KA"),Clock);Push();return;}
            var token=permit.Token;var rules=q.Rules;var dup=q.Conflicts(task);var lookup=q.LookupOnly;var after=q.Tail;Push();
            bool Commit()=>Dispatcher.Invoke(()=>{
                if(closed||target!=q||token.IsCancellationRequested||!q.CommitHead(task))return false;
                if(!Persist(true))return false;
                Push();return true;
            });
            var result=await Task.Run(()=>KaPlayer.Search(Versions.SearchWord(task),rules,next.Song,()=>!closed&&!token.IsCancellationRequested&&
                (task.User!="idle"||target.StandbyAllowed),dup,task.Target,lookupOnly:lookup,commit:Commit,entry:next.Entry,order:task.Order,after:after));
            if(closed||target!=q)return;
            if((lookup||q.Preparing)&&token.IsCancellationRequested)result=new(Delivery.Cancelled,"搜索已取消");
            q.Finish(task,next.Song,result,Clock);Push();
            if(q.Auto&&q.List.Count>0&&result.Result is Delivery.Preview or Delivery.Sent or Delivery.NoMatch or Delivery.Duplicate)
                _=Dispatcher.BeginInvoke(new Action(()=>_ = Refresh()));
        }catch(Exception){
            if(closed||q!=target)return;
            if(q.Busy>0){
                var request=q.List.Find(x=>x.Id==q.Busy);
                Auto(false);q.Finish(request,null,q.LockedId==0?new(Delivery.Cancelled,"搜索中断"):new(Delivery.Unknown,"添加中断，请查看 KA 的播放列表"),Clock);
            }
            q.Observe(Media.Gone("KA 没有响应，请检查播放器"),Clock);Push();
        }finally{running=false;}
    }
}
