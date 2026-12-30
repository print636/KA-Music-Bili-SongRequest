using System.IO;
using System.Text.Json;
using Microsoft.Web.WebView2.Wpf;
namespace KADesk;

internal static partial class Checks {
    static void Extended(){
        Song pad=new("垫乐","主播",180),a=new("甲曲","甲",180),b=new("乙曲","乙",180),other=new("新曲","丙",180);
        Media M(Song s,double pos=10,bool play=true)=>new(true,play,s,pos,s.Seconds,"");
        Line Pair(bool send=false) {
            var l=Line.Open("100",new Options());
            l.Arm(true);l.Observe(M(pad),10000);
            l.Chat("52","小甲","点歌 甲曲","100",10100);l.Chat("53","小乙","点歌 乙曲","100",10200);
            if(send)l.Finish(l.Begin(11000),pad,new(Delivery.Sent,"模拟",a),11100);
            return l;
        }
        var q=Pair(true);
        q.Observe(M(other),12000);q.Observe(M(other),17600);
        Assert(q.Count==1 && !q.Auto && q.Unsafe && q.Held.Single().Item.Text=="甲曲" && q.Played==0,"R1 换曲不符转核对，保留甲乙两单");
        q.Arm(true);Assert(!q.Auto&&q.Begin(40000)==null,"未核对时不能强行送第二首");
        q.ArchiveInterrupted();q.Arm(true);
        Assert(q.Held.Count==0&&q.List.Single().Id==2&&!q.Unsafe&&q.Auto,"异常只记历史，继续接播不重发前一首");
        q=Pair();
        for(int i=0;i<3;i++){
            long t=11000+i*7600;var k=q.Begin(t);
            if(k==null||k.Id!=1)throw new Exception("retry timing");
            q.Finish(k,pad,new(Delivery.Busy,"搜索超时"),t);
            if(q.Begin(t+500)!=null)throw new Exception("missing delay");
        }
        Assert(q.Held.Count==0&&q.History[0].State=="已跳过"&&!q.Unsafe&&q.Begin(29600)?.Text=="乙曲","单曲搜索超时自动跳过，下一单可继续");
        q=Pair();
        for(int i=0;i<3;i++){long t=11000+i*7600;q.Finish(q.Begin(t),pad,new(Delivery.Unavailable,"窗口不可用"),t);}
        Assert(!q.Auto&&q.Count==2&&q.Held.Count==0,"播放器整体不可用时暂停，不逐个消耗订单");
        q=Pair(true);
        q.Observe(M(pad,60,false),32100);q.Observe(M(pad,60),950000);
        Assert(q.Sent!=null,"暂停时不累计换曲超时");
        for(int i=1;i<=25;i++)q.Observe(M(pad,(i*10)%180),950000+i*10000);
        Assert(q.Unsafe&&!q.Auto&&q.Held.Single().Reason.Contains("超时"),"R3 原曲循环超时，提醒而不重送");
        q.ArchiveInterrupted();Assert(!q.Unsafe&&q.Played==0&&q.List.Single().Text=="乙曲","未确认的歌不计已播");
        q=Pair();q.SetReceive(false);q.Chat("52","小甲","取消点歌","100",10400);
        Assert(q.Chat("54","小丙","点歌 丙曲","100",10500)=="暂不收歌"&&q.List.Count==2&&q.Begin(11000)?.Id==1,"暂停收歌不打乱已排顺序");
        q=Pair(true);q.Observe(M(new("甲曲","",55)),15000);q.Observe(M(new("甲曲","",55)),21000);
        Assert(q.Played==0&&q.Unsafe,"R6 缺艺术家且时长差异大，不误记为已播");
        q.ArchiveInterrupted();Assert(q.Held.Count==0&&q.Played==0&&q.History.First().State=="未确认播放","版本不符自动存历史，不要求人工处理");
        q=Line.Open("100",new Options(RequireUid:true,DenyIds:"200,201",DenySongs:"禁曲,歌名 歌手",Block:"词语"));
        Assert(q.Chat("0","同名","点歌 甲曲","100",10)!.Contains("UID")&&q.Count==0,"R7 严格 UID 模式拒绝匿名点歌");
        Assert(q.Chat("200","甲","点歌 甲曲","100",10)!.Contains("黑名单")&&
            q.Chat("210","甲","点歌 禁曲","100",10)=="这首歌不符合点歌规则"&&q.Rules.Excluded("歌名","歌手")&&
            q.Chat("211","乙","点歌 词语","100",10)=="这首歌不符合点歌规则"&&q.Count==0,"用户、歌曲精确黑名单及关键词");
        q=Pair(true);q.Observe(M(a),30000);
        Assert(q.Duplicates().Any(x=>x.Same(new("甲曲","甲",181)))&&!q.Duplicates().Any(x=>x.Same(new("甲曲","乙",180))),
            "R8 搜索后按已播曲目去重，不混淆其他歌手");
        q=Pair();q.Chat("52","小甲","我的点歌","100",11200);
        Assert(q.Response.Contains("第1位")&&!q.Response.Contains("/u/"),"观众查位置反馈不暴露 UID");
        q.Rules=q.Rules with{Staff="198,199",DenyIds="199"};
        Assert(StaffCommands.Run(q,"0","暂停收歌")==StaffAction.Ignored&&
            StaffCommands.Run(q,"199","暂停收歌")==StaffAction.Ignored&&q.Receiving,"匿名、冒名和黑名单不能管理");
        Assert(StaffCommands.Run(q,"198","置顶 #2")==StaffAction.Ignored&&q.List[0].Id==1&&
            StaffCommands.Run(q,"198","移除 #1")==StaffAction.Ignored&&q.Count==2,"旧版房管改队指令无效");
        Assert(StaffCommands.Run(q,"198","切歌")==StaffAction.Ignored,"房管切歌默认关闭");
        q.Rules=q.Rules with{RemoteSkip=true};
        bool allow=StaffCommands.Run(q,"198","下一首")==StaffAction.Skip;q.Arm(false);
        Assert(allow&&StaffCommands.Run(q,"198","下一首")==StaffAction.Ignored,"房管切歌仅在已授权并自动排队时可请求（只测判定）");
        q=Pair();q.Rules=q.Rules with{DenyIds="52"};
        Assert(q.Begin(15200)==null&&q.Count==1&&q.Begin(16000)?.Id==2,"新黑名单对原待送队列也有效");
        q=Pair();q.Observe(M(pad,176),12000);
        Assert(q.BeginWork(12500)?.Id==1&&q.Preparing&&KaPlayer.CanQueue(pad,M(pad,178),.2)&&
            !KaPlayer.CanQueue(pad,M(pad,179),.1)&&!KaPlayer.CanQueue(pad,M(other)),
            "临近曲终仍尝试接播，不在换曲瞬间或曲目变化时盲点");
        q=Pair();q.Finish(q.Begin(11000),pad,new(Delivery.NoMatch,"无匹配"),11200);
        Assert(q.Held.Count==0&&q.History[0].Item.Text=="甲曲"&&!q.Unsafe&&q.Begin(13000)?.Text=="乙曲","搜索失败可追踪，继续下一单");
        q=Pair(true);q.Observe(Media.Gone("模拟离线"),30000);q.Observe(Media.Gone("模拟离线"),151000);
        Assert(q.Unsafe&&!q.Auto&&q.Held[0].Reason.Contains("两分钟"),"媒体会话长时间丢失转人工核对");
        q=Pair();q.Rules=q.Rules with{Retries=1};
        q.Finish(q.Begin(11100),pad,new(Delivery.Busy,"超时"),11150);
        q.Finish(q.Begin(14000),pad,new(Delivery.Busy,"超时"),14050);
        Assert(!q.Auto&&q.Held.Count==0&&q.History.Count(h=>h.State=="已跳过")==2,"连续两首超时自动暂停，无待处理订单");
        q=Line.Open("100",new Options(AllowIds:"56,57",Staff:"58",Alias:"点播"));
        Assert(!Options.ValidAlias("点歌测试")&&q.Chat("55","听众","点播 甲曲","100",10)=="仅限白名单点歌"&&
               q.Chat("56","观众","点播 甲曲","100",11)==null&&q.Chat("58","房管","点歌 乙曲","100",12)==null&&q.Count==2,"额外口令、白名单与授权房管");
        q.Restrict(1,true);q.Restrict(2,false);
        Assert(q.Rules.Denied("56")&&q.Rules.Excluded("乙曲")&&q.Count==0,"单笔订单快速屏蔽 UID 或禁点曲目");
        var home=Path.Combine(Program.Home,"fixtures");var shelf=new Shelf(home);
        q=Pair();q.SetReceive(false);q.Rules=q.Rules with{DenyIds="88",Staff="99"};shelf.Save(q);shelf.Select("100");
        var q2=shelf.Load("200",new());q2.Chat("52","小甲","点歌 新房","200",3000);shelf.Save(q2);
        var restored=shelf.Load(shelf.Last(),new());
        Assert(!restored.Receiving&&!restored.Auto&&restored.Count==2&&restored.Rules.Denied("88")&&restored.Rules.Moderator("99")
            &&restored.History.Count==2&&shelf.Load("200",new()).List.Single().Text=="新房"&&
            restored.Chat("12","小白","点歌 越房","200",5000)=="房间不符","R5 分房间保存、重启恢复、规则与接收状态隔离");
        q=Pair(true);shelf.Save(q);restored=shelf.Load("100",new());
        Assert(restored.Unsafe&&restored.Held.Single().Item.Text=="甲曲"&&restored.List.Single().Id==2&&restored.Sent==null,"重启后不重发等候换曲的订单");
        q=Pair();q.Begin(11000);shelf.Save(q);restored=shelf.Load("100",new());
        Assert(restored.Unsafe&&restored.List.Single().Id==2,"点击前写入进行中标记，异常中断后转人工核对");
        shelf.Save(Pair());shelf.Save(Pair());
        File.WriteAllText(Path.Combine(home,"Queues-v02","100.json"),"broken");
        restored=shelf.Load("100",new());
        Assert(!restored.Auto&&restored.Held.Count==2&&restored.Unsafe&&restored.Count==0,"主存档损坏后从备份恢复，不盲目重发");
        using var sim=new Bili();var count=0;sim.Real=sim.Id="100";sim.OnSong=(_,_,_)=>count++;
        void Event(string kind,string msg="",string id="")=>sim.Accept(JsonSerializer.Serialize(new{kaWatch=kind,text=msg,id,uid="52",name="小甲"}));
        Event("ready");sim.BeginTest();string phrase=sim.TestPhrase;
        Event("song","点歌 测试歌曲","d1");Event("song",phrase+"0","d2");
        Assert(sim.Testing&&count==0,"测试期间普通点歌不入队，错误短语不通过");
        Event("song",phrase,"d3");Event("song",phrase,"d4");
        Assert(!sim.Testing&&sim.TestResult.StartsWith("通过")&&count==0,"完全匹配才通过；测试词重复出现始终不入队（模拟）");
        Event("song","点歌 新单","d5");Event("ready");Event("song","点歌 新单","d5");
        Assert(count==1,"同房页面重新就绪不会重复转发相同事件 ID");
        Event("pulse");Assert(sim.Pulse!=""&&sim.Received==0&&sim.LastText=="","心跳不冒充已收到弹幕");
        Event("gone");Assert(sim.RetrySeconds>0&&Bili.Backoff(0)==3&&Bili.Backoff(10)==45,"容器丢失安排退避重连，不因无弹幕重连");
        sim.Disconnect();Assert(sim.RetrySeconds==0&&!sim.Online,"主动断开取消重连");
        sim.Real=sim.Id="100";Event("ready");Event("offline");Event("network");
        Assert(sim.RetrySeconds<=1&&sim.RetrySeconds>0&&!sim.Online,"网络恢复后提前安排重连（模拟事件）");
        sim.Disconnect();sim.AutoReconnect=false;sim.Real=sim.Id="100";Event("ready");Event("offline");
        Assert(sim.RetrySeconds==0&&sim.Status=="请重连","关闭自动重连时只提醒");
        sim.Disconnect();
    }
    static async Task DesktopActions(WebView2 ui,Desk desktop,Microsoft.Web.WebView2.Core.CoreWebView2 source){
        var w=ui.CoreWebView2;
        async Task Expect(string action,string check,string label){
            await w.ExecuteScriptAsync(action);
            for(int i=0;i<24;i++){
                await Task.Delay(120);
                if(await w.ExecuteScriptAsync(check)=="true"){Assert(true,label);return;}
            }
            throw new Exception("Failed: "+label+" state="+await w.ExecuteScriptAsync("document.body.innerText.slice(-400)"));
        }
        await Expect("void 0","$('welcome').open&&!$('noIntro').checked&&!last.auto","首次使用提示不自动操作播放器");
        await Expect("$('noIntro').click();$('gotIt').click()","!$('welcome').open&&last.skipIntro","不再提示已生效");
        Assert(File.Exists(Path.Combine(Program.Home,"skip-welcome")),"不再提示保存在隔离目录，跨房间使用");
        await Expect("$('advanced').click()","$('plus').open&&$('advancedLabel').textContent==='进阶设置'","进阶设置入口名称");
        await Expect("proPage('guide');$('openIntro').click()","$('welcome').open&&$('noIntro').checked&&!$('guide').hidden","可重新查看使用说明");
        await Expect("$('noIntro').click();$('gotIt').click();$('plus').close()","!last.skipIntro&&!$('welcome').open","可以重新启用启动提示");
        Assert(!File.Exists(Path.Combine(Program.Home,"skip-welcome")),"恢复启动提示不影响队列");
        await Expect("$('settings').click()","!$('firstFallback')&&!$('heldTab')&&!$('auto')&&!('firstFallback' in last.rules)","不再展示排队、首条开关和待核对");
        await Expect("$('prefs').requestSubmit()","!$('rules').open&&!('firstFallback' in last.rules)","保存规则不写回已删除的开关");
        Assert(Desk.StartsPlayback(true,null,"房间就绪",false,false,false)&&Desk.StartsPlayback(false,true,"直播事件",false,false,false)&&
            !Desk.StartsPlayback(false,false,"直播事件",false,false,false)&&!Desk.StartsPlayback(true,true,"房间就绪",false,true,false)&&
            !Desk.StartsPlayback(true,true,"房间就绪",false,false,true),"主动连接就绪或开播自动接播，测试、下播和故障时不自启");
        await Expect("document.getElementById('song').value='离线订单';document.getElementById('add').click()",
            "document.querySelector('#queueRows .track b')?.textContent==='离线订单'","正式面板 → 原生队列新增（隔离存档）");
        await Expect("document.querySelector('#queueRows .orderLink').click()",
            "document.getElementById('orderAction').open&&document.getElementById('banUser').disabled","订单管理不允许拉黑无 UID 的请求");
        await Expect("document.getElementById('orderAction').close();document.getElementById('historyTab').click()",
            "document.querySelector('#historyList b')?.textContent==='离线订单'","新增订单写入历史视图");
        await Expect("document.getElementById('settings').click();document.getElementById('denySongs').value='不可加入';document.getElementById('prefs').requestSubmit()",
            "!document.getElementById('rules').open&&document.getElementById('toast').textContent.includes('已保存')","正式面板保存禁点歌曲");
        await Expect("document.getElementById('song').value='不可加入';document.getElementById('add').click()",
            "document.getElementById('toast').textContent==='主播点歌失败：这首歌不符合点歌规则'&&document.querySelectorAll('#queueRows .record').length===1","界面实际拒收受限歌曲");
        if(await w.ExecuteScriptAsync("!!document.getElementById('output')")=="true"){
            using var http=new System.Net.Http.HttpClient(){Timeout=TimeSpan.FromSeconds(3)};
            if(await w.ExecuteScriptAsync("!!last.obs")=="true"){
                var json=await http.GetStringAsync(Output.Url+"state");
                using var result=System.Text.Json.JsonDocument.Parse(json);
                Assert(result.RootElement.GetProperty("feedback").GetString()=="主播点歌失败：这首歌不符合点歌规则","真实控制台拒收时，网页源立即收到点歌人和原因");
                await Task.Delay(5100);
                using var expired=System.Text.Json.JsonDocument.Parse(await http.GetStringAsync(Output.Url+"state"));
                Assert(expired.RootElement.GetProperty("feedback").GetString()==""&&
                    expired.RootElement.GetProperty("items")[0].GetProperty("text").GetString()=="离线订单",
                    "实际计时五秒后，结果清空，最新待播歌曲仍在");
                Assert(json.Contains("feedback")&&!json.Contains("\"uid\"")&&!json.Contains("denyIds")&&!json.Contains("staff")&&!json.Contains("history"),"真实控制台的 OBS 反馈不输出 UID、权限或历史");
            }
        }
        await CheckWidgetEditor(Expect,source);
        await Expect("document.getElementById('receive').click()",
            "document.getElementById('receive').textContent==='恢复收歌'","暂停收歌状态回传");
        Assert(new Shelf(Program.Home).Load("local",new()).List.Single().Text=="离线订单","正式控制台队列已写盘，独立实例可恢复");
        await Expect("$('advanced').click()","$('plus').open&&$('pLearnGifts').checked&&!last.advanced.gated&&$('authorize').disabled","原生进阶设置打开，离线不可授权发言");
        await Expect("$('pCatalog').value='123456|示例曲目|示例歌手';$('pPlaylist').value='示例备用';$('pStandby').checked=true;$('pLyrics').checked=true;$('pGuard').value='3';$('savePlus').click()",
            "$('plusMsg').textContent.includes('已保存')&&last.advanced.catalogCount===1&&last.advanced.gated&&last.advanced.standby&&last.advanced.lyrics","进阶配置保存回传，读取曲目表");
        await Expect("post('importLrc',{title:'测试台',artist:'测试人',text:'[00:02.25]第一行'})",
            "$('plusMsg').textContent.includes('已导入 1 行')","原生消息导入隔离 LRC 文件");
        await Expect("$('plus').close();$('song').value='ID:123456';$('add').click()",
            "document.querySelectorAll('#queueRows .record').length===2&&document.querySelectorAll('#queueRows .track b')[1].textContent==='示例曲目 示例歌手'","面板编号点歌解析后排队，不操作 KA");
        var restored=new Shelf(Program.Home).Load("local",new());
        Assert(restored.Index.Count==1&&restored.Features.Guard==3&&restored.List[1].Exact?.Artist=="示例歌手"&&!restored.Auto,"重开隔离存档，进阶设置和编号约束保留且送歌关闭");
        using var inspect=new System.Net.Http.HttpClient(){Timeout=TimeSpan.FromSeconds(3)};
        var state=await inspect.GetStringAsync(Output.Url+"state");
        Assert(!state.Contains("catalog")&&!state.Contains("advanced")&&!state.Contains("ban")&&!state.Contains("stats")&&!state.Contains("playlist"),"挂件不包含曲目表、禁点目标、排行和备用歌单");
        desktop.DiagnosticDb=Fixture;
        await Expect("document.querySelector('#queueRows .orderLink').click()",
            "$('orderAction').open&&!$('pickVersion')&&!$('versions')","正式面板只保留管理入口");
        await Expect("$('orderAction').close()","!last.items[0].ready&&!last.items[1].ready","未加到 KA 的歌曲不报成功");
        await Expect("$('advanced').click()","$('plus').open","打开正式面板进阶入口");
        await Expect("proPage('backfill');$('importKA').click();$('loadLocal').click()",
            "$('lists').options.length===2&&!$('readList').disabled","面板读取隔离 SQLite 歌单目录");
        await Expect("$('lists').value='2';$('readList').click()","$('previewList').children.length===2","歌单只读预览和去重");
        await Expect("$('appendList').click();proPage('gifts');$('savePlus').click()",
            "!$('listImport').open&&$('pPlaylist').value.includes('示例乙｜歌手乙')&&last.advanced.learnGifts","进阶保存：歌单保留歌手边界，自动记录礼物独立开启");
        await Expect("proPage('session');$('runSwitch').click()","!!last.advanced.session&&$('runSwitch').textContent==='立即结算'","正式面板手动开场");
        await Expect("$('runSwitch').click();$('yes').click()","!last.advanced.session&&$('runHistory').querySelectorAll('button').length===1","正式面板生成单场结算记录");
        var extra=new Shelf(Program.Home).Load("local",new());
        Assert(extra.List.Count==2&&!extra.Auto&&extra.List[0].Exact==null&&extra.Features.Playlist.Split('\n').Length==3&&
            File.Exists(Reports.PathOf(Program.Home,"local",extra.Plus.Finished.Single().Key)),"点歌、备用歌单和结算 CSV 可从磁盘恢复，未改变真实队列");
        desktop.DiagnosticBroadcast(true);desktop.DiagnosticBroadcast(true);
        await Expect("void 0","!!last.advanced.session&&last.advanced.recaps.length===1","正式控制台接到模拟开播信号开场，重复开播不分场");
        desktop.DiagnosticBroadcast(false);
        await Expect("void 0","!last.advanced.session&&last.advanced.recaps.length===2&&last.advanced.recaps[0].why==='直播已结束'","正式控制台下播自动结算并归档，无需手工点击");
        await CheckSwitchPanel(desktop,Expect);
        await Expect("if($('plus').open)$('plus').close();$('pendingTab').click();document.querySelector('#queueRows .deletePending').click()",
            "$('confirm').open&&$('question').textContent.includes('离线订单')&&last.items.length===2","删除前核对歌名，尚未修改队列");
        await Expect("$('confirm').querySelector('[data-close]').click()","!$('confirm').open&&last.items.length===2","取消删除保留两首歌");
        await Expect("post('deletePending',{id:last.items[0].id,order:last.items[1].order})","last.notice==='这首歌已不在待播列表'&&last.items.length===2","过期按钮不能删错歌");
        await Expect("document.querySelector('#queueRows .deletePending').click();$('yes').click()",
            "last.items.length===1&&last.items[0].text.includes('示例曲目')&&last.notice==='已删除'","主播删除本地待播，后一首自动前移");
        Assert(new Shelf(Program.Home).Load("local",new()).List.Single().Text.Contains("示例曲目"),"删除结果写入隔离存档");
        var state2=await inspect.GetStringAsync(Output.Url+"state");
        Assert(!state2.Contains("recaps")&&!state2.Contains("gifts")&&!state2.Contains("learnGifts")&&!state2.Contains("session")&&!state2.Contains("autoSettle")&&!state2.Contains("trackTotals"),"OBS 不输出结算记录、赠礼明细、开关或礼物设置");
    }
}
