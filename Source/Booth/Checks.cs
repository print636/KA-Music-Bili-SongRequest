using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
namespace KADesk;

// User-run diagnostic: no KA queue/transport commands. UI checks use a separate profile.
internal static partial class Checks {
    static readonly List<string> results=new();
    static string log="";
    static void Write(string s){results.Add(s);File.WriteAllLines(log,results);}
    static void Assert(bool ok,string label){
        if(!ok)throw new Exception("FAILED "+label);
        Write("PASS  "+label);
    }

    public static int Offline(){
        log=Path.GetFullPath("ka-check.txt");
        try{
            CoreTests();Extended();NewChecks();MoreTests();SwitchTests();WidgetStorage();BackgroundChecks();
            Write("DONE offline");return 0;
        }catch(Exception ex){Write(ex.ToString());return 1;}
    }
    static void BackgroundChecks(){
        foreach(bool playing in new[]{true,false}){
            var line=new Line{Rules=new Options(Retries:1)};
            line.Arm(true);line.Add("host","主播","测试曲",100);
            var song=new Song("背景曲","甲",180);
            line.Observe(new(true,playing,song,20,180,""),200);
            var t=line.BeginWork(300);
            Assert(t!=null&&line.LookupOnly!=playing,"模拟"+(playing?"排歌":"仅搜索")+"时断开连接");
            line.Finish(t,song,new(Delivery.Unavailable,"KA 连接已断开"),400);
            Assert(!line.Auto&&line.Count==1&&line.Banner.Contains("KA 连接已断开")&&line.Banner.Contains("继续排歌"),
                "显示具体错误并保留待播歌曲");
        }
    }
    static void CoreTests(){
        var panel=Program.Html();
        var uses=System.Text.RegularExpressions.Regex.Matches(panel,"""<use\b[^>]*\bhref="#([\w-]+)"\s*""");
        Assert(uses.Count>0&&uses.All(x=>panel.Contains(" id=\""+x.Groups[1].Value+"\"")),
            "面板引用的每个图标都有定义");
        var q=new Line();long now=10000;
        Assert(Options.RoomNumber("https://live.bilibili.com/67890?share=1")=="67890" &&
               Options.RoomNumber("https://live.bilibili.com.evil/9")==null && Options.RoomNumber("0")==null,"房间链接与非法输入");
        q.Chat("100","小光","聊天", "9",now);
        q.Chat("100","小光","点歌: 测试甲","9",now);
        q.Chat("101","小月","点歌 测试乙","9",now);
        q.Chat("100","小光","点歌 测试丙","9",now+1000);
        q.Chat("102","小雪","点歌 测试乙","9",now);
        Assert(q.Count==2&&q.List[0].Text=="测试甲"&&q.List[1].Text=="测试乙","指令解析 / 冷却 / 去重 / FIFO");
        var a=new Song("测试甲","甲",100);var b=new Song("测试乙","乙",120);var pad=new Song("垫乐","主播",60);
        q.Observe(new(true,true,pad,5,60,""),now);
        Assert(!q.Auto && q.Begin(now)==null,"默认只收歌，收到弹幕不会改动播放器");
        q.Arm(true);
        var first=q.Begin(now);
        Assert(first!=null&&first.Text=="测试甲"&&q.Begin(now)==null,"模拟送出第一首，禁止并发");
        q.Finish(first,pad,new(Delivery.Sent,"mock",a),now);
        var second=q.Begin(now+50000);
        Assert(second?.Text=="测试乙"&&q.Count==2,"当前未换曲，直接按顺序追加第二首");
        q.Finish(second,pad,new(Delivery.Sent,"mock",b),now+50000);
        q.Observe(new(true,false,a,0,100,""),now+60000);
        Assert(q.Sent!=null && q.Begin(now+63000)==null,"暂停不是播完");
        q.Observe(new(true,true,a,0,100,""),now+64000);
        Assert(q.Playing?.From=="小光"&&q.Sent?.Song==b,"模拟 KA 换曲回执，按原顺序交接");
        q.Observe(new(true,true,b,0,120,""),now+165000);
        Assert(q.Played==2&&q.Count==0&&q.Playing?.From=="小月","模拟两首连续确认，队列归零");
        q.Chat("23","小青","#点歌 测试丙","9",now+190000);
        q.Chat("24","小白","取消点歌","9",now+191000);
        Assert(q.Count==1,"不同用户不可撤回他人请求");
        q.Chat("23","小青","取消点歌","9",now+192000);
        Assert(q.Count==1,"已移除撤歌指令");
        var unknown=q.Begin(now+200000);
        q.Finish(unknown,b,new(Delivery.Unknown,"模拟未知"),now+202000);
        Assert(!q.Auto&&q.Count==0&&q.Held.Count==1&&q.Unsafe,"模拟提交结果不明时停送并保留订单待核对");
        Assert(Song.Parse("姚璎格 - 茉莉花","姚璎格",217).Score("茉莉花 姚璎格")==1000 &&
          new Song("同名曲","乙").Score("同名曲 甲")==-1,"歌名歌手匹配和同名排除");
    }
    public static int Start(Application app,string[] args){
        log=Path.GetFullPath("ka-check.txt");
        var b=new WebView2();var w=new Window{Title="KA 点歌姬 · 诊断",Width=1136,Height=816,Opacity=0,
            ShowActivated=false,ShowInTaskbar=false,Content=b,WindowStartupLocation=WindowStartupLocation.CenterScreen};
        app.MainWindow=w;
        w.Loaded+=async (_,_)=>{
            int exit=0;
            try{
                Write(DateTimeOffset.Now.ToString("O")+"  "+string.Join(" ",args));CoreTests();Extended();NewChecks();MoreTests();SwitchTests();WidgetStorage();
                var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Program.Home,"PanelWeb"));
                await b.EnsureCoreWebView2Async(env);
                var web=b.CoreWebView2;
                async Task Load(string page){
                    var t=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    void Finish(object? _,CoreWebView2NavigationCompletedEventArgs e)=>t.TrySetResult(e.IsSuccess);
                    web.NavigationCompleted+=Finish;
                    b.NavigateToString(page);
                    if(!await t.Task.WaitAsync(TimeSpan.FromSeconds(12)))throw new Exception("Page load failed");
                    web.NavigationCompleted-=Finish;
                }
                using var mock=new Bili();
                List<string> songs=new();
                mock.OnSong=(uid,name,msg)=>songs.Add(name+" "+msg);
                void Accept(object? _,CoreWebView2WebMessageReceivedEventArgs e)=>mock.Accept(e.WebMessageAsJson);
                web.WebMessageReceived+=Accept;
                await Load("""<!DOCTYPE html><div id="chat-history-list"><div class="chat-items"><div class="danmaku-item" data-uname="旧弹幕" data-danmaku="点歌 历史"></div></div></div>""");
                await web.ExecuteScriptAsync(Program.Asset("watch.js"));
                await Task.Delay(3500);
                await web.ExecuteScriptAsync("""
                  const parent=document.querySelector('.chat-items');
                  for(let [n,x,id] of [['空白','普通弹幕',1],['微风','点歌 测试甲',2],['微风','点歌 测试甲',2],['雨声','点歌 测试乙',3]]){
                   const item=document.createElement('div');item.className='chat-item danmaku-item';
                   Object.assign(item.dataset,{id,uname:n,danmaku:x});parent.append(item);}
                """);
                await Task.Delay(1200);
                web.WebMessageReceived-=Accept;
                Write("DOM  "+mock.Status+" count="+mock.Received+" songs="+string.Join(", ",songs));
                Assert(songs.SequenceEqual(["微风 点歌 测试甲","雨声 点歌 测试乙"]),"WebView2 模拟 DOM：不重放历史、过滤普通弹幕和重复 ID");
                await web.ExecuteScriptAsync("""
                  const recycled=parent.querySelector('[data-id="3"]');
                  Object.assign(recycled.dataset,{id:'4',danmaku:'点歌 新行'});
                """);
                await Task.Delay(400);
                // Handler is detached above for page navigation, so reattach before the actual observation.
                web.WebMessageReceived+=Accept;
                await web.ExecuteScriptAsync("""
                  Object.assign(recycled.dataset,{id:'5',danmaku:'点歌 回收行'});
                """);
                await Task.Delay(650);
                Assert(songs.Count==3&&songs[2].EndsWith("点歌 回收行"),"模拟聊天复用同一 DOM 行，新 ID 可读取");
                await web.ExecuteScriptAsync("""
                  const dup=document.createElement('div');dup.className='danmaku-item';
                  Object.assign(dup.dataset,{id:'5',danmaku:'点歌 重复'});parent.append(dup);
                  const historical=document.createElement('div');historical.className='danmaku-item history-item';
                  Object.assign(historical.dataset,{id:'6',danmaku:'点歌 历史'});parent.append(historical);
                """);
                await Task.Delay(550);
                Assert(songs.Count==3,"新 DOM 行的重复 ID 和历史弹幕不回放");
                await web.ExecuteScriptAsync("""
                  window.__kaAlias="点播";
                  const alt=document.createElement('div');alt.className='danmaku-item';
                  Object.assign(alt.dataset,{id:'7',danmaku:'点播 测试乙'});parent.append(alt);
                """);
                await Task.Delay(400);
                Assert(songs.Count==4&&songs[^1].EndsWith("点播 测试乙"),"WebView2 自定义点歌口令转发");
                web.WebMessageReceived-=Accept;
                await ReplyFixture(web);
                int i=Array.IndexOf(args,"--live");
                if(i>=0 && i+1<args.Length && Options.RoomNumber(args[i+1]) is string n){
                    using var readOnly=new Bili();
                    readOnly.Changed=()=>Write("LIVE  "+readOnly.Id+"/"+readOnly.Real+" "+readOnly.Status+" "+readOnly.Info);
                    await readOnly.Connect(n);
                    for(int s=0;s<34&&!readOnly.Online;s++)await Task.Delay(1000);
                    Write("PAGE  "+await readOnly.Counts());
                    for(int s=0;s<18&&readOnly.Online&&readOnly.Received<1;s++)await Task.Delay(1000);
                    Write("PAGE  "+await readOnly.Counts());
                    Write("LIVE  公开页可见聊天栏="+readOnly.Online+" 新文本数="+readOnly.Received+" 无队列绑定");
                }
                if(args.Contains("--ui")){
                    bool ready=false,bridge=false;int skips=0;
                    web.WebMessageReceived+=(_,e)=>{if(e.Source!="about:blank")return;
                        using var msg=JsonDocument.Parse(e.WebMessageAsJson);
                        if(!msg.RootElement.TryGetProperty("action",out var a))return;
                        if(a.GetString()=="ready")ready=true;
                        if(a.GetString()=="next")skips++;
                        if(a.GetString()=="add")bridge=true;};
                    await Load(Program.Html());await Task.Delay(320);
                    Assert(ready,"面板启动与原生通信");
                    await web.ExecuteScriptAsync("""
                    const frame={media:{online:false,playing:false,hint:'请启动 KA Music 并播放一首歌',song:null,position:0,total:0},show:{from:''},items:[],logs:[{time:'12:00:00',message:'连上直播间后，观众发「点歌 歌名」就能点歌',kind:'info'}],
                     scope:'local',keys:['local'],review:[],history:[],room:{id:'',online:false,status:'未连接',info:'填好房间号，点「连接弹幕」',received:0},auto:false,receiving:true,rules:{room:'',gap:45,perUser:2,limit:30,minutes:12,block:''},busy:0,played:0,obs:'http://127.0.0.1:17862/?v=/* VERSION */',noticeId:0};
                    const show=()=>chrome.webview.dispatchEvent(new MessageEvent('message',{data:structuredClone(frame)}));show();
                    """.Replace("/* VERSION */",Program.Version));
                    async Task Shot(string img){
                        await Task.Delay(400);
                        await using var f=File.Create(img+".png");await web.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,f);
                        Write("UI    "+img+" "+await web.ExecuteScriptAsync("[innerWidth,innerHeight,document.body.scrollWidth,document.body.scrollHeight]"));
                    }
                    async Task ClickClose(string id,string label){
                        var result=await web.ExecuteScriptAsync($$"""
                        (()=>{
                          const dialog=document.getElementById('{{id}}');
                          const button=dialog.querySelector('button[aria-label^="关闭"]');
                          const icon=button?.querySelector('svg use');
                          if(!dialog.open||!icon||button.disabled)return false;
                          const box=icon.getBoundingClientRect(),style=getComputedStyle(icon);
                          if(box.width<8||box.height<8||style.stroke==='none'||!icon.checkVisibility({opacityProperty:true,visibilityProperty:true}))return false;
                          if(!button.contains(document.elementFromPoint(box.x+box.width/2,box.y+box.height/2)))return false;
                          button.click();
                          return !dialog.open;
                        })()
                        """);
                        Assert(result=="true",label+"右上角叉号可见，点击后关闭");
                    }
                    await web.ExecuteScriptAsync("frame.skipIntro=false;show();");
                    await Shot("desk-welcome");
                    Assert(await web.ExecuteScriptAsync("$('welcome').open&&$('welcome').textContent.includes('KA Music')")=="true","打开后显示使用方法和播放器限制");
                    Assert(await web.ExecuteScriptAsync("$('welcome').textContent.includes('点歌 歌名')&&$('welcome').textContent.includes('按点歌顺序播放')")=="true","启动说明写清点歌格式和播放顺序");
                    Assert(await web.ExecuteScriptAsync("$('guide').textContent.includes('歌名｜歌手')&&$('guide').textContent.includes('第一首')&&!$('guide').textContent.includes('取消点歌')")=="true","说明区写清指定歌手、自动选歌方法");
                    Assert(await web.ExecuteScriptAsync("$('resume').textContent==='继续排歌'&&$('pAutoStart').parentElement.textContent.includes('自动开始统计')")=="true","排歌和单场统计按钮与说明一致");
                    Assert(Line.StateLabel("重复跳过")=="重复点歌，已跳过"&&Line.StateLabel("备用让位")=="优先播观众点的歌"&&Line.StateLabel("已播放")=="已播放","旧记录显示中文说明，原状态不变");
                    await web.ExecuteScriptAsync("$('gotIt').click();show()");
                    Assert(await web.ExecuteScriptAsync("!$('welcome').open")=="true","状态刷新不重复弹出使用提示");
                    await Shot("desk-idle");
                    await web.ExecuteScriptAsync("$('nextbtn').click()");
                    Assert(skips==0&&await web.ExecuteScriptAsync("$('nextbtn').disabled&&!$('confirm').open")=="true","播放器未连接时不能切歌");
                    await web.ExecuteScriptAsync("""
                    document.getElementById('song').value="面板自测";document.getElementById('add').click();
                    frame.media={online:true,playing:true,song:{title:"测试唱片",artist:"模拟歌手"},position:83,total:254};
                    frame.show.from='示例听众';frame.room={id:"123456",online:true,status:'监听中',info:'仅接收连接后新出现的弹幕',received:126};
                    frame.logs=[{time:'12:31:06',message:'示例听众 点了 窗边的雨',kind:'song'},{time:'12:30:51',message:'下一首：夜空中的星 · 试听',kind:'song'},{time:'12:30:33',message:'已连接模拟直播间',kind:'info'}];
                    frame.auto=true;frame.scope='123456';frame.room.real=frame.scope;frame.room.lastText='12:31:06';frame.room.pulse='12:31:07';
                    frame.review=[{id:7,text:'河畔 · 试音',from:'示例听众',risk:false,reason:'没找到能播的版本'}];
                    frame.items=['夜空中的星 · 试听','窗边的雨','山海之间','很长很长很长很长很长很长的点歌标题和歌手名字'].map((text,i)=>({id:i+1,order:'mock-'+i,text,from:'模拟观众 '+i,state:i===0?'等候换曲':'待送',at:'12:31'}));
                    show();
                    """);
                    await web.ExecuteScriptAsync("$('nextbtn').click()");
                    await Shot("desk-test");
                    Assert(skips==1&&await web.ExecuteScriptAsync("!$('confirm').open")=="true","点击切歌直接发送一次 next，无确认框（仅模拟接收）");
                    Assert(await web.ExecuteScriptAsync("""
                        (()=>{frame.busy=12;show();$('nextbtn').click();const blocked=$('nextbtn').disabled;
                         frame.busy=0;show();return blocked&&document.querySelectorAll('#queueRows .deletePending:enabled').length===4&&!$('clear')&&!document.querySelector('#queueRows .omit,#queueRows .up');})()
                        """)=="true"&&skips==1,"搜索中不能切歌，待播每行都有删除按钮，没有置顶或清空入口");
                    Assert(bridge,"手动点歌提交到测试接收器");
                    await web.ExecuteScriptAsync("$('output').click()");
                    await Shot("desk-widget");
                    Assert(await web.ExecuteScriptAsync("$('obs').open&&$('widgetView').shadowRoot.getElementById('songs').children.length===3&&$('wApply').disabled")=="true",
                        "编辑器可使用示例预览，不需要连接直播间");
                    await CheckProgressPreview(web);
                    await CheckNoticePreview(web,Shot);
                    await web.ExecuteScriptAsync("$('wContent').click();document.querySelector('[data-w=names]').click();$('wDemo').click();show()");
                    await Shot("desk-widget-content");
                    Assert(await web.ExecuteScriptAsync("!document.querySelector('[data-w=names]').checked&&$('widgetView').shadowRoot.getElementById('response').textContent.includes('云朵点歌成功')")=="true",
                        "状态推送不覆盖草稿，隐藏队列昵称后仍能看到带名字的成功提示");
                    await web.ExecuteScriptAsync("frame.show.resultFeedback='小明点歌失败：队列已满';show();$('wReal').click()");
                    await Shot("desk-widget-failure");
                    Assert(await web.ExecuteScriptAsync("$('widgetView').shadowRoot.getElementById('response').textContent==='小明点歌失败：队列已满'")=="true",
                        "当前队列预览显示点歌人和失败原因");
                    await web.ExecuteScriptAsync("delete frame.show.resultFeedback;show()");
                    await web.ExecuteScriptAsync("""
                    $('wIdle').click();const emptyLabel=document.querySelector('[data-w=emptyText]');
                    emptyLabel.value='欢迎点播 · <示例>';emptyLabel.dispatchEvent(new Event('input',{bubbles:true}));
                    """);
                    Assert(await web.ExecuteScriptAsync("$('widgetView').shadowRoot.getElementById('title').textContent==='欢迎点播 · <示例>'")=="true",
                        "空闲预览直接显示自定义标题，标记只作文本");
                    await web.ExecuteScriptAsync("document.querySelector('[data-w=hideIdle]').click()");
                    Assert(await web.ExecuteScriptAsync("!$('wHidden').hidden&&$('widgetView').shadowRoot.querySelector('article').hidden")=="true",
                        "空闲隐藏在本地预览和直播画面一致");
                    await ClickClose("obs","直播挂件");
                    w.Width=744;w.Height=635;await Shot("desk-small");
                    await web.ExecuteScriptAsync("""
                      frame.items.shift();frame.auto=true;frame.banner='';
                      frame.history=[{id:8,text:'春日清晨',from:'模拟观众',state:'已跳过',why:'第一首不能播'}];
                      show();$('historyTab').click();
                    """);
                    await Shot("desk-review");
                    Assert(await web.ExecuteScriptAsync("!$('historyList').hidden&&$('historyList').textContent.includes('已跳过')&&!$('heldTab')&&!$('firstFallback')&&!$('auto')")=="true","失败原因进历史，队列无待处理步骤");
                    w.Width=1136;w.Height=816;
                    await web.ExecuteScriptAsync("""
                       document.getElementById('diagnose').click();
                       frame.room.testing=true;frame.room.testPhrase='点歌测试 123456';frame.room.testSeconds=48;frame.room.testResult='示例 · 等待完整测试词';show();
                    """);
                    await Shot("desk-health");
                    Assert(await web.ExecuteScriptAsync("document.getElementById('health').open&&document.getElementById('code').textContent==='点歌测试 123456'")=="true","弹幕自测窗口、模拟短语和倒计时");
                    await web.ExecuteScriptAsync("""
                      document.getElementById('health').close();document.getElementById('settings').click();
                      document.querySelector('[data-page="people"]').click();
                    """);
                    await Shot("desk-rules");
                    await web.ExecuteScriptAsync("page('basic')");
                    await Shot("desk-basic");
                    await ClickClose("rules","点歌规则");
                    await web.ExecuteScriptAsync("""
                        frame.room.testing=false;frame.unsafe=false;frame.banner='';
                        frame.advanced={gated:true,autoStart:true,autoSettle:true,settleOnLeave:false,learnGifts:true,trackTotals:true,events:'模拟 · 等待本房事件',catalogCount:0,replies:false,
                        stats:{since:'本次示例',accepted:6,started:3,dropped:1,fallback:1,host:0,gifts:8,
                        people:[{name:'示例听众',accepted:4,started:2,dropped:1},{name:'模拟观众',accepted:2,started:1,dropped:0}],tracks:[]}};
                        show();
                        settingsMessage({kind:'extraSettings',scope:frame.scope,r:{autoStart:true,autoSettle:true,settleOnLeave:false,learnGifts:true,trackTotals:true,guard:3,medal:8,any:true,replyGap:15,quiet:45,shift:0}});
                    """);
                    await Shot("desk-plus");
                    await web.ExecuteScriptAsync("proPage('guide')");
                    await Shot("desk-guide");
                    await web.ExecuteScriptAsync("""
                        frame.advanced.gifts=[{id:'12',name:'示例星',units:9},{id:'78',name:'示例花',units:32}];
                        frame.advanced.session=frame.advanced.stats;
                        frame.advanced.recaps=[{key:'fixture',since:'2026-12-29T18:30:00',end:'2026-12-29T20:30:00',accepted:12,started:8,gifts:7,remaining:1,why:'模拟下播'}];
                        show();proPage('gifts');
                    """);
                    Assert(await web.ExecuteScriptAsync("$('seenGifts').children.length===2&&$('seenGifts').textContent.includes('32 件')")=="true","礼物清单直接展示识别结果和件数");
                    await Shot("desk-gifts");
                    await web.ExecuteScriptAsync("proPage('session')");
                    await Shot("desk-session");
                    await web.ExecuteScriptAsync("""
                        $('pAutoSettle').click();
                        frame.advanced.pausedAt='12-29 20:30';frame.advanced.pauseReason='手动断开';
                        frame.advanced.autoSettle=false;show();$('plusMsg').textContent='';
                    """);
                    await Shot("desk-paused");
                    Assert(await web.ExecuteScriptAsync("$('pSettleOnLeave').disabled&&!$('resumeRun').hidden&&$('runPolicy').textContent.includes('点「立即结算」才会生成结算单')")=="true","自动结算关闭后从属开关禁用，显示手动继续与不导出说明");
                    await web.ExecuteScriptAsync("frame.advanced.pausedAt=null;show()");
                    await web.ExecuteScriptAsync("""
                        proPage('backfill');$('importKA').click();
                        imported({scope:frame.scope,kind:'listSource',lists:[{id:'2',name:'模拟晚间歌单',count:2}]});
                        imported({scope:frame.scope,kind:'importPreview',preview:{lines:['示例乙 歌手乙','示例甲 歌手甲'],ignored:0,partial:false}});
                    """);
                    await Shot("desk-import");
                    Assert(await web.ExecuteScriptAsync("!$('versions')&&!$('pickVersion')")=="true","没有手动选版入口");
                    await web.ExecuteScriptAsync("$('listImport').close();$('plus').close();$('plus').showModal();");
                    await web.ExecuteScriptAsync("proPage('totals')");
                    await Shot("desk-stats");
                    Assert(await web.ExecuteScriptAsync("document.querySelectorAll('#ranking tr').length===2&&document.getElementById('metrics').children.length===6")=="true","进阶统计计数及观众排名渲染");
                    w.Width=732;w.Height=588;await web.ExecuteScriptAsync("proPage('session')");
                    await Task.Delay(180);
                    Assert(await web.ExecuteScriptAsync("['gifts','session','totals'].every(id=>{proPage(id);return $('plusScroll').scrollWidth<=$('plusScroll').clientWidth&&$('savePlus').getBoundingClientRect().bottom<=innerHeight;})")=="true","小窗口的本场、礼物、累计开关均可保存，无横向溢出");
                    await web.ExecuteScriptAsync("proPage('captions')");
                    await Shot("desk-lrc-small");
                    Assert(await web.ExecuteScriptAsync("document.getElementById('plus').scrollWidth<=document.getElementById('plus').clientWidth&&document.getElementById('savePlus').getBoundingClientRect().bottom<=innerHeight")=="true","小窗口滚动歌词设置可保存，无横向溢出");
                    await ClickClose("plus","进阶设置（小窗口）");
                    await web.ExecuteScriptAsync("$('output').click();$('wThemes').children[2].click();$('wContent').click()");
                    await Shot("desk-widget-small");
                    Assert(await web.ExecuteScriptAsync("['wLook','wContent','wNote'].every(k=>{$(k).click();return $('obs').scrollWidth<=$('obs').clientWidth&&$('wControls').scrollWidth<=$('wControls').clientWidth&&$('wApply').getBoundingClientRect().bottom<=innerHeight;})")=="true",
                        "小窗可见预览和保存按钮，外观与显示内容均无横向溢出");
                    await ClickClose("obs","直播挂件（小窗口）");
                    using var output=new Output();
                    if(output.Start()){
                        output.Publish("""{"title":"模拟","count":0,"items":[]}""");
                        using var http=new System.Net.Http.HttpClient(){Timeout=TimeSpan.FromSeconds(5)};
                        var data=await http.GetStringAsync(Output.Url+"state");
                        Assert(data.Contains("模拟") && (await http.GetStringAsync(Output.Url)).Contains("/state"),"OBS 本机只读接口");
                        Assert((await http.GetStringAsync(Output.Url+"lyrics")).Contains("/state"),"OBS 独立歌词挂件在本地可读");
                        using var denied=await http.PostAsync(Output.Url+"state",null);
                        Assert(!denied.IsSuccessStatusCode,"OBS 不接受写操作");
                        await CheckWidgetSource(web,output);
                    }else throw new Exception("诊断挂件端口不可用");
                }
                if(args.Contains("--desktop")){
                    var desktop=new Desk(){ShowInTaskbar=false,ShowActivated=false,Opacity=0};
                    desktop.Show();
                    try{
                        var ui=(WebView2)desktop.Content;
                        var result="";
                        for(int count=0;count<24;count++){
                            await Task.Delay(500);
                            if(ui.CoreWebView2==null)continue;
                            result=await ui.CoreWebView2.ExecuteScriptAsync("!document.querySelector('#auto')&&!!document.querySelector('#resume') && !!document.querySelector('#logs .event') && document.getElementById('count').textContent==='0'");
                            if(result=="true")break;
                        }
                        if(result!="true"&&ui.CoreWebView2!=null)
                            Write("DEBUG  "+await ui.CoreWebView2.ExecuteScriptAsync("[document.title,typeof draw,document.body.innerText.length,document.getElementById('count')?.textContent]"));
                        Assert(result=="true","正式控制台无排队开关，启动不动 KA");
                        await DesktopActions(ui,desktop,web);
                    }finally{desktop.Close();}
                }
                Write("DONE  no player action was sent.");
            }catch(Exception ex){exit=1;Write(ex.ToString());}
            finally{b.Dispose();app.Shutdown(exit);}
        };
        return app.Run(w);
    }
}
