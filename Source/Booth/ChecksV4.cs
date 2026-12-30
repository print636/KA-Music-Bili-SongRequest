using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
namespace KADesk;

internal static partial class Checks {
    static void QueueOrderTests(){
        long n=Environment.TickCount64;
        var current=new Song("背景","主播",180);
        var b=new ResultRow(new Song("第二曲","测试乙",180),"原版");
        var c=new ResultRow(new Song("第三曲","测试丙",190),"精选");
        Media Frame(Song song,double pos=10)=>new(true,true,song,pos,song.Seconds,"");
        Line Make(double pos=10){
            var l=Line.Open("910",new(Gap:0,PerUser:4));
            l.Arm(true);l.Observe(Frame(current,pos),n);
            l.Chat("11","甲","点歌 第二曲","910",n);l.Chat("22","乙","点歌 第三曲","910",n+1);return l;
        }
        Outcome Match(ResultRow r,bool sent=false)=>new(sent?Delivery.Sent:Delivery.Preview,"模拟",r.Song){Selected=r.Selection};
        var q=Make();var t=q.BeginWork(n)!;
        Assert(q.Preparing&&q.LockedId==0&&q.Snapshot().Busy==0&&q.Edit(2,"top")&&!q.CommitHead(t),
            "搜首单时改置顶：旧任务不能再点 KA，未点击时存档无风险标志");
        q.Finish(t,current,new(Delivery.Cancelled,"改序"),n+5);
        // Older requests resolve first for deduplication, not for dispatch priority.
        t=q.BeginWork(n+6)!;
        Assert(q.LookupOnly&&t.Id==1,"置顶不让后单抢走先点者的同曲，先查重不提交");
        q.Finish(t,current,Match(b),n+9);t=q.BeginWork(n+10)!;
        Assert(t.Id==2&&q.CommitHead(t)&&q.Snapshot().Busy==2&&!q.CommitHead(t),"重新选择置顶单，只放行一次，保存即将提交的编号");
        q.Clear();
        Assert(q.List.Single().Id==2&&!q.Edit(2,"remove"),"已经开始提交不能被清空或移除");
        q.Finish(t,current,Match(c,true),n+12);
        Assert(q.Sent?.Item.Id==2&&q.Count==1,"清空不会撤销已经提交给 KA 的歌");
        q=Make();t=q.BeginWork(n)!;q.Clear();
        Assert(!q.CommitHead(t)&&q.Count==0,"搜首单时清空，禁止迟到的点击");
        q.Finish(t,current,Match(b),n+20);
        Assert(!q.Unsafe&&q.Count==0&&!q.Response.Contains("点歌成功"),"清空后忽略迟到的搜索结果");
        q=Make();t=q.BeginWork(n)!;
        q.Chat("11","甲","取消点歌","910",n+10);
        Assert(!q.CommitHead(t)&&q.List.Single().Id==2,"观众可撤回仍在搜索的队首");
        q.Finish(t,current,new(Delivery.Unavailable,"迟到"),n+20);
        Assert(q.Attempts==0&&q.BeginWork(n+30)?.Id==2,"撤回后迟到的错误不阻塞下一单");
        q=Make();t=q.BeginWork(n)!;q.CommitHead(t);q.Finish(t,current,Match(b,true),n+1);
        q.Chat("22","乙","点歌 第四曲","910",n+2);
        var lookup=q.BeginWork(n+3)!;
        q.Finish(lookup,current,Match(c),n+4);
        lookup=q.BeginWork(n+5)!;
        Assert(q.LookupOnly&&q.Edit(2,"top")&&q.List.First().Id==2&&q.Sent?.Item.Id==1,"后单查歌时重复置顶原队首，不会反向移位");
        q.Chat("22","乙","取消点歌","910",n+6);
        q.Finish(lookup,current,Match(b),n+7);
        Assert(q.List.Single().Id==2&&q.Response.EndsWith("#3"),"两次点歌只撤回最新的搜索，旧单不受影响");
        q.Observe(Frame(b.Song with{Artist=""}),n+100);
        Assert(q.Played==0&&q.Sent!=null,"自动锁定版本缺歌手时不误报已播");
        q.Observe(Frame(b.Song with{Seconds=186}),n+6000);
        Assert(q.Played==0&&q.Unsafe&&!q.Auto,"同名同歌手但时长明显不同，超时转核对");
        q=Make();t=q.BeginWork(n)!;
        q.Finish(t,current,new(Delivery.Busy,"首单搜索超时"),n+1);
        var later=q.BeginWork(n+50)!;
        q.Finish(later,current,Match(b),n+150);
        Assert(q.Responses==0&&q.List[1].AwaitingPriority&&!q.Conflicts(t).Any(b.Song.Same),
            "后单先匹配时暂不报成功，不抢先点用户的同曲");
        var backup=Line.Open("910",new(),JsonSerializer.Deserialize<Archive>(JsonSerializer.Serialize(q.Snapshot())));
        backup.Arm(true);backup.Observe(Frame(current),n+200);
        Assert(backup.List[1].AwaitingPriority&&backup.BeginWork(n+250)?.Id==1,"存档恢复仍按先后查重");
        t=q.BeginWork(n+4000)!;q.CommitHead(t);q.Finish(t,current,Match(b,true),n+4500);
        Assert(q.Count==1&&q.Sent?.Item.From=="甲"&&q.Responses==1&&q.History.Any(x=>x.Item.Id==2&&x.State=="重复跳过"),
            "同曲只留先点者，后单不重复报成功");
        q=Make();t=q.BeginWork(n)!;
        q.Finish(t,current,new(Delivery.Busy,"首单搜索超时"),n+1);
        later=q.BeginWork(n+2)!;q.Finish(later,current,Match(c),n+5);
        q.Chat("11","甲","撤回点歌","910",n+10);q.BeginWork(n+20);
        Assert(q.List.Single().Id==2&&!q.List[0].AwaitingPriority&&q.Response.Contains("第三曲"),"先点者撤回，保留并确认后面的有效请求");
        q=Make(177);t=q.BeginWork(n)!;
        Assert(!q.LookupOnly&&KaPlayer.CanQueue(current,q.Now,.8)&&!KaPlayer.CanQueue(current,q.Now,2.1)&&
            !KaPlayer.CanQueue(current,q.Now with{Playing=false}),"剩三秒立即安排，耗时过长或暂停时禁止抢点");
        q.Finish(t,current,Match(b),n+2500);
        Assert(q.Sent==null&&q.List[0].Target==b.Selection&&q.Attempts==0,"错过换曲窗口保留队首版本，不算搜索失败");
        q.Observe(Frame(new("原列表歌曲","其他",190)),n+4000);
        t=q.BeginWork(n+4100)!;
        Assert(t.Id==1&&t.Target==b.Selection&&q.CommitHead(t),"KA 已自行换曲时仍从原队首接播");
        q.Finish(t,q.Now.Song,Match(b,true),n+4300);
        Assert(q.Sent?.Item.Id==1&&q.Responses==1,"跨换曲后不会二次提示点歌成功");
    }
    static void MoreTests(){
        QueueOrderTests();
        long now=Environment.TickCount64;
        using(var feed=new Bili{Real="100",Id="100",AdvancedMode=true}){
            int calls=0;feed.OnSong=(_,_,_)=>calls++;
            feed.Accept("""{"kaWatch":"ready"}""");feed.Accept("""{"kaWatch":"pulse"}""");
            feed.CheckWire(now+300000);
            Assert(feed.Online&&feed.RetrySeconds==0,"R1 安静房间只收到页面心跳，不按时间误判断线");
            feed.BeginTest();
            feed.Accept(JsonSerializer.Serialize(new{kaWatch="song",id="1",text=feed.TestPhrase}));
            feed.Accept("""{"kaWatch":"song","id":"2","uid":"34","name":"测试","text":"暂停送歌"}""");
            feed.CheckWire(Environment.TickCount64+4200);
            Assert(!feed.Testing&&!feed.Online&&feed.RetrySeconds>0&&calls==0&&feed.TestResult.Contains("未通过"),"R1 页面测试词与进阶通道不符，明确失败并重连，不放行未验证指令");
            feed.Disconnect();feed.Id=feed.Real="100";feed.Accept("""{"kaWatch":"ready"}""");
            feed.Accept("""{"kaWatch":"count","n":1}""");
            feed.Incoming(new("34","甲","查歌","3",new(2,5)));
            feed.CheckWire(Environment.TickCount64+14000);
            Assert(feed.Online&&feed.SignalWarning==""&&calls==1,"R1 有效消息解除疑似异常，只处理一次");
            feed.Disconnect();feed.Id=feed.Real="100";feed.Accept("""{"kaWatch":"ready"}""");
            feed.Accept("""{"kaWatch":"count","n":1}""");feed.Accept("""{"kaWatch":"pulse"}""");
            feed.CheckWire(Environment.TickCount64+13000);
            Assert(!feed.Online&&feed.SignalWarning!=""&&feed.RetrySeconds>0,"R1 开启资格后只有网页文字无有效互动帧，心跳不能掩盖持续漏收");
        }
        var pad=new Song("垫乐","垫乐人",200);var target=new Song("样例甲","测试甲",180);
        foreach(var gate in new[]{new Extras(Guard:3,Any:false),new Extras(Medal:8,Any:false),new Extras(Guard:3,Medal:8,Any:false)}){
            var identity=Line.Open("100",new(Gap:0));identity.Configure(gate);
            string? Ask(Badge proof)=>identity.Chat("11","甲","点歌 样例甲","100",now,proof);
            Assert(Ask(new())!=null&&(gate.Guard==0||Ask(new(0,9))!=null)&&(gate.Medal==0||Ask(new(2,0))!=null)&&
                Ask(new(2,9))==null&&identity.Count==1,
                $"身份全满足：舰队 {gate.Guard} / 牌子 {gate.Medal}，少一项不放行");
        }
        foreach(var sep in new[]{" | ","｜"}){
            var order=new Ticket(1,"100/u/11","甲","样例甲"+sep+"测试甲",DateTime.Now);
            var word=Versions.SearchWord(order);
            bool AutoPick(Song candidate)=>Versions.Choose([new(candidate,"测试专辑")],word,new(),null,out _)>=0;
            Assert(Versions.PlayerQuery(word)=="样例甲 测试甲"&&AutoPick(target)&&
                !AutoPick(new("测试甲","样例甲",180))&&!AutoPick(new("样例甲 测试甲","测试乙",180))&&
                !AutoPick(new("样例甲","测试乙",180))&&target.Score(word+sep+"其他")<0,
                "按显式分隔符核对歌名和歌手，拒绝字段互换、整串标题碰撞和多余字段："+sep);
        }
        Media Playing(Song s,double t=1)=>new(true,true,s,t,s.Seconds,"");
        Line Ready(){
            var l=Line.Open("100",new(Gap:0));l.Observe(Playing(pad),now);l.Arm(true);return l;
        }
        Line Exact(){
            var l=Ready();l.Configure(new(Catalog:"123456|样例甲|测试甲|180|专辑一"));
            l.Chat("11","观众","点歌 ID:123456","100",now);
            l.Finish(l.Begin(now),pad,new(Delivery.Sent,"离线",target),now+50);return l;
        }
        var q=Exact();var alt=target with{Seconds=187};
        q.Observe(Playing(alt),now+800);q.Observe(Playing(alt),now+6900);
        Assert(q.Played==0&&q.Unsafe&&!q.Auto&&q.Held.Count==1,"R2 登记 180 秒而回报 187 秒不确认，持续不符转核对");
        q=Exact();q.Observe(Playing(target with{Artist=""}),now+200);
        Assert(q.Played==0&&q.Sent!=null,"R2 登记版缺失歌手时不作成功判断");
        q.Observe(Playing(target with{Seconds=182}),now+500);
        Assert(q.Played==1&&q.Sent==null,"R2 本次登记时长允许 2 秒误差");
        Assert(new Song("样例甲（伴奏）","测试甲").Score("样例甲 测试甲")<0&&new Song("样例甲测试甲","测试乙").Score("样例甲 测试甲")<0,
            "R3 不把伴奏或标题含歌手字样的异人版本当成原版");
        Assert(target.Score("样例甲 测试甲")==1000&&target.Score("样例甲 | 测试甲")==1000&&new Song("样例甲 (Live)","测试甲").Score("样例甲 (Live) 测试甲")==1000,
            "R3 歌名歌手、明确分隔符、显式要求的 Live 版仍可匹配");
        ResultRow a=new(target,"专辑一"),b=new(target,"专辑二");
        Assert(Versions.Choose([a,b],"样例甲",new(),null,out var decision)==0&&decision==""&&
            Versions.Choose([b,a],"样例甲",new(),null,out _)==0&&Versions.Choose([a,b],"样例甲",new(),b.Selection,out _)==1,
            "同名多专辑按 KA 排名取第一条，锁定专辑优先于排名");
        var other=new ResultRow(target with{Artist="测试乙"},"另一专辑");
        Assert(Versions.Choose([other,a,b],"样例甲｜测试甲",new(),null,out _)==-1&&
            Versions.Choose([other,a,b],"样例甲",new(Block:"测试乙"),null,out _)==-1,"首条违反歌手约束或禁点时不会改选后面的歌");
        Assert(Versions.Choose([new(pad,"其他"),a,b,other],"样例甲",new(),null,out decision)==0&&decision=="",
            "后面有完全匹配的版本，也以 KA 的第一条为准");
        Assert(Versions.Choose([a with{Enabled=false},b with{Hint="无版权"}],"样例甲",new(),null,out decision)==-1&&
            decision.Contains("不可用")&&Versions.Choose([other,a],"样例甲",new(),b.Selection,out decision)==-1&&decision.Contains("未找到"),
            "全不可用或指定专辑消失仍待核对，不降级为其他结果");
        q=Ready();q.Chat("11","观众","点歌 样例甲","100",now);q.Chat("12","观众乙","点歌 样例乙","100",now+1);
        Assert(q.Responses==0&&q.Sent==null&&q.Played==0&&q.NeedsSearch,
            "只收到请求不提示成功，也不向观众发送排队成功回复");
        var first=q.BeginWork(now+2)!;
        ResultRow[] ranked=[other,b,a];
        int picked=Versions.Choose(ranked,Versions.SearchWord(first),q.Rules,first.Target,out decision);
        List<string> replies=[];q.ReplyOut=replies.Add;
        q.Finish(first,pad,new(Delivery.Sent,"模拟",ranked[picked].Song){Selected=ranked[picked].Selection},now+10);
        Assert(q.Sent?.Item.Id==first.Id&&q.Played==0&&replies.Single().Contains("点歌成功：样例甲 · 测试乙"),
            "可直接安排下一首时只搜一次，成功提示含所选歌名和实际歌手");
        var second=q.BeginWork(now+11)!;
        Assert(q.LookupOnly&&q.Busy==second.Id&&q.Snapshot().Busy==0&&q.BeginWork(now+12)==null&&q.Conflicts(second).Contains(other.Song),
            "B 等待换曲时立即查 C，查歌不写点击标识，不重入，查重包含 B");
        var fallback=new ResultRow(new("样例乙（现场）","歌手丙",195),"专辑丙");
        int indexC=Versions.Choose([fallback],second.Text,q.Rules,null,out _);
        Outcome Found(ResultRow r)=>new(Delivery.Preview,"已找到",r.Song){Selected=r.Selection};
        q.Finish(second,pad,Found(fallback),now+100);
        Assert(indexC==0&&q.Response.Contains("点歌成功：样例乙（现场） · 歌手丙")&&q.Response.Contains("第 2 位")&&
            q.List.Single().Label=="样例乙（现场） · 歌手丙"&&q.Sent?.Item.Id==first.Id&&!q.NeedsSearch&&replies.Count==2,
            "未准确匹配时，待播歌单与反馈显示首条实际版本，不拿关键词报成功");
        Assert(Bili.ShortReply(q.Response).Contains("样例乙（现场）")&&Bili.ShortReply(q.Response).Length<=20,
            "短弹幕优先保留实际歌名，遵守 20 字限制");
        q.Chat("13","观众丙","点歌 样例丙","100",now+115);
        var third=q.BeginWork(now+120)!;
        Assert(third.Text=="样例丙"&&q.LookupOnly&&q.Conflicts(third).Any(fallback.Song.Same),"第三首也立即搜，查重包括已选定的待播版本");
        q.Finish(third,pad,new(Delivery.NoMatch,"没找到"),now+130);
        Assert(!q.Response.Contains("点歌成功")&&q.Held.Count==0&&q.History[0].State=="已跳过"&&q.Sent?.Item.Id==first.Id,
            "搜不到直接跳过，不报成功，不撤回上一单");
        q.Observe(Playing(other.Song),now+1200);
        Assert(picked==0&&q.Played==1&&q.Playing?.Id==first.Id&&q.List.Single().Text=="样例乙"&&q.Auto,
            "只点歌名，多歌手取首位并确认起播，不阻塞下一单");
        var restored=Line.Open("100",new(),System.Text.Json.JsonSerializer.Deserialize<Archive>(System.Text.Json.JsonSerializer.Serialize(q.Snapshot())));
        var locked=restored.List.Single();
        Assert(locked.Target==fallback.Selection&&locked.Ready&&Versions.Choose([other],Versions.SearchWord(locked),q.Rules,locked.Target,out _)<0,
            "重启保留已找到的专辑和时长，排名变化不换歌");
        var dispatch=q.BeginWork(now+3000)!;
        Assert(dispatch.Id==second.Id&&!q.LookupOnly&&dispatch.Target==fallback.Selection,"B 开始后只接播 C 的指定版本");
        int nReplies=replies.Count;
        q.Finish(dispatch,other.Song,new(Delivery.Sent,"模拟",fallback.Song){Selected=fallback.Selection},now+3100);
        Assert(nReplies==replies.Count&&q.Plus.Stats.Accepted==3&&q.Plus.Stats.Started==1,"接播不二次报成功，接单和起播统计不翻倍");
        q=Ready();q.Observe(Playing(pad) with{Playing=false},now);
        q.Chat("15","观众","点歌 输入词","100",now);
        var read=q.BeginWork(now)!;
        Assert(q.LookupOnly&&Line.Open("100",new(),q.Snapshot()).Held.Count==0,"暂停期间能查歌，查歌中断重启不产生误加歌警告");
        q.Arm(false);q.Finish(read,pad,Found(a),now+1);
        Assert(!q.List.Single().Ready&&q.Responses==0&&q.BeginWork(now+2)==null,"中途关闭自动排队，丢弃迟到的结果且不报成功");
        q.Arm(true);read=q.BeginWork(now+3)!;
        q.Finish(read,pad,new(Delivery.Busy,"超时"),now+4);
        Assert(q.BeginWork(now+50)==null&&q.BeginWork(now+4000)?.Id==read.Id&&q.LookupOnly,"只读搜歌超时不误报成功，退避后重试");
        q=Ready();q.Chat("11","观众","点歌 样例甲","100",now);var failed=q.Begin(now)!;
        q.Finish(failed,pad,new(Delivery.NoMatch,"没有搜到歌曲"),now);
        Assert(q.Held.Count==0&&q.Count==0&&q.Chat("22","乙","点歌 样例甲","100",now+1)==null,
            "搜索失败不残留隐藏订单，不占用重复点歌名额");
        var old=q.Snapshot() with{Pending=[],Held=[new(failed,"历史版本待选",false,null)]};
        var migrated=Line.Open("100",new(),old);
        Assert(migrated.Count==0&&migrated.Held.Count==0&&migrated.History.First().State=="已跳过","旧待处理单移入历史，不再发送");
        var loose=new ResultRow(new("样例甲（现场版）","测试乙",210),"现场");
        Assert(Versions.Choose([loose,a],"样例甲",new(),null,out _)==0&&
            Versions.Choose([loose,b],"样例",new(),null,out _)==0,"搜索首条优先，不再给同名项加权");
        var legacy=JsonSerializer.Deserialize<Options>("{\"FirstFallback\":false,\"Gap\":8}")!;
        Assert(legacy.Gap==8&&Versions.Choose([loose],"样例甲",legacy,null,out _)==0&&
            Versions.Choose([loose],"样例甲",new(),b.Selection,out _)<0&&Versions.Choose([],"样例甲",new(),null,out _)<0,
            "忽略旧开关，仍保护已锁定的版本和空结果");
        Assert(Versions.Choose([loose with{Enabled=false},a],"样例",new(),null,out _)<0&&
            Versions.Choose([loose,a with{Hint="无版权"}],"样例甲",new(),null,out _)==0&&
            Versions.Choose([loose],"样例",new(Block:"现场"),null,out _)<0,"仅检查首条可播性，禁点和不可播仍拦截");
        var bad=Versions.Check([a with{Enabled=false},b with{Hint="暂无版权"},a with{Song=target with{Seconds=0}},a with{Hint="仅可试听"}],"样例甲",new(),null,null,[]);
        Assert(bad.All(row=>row.Error!="")&&Versions.Reason(a,new(Minutes:1))!=""&&Versions.Reason(a,new(Block:"样例"))!=""&&Versions.Reason(a,new())=="",
            "可用性预检：灰色按钮、版权提示、时长缺失、试听、超长及拦截词不放行");
        q=Ready();q.Chat("11","观众","点歌 样例甲","100",now);var item=q.Begin(now)!;
        q.Finish(item,pad,new(Delivery.Cancelled,"撤销"),now);q.Arm(false);
        Assert(q.ChooseVersion(item.Id,b)==null&&q.Held.Count==0&&q.List.Single().Exact?.Album=="专辑二"&&q.Plus.Stats.Accepted==1&&!q.Auto,
            "手动调整待播版本不会重复建单");
        q=Ready();q.Chat("11","观众","点歌 样例甲","100",now);item=q.Begin(now)!;q.Finish(item,pad,new(Delivery.Unknown,"不确定"),now);
        Assert(q.ChooseVersion(item.Id,a)!=null&&q.Unsafe,"提交结果不明时不允许靠选版本绕过核对");
        Line Idle(){
            var l=Ready();l.Configure(new(Standby:true,Quiet:10,Playlist:"备用甲"));
            l.Observe(Playing(pad,180),now);l.Standby(now+20000);return l;
        }
        q=Idle();item=q.Begin(now+21000)!;q.Finish(item,pad,new(Delivery.Unknown,"模拟"),now+22000);
        q.ArchiveInterrupted();q.Arm(true);
        Assert(!q.Unsafe&&q.Count==0&&q.Begin(now+23000)==null,"备用歌已尝试提交但回执不明确，不会重发");
        q=Idle();item=q.Begin(now+21000)!;q.Chat("22","乙","点歌 观众乙曲","100",now+22000);
        Assert(!q.StandbyAllowed&&q.Responses==0&&q.Visible.Single().From=="乙","R5 搜索中的候补让位，不虚报第 2 位");
        q.Chat("22","乙","我的点歌","100",now+22500);
        Assert(q.Response.Contains("第1位"),"R5 交接期间查单位置和接单提示一致");
        List<string> sent=[];q=Ready();q.ReplyOut=sent.Add;
        void Add(string key)=>q.Chat("22","乙","点歌 "+key,"100",now);
        Add("待移除");q.Edit(q.List.Single().Id,"remove");Add("重复单");q.Finish(q.Begin(now),pad,new(Delivery.Duplicate,"模拟"),now+100);
        Add("失败单");q.Finish(q.Begin(now+3000),pad,new(Delivery.NoMatch,"模拟"),now+4000);
        Assert(sent.Count==3&&sent.Any(x=>x.Contains("已移除"))&&sent.Any(x=>x.Contains("重复点歌，已跳过"))&&sent.Any(x=>x.Contains("已跳过")),
            "移除、去重和搜索失败各回复一次");
        q.Chat("22","乙","查歌","100",now+6000);
        Assert(q.Response.Contains("已跳过")&&q.Response.Contains("#")&&sent.Count==3,"查单可见已跳过，无重复通知");
        q.Chat("23","丙","查歌","100",now+6000);
        Assert(q.Response.Contains("暂无点歌"),"R6 查单不返回其他人的记录");
        var pending=new ReplyBacklog();
        foreach(string word in new[]{"甲","甲","乙","丙","丁","戊"})pending.Add(word,now);
        Assert(pending.Status=="待发 4 · 尝试发送 0 · 跳过 1 · 合并 1"&&pending.Take(now)=="甲"&&pending.Take(now+60001)==null&&
            pending.Status=="待发 0 · 尝试发送 1 · 跳过 4 · 合并 1","R6 待发送、尝试、合并、限频和超时丢弃单独统计");
        var bank=new LrcBank(Program.Home);
        bank.Import("[00:01.00]测试甲栏\n[00:01.000]测试乙栏\n[00:01.000]测试乙栏\n[00:02]测试丙栏","样例甲","测试甲");
        Assert(bank.Frame(Playing(target),new(Lyrics:true)) is {Current:"测试甲栏 ／ 测试乙栏",Next:"测试丙栏"},"R7 同毫秒双语合并且相同内容去重");
        Assert(bank.Frame(Playing(target),new(Lyrics:true,FirstLineOnly:true)) is {Current:"测试甲栏",Next:"测试丙栏"}&&
            bank.Frame(Playing(target),new(Lyrics:true))?.Current=="测试甲栏 ／ 测试乙栏","R7 单行与双行随时切换，不改写本地歌词");
        GiftAndRunTests();
        var db=MakePlaylist();
        var sha=SHA256.HashData(File.ReadAllBytes(db));var names=PlaylistReader.Lists(db);var songs=PlaylistReader.Playlist(db,"2");
        Assert(names.Length==2&&names.Single(x=>x.Id=="2").Count==3&&songs.Lines.SequenceEqual(["示例乙｜歌手乙","示例甲｜歌手甲"])&&songs.Ignored==1,"实际 SQLite 模拟歌单按 position 取序，忽略重复且不混入其他歌单");
        Assert(sha.SequenceEqual(SHA256.HashData(File.ReadAllBytes(db)))&&!File.Exists(db+"-journal"),"只读导入前后模拟歌单库 SHA256 一致");
        RequestPolicyTests(songs.Lines[0]);
        bool malformed=false;try{PlaylistReader.Playlist(db,"bad");}catch(InvalidDataException){malformed=true;}
        Assert(malformed&&PlaylistReader.Prepare(Enumerable.Range(1,320).Select(i=>new Song("测试"+i,"甲"))).Lines.Length==300,
            "只接受有效歌单编号，最多导入 300 首");
    }
    static void RequestPolicyTests(string imported){
        long now=Environment.TickCount64;
        var q=Line.Open("100",new());
        string? Ask(string text,string uid="11")=>q.Chat(uid,"观众"+uid,text,"100",now);
        var song=new Song("模拟甲","样本乙",180);
        var artist2=song with{Artist="样本丙"};
        Assert(Ask("点歌 模拟甲")==null&&q.List.Single().Text==song.Title,"默认仅输入歌名就能点歌，无身份要求");
        string word=Versions.SearchWord(q.List[0]);
        Assert(Versions.Choose([new(song,"甲")],word,q.Rules,null,out _)==0&&
            Versions.Choose([new(song,"甲"),new(artist2,"乙")],word,q.Rules,null,out _)==0,
            "歌手选填，唯一或多条可用同名版本均选搜索首位");
        var live=song with{Title="模拟甲（现场版）"};
        Assert(q.ChooseVersion(1,new(live,"示例专辑"))==null&&q.BanText(q.List[0])==live.Title+" "+live.Artist,
            "禁点预览展示锁定曲目，不使用之前的搜索词");
        Assert(q.Restrict(1,false).Contains("已禁点")&&q.Count==0&&q.Rules.Excluded(live.Title,live.Artist)&&
            !q.Rules.Excluded(song.Title,song.Artist)&&!q.Rules.Excluded(live.Title,artist2.Artist)&&
            Ask("点歌 模拟甲（现场版） | 样本乙","12")=="这首歌不符合点歌规则"&&Ask("点歌 模拟甲","12")==null,
            "禁点锁定版本不会误伤原歌，已禁版本不能重收");
        q=Line.Open("100",new(Gap:0,DenySongs:"模拟甲"));
        q.Configure(new(Catalog:"123456 | 模拟甲 | 样本乙"));
        Assert(new[]{"模拟甲","模拟甲 | 样本乙","模拟甲｜样本乙","ID:123456"}.All(x=>Ask("点歌 "+x)=="这首歌不符合点歌规则")&&
            q.Count==0&&q.Held.Count==0&&q.Plus.Stats.Accepted==0,"禁歌在收单前拦截：歌名、两种分隔符、登记编号");
        Assert(Ask("点歌 第一首")==null&&Ask("点歌 第二首")==null&&q.Edit(2,"top")&&Ask("撤回点歌")==null&&
            q.List.Single().Id==1&&q.Response.EndsWith("#2"),"置顶不影响撤回最近一单");
        q=Line.Open("100",new(Gap:0,PerUser:3));
        Ask("点歌 第一首");Ask("点歌 第二首");Ask("点歌 第三首");q.Edit(3,"top");
        q.Arm(true);q.Observe(new(true,true,song,10,180,""),now);
        var busy=q.Begin(now+1);
        Assert(busy?.Id==3&&Ask("取消点歌")!=null&&q.Response.Contains("正在提交")&&q.List.Select(t=>t.Id).SequenceEqual([3,1,2]),
            "最近一单已在提交时，拒绝撤回，不误撤更早订单");
        q=Line.Open("100",new());q.Configure(new(Standby:true,Quiet:10,Playlist:imported));
        q.Arm(true);now=Environment.TickCount64;q.Observe(new(true,true,song,160,180,""),now);
        q.Standby(now+20000);
        string query=Versions.SearchWord(q.List.Single());
        bool Match(string title,string artist)=>Versions.Choose([new(new(title,artist,180),"模拟")],query,q.Rules,null,out _)>=0;
        Assert(Versions.PlayerQuery(query)=="示例乙 歌手乙"&&Match("示例乙","歌手乙")&&!Match("歌手乙","示例乙")&&
            !Match("示例乙 歌手乙","其他人"),"导入歌单进入备用流程后仍按标题、歌手分别匹配");
    }
    static void GiftAndRunTests(){
        using var feed=new Bili{Real="100",Id="100"};
        feed.Accept("""{"kaWatch":"ready"}""");
        var q=Line.Open("100",new(Gap:0));
        feed.OnPresent=p=>q.Gift(p);
        var missing=JsonSerializer.SerializeToElement(new{cmd="SEND_GIFT",data=new{roomid=100,ruid=12,giftName="小花",giftId=88,num=2}});
        if(RoomNotes.GiftLabel(missing,"100","12") is { } label)q.LearnOnly(label.Name,label.Id);
        Assert(RoomNotes.Decode(missing,"100","12")==null&&q.Plus.Learned.Single().Units==0&&q.Plus.Stats.Gifts==0&&RoomNotes.GiftLabel(missing,"101","12")==null,
            "礼物缺少交易标识只学习，不入账，不跨房识别");
        feed.OnBroadcast=(live,why)=>{if(live==true)q.OpenRun("直播中");else if(live==false)q.Settle("收到下播事件");};
        using var start=JsonDocument.Parse("""{"cmd":"LIVE","roomid":"100"}""");
        using var end=JsonDocument.Parse("""{"cmd":"PREPARING","roomid":"100"}""");
        void Signal(JsonElement root){if(RoomNotes.LiveState(root,"100","10") is bool state)feed.ReportBroadcast(state,"模拟消息");}
        Signal(start.RootElement);
        var key=q.Plus.Current!.Key;Signal(start.RootElement);
        Assert(q.Plus.Current.Key==key&&RoomNotes.LiveState(end.RootElement,"101","11")==null,"开播只开一场，不接受其他房间的下播事件");
        PublicNotice Gift(string id,int units,string name,int gid){
            var msg=JsonSerializer.SerializeToElement(new{cmd="SEND_GIFT",data=new{tid=id,uid=91,roomid=100,ruid=12,uname="测试人",giftName=name,giftId=gid,num=units}});
            return RoomNotes.Decode(msg,"100","12")!;
        }
        feed.Incoming(Gift("a",2,"小花",88));feed.Incoming(Gift("a",2,"小花",88));
        Assert(q.Plus.Stats.Gifts==2&&q.Plus.Learned.Single().Id=="88"&&q.Plus.Learned.Single().Units==2,"自动识别礼物 ID 和名称，同笔只统计一次");
        feed.Incoming(Gift("b",2,"星星",99));feed.Incoming(Gift("c",3,"小花",77));
        Assert(q.Plus.Stats.Gifts==7&&q.Plus.Learned.Count==3,"同名不同 ID 分开记录，累计计数正确");
        feed.Incoming(Gift("d",1,"小花",77));feed.Incoming(Gift("e",1,"星星",99));
        var unknown=Gift("f",1,"新礼物",1000);feed.Incoming(unknown);
        Assert(q.Plus.Stats.Gifts==10&&q.Plus.Learned.First().Name=="新礼物"&&q.Plus.Current.Stats.Gifts==10,"所有有效礼物计入本场与累计统计");
        q.Configure(q.Features with{LearnGifts=false});feed.Incoming(unknown);
        Assert(q.Plus.Stats.Gifts==10&&!q.Features.Gated,"切换礼物记录不重计，且不改变点歌身份门槛");
        q.Chat("91","测试人","点歌 例子甲","100",1);q.Chat("91","测试人","取消点歌","100",2);
        q.Chat("91","测试人","我的点歌","100",3);
        Assert(q.Response.Contains("已撤回")&&q.Count==0,"R6 观众可查询已撤回订单");
        Signal(end.RootElement);Signal(end.RootElement);
        var recap=q.Plus.Finished.Single();
        Assert(q.Plus.Current==null&&recap.Accepted==1&&recap.Dropped==1&&recap.Gifts==10&&q.Plus.Stats.Gifts==10,"重复下播只结算一次，保留准确的接单、撤回与礼物数");
        var home=Path.Combine(Program.Home,"report-test");
        var shelf=new Shelf(home);shelf.Save(q);
        var restored=shelf.Load("100",new());
        var file=Reports.PathOf(home,"100",key);
        var csv=File.ReadAllText(file);
        Assert(restored.Plus.Outbox.Count==0&&restored.Plus.Finished.Single().Key==key&&csv.Contains("小花 #88")&&
            csv.Contains("开场未结,结算未结"+Environment.NewLine)&&!csv.Contains("100/u/"),"结算自动写 CSV，重开后可查，不包含 UID 键");
        var previous=new Line();
        previous.Gift(new("legacy1","87","甲","旧礼物",1));
        var doc=JsonSerializer.SerializeToNode(previous.Snapshot(),Program.Json)!.AsObject();
        var edition=doc["plus"]!.AsObject();
        foreach(var name in new[]{"learned","current","finished","outbox"})edition.Remove(name);
        var old=Line.Open("local",new(),doc.Deserialize<Archive>(Program.Json));
        Assert(!old.Gift(new("legacy1","87","甲","旧礼物",1))&&old.Plus.Stats.Gifts==1&&!old.Features.Gated,"兼容旧版存档的累计统计和礼物去重");
        restored.OpenRun("手动开场");
        Assert(restored.Plus.Current!.Stats.Accepted==0&&restored.Plus.Stats.Accepted==1&&restored.Plus.Current.Key!=key,"新场清零本场计数，不清累计");
    }
    [DllImport("winsqlite3.dll")] static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)]string name,out nint db,int flags,nint vfs);
    [DllImport("winsqlite3.dll")] static extern int sqlite3_exec(nint db,[MarshalAs(UnmanagedType.LPUTF8Str)]string sql,nint callback,nint data,nint error);
    [DllImport("winsqlite3.dll")] static extern int sqlite3_close(nint db);
    static string Fixture=>Path.Combine(Program.Home,"test-list.db");
    static string MakePlaylist(){
        if(!Program.IsCheck||File.Exists(Fixture))throw new InvalidOperationException("仅允许新建隔离测试库");
        if(sqlite3_open_v2(Fixture,out var db,6,0)!=0)throw new IOException("模拟库创建失败");
        try{
            const string sql="""
                CREATE TABLE playlists(id INTEGER PRIMARY KEY,name TEXT);
                CREATE TABLE playlist_tracks(playlist_id INTEGER,track_id INTEGER,position INTEGER);
                CREATE TABLE tracks(id INTEGER PRIMARY KEY,title TEXT,artist TEXT,duration_seconds REAL);
                INSERT INTO playlists VALUES (1,'其他歌单'),(2,'离线歌单');
                INSERT INTO tracks VALUES(5,'示例甲','歌手甲',200),(6,'示例乙','歌手乙',220),(7,'示例甲','歌手甲',200),(8,'其他','其他',100);
                INSERT INTO playlist_tracks VALUES (2,5,2),(2,6,1),(2,7,3),(1,8,1);
                """;
            if(sqlite3_exec(db,sql,0,0,0)!=0)throw new IOException("模拟歌单数据写入失败");
        }finally{sqlite3_close(db);}
        return Fixture;
    }
}

// Detached events for the actual Desk handler. This entry never navigates, opens a message socket or reads a live account.
internal sealed partial class Desk {
    internal void DiagnosticBroadcast(bool? live){
        if(!Program.IsCheck||q.Scope!="local")throw new InvalidOperationException();
        room.Id=room.Real=q.Scope;room.Status="监听中";room.ReportBroadcast(live,"直播事件");
    }
}
