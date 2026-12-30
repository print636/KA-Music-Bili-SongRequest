using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;
namespace KADesk;

// Only incoming public room events in the helper's own BiliWeb view. No connection/authentication packets are saved.
internal sealed record PublicNotice(string Uid,string Name,string Text,string Id,Badge Proof,Present? Gift=null);
internal static class RoomNotes {
    static JsonElement Field(JsonElement el,string key)=>el.ValueKind==JsonValueKind.Object&&el.TryGetProperty(key,out var value)?value:default;
    static JsonElement At(JsonElement el,int n)=>el.ValueKind==JsonValueKind.Array&&el.GetArrayLength()>n?el[n]:default;
    static string Val(JsonElement el)=>el.ValueKind is JsonValueKind.Number or JsonValueKind.String?el.ToString():"";
    static string Text(JsonElement el,string k)=>Val(Field(el,k));
    static int Num(JsonElement el)=>int.TryParse(Val(el),out var n)?n:0;
    public static PublicNotice? Decode(JsonElement doc,string room,string anchor){
        var kind=Text(doc,"cmd").Split(':')[0];var d=Field(doc,"data");
        var inRoom=Text(d,"roomid");if(inRoom=="")inRoom=Text(d,"room_id");
        if(inRoom!=""&&inRoom!="0"&&inRoom!=room)return null;
        if(kind=="SEND_GIFT"){
            string uid=Text(d,"uid"),name=Line.Clean(Text(d,"uname"),30),gift=Line.Clean(Text(d,"giftName"),30);
            string tid=Text(d,"tid");if(tid is "" or "0")tid=Text(d,"biz_id");
            string target=Text(d,"ruid");int units=Num(Field(d,"num"));
            if(target!=""&&target!="0"&&target!=anchor||!Options.Uid(uid)||tid is "" or "0"||units<=0||gift=="")return null;
            string gid=Text(d,"giftId");if(!Options.Uid(gid))gid=Text(d,"gift_id");
            var present=new Present(uid+":"+tid,uid,name,gift,units,Options.Uid(gid)?gid:"");
            return new(uid,name,"",tid,new(),present);
        }
        if(kind!="DANMU_MSG")return null;
        var info=Field(doc,"info");var author=At(info,2);var flags=At(info,0);
        string who=Val(At(author,0)),user=Line.Clean(Val(At(author,1)),30);
        string body=Line.Clean(Val(At(info,1)),600);
        if(body.Length==0)return null;
        var medal=At(info,3);var badge=Field(Field(At(flags,15),"user"),"medal");
        var targetUid=Val(At(medal,12));if(targetUid=="")targetUid=Text(badge,"ruid");
        var targetRoom=Val(At(medal,3));
        bool same=(Options.Uid(targetUid)&&Options.Uid(anchor))?targetUid==anchor:targetRoom!=""&&targetRoom==room;
        int level=same?Math.Clamp(Math.Max(Num(At(medal,0)),Num(Field(badge,"level"))),0,120):0;
        int guard=Num(At(info,7));
        if(guard is not (1 or 2 or 3))guard=same?Math.Max(Num(At(medal,10)),Num(Field(badge,"guard_level"))):0;
        string messageId=Text(doc,"msg_id");
        if(messageId is "" or "0"){
            var stamp=Val(At(flags,4));var nonce=Val(At(flags,5));
            messageId=stamp!=""&&nonce!=""?who+":"+stamp+":"+nonce+":"+body:"";
        }
        return new(who,user,body,messageId,new(guard,level));
    }
    public static (string Name,string Id)? GiftLabel(JsonElement doc,string room,string anchor){
        if(Text(doc,"cmd").Split(':')[0]!="SEND_GIFT")return null;
        var d=Field(doc,"data");
        var rid=Text(d,"roomid");if(rid=="")rid=Text(d,"room_id");
        var target=Text(d,"ruid");
        if(rid!=""&&rid!="0"&&rid!=room||target!=""&&target!="0"&&target!=anchor)return null;
        var name=Line.Clean(Text(d,"giftName"),30);
        var gid=Text(d,"giftId");if(!Options.Uid(gid))gid=Text(d,"gift_id");
        return name==""?null:(name,Options.Uid(gid)?gid:"");
    }
    public static bool? LiveState(JsonElement doc,string room,string shortId){
        var cmd=Text(doc,"cmd");if(cmd is not ("LIVE" or "PREPARING"))return null;
        string id=Text(doc,"roomid");if(id=="")id=Text(doc,"room_id");
        if(id=="")id=Text(Field(doc,"data"),"roomid");
        if(id!=""&&id!=room&&id!=shortId)return null;
        return cmd=="LIVE";
    }
    public static void Read(ReadOnlySpan<byte> data,Action<JsonElement> onJson,int depth=0){
        if(depth>2||data.Length>2_000_000)return;
        int count=0;
        while(data.Length>=16&&++count<=512){
            int len=BinaryPrimitives.ReadInt32BigEndian(data),head=BinaryPrimitives.ReadUInt16BigEndian(data[4..]);
            int encoding=BinaryPrimitives.ReadUInt16BigEndian(data[6..]),op=BinaryPrimitives.ReadInt32BigEndian(data[8..]);
            if(head<16||len<head||len>data.Length)return;
            var body=data[head..len];data=data[len..];
            if(op!=5)continue;
            if(encoding is 2 or 3){
                using var input=new MemoryStream(body.ToArray());
                using Stream packed=encoding==3?new BrotliStream(input,CompressionMode.Decompress):new ZLibStream(input,CompressionMode.Decompress);
                using var output=new MemoryStream();byte[] tmp=new byte[8192];int n;
                while((n=packed.Read(tmp))>0){if(output.Length+n>2000000)return;output.Write(tmp,0,n);}
                Read(output.GetBuffer().AsSpan(0,(int)output.Length),onJson,depth+1);
            }else if(encoding is 0 or 1&&body.Length<=256000){
                try{using var doc=JsonDocument.Parse(body.ToArray());onJson(doc.RootElement);}catch(JsonException){}
            }
        }
    }
}
// Keep reply limits independent of the page; no user text is exposed to the overlay.
internal sealed class ReplyBacklog {
    readonly Queue<(string Text,long Added)> items=new();
    int limited,merged,attempts;
    public string Status=>$"待发 {items.Count} · 尝试发送 {attempts} · 跳过 {limited} · 合并 {merged}";
    public void Expire(long now){
        while(items.Count>0&&now-items.Peek().Added>60000){items.Dequeue();limited++;}
    }
    public void Add(string text,long now){
        Expire(now);
        if(text=="")return;
        if(items.Any(x=>x.Text==text)){merged++;return;}
        if(items.Count>=4){limited++;return;}
        items.Enqueue((text,now));
    }
    public string? Take(long now){
        Expire(now);
        if(items.Count==0)return null;
        attempts++;return items.Dequeue().Text;
    }
}
internal sealed partial class Bili {
    public bool AdvancedMode;
    public string Anchor="",EventHint="等待弹幕";
    public Action<Present>? OnPresent;
    public Action<string,string>? OnLabel;
    public Badge? CurrentProof {get;private set;}
    readonly HashSet<string> roomSockets=new();
    CoreWebView2DevToolsProtocolEventReceiver? sockets,frames;
    public Action<bool?,string>? OnBroadcast;
    public bool? Live {get;private set;}
    bool wire;
    int liveSignal;
    long lastWire,witnessed,pageEcho;
    public string SignalWarning {get;private set;}="";
    public void ReportBroadcast(bool? live,string source){
        liveSignal++;Live=live;
        OnBroadcast?.Invoke(live,source);
    }
    void Witness(bool phrase){
        long now=Environment.TickCount64;
        if(phrase&&pageEcho==0)pageEcho=now;
        if((!wire||now-lastWire>3000)&&witnessed==0)witnessed=now;
        if(witnessed!=0&&AdvancedMode){
            SignalWarning="收到弹幕了，暂时无法确认点歌人身份。";
            Fresh=false;
        }
    }
    internal void CheckWire(long now){
        if(!Online||!AdvancedMode)return;
        bool missed=pageEcho!=0&&Testing&&now-pageEcho>3500;
        if(!missed&&(witnessed==0||now-witnessed<12000))return;
        if(missed)StopTest("未通过：看到了测试词，但没收到身份信息。请重连再试。");
        SignalWarning="无法核对观众身份，已暂停接收点歌。请重新连接。";
        EventHint=SignalWarning;Fresh=false;wire=false;pageEcho=witnessed=0;
        Failure(SignalWarning);
    }
    async Task Listen(CoreWebView2 web,int v){
        if(Program.IsCheck)return;
        try{
            sockets=web.GetDevToolsProtocolEventReceiver("Network.webSocketCreated");
            frames=web.GetDevToolsProtocolEventReceiver("Network.webSocketFrameReceived");
            sockets.DevToolsProtocolEventReceived+=(_,e)=>{
                if(v!=version)return;
                try{
                    using var row=JsonDocument.Parse(e.ParameterObjectAsJson);var p=row.RootElement;
                    if(Uri.TryCreate(p.GetProperty("url").GetString(),UriKind.Absolute,out var u)&&u.Scheme=="wss"&&
                        (u.Host.EndsWith(".chat.bilibili.com",StringComparison.OrdinalIgnoreCase)||u.Host=="chat.bilibili.com")&&
                        u.AbsolutePath.StartsWith("/sub",StringComparison.Ordinal))roomSockets.Add(p.GetProperty("requestId").ToString());
                }catch{}
            };
            frames.DevToolsProtocolEventReceived+=(_,e)=>{
                if(v!=version||!Online)return;
                try{
                    if(!RoomPage(web.Source))return;
                    var json=e.ParameterObjectAsJson;if(json.Length>2800000)return;
                    using var row=JsonDocument.Parse(json);var p=row.RootElement;
                    if(!roomSockets.Contains(p.GetProperty("requestId").ToString()))return;
                    var frame=p.GetProperty("response");if(frame.GetProperty("opcode").GetDouble()!=2)return;
                    var payload=frame.GetProperty("payloadData").GetString();if(string.IsNullOrEmpty(payload))return;
                    RoomNotes.Read(Convert.FromBase64String(payload),doc=>{
                        if(RoomNotes.LiveState(doc,Real,Id) is bool live){ReportBroadcast(live,"直播事件");return;}
                        var x=RoomNotes.Decode(doc,Real,Anchor);
                        if(x!=null)Incoming(x);
                        else if(!Testing&&RoomNotes.GiftLabel(doc,Real,Anchor) is { } label)OnLabel?.Invoke(label.Name,label.Id);
                    });
                }catch{EventHint="未能读取本次互动";}
            };
            await web.CallDevToolsProtocolMethodAsync("Network.enable","{}");
            if(v==version)EventHint="等待直播间的弹幕或礼物";
        }catch{EventHint="暂时无法核对观众身份";}
    }
    void ResetWire(){
        roomSockets.Clear();wire=false;lastWire=witnessed=pageEcho=0;SignalWarning="";Live=null;nextLiveCheck=0;sockets=null;frames=null;CurrentProof=null;
        EventHint="等待连接直播间";
    }
    public void Incoming(PublicNotice x){
        if(!Online)return;
        EventHint="上次互动 "+DateTime.Now.ToString("HH:mm:ss");
        if(x.Gift!=null){if(!Testing)OnPresent?.Invoke(x.Gift);return;}
        if(!AdvancedMode)return;
        wire=true;lastWire=Environment.TickCount64;witnessed=0;SignalWarning="";
        if(x.Text.StartsWith("【回】",StringComparison.Ordinal))return;
        Fresh=true;LastText=DateTime.Now.ToString("HH:mm:ss");lastBeat=Environment.TickCount64;Received++;
        if(!Regex.IsMatch(x.Text,"^(?:[!！#＃]?点歌|我的点歌|取消点歌|撤回点歌|查歌|查询点歌|暂停收歌|恢复收歌|暂停送歌|移除|置顶|下一首|切歌)")&&
           (alias==""||!x.Text.StartsWith(alias,StringComparison.Ordinal)))return;
        CurrentProof=x.Proof;
        try{Accept(JsonSerializer.Serialize(new{kaWatch="song",uid=x.Uid,name=x.Name,text=x.Text,id=x.Id}),true);}
        finally{CurrentProof=null;}
    }

    public bool Replies {get;private set;}
    string replyHint="还没开启自动回复";
    public string ReplyState=>Replies?replyHint+" ｜ "+pending.Status:replyHint;
    public int ReplyGap=15;
    long lastReply=-300000;
    int replyEpoch;
    bool sending;
    ReplyBacklog pending=new();
    public void ArmReplies(bool yes,string reason="已关闭"){
        Replies=yes&&Online&&!Testing&&!Program.IsCheck;pending=new();replyEpoch++;
        replyHint=Replies?"已开启，断开后自动关闭":reason;
    }
    internal static string ShortReply(string source){
        string text=Line.Clean(source,90);
        if(text.StartsWith("点歌成功：",StringComparison.Ordinal)){
            string reply="【回】"+text;
            if(reply.Length<=20)return reply;
            return reply[..(char.IsHighSurrogate(reply[18])?18:19)]+"…";
        }
        var split=text.LastIndexOf(" · ",StringComparison.Ordinal);
        if(split<0)return "";
        string who=Line.Clean(text[..split],4);
        who=Regex.Replace(who,@"[^\p{L}\p{N}_]","");
        if(who=="")who="听众";
        string rest=Line.Clean(text[(split+3)..],30);
        return Line.Clean("【回】"+who+" "+rest,20);
    }
    public void EnqueueReply(string text){
        if(!Replies||Program.IsCheck||!Online||Testing)return;
        pending.Add(ShortReply(text),Environment.TickCount64);
    }
    public async Task SendDue(){
        if(!Replies||Program.IsCheck||sending||!Online||Testing||view?.CoreWebView2 is not { } web||!RoomPage(web.Source))return;
        long now=Environment.TickCount64;
        pending.Expire(now);
        if(now-lastReply<1000L*ReplyGap||pending.Take(now) is not string next)return;
        int v=replyEpoch;
        lastReply=now;sending=true;
        try{
            var code=Program.Asset("reply.js").Replace("/*ARGS*/",JsonSerializer.Serialize(new{room=Real,shortId=Id,text=next}));
            var result=await web.ExecuteScriptAsync(code).WaitAsync(TimeSpan.FromSeconds(5));
            if(v!=replyEpoch)return;
            string state=JsonSerializer.Deserialize<string>(result)??"没找到弹幕发送按钮";
            if(state=="clicked")replyHint=DateTime.Now.ToString("HH:mm:ss")+" 已点发送，请到直播间查看";
            else ArmReplies(false,"已停发："+Line.Clean(state,50));
        }catch{if(v==replyEpoch)ArmReplies(false,"无法确认是否发出，已暂停回复");}
        finally{sending=false;}
    }
}
