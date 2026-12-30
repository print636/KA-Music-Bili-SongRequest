using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace KADesk;

internal sealed record Options(int Gap=45,int PerUser=2,int Limit=30,int Minutes=12,string Block="",string Room="",
    string DenyIds="",string DenySongs="",string Staff="",bool RequireUid=false,bool RemoteSkip=false,
    int Retries=3,int Grace=40,int RepeatMinutes=10,bool Feedback=true,bool Reconnect=true,
    string AllowIds="",string Alias="")
{
    public Options Valid() => this with {
        Gap=Math.Clamp(Gap,0,3600), PerUser=Math.Clamp(PerUser,1,10),
        Limit=Math.Clamp(Limit,1,100), Minutes=Math.Clamp(Minutes,1,60),
        Block=Line.Clean(Block,400),Room=RoomNumber(Room) ?? "",
        DenyIds=Ids(DenyIds),Staff=Ids(Staff),AllowIds=Ids(AllowIds),DenySongs=Line.Clean(DenySongs,1500),
        Alias=ValidAlias(Alias)?(Alias??""):"",
        Retries=Math.Clamp(Retries,1,6),Grace=Math.Clamp(Grace,10,180),RepeatMinutes=Math.Clamp(RepeatMinutes,0,1440)
    };
    public static string? RoomNumber(string? raw){
        var m=Regex.Match(raw?.Trim()??"", @"^(?:(?:https?://)?live\.bilibili\.com/(?:blanc/)?)?([1-9]\d{0,17})/?(?:[?#].*)?$",RegexOptions.IgnoreCase);
        return m.Success?m.Groups[1].Value:null;
    }
    public static bool ValidAlias(string? raw)=>string.IsNullOrEmpty(raw)||
        Regex.IsMatch(raw,@"^[\p{L}][\p{L}\p{N}]{0,7}$")&&
        !new[]{"点歌","取消点歌","撤回点歌","查歌","我的点歌","查询点歌","暂停收歌","恢复收歌","暂停送歌","置顶","移除","切歌","下一首"}
        .Any(x=>raw.StartsWith(x,StringComparison.Ordinal)||x.StartsWith(raw,StringComparison.Ordinal));
    public static bool Uid(string? id)=>Regex.IsMatch(id??"", @"^[1-9][0-9]{0,20}$");
    public static string[] Tokens(string? value)=>Regex.Split(value??"", @"[,，、|；;\s]+").Where(x=>x!="").ToArray();
    static string Ids(string? s)=>string.Join(",",Tokens(s).Where(Uid).Distinct().Take(200));
    public bool Denied(string uid)=>Uid(uid) && Tokens(DenyIds).Contains(uid);
    public bool Allowed(string uid)=>!Denied(uid)&&(AllowIds==""||Tokens(AllowIds).Contains(uid)||Moderator(uid));
    public bool Moderator(string uid)=>Uid(uid)&&!Denied(uid)&&Tokens(Staff).Contains(uid);
    public bool Excluded(string title,string artist="")=>DenySongs.Split(new[]{'，',',','、',';','；','|'},StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)
        .Select(Line.Norm).Any(k=>k.Length>0&&(k==Line.Norm(title)||k==Line.Norm(title+artist)));
    // Check structured requests before admission as well as the final KA search result.
    public bool ExcludedRequest(string word,Pin? pin=null){
        if(pin!=null)return Excluded(pin.Title,pin.Artist);
        return Song.SplitRequest(word,out var title,out var artist)?Excluded(title,artist):Excluded(word);
    }
    public bool Blocked(string s)=>Block.Split(new[]{'，',',','、',';','；','|'},StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)
        .Any(k=>s.Contains(k,StringComparison.OrdinalIgnoreCase));
}
internal sealed record Song(string Title,string Artist,int Seconds=0){
    public string Key=>Line.Norm(Title)+"|"+Line.Norm(Artist);
    public bool Same(Song? other)=>other!=null && Line.Norm(Title)==Line.Norm(other.Title) &&
        (Seconds<=0||other.Seconds<=0||Math.Abs(Seconds-other.Seconds)<=Math.Max(6,Seconds*.04)) &&
        (string.IsNullOrWhiteSpace(Artist)||string.IsNullOrWhiteSpace(other.Artist)
          ? Seconds>0&&other.Seconds>0 : Line.Norm(Artist)==Line.Norm(other.Artist));
    public static Song Parse(string raw,string singer,int seconds){
        var name=raw.Trim();
        if(singer.Length>0)
            foreach(var sep in new[]{" - ","-","–","—",":","："}){
                string pre=singer+sep;
                if(name.StartsWith(pre,StringComparison.OrdinalIgnoreCase)){name=name[pre.Length..].Trim();break;}
            }
        return new(name,singer.Trim(),seconds);
    }
    public static bool SplitRequest(string word,out string title,out string artist){
        title=word;artist="";
        if(word.IndexOfAny(['|','｜'])<0)return false;
        var fields=word.Split(['|','｜'],StringSplitOptions.TrimEntries);
        if(fields.Length!=2||fields[0]==""||fields[1]=="")return false;
        title=fields[0];artist=fields[1];return true;
    }
    internal static string Forms(string s)=>Regex.Replace(s.Trim().Normalize(NormalizationForm.FormKC),@"\s+"," ").ToUpperInvariant();
    public int Score(string query){
        // The order of separated parts matters. Don't collapse a singer token into an unrelated title.
        var title=Line.Norm(Title);var artist=Line.Norm(Artist);var q=Line.Norm(query);
        if(title==""||q=="")return -1;
        if(query.Contains('|')||query.Contains('｜')){
            return SplitRequest(query,out var requested,out var singer)&&artist!=""&&
                Forms(requested)==Forms(Title)&&Forms(singer)==Forms(Artist)?1000:-1;
        }
        if(artist!=""&&(q==title+artist||q==artist+title)){
            foreach(Match sep in Regex.Matches(query,@"[\s\-－—/，,|｜]+")){
                var a=Line.Norm(query[..sep.Index]);var b=Line.Norm(query[(sep.Index+sep.Length)..]);
                if((a==title&&b==artist)||(b==title&&a==artist))return 1000;
            }
        }
        if(title!=q)return -1;
        if(Regex.IsMatch(query,@"[\s/|｜，,]")&&Forms(query)!=Forms(Title))return -1;
        return 1000;
    }
}
internal sealed record Media(bool Online,bool Playing,Song? Song,double Position,double Total,string Hint){
    [System.Text.Json.Serialization.JsonIgnore] public Guid Entry {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] public long SongId {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] public KaBridge.Receipt[]? Pending {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] public KaBridge.Receipt? Current {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] public KaBridge.Receipt? Removed {get;init;}
    public static Media Gone(string reason)=>new(false,false,null,0,0,reason);
}
internal sealed record Ticket(int Id,string User,string From,string Text,DateTime At,Pin? Exact=null){
    // Preserve the request and catalog constraints separately from KA's selected row.
    public Guid Order {get;init;}=Guid.NewGuid();
    public Pin? Found {get;init;}
    public bool AwaitingPriority {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] public Pin? Target=>Found??Exact;
    [System.Text.Json.Serialization.JsonIgnore] public bool Ready=>Found!=null||Exact?.Key=="manual";
    [System.Text.Json.Serialization.JsonIgnore] public string Label=>Ready&&Target is Pin p?p.Title+" · "+p.Artist:Text;
    [System.Text.Json.Serialization.JsonIgnore] public string Display=>Exact?.Key=="manual"&&Exact.Album!=""?Label+" / "+Exact.Album:Label;
}
internal enum Delivery { Sent, Preview, NoMatch, Busy, Unknown, Duplicate, Unavailable, Cancelled }
internal sealed record Outcome(Delivery Result,string Note,Song? Song=null){
    public Guid Entry {get;init;}
    public Pin? Selected {get;init;}
}
internal sealed record LogRow(string Time,string Message,string Kind);
internal sealed record Slot(Ticket Item,Song Song,string Before,Guid Entry=default,Guid Parent=default);
internal sealed record Review(Ticket Item,string Reason,bool Risk,Song? Song);
internal sealed record History(DateTime At,Ticket Item,string State,string Why,Song? Song=null);
internal sealed record Archive(string Scope,Options Rules,int Serial,Ticket[] Pending,Review[] Held,History[] History,
    Slot? Sent,int Busy,bool Receiving,int Played,Dictionary<string,DateTime>? Cooldown=null,Edition? Plus=null,Slot[]? Following=null);
internal sealed partial class Line {
    public string Scope {get;private set;}="local";
    public Options Rules = new();
    public bool Auto {get;private set;}
    public bool Receiving=true;
    public Media Now=Media.Gone("正在检查 KA Music");
    public List<Ticket> List {get;}=new();
    public List<LogRow> Logs {get;}=new();
    public List<Review> Held {get;}=new();
    public List<History> History {get;}=new();
    public Slot? Sent {get;private set;}
    public Ticket? Playing {get;private set;}
    public int Busy {get;private set;}
    public bool Checking {get;private set;}
    public int Played {get;private set;}
    readonly List<Slot> following=new();
    public IEnumerable<Slot> Queued=>Sent is Slot head?following.Prepend(head):Enumerable.Empty<Slot>();
    public Guid Tail=>following.LastOrDefault()?.Entry??Sent?.Entry??Guid.Empty;
    int InKA=>Sent==null?0:1+following.Count;
    public int Count=>List.Count+InKA;
    public IEnumerable<Ticket> Visible=>List.Where(t=>t.User!="idle"||StandbyAllowed);
    int AudienceCount=>Visible.Count()+InKA;
    public bool Unsafe=>Held.Any(x=>x.Risk);
    public int Session {get;private set;}
    public int Revision {get;private set;}
    public int Attempts {get;private set;}
    public string Response {get;private set;}="";
    public int Responses {get;private set;}
    public const int FeedbackMs=5000;
    public long ResponseUntil {get;private set;}
    public string Banner {get;private set;}="";
    public int RetryIn(long now)=>(int)Math.Max(0,Math.Ceiling((retryAt-now)/1000d));
    public int Newest=>serial;
    int serial,failedId;
    long retryAt,otherSince,lastSample,remainingMs,offlineSince;
    int timedOutSongs;
    bool advancing;
    string playingKey="";
    Guid playingEntry;
    bool restoring;
    readonly Dictionary<string,long> recent=new();
    readonly Dictionary<string,DateTime> stamps=new();
    public static string Clean(string? s,int len){
        if(string.IsNullOrWhiteSpace(s))return "";
        string safe=Regex.Replace(s,@"[\p{C}]+"," ").Trim();
        safe=Regex.Replace(safe,@"\s+"," ");
        return safe.Length<=len?safe:safe[..len];
    }
    public static string Norm(string? s)=>Regex.Replace((s??"").Normalize(NormalizationForm.FormKC).ToUpperInvariant(),@"[^\p{L}\p{N}]","");
    public void Log(string msg,string kind="info"){
        Logs.Insert(0,new(DateTime.Now.ToString("HH:mm:ss"),Clean(msg,165),kind));
        if(Logs.Count>60)Logs.RemoveAt(Logs.Count-1);
    }
    public void Touch()=>Revision++;
    public void SetReceive(bool active){
        Receiving=active;Touch();Log(active?"已恢复收歌":"已暂停收歌，排好的歌照常播");
    }
    // Keep the original state keys in saved queues and statistics.
    internal static string StateLabel(string state)=>state switch {
        "等候换曲"=>"已排为下一首", "已匹配"=>"已找到歌曲", "受限移除"=>"已按规则移除",
        "受限跳过"=>"不符合规则，已跳过", "重复跳过"=>"重复点歌，已跳过",
        "备用待送"=>"备用歌已排队", "备用让位"=>"优先播观众点的歌", "备用跳过"=>"已跳过备用歌",
        "未确认播放"=>"未能确认是否播放", "已指定版本"=>"已选版本", _=>state
    };
    void Record(Ticket item,string state,string why="",Song? song=null){
        Account(item,state);
        if(item.User is not ("idle" or "host")&&state is "已移除" or "已清空" or "受限移除" or "受限跳过" or "主播跳过" or "重复跳过" or "人工确认"){
            ReplyOut?.Invoke($"{item.From} · {StateLabel(state)} #{item.Id}");
        }
        History.Insert(0,new(DateTime.Now,item,state,Clean(why,140),song));
        if(History.Count>200)History.RemoveRange(200,History.Count-200);
        Touch();
    }
    public void ClearHistory(){History.Clear();Touch();Log("已清除点歌历史");}
    // Chat replies and the on-air notice have different lifetimes. A query or
    // playback update must not erase a request result before its five seconds end.
    Guid resultOrder;
    string notice="",resultNotice="";
    public string WidgetFeedback(long now,bool names=true)=>
        now>=ResponseUntil?"":resultNotice!=""?resultNotice:names?notice:"";
    public void Feedback(string text,string result="",Guid order=default){
        Responses++;Response=Clean(text,90);
        long now=Environment.TickCount64;
        if(result==""&&resultNotice!=""&&now<ResponseUntil)return;
        notice=Response;resultNotice=Clean(result,140);resultOrder=order;
        ResponseUntil=now+FeedbackMs;
    }
    void Failed(string from,string why)=>Feedback(from+" · "+why,$"{from}点歌失败：{why}");
    string Reject(string from,string why){
        Log(from+" · "+why,"warn");Failed(from,why);return why;
    }
    string DuplicateReason(Song? song,string fallback){
        if(song==null)return fallback;
        if(song.Same(Now.Song))return "这首歌正在播放";
        if(Queued.Any(x=>song.Same(x.Song)))return "这首歌已在队列里";
        if(Held.Any(x=>song.Same(x.Song)))return "这首歌还在等 KA 确认";
        if(Duplicates().Any(song.Same))return "这首歌刚播过";
        return fallback;
    }
    public Archive Snapshot()=>new(Scope,Rules,serial,List.ToArray(),Held.ToArray(),History.ToArray(),Sent,
        LockedId,Receiving,Played,new(stamps),Plus,following.ToArray());
    public static Line Open(string scope,Options fallback,Archive? data=null){
        var q=new Line{Scope=scope,Rules=(data?.Rules??fallback).Valid()};
        if(data==null)return q;
        if(scope!=data.Scope)throw new InvalidDataException("队列与房间不符");
        q.Plus=data.Plus??new();q.Index=TrackBook.Parse(q.Features.Catalog);
        q.Plus.Widget=(q.Plus.Widget??new WidgetStyle()).Valid();
        q.serial=data.Serial;q.Receiving=data.Receiving;q.Played=data.Played;
        q.History.AddRange(data.History.Take(200));q.List.AddRange(data.Pending);
        foreach(var old in data.Held){
            if(old.Risk)q.Held.Add(old);
            else q.Record(old.Item,"已跳过",old.Reason,old.Song);
        }
        foreach(var kv in data.Cooldown??new()){
            long age=(long)(DateTime.UtcNow-kv.Value).TotalMilliseconds;
            if(age>=0&&age<q.Rules.Gap*1000L){q.stamps[kv.Key]=kv.Value;q.recent[kv.Key]=Environment.TickCount64-age;}
        }
        // A process can exit after sending the request but before saving its receipt.
        if(data.Sent is Slot s){
            if(s.Entry==Guid.Empty)q.Hold(s.Item,"请检查 KA 是否已有这首歌",true,s.Song);
            else{
                q.Sent=s;q.following.AddRange(data.Following??[]);q.restoring=true;
            }
        }
        if(data.Busy!=0&&q.List.Find(x=>x.Id==data.Busy) is Ticket active)q.Hold(active,"上次操作中断，请检查 KA 是否已加歌",true);
        if(q.Unsafe)q.Banner="上次没收到加歌确认，请先检查 KA 播放列表，确认后点「继续排歌」";
        q.YieldStandby();
        q.Log($"已恢复 {q.Count} 首待播歌曲");
        return q;
    }
    public void Arm(bool on){
        if(on&&Unsafe){Banner="请先确认 KA 是否已加歌";return;}
        Auto=on; Session++;retryAt=lookupRetry=0;Attempts=failedId=lookupAttempts=lookupId=0;
        if(on){Banner="";timedOutSongs=0;LastViewer=Environment.TickCount64;}else YieldStandby();
        Log(on?"已开始排歌，按点歌顺序播放":"已暂停排歌，KA 继续播放");
    }
    void PlayerUnavailable(Ticket item,string reason){
        Stop(Clean(reason,90).TrimEnd('。')+"。处理后点「继续排歌」");
        if(item.User!="idle")Feedback(item.From+" · "+reason,$"{item.From}暂未排上：{reason}",item.Order);
    }
    public void Stop(string reason){Arm(false);Banner=reason;Log(reason,"warn");}
    public string? Chat(string uid,string name,string message,string room,long now,Badge? proof=null){
        if(Scope!="local"&&Scope!=room)return "房间不符";
        string text=Clean(message,600),from=Clean(name,30);
        if(from=="")from="匿名观众";
        bool reliable=Options.Uid(uid);
        string id=reliable?room+"/u/"+uid:room+"/n/"+from;
        if(Rules.Denied(uid)){Log(from+" · 已拦截黑名单 UID","warn");return "用户在黑名单";}
        string? Reply(string why){Feedback(from+" · "+why);Log(from+" · "+why);return why;}
        if(text is "我的点歌" or "查歌" or "查询点歌"){
            if(!reliable)return Reply("没认出账号，请看挂件");
            var pos=Queued.Select(x=>x.Item).Concat(Visible).Select((t,i)=>(t,i))
                .Where(x=>x.t.User==id).Select(x=>"#"+x.t.Id+" 第"+(x.i+1)+"位").ToList();
            if(pos.Count==0&&History.FirstOrDefault(x=>x.Item.User==id) is History last)
                pos.Add($"#{last.Item.Id} {StateLabel(last.State)}");
            Reply(pos.Count==0?"暂无点歌":string.Join(" / ",pos));return null;
        }
        if(Rules.Alias!=""&&text.StartsWith(Rules.Alias,StringComparison.Ordinal))
            text="点歌 "+text[Rules.Alias.Length..].TrimStart(' ',':','：');
        var m=Regex.Match(text,@"^[!！#＃]?点歌(?!测试)[\s:：]*([^\s].*)$");
        if(!m.Success)return null;
        if(!Receiving)return Reject(from,"暂不收歌");
        if(!Rules.Allowed(uid))return Reject(from,"仅限白名单点歌");
        if(!reliable && Rules.RequireUid)return Reject(from,"没读到 UID，无法点歌");
        if(CheckGate(uid,proof) is string refuse)return Reject(from,refuse);
        return Add(id,from,m.Groups[1].Value,now);
    }
    public string? Add(string who,string from,string keyword,long now){
        string text=Clean(keyword,600);
        bool host=who=="host";
        string Bad(string why)=>Reject(from,why);
        if(!Index.Resolve(ref text,out var pin,out var problem))return Bad(problem??"未找到编号");
        var key=Norm(text);
        if(text.Length>60||key.Length<1||text.Contains("://")||text.StartsWith("www.",StringComparison.OrdinalIgnoreCase))
            return Bad("请输入 1–60 字的歌名，可加歌手");
        if(Rules.Blocked(text)||Rules.ExcludedRequest(text,pin))return Bad("这首歌不符合点歌规则");
        if(Now.Song?.Score(text)==1000)return Bad("这首歌正在播放");
        if(Held.Any(x=>Norm(x.Item.Text)==key))return Bad("这首歌还在等 KA 确认");
        if(List.Any(t=>t.User!="idle"&&Norm(t.Text)==key) ||
           Queued.Any(x=>Norm(x.Item.Text)==key||x.Song.Score(text)==1000))return Bad("这首歌已在队列里");
        if(Count-List.Count(x=>x.User=="idle")>=Rules.Limit||Count+Held.Count>=300)return Bad("队列已满");
        if(!host){
            if(List.Count(t=>t.User==who)+Queued.Count(x=>x.Item.User==who)>=Rules.PerUser)return Bad("你的待播歌曲已满");
            if(recent.TryGetValue(who,out long at)&&now-at<Rules.Gap*1000L)return Bad("点得太快，请稍后再点");
            recent[who]=now;stamps[who]=DateTime.UtcNow;
            if(recent.Count>200)foreach(var k in recent.Where(x=>now-x.Value>3600000).Select(x=>x.Key).ToArray()){recent.Remove(k);stamps.Remove(k);}
        }
        var item=new Ticket(++serial,who,from,text,DateTime.Now,pin);
        LastViewer=now;YieldStandby();
        List.Add(item);Record(item,"已收到");Log(from+" 点了 "+text,"song");
        if(!Auto)Feedback($"{from} · 已收到 #{serial}，第 {AudienceCount} 位，等待搜歌");
        return null;
    }
    public Song[] Duplicates()=>History.Where(x=>(x.State is "已播放" or "人工确认") && x.Song!=null &&
        Rules.RepeatMinutes>0 && DateTime.Now-x.At<TimeSpan.FromMinutes(Rules.RepeatMinutes))
        .Select(x=>x.Song!).Concat(Held.Where(x=>x.Song!=null).Select(x=>x.Song!)).ToArray();
    void Hold(Ticket item,string reason,bool risk,Song? song=null){
        List.Remove(item);if(Sent?.Item.Id==item.Id)Sent=null;
        // Keep uncertain deliveries until the bridge confirms or the operator resumes.
        // Search misses are terminal: no hidden review queue and no duplicate lock.
        if(risk)Held.Add(new(item,reason,true,song));
        Record(item,risk?"未确认播放":"已跳过",reason,song);
        string msg=$"#{item.Id} {item.Text}：{reason}";
        if(risk)Stop(msg+"。检查 KA 后点「继续排歌」");else Log(msg,"warn");
        string status=risk?"没确认是否播放，已暂停排歌":"已跳过："+reason;
        Feedback($"{item.From} · #{item.Id} {status}",item.User=="idle"?"":
            risk?$"{item.From}的点歌未确认：{reason}":$"{item.From}点歌失败：{reason}");
        if(item.User is not ("idle" or "host"))ReplyOut?.Invoke(Response);
        if(Sent==null)otherSince=0;
    }
    public void ArchiveInterrupted(){
        if(Held.Count==0)return;
        foreach(var h in Held){
            Account(h.Item,"放弃确认");
            if(History.FirstOrDefault(x=>x.Item.Id==h.Item.Id)?.State!="未确认播放")
                Record(h.Item,"未确认播放",h.Reason,h.Song);
        }
        Held.Clear();Touch();
    }
    public static string UidOf(Ticket t)=>t.User.Contains("/u/")?t.User.Split('/')[^1]:"";
    public Ticket? TicketById(int id)=>List.Find(x=>x.Id==id)??Queued.FirstOrDefault(x=>x.Item.Id==id)?.Item??
        Held.Find(x=>x.Item.Id==id)?.Item??History.Find(x=>x.Item.Id==id)?.Item;
    // The panel and the actual restriction must refer to the same version, not the old search string.
    public string BanText(Ticket t){
        if(t.Target is Pin pin)return pin.Keyword;
        if(Queued.FirstOrDefault(x=>x.Item.Id==t.Id) is Slot s)return s.Song.Title+" "+s.Song.Artist;
        return Song.SplitRequest(t.Text,out var title,out var artist)?title+" "+artist:t.Text;
    }
    public string Restrict(int id,bool user){
        var t=TicketById(id);
        if(t==null||Busy!=0)return "列表有变化，请稍后再试";
        string target=BanText(t);
        var match=Rules with{DenySongs=target};
        if(user){
            string uid=UidOf(t);
            if(!Options.Uid(uid))return "没读到这位观众的 UID";
            if(Rules.Denied(uid))return "该 UID 已在黑名单";
            if(Options.Tokens(Rules.DenyIds).Length>=200)return "黑名单已满，请先到「规则」里移除一些 UID";
            Rules=(Rules with{DenyIds=Rules.DenyIds+","+uid}).Valid();
        }else{
            if(target.IndexOfAny([',','，','、',';','；','|'])>=0)return "歌名里有分隔符，请改用「规则」里的过滤词";
            if(Rules.ExcludedRequest(t.Text,t.Target)||Rules.Excluded(target))return "歌曲已在禁点列表";
            string deny=string.IsNullOrEmpty(Rules.DenySongs)?target:Rules.DenySongs+","+target;
            if(deny.Length>1500)return "禁点列表已满";
            Rules=Rules with{DenySongs=deny};
        }
        int n=0;
        foreach(var x in List.Where(x=>user?UidOf(x)==UidOf(t):match.ExcludedRequest(x.Text,x.Target)).ToArray()){
            List.Remove(x);Record(x,"受限移除");n++;
        }
        Touch();string msg=(user?"已屏蔽 UID":"已禁点这首歌")+$"，已移除 {n} 首待播歌曲";Log(msg);return msg;
    }
    void StartClock(long now){
        otherSince=offlineSince=0;
        remainingMs=(long)(1000*(Rules.Grace+(Now.Total>0?Math.Max(0,Now.Total-Now.Position):Rules.Minutes*60)));
        lastSample=now;advancing=Now.Playing;
    }
    void Pop(){
        Sent=following.FirstOrDefault();
        if(Sent!=null)following.RemoveAt(0);
    }
    void Removed(Ticket item,Song? song){
        Record(item,"已移除","主播删除",song);
        Log($"已删除 #{item.Id} {item.Label}");
        if(resultOrder==item.Order)ResponseUntil=0;
    }
    public bool RemoveLocal(int id,Guid order){
        var item=List.Find(x=>x.Id==id&&x.Order==order);
        if(item==null||order==Guid.Empty||LockedId==id)return false;
        // A pending search can finish later. CommitHead and Finish both check membership.
        List.Remove(item);
        if(failedId==id){retryAt=Attempts=failedId=0;}
        if(lookupId==id){lookupRetry=lookupAttempts=lookupId=0;}
        Removed(item,null);SettlePriority();return true;
    }
    public bool ConfirmRemoval(KaBridge.Receipt receipt,long now){
        if(receipt.Order==Guid.Empty||receipt.Entry==Guid.Empty)return false;
        var slot=Queued.FirstOrDefault(x=>x.Item.Order==receipt.Order&&x.Entry==receipt.Entry);
        if(slot==null)return false;
        // The successor must now expect the deleted entry's predecessor, even after a restart.
        Slot Relink(Slot next)=>next with{Parent=slot.Parent,Before=slot.Before};
        if(slot==Sent){
            Pop();
            if(Sent!=null)Sent=Relink(Sent);
            StartClock(now);
        }else{
            int index=following.IndexOf(slot);
            following.RemoveAt(index);
            if(index<following.Count)following[index]=Relink(following[index]);
        }
        Removed(slot.Item,slot.Song);
        return true;
    }
    void Quarantine(string reason){
        var pending=Queued.ToArray();
        following.Clear();Sent=null;
        foreach(var slot in pending)Hold(slot.Item,reason,true,slot.Song);
    }
    void RecoverReceipt(Media m,long now){
        if(Held.Count!=1||m.Pending==null||Held[0].Reason is "KA 的播放列表变了" or "换歌超时，请检查 KA 播放进度")return;
        var lost=Held[0];
        var match=m.Current?.Order==lost.Item.Order?m.Current:m.Pending.FirstOrDefault(x=>x.Order==lost.Item.Order);
        if(match==null||match.Entry==Guid.Empty||lost.Item.Order==Guid.Empty||
            lost.Song==null&&m.Entry!=match.Entry&&string.IsNullOrEmpty(match.Title))return;
        var song=lost.Song??(m.Entry==match.Entry?m.Song:new Song(match.Title,match.Artist,match.Seconds));
        if(song==null)return;
        var slot=new Slot(lost.Item,song,"",match.Entry,Tail==Guid.Empty?m.Entry:Tail);
        if(Sent==null){Sent=slot;StartClock(now);}else following.Add(slot);
        Held.Clear();Banner="KA 已收到这首歌，点「继续排歌」即可";
        Record(lost.Item,"已排进 KA","已找回加歌确认",song);
    }
    // A cold KA startup allocates new entry GUIDs. Accept only a complete
    // receipt chain with the original order AND recording IDs, never titles alone.
    void ReconnectOrders(Media m){
        if(Sent==null||m.Pending==null||m.Entry==Guid.Empty||
           (Sent.Entry==m.Entry||Sent.Entry==m.Pending.FirstOrDefault()?.Entry))return;
        var slots=Queued.ToArray();
        int currentIndex=m.Current is {} current&&current.Entry==m.Entry?
            Array.FindIndex(slots,x=>x.Item.Order==current.Order):-1;
        bool started=currentIndex>=0;
        int start=started?currentIndex:0;
        if(started&&slots[start].Entry==m.Entry)return;
        int first=start+(started?1:0);
        if(first+m.Pending.Length!=slots.Length)return;
        var used=new HashSet<Guid>();
        Guid parent=started?Guid.Empty:m.Entry;
        if(!started)used.Add(parent);
        for(int i=start;i<slots.Length;i++){
            var r=i<first?m.Current!:m.Pending[i-first];
            var item=slots[i].Item;
            if(item.Order==Guid.Empty||item.Order!=r.Order||r.SongId<=0||item.Target?.SongId!=r.SongId||
                r.Entry==Guid.Empty||!used.Add(r.Entry))return;
            slots[i]=slots[i] with{Entry=r.Entry,Parent=parent};
            parent=r.Entry;
        }
        Sent=slots[0];following.Clear();following.AddRange(slots.Skip(1));
        restoring=true;otherSince=0;Touch();Log("已核对 KA 里的待播歌曲");
    }
    public void Observe(Media next,long now){
        var prev=Now;
        Now=next;
        long span=advancing?Math.Max(0,now-lastSample):0;
        lastSample=now;advancing=next.Online&&next.Playing&&next.Song!=null;
        if(!next.Online||next.Song==null){
            // A restored queue may be opened before KA has even launched.
            if(Sent!=null&&!restoring){
                if(offlineSince==0)offlineSince=now;
                if(now-offlineSince>=120000)Quarantine("已两分钟没读到 KA 的播放状态");
            }
            otherSince=0;return;
        }
        offlineSince=0;
        if(playingEntry!=next.Entry||playingKey!=next.Song.Key){
            playingEntry=next.Entry;playingKey=next.Song.Key;Playing=null;
        }
        if(next.Removed is {} deleted)ConfirmRemoval(deleted,now);
        RecoverReceipt(next,now);
        ReconnectOrders(next);
        if(!advancing){otherSince=0;return;}
        if(Sent is not Slot s)return;
        if(restoring){StartClock(now);restoring=false;}
        // Several tracks may have advanced while disconnected. Never credit a skipped request.
        if(next.Entry!=Guid.Empty&&following.Any(x=>x.Entry==next.Entry)){
            while(Sent!=null&&Sent.Entry!=next.Entry){
                Record(Sent.Item,"已跳过","重连或切歌后未确认播放",Sent.Song);Pop();
            }
            s=Sent!;
        }
        var pin=s.Item.Target??new Pin("sent",s.Song.Title,s.Song.Artist,s.Song.Seconds);
        bool correctId=pin.SongId<=0||next.SongId<=0||pin.SongId==next.SongId;
        bool match=s.Entry!=Guid.Empty ? next.Entry==s.Entry && correctId :
            correctId && (pin.SongId>0&&pin.SongId==next.SongId ||
                s.Song.Same(next.Song)&&pin.Confirms(next.Song)&&(s.Item.Exact?.Confirms(next.Song)??true));
        if(match){
            Playing=s.Item;Played++;Log("KA 已开始播放 "+next.Song.Title+" · "+Playing.From,"song");
            Record(s.Item,"已播放","KA 已开始播放",s.Song);Feedback(Playing.From+" · 正在播放 #"+Playing.Id);
            if(Playing.User is not ("idle" or "host"))ReplyOut?.Invoke(Playing.From+" · 正在播放 #"+Playing.Id);
            Pop();StartClock(now);
        }else if((s.Parent!=Guid.Empty?next.Entry!=s.Parent:next.Song.Key!=s.Before)||
                 (s.Entry!=Guid.Empty&&next.Pending!=null&&!Queued.Select(x=>x.Entry).SequenceEqual(next.Pending.Select(x=>x.Entry)))){
            if(otherSince==0)otherSince=now;
            if(now-otherSince>5500)Quarantine("KA 的播放列表变了");
        }else{
            otherSince=0;
            // Rebase on real progress or a seek. A stalled clock still times out.
            if(next.Entry!=Guid.Empty&&next.Total>0&&
                (prev.Entry!=next.Entry||!prev.Playing||Math.Abs(next.Position-prev.Position)>.05)){
                remainingMs=(long)(1000*(Rules.Grace+Math.Max(0,next.Total-next.Position)));
            }else remainingMs-=span;
            if(remainingMs<=0)Quarantine("换歌超时，请检查 KA 播放进度");
        }
    }
    bool Restricted(Ticket t)=>Rules.ExcludedRequest(t.Text,t.Target)||Rules.Blocked(t.Text)||(t.Target!=null&&Rules.Blocked(t.Target.Keyword))||
        (t.User!="host"&&t.User!="idle"&&(!Rules.Allowed(UidOf(t))||Rules.RequireUid&&UidOf(t)==""));
    public Ticket? Begin(long now){
        if(!Auto||Unsafe||Busy!=0||otherSince!=0||List.Count==0||!Now.Online||Now.Song==null||!Now.Playing||now<retryAt)return null;
        if(Now.Total>0&&Now.Total-Now.Position<5&&List[0].User=="idle")return null;
        var t=List[0];
        if(t.User=="idle"&&(!Features.Standby||!StandbyAllowed)){YieldStandby();return null;}
        if(Restricted(t)){
            List.RemoveAt(0);Record(t,"受限跳过");Log($"#{t.Id} 不符合新规则，已跳过","warn");Failed(t.From,"这首歌不符合点歌规则");return null;
        }
        if(failedId!=t.Id){Attempts=0;failedId=t.Id;}
        Busy=t.Id;Touch();return t;
    }
    public bool BeginPreview(){if(Busy!=0)return false;Busy=-1;Checking=true;return true;}
    public void Finish(Ticket? request,Song? before,Outcome outcome,long now){
        bool lookup=LookupOnly;
        Busy=0;Checking=LookupOnly=Preparing=false;
        if(request==null){Log(outcome.Note,outcome.Result==Delivery.Preview?"song":"warn");return;}
        Touch();
        // A standby ticket may have yielded to a viewer during the search.
        if(!List.Contains(request))return;
        if(!lookup&&outcome.Result==Delivery.Preview&&request.User!="idle"){
            // The match remains valid if KA began changing tracks during search.
            if(!request.Ready)FinishLookup(request,outcome,now);
            retryAt=now+1100;
            Log("KA 正在换歌，这首仍排第一");
        }
        else if(lookup)FinishLookup(request,outcome,now);
        else FinishDelivery(request,before,outcome,now);
        SettlePriority();
    }
    void FinishDelivery(Ticket request,Song? before,Outcome outcome,long now){
        if(request.User=="idle"&&outcome.Result is not (Delivery.Sent or Delivery.Unknown)){
            List.Remove(request);Record(request,"备用跳过",outcome.Note);Log("备用曲已跳过："+outcome.Note);
            coolStandby=now+20000;return;
        }
        switch(outcome.Result){
            case Delivery.Sent when outcome.Song!=null&&before!=null:
                List.Remove(request);
                bool report=request.User!="idle"&&outcome.Selected!=null;
                if(report)request=request with{Found=outcome.Selected};
                var slot=new Slot(request,outcome.Song,before.Key,outcome.Entry,Tail==Guid.Empty?Now.Entry:Tail);
                if(Sent==null){Sent=slot;StartClock(now);}else following.Add(slot);
                timedOutSongs=Attempts=0;
                Record(request,"已排进 KA","第 "+InKA+" 位",outcome.Song);
                Log("已排进 KA："+outcome.Song.Title+" · "+outcome.Song.Artist,"song");
                if(report)Success(request,InKA);
                break;
            case Delivery.NoMatch:
                timedOutSongs=0;Hold(request,outcome.Note,false);retryAt=now+1600;break;
            case Delivery.Duplicate:
                List.Remove(request);Record(request,"重复跳过",outcome.Note,outcome.Song);Log(request.Text+" · "+outcome.Note,"warn");
                Failed(request.From,DuplicateReason(outcome.Song,outcome.Note));retryAt=now+1600;break;
            case Delivery.Cancelled:Log("搜索已停止，歌曲保留在队列");break;
            case Delivery.Unknown:case Delivery.Sent:
                Hold(request,outcome.Note,true,outcome.Song);break;
            default:
                Attempts++;
                Log($"#{request.Id} 第 {Attempts}/{Rules.Retries} 次：{outcome.Note}","warn");
                if(Attempts>=Rules.Retries){
                    if(outcome.Result==Delivery.Unavailable)PlayerUnavailable(request,outcome.Note);
                    else {
                        Hold(request,"多次失败："+outcome.Note,false);
                        if(++timedOutSongs>=2)Stop("连续两首搜歌超时。请检查网络和 KA 登录状态，再点「继续排歌」");
                    }
                    retryAt=now+1500;
                }else retryAt=now+Math.Min(20000,3500L*Attempts);
                break;
        }
    }
}
