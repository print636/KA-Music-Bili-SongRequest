using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
namespace KADesk;

internal static partial class Checks {
    static void NewChecks(){
        const string link="https://www.kugou.com/song/#album_audio_id=123456";
        const string table="123456|测试曲|测试者|180|专辑甲|https://t1.kugou.com/song.html?chain=fixture";
        var q=Line.Open("100",new(Gap:0));long n=Environment.TickCount64;
        q.Configure(new(Guard:2,Medal:8,Catalog:table));
        string? Say(string text,Badge? b=null,string uid="81")=>q.Chat(uid,"=演示",text,"100",n,b);
        Assert(Say("点歌 测试曲",new(3,7))!=null&&Say("点歌 测试曲",new(1,9),"")!=null&&q.Count==0,"身份不足或无 UID 不放行");
        var p=new Present("one","81","=演示","测试礼物",2);
        Assert(q.Gift(p)&&!q.Gift(p)&&q.Gift(p with{Id="two"})&&q.Plus.Stats.Gifts==4&&Say("点歌 曲目甲")== "不符合本直播间的点歌条件",
            "礼物交易去重，送礼不能绕过身份要求");
        Assert(Say("点歌 曲目甲",new(2,0))==null&&q.Count==1,"任一达标：提督可点歌");
        Say("取消点歌");Say("点歌 曲目乙",new(0,8));Assert(q.Count==1,"本房粉丝牌达标可点歌");
        Say("取消点歌");
        Assert(Say("点歌 ID:888888",new(1,8))!=null&&Say("点歌 "+link,new(1,8))==null,"拒绝未登记编号，已登记酷狗链接按编号入队");
        var t=q.List.Single();var song=new Song("测试曲","测试者",180);
        Assert(t.Exact!=null&&t.Text=="测试曲 测试者"&&t.Exact.Matches(song,"专辑甲")&&!t.Exact.Matches(song,"专辑乙")
            &&!t.Exact.Matches(song with{Seconds=120},"专辑甲")&&!t.Exact.Matches(song with{Artist="其他人"},"专辑甲"),"编号点歌校验歌名、歌手、时长、专辑");
        Say("取消点歌");Say("查歌");
        Assert(q.Response.Contains("已撤回")&&!q.Edit(t.Id,"remove"),"撤回结果可查询，订单不可再次移除");
        q.Configure(q.Features with{Any=false});
        Assert(Say("点歌 ID:123456",new(3,15))!=null&&Say("点歌 #123456",new(1,8))==null&&q.Count==1,"全部条件：身份同时满足才放行");
        var shelf=new Shelf(Path.Combine(Program.Home,"extras"));
        shelf.Save(q);q=shelf.Load("100",new());
        Assert(q.Index.Count==1&&q.List.Single().Exact==t.Exact&&!q.Gift(p)&&shelf.Load("101",new()).Index.Count==0,"去重表和精确曲目一起存档，不串房");
        var legacy=JsonSerializer.SerializeToNode(q.Snapshot(),Program.Json)!.AsObject();
        legacy.Remove("plus");var order=legacy["pending"]![0]!.AsObject();order.Remove("exact");
        var v2=Line.Open("100",new(),legacy.Deserialize<Archive>(Program.Json));
        Assert(!v2.Features.Gated&&v2.Count==1&&!v2.Auto,"读取 0.2 格式，不自动开启新功能或送歌");
        Assert(q.Edit(t.Id+1,"remove")&&q.Count==0,"主播可移除未送订单");
        var cfg=q.Features;bool invalid=false;
        try{q.Configure(cfg with{Catalog=table+"\n123456|另一个|歌手"});}catch(InvalidDataException){invalid=true;}
        Assert(invalid&&q.Features==cfg&&Say("点歌 https://www.kugou.com.invalid/song/123456",new(1,8))!=null,"冲突或仿冒链接不允许静默回退");
        Assert(Say("点歌 https://t1.kugou.com/song.html?chain=fixture",new(1,8))==null&&q.Count==1,"已登记的分享别名映射到同一曲目");
        var pad=new Song("垫乐","临时",100);
        q.Observe(new(true,true,pad,75,100,""),n);q.Arm(true);
        string notice="";q.ReplyOut=x=>notice=x;
        q.Finish(q.Begin(n),pad,new(Delivery.Sent,"模拟",song),n);
        Assert(q.Plus.Stats.Started==0&&notice=="","仅提交不计起播，不提前发播放反馈");
        q.Observe(new(true,true,song,1,180,""),n+25000);
        var stats=q.Plus.Stats;string csv=stats.Csv("100");
        Assert(stats.Accepted==5&&stats.Started==1&&stats.Dropped==4&&stats.Gifts==4&&stats.People.Count==1&&
            stats.Tracks[Line.Norm(t.Text)].Started==1&&notice.Contains("正在播放"),"确认换曲才统计起播、触发回复，按观众及曲目归并");
        Assert(csv.Contains("\"'=演示\"")&&!csv.Contains("100/u/")&&csv.Contains("曲目,1,"),"统计 CSV 处理公式前缀，不写 UID 及内部键");
        q.ResetStats();Assert(q.Plus.Stats.Accepted==0&&q.Plus.GiftIds.Contains("one")&&q.History.Count>0,"重置统计保留去重表和历史");
        var idle=new Line();
        idle.Configure(new(Standby:true,Quiet:15,Playlist:"备用甲\n备用乙"));n=Environment.TickCount64;
        var tail=new Media(true,true,pad,78,100,"");idle.Observe(tail,n);idle.Standby(n+40000);
        Assert(idle.Count==0,"自动排队未开，空队列不补歌");
        idle.Arm(true);idle.Standby(n+8000);idle.Observe(tail with{Position=1},n+30000);idle.Standby(n+31000);
        Assert(idle.Count==0,"空闲时间和临近换曲须同时满足");
        idle.Observe(tail,n+31000);idle.Standby(n+31000);var candidate=idle.Begin(n+31000);
        Assert(candidate?.Text=="备用甲"&&idle.StandbyAllowed,"仅临近换曲时准备一首备用歌");
        idle.Chat("82","用户乙","点歌 优先曲","100",n+32000);
        Assert(!idle.StandbyAllowed,"观众在搜索期间点歌，撤销备用提交许可");
        idle.Finish(candidate,pad,new(Delivery.Cancelled,"取消"),n+33000);
        Assert(idle.List.Single().Text=="优先曲","取消候选后保留观众订单");
        idle.Clear();idle.Standby(n+64000);candidate=idle.Begin(n+64000);
        Assert(candidate?.Text=="备用乙","备用歌单按顺序轮换");
        var fill=new Song("备用乙","歌手",120);
        idle.Finish(candidate,pad,new(Delivery.Sent,"模拟",fill),n+64000);
        idle.Observe(new(true,true,fill,0,120,""),n+86000);
        Assert(idle.Plus.Stats.Fallback==1&&idle.Plus.Stats.Started==0,"备用起播不占观众榜");
        var bank=new LrcBank(Program.Home);var on=new Extras(Lyrics:true);
        var l=bank.Import("[ti:测试曲]\n[ar:测试者]\n[offset:100]\n[00:01.2][00:05.100]第一行\n[00:03.00]第二行","","");
        var m=new Media(true,true,song,3,180,"");
        Assert(l.Count==3&&bank.Frame(m,on) is {Previous:"第一行",Current:"第二行",Next:"第一行",Index:1},"本地 LRC：标签、偏移、重复时间点、三行窗口");
        Assert(bank.Frame(m with{Position=1},on)?.Current==""&&bank.Frame(m,on with{Shift=2200})?.Index==2&&
            bank.Frame(m,new())==null&&bank.Frame(m with{Song=pad},on)==null,"歌词跟随时间跳转，微调可用，关闭或换曲无残留");
        bool refused=false;try{bank.Import("无时间标签","测试曲","测试者");}catch(InvalidDataException){refused=true;}
        Assert(refused&&new LrcBank(Program.Home).Frame(m,on)?.Index==1,"坏文件不覆盖原歌词");
        InteractionChecks();
    }
    static void InteractionChecks(){
        const string chat="""{"cmd":"DANMU_MSG:4","msg_id":"a","info":[[],"点歌 测试曲",[81,"测试"],[9,"牌","主播",100,0,0,0,0,0,0,3,1,555],[],0,0,2]}""";
        const string gift="""{"cmd":"SEND_GIFT","data":{"tid":"abc","uid":81,"uname":"甲","ruid":555,"roomid":100,"giftName":"测试礼物","num":2}}""";
        static PublicNotice? Read(string json,string anchor="555"){
            using var doc=JsonDocument.Parse(json);return RoomNotes.Decode(doc.RootElement,"100",anchor);
        }
        var x=Read(chat)!;
        Assert(x.Proof==new Badge(2,9)&&Read(chat,"666")?.Proof.Medal==0,"弹幕身份字段，异房粉丝牌不放行");
        Assert(Read(gift)?.Gift is {Units:2,Uid:"81"}&&Read(gift,"999")==null&&Read(gift.Replace("\"tid\"","\"missing\""))==null,"仅受理带交易标识、本房收礼人的礼物记录");
        static byte[] Packet(int code,byte[] data){
            byte[] arr=new byte[data.Length+16];
            BinaryPrimitives.WriteInt32BigEndian(arr,arr.Length);arr[5]=16;arr[7]=(byte)code;arr[11]=5;
            data.CopyTo(arr,16);return arr;
        }
        var plain=Packet(0,Encoding.UTF8.GetBytes(chat)).Concat(Packet(0,Encoding.UTF8.GetBytes(gift))).ToArray();
        foreach(int code in new[]{2,3}){
            using var target=new MemoryStream();
            using(Stream s=code==2?new ZLibStream(target,CompressionLevel.Fastest,true):new BrotliStream(target,CompressionLevel.Fastest,true))s.Write(plain);
            var notes=new List<PublicNotice?>();
            RoomNotes.Read(Packet(code,target.ToArray()),j=>notes.Add(RoomNotes.Decode(j,"100","555")));
            Assert(notes.Count==2&&notes[0]==x&&notes[1]?.Gift?.Units==2,"模拟压缩帧解析与合包，协议 "+code);
        }
        using var sim=new Bili{Real="100",Id="100",AdvancedMode=true};
        int count=0;Badge? found=null;
        sim.OnSong=(_,_,_)=>{count++;found=sim.CurrentProof;};
        sim.Accept("""{"kaWatch":"ready"}""");sim.Incoming(x);sim.Incoming(x);sim.Incoming(x with{Id="b",Text="【回】测试"});
        Assert(found==x.Proof&&sim.CurrentProof==null&&count==1,"同一消息只处理一次，自身回复不触发点歌，身份单次有效");
        sim.ArmReplies(true);sim.EnqueueReply("名字 · 正在播放");
        Assert(!sim.Replies&&Bili.ShortReply("名字 · 正在播放").StartsWith("【回】")&&Bili.ShortReply("甲 · "+new string('乙',60)).Length<=20,"诊断模式不能向直播间发送，短回复有前缀与字数上限");
    }
    static async Task ReplyFixture(CoreWebView2 web){
        if(await web.ExecuteScriptAsync("location.href==='about:blank'")!="true")throw new Exception("只允许在离线模拟页验证回复");
        await web.ExecuteScriptAsync("""
            document.body.insertAdjacentHTML('beforeend','<div class="chat-control-panel"><textarea class="chat-input"></textarea><button class="send-btn">发送</button></div>');
            window.testClicks=0;document.querySelector('.send-btn').onclick=()=>window.testClicks++;
        """);
        string js=Program.Asset("reply.js").Replace("/*ARGS*/","""{"room":"100","shortId":"10","text":"【回】测试 通过"}""");
        Assert(await web.ExecuteScriptAsync(js)!="\"clicked\"","回复脚本拒绝非目标房间");
        js=js.Replace("location.origin","'https://live.bilibili.com'").Replace("location.pathname","'/100'");
        await web.ExecuteScriptAsync(js);
        Assert(await web.ExecuteScriptAsync("testClicks===1&&document.querySelector('textarea.chat-input').value==='【回】测试 通过'")=="true",
            "本地假输入框和计数器验证回复按钮，不访问 B 站");
        await web.ExecuteScriptAsync(js);
        Assert(await web.ExecuteScriptAsync("testClicks===1")=="true","已有输入时保留草稿，不重复点按钮");
    }
}
