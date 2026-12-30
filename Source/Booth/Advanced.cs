using System.IO;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
namespace KADesk;

internal sealed record Extras(
    int Guard=0,int Medal=0,bool Any=true,
    int ReplyGap=15,bool Standby=false,int Quiet=45,string Playlist="",
    string Catalog="",bool Lyrics=false,int Shift=0,bool FirstLineOnly=false,
    bool AutoStart=true,bool AutoSettle=true,bool SettleOnLeave=true,
    bool LearnGifts=true,bool TrackTotals=true) {
    [JsonIgnore] public bool Gated=>Guard!=0||Medal!=0;
    public Extras Valid(){
        string list=(Playlist??"").Replace("\r","").Trim(), ids=(Catalog??"").Replace("\r","").Trim();
        if(list.Length>24000||list.Split('\n').Length>300)throw new InvalidDataException("备用歌单最多 300 行、24000 字符");
        if(ids.Length>150000||ids.Split('\n').Length>1000)throw new InvalidDataException("曲目表最多 1000 行、150000 字符");
        var index=TrackBook.Parse(ids);
        foreach(string row in Lines(list)){
            string word=row;
            if(!index.Resolve(ref word,out _,out var problem)||word.Length>60||Line.Norm(word)=="")
                throw new InvalidDataException("备用歌单："+(problem??"请检查歌名是否为空或超过字数限制"));
        }
        if(Standby&&!Lines(list).Any())throw new InvalidDataException("请先填写备用歌单");
        return this with{Guard=Math.Clamp(Guard,0,3),Medal=Math.Clamp(Medal,0,120),
            ReplyGap=Math.Clamp(ReplyGap,10,120),Quiet=Math.Clamp(Quiet,10,600),Shift=Math.Clamp(Shift,-15000,15000),Playlist=list,Catalog=ids};
    }
    public static string[] Lines(string value)=>value.Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
}
internal sealed record Badge(int Guard=0,int Medal=0);
internal sealed record Present(string Id,string Uid,string From,string Gift,int Units,string GiftId="");
internal sealed record Pin(string Key,string Title,string Artist,int Seconds=0,string Album=""){
    public long SongId {get;init;}
    public Guid Pick {get;init;}
    [JsonIgnore] public string Keyword=>Title+" "+Artist;
    static string Exact(string value)=>Regex.Replace(value.Trim().Normalize(NormalizationForm.FormKC),@"\s+"," ").ToUpperInvariant();
    public bool Confirms(Song song)=>Exact(Title)==Exact(song.Title)&&Exact(Artist)==Exact(song.Artist)
        &&(Seconds==0||song.Seconds>0&&Math.Abs(song.Seconds-Seconds)<=2);
    public bool Matches(Song song,string album)=>Confirms(song)&&(Album==""||Exact(Album)==Exact(album));
}
internal sealed class TrackBook {
    readonly Dictionary<string,Pin> table=new(StringComparer.Ordinal);
    public int Count {get;private set;}
    static string? Key(string input){
        string s=input.Trim();
        var m=Regex.Match(s,@"^(?:ID\s*[:：]?\s*|#)?([1-9][0-9]{0,19})#?$",RegexOptions.IgnoreCase);
        if(m.Success)return "id:"+m.Groups[1].Value;
        if(Regex.IsMatch(s,"^[a-fA-F0-9]{32}$"))return "hash:"+s.ToUpperInvariant();
        if(!Uri.TryCreate(s,UriKind.Absolute,out var uri)||uri.Scheme is not ("http" or "https")||
           !uri.IsDefaultPort||uri.UserInfo!=""||uri.IdnHost is not ("kugou.com" or "www.kugou.com" or "m.kugou.com" or "t1.kugou.com" or "t2.kugou.com" or "t3.kugou.com" or "t4.kugou.com" or "t5.kugou.com" or "t6.kugou.com" or "t7.kugou.com" or "t8.kugou.com" or "t9.kugou.com"))return null;
        string args=uri.Query+uri.Fragment;
        foreach(string tag in new[]{"album_audio_id","albumAudioId","mixsongid","songid","song_id","audio_id","hash","chain","enc_audio_id"}){
            var a=Regex.Match(args,@"[?&#]"+tag+@"=([A-Za-z0-9_-]{1,100})(?:$|[&#])",RegexOptions.IgnoreCase);
            if(!a.Success)continue;
            string value=a.Groups[1].Value;
            if(tag=="chain"||tag=="enc_audio_id")return tag+":"+value;
            if(tag=="hash"&&Regex.IsMatch(value,"^[0-9a-fA-F]{32}$"))return "hash:"+value.ToUpperInvariant();
            if(tag!="hash"&&Regex.IsMatch(value,"^[1-9][0-9]{0,19}$"))return "id:"+value;
        }
        var part=Regex.Match(uri.AbsolutePath,@"^/song/([0-9A-Za-z_-]+)(?:\.html)?/?$");
        if(part.Success)return Key(part.Groups[1].Value)??"slug:"+part.Groups[1].Value;
        return "url:"+uri.IdnHost+uri.PathAndQuery+uri.Fragment;
    }
    public static TrackBook Parse(string raw){
        var book=new TrackBook();
        int i=0;
        foreach(string row in Extras.Lines(raw)){
            i++;
            var fields=row.Split(new[]{'|','\t'},StringSplitOptions.TrimEntries);
            void Fail(string why)=>throw new InvalidDataException($"曲目表第 {i} 行：{why}");
            if(fields.Length<3||fields.Length>6||Line.Norm(fields[1])==""||Line.Norm(fields[2])==""||fields[1].Length+fields[2].Length>59)
                Fail("请按这个顺序填写：编号或链接 | 歌名 | 歌手 | 秒数 | 专辑 | 另一链接");
            string? key=Key(fields[0]);if(key==null)Fail("请用酷狗链接、32 位曲目标识或数字 ID");
            int sec=0;
            if(fields.Length>=4&&fields[3]!=""&&(!int.TryParse(fields[3],out sec)||sec<1||sec>36000))Fail("时长请填整秒数，至少 1 秒");
            var item=new Pin(key!,fields[1],fields[2],sec,fields.ElementAtOrDefault(4)??"");
            foreach(string token in new[]{fields[0],fields.ElementAtOrDefault(5)??""}.Where(x=>x!="")){
                var id=Key(token);
                if(id==null)Fail("链接无效，请使用酷狗分享链接");
                if(book.table.TryGetValue(id!,out var prev)&&prev!=item)Fail("同一个编号或链接只能登记一首歌");
                book.table[id!]=item;
            }
            book.Count++;
        }
        return book;
    }
    public bool Resolve(ref string word,out Pin? pin,out string? problem){
        word=word.Trim();pin=null;problem=null;
        bool url=word.Contains("://")||word.StartsWith("www.",StringComparison.OrdinalIgnoreCase);
        bool explicitId=Regex.IsMatch(word,@"^(?:ID\s*[:：]?\s*[0-9]|#[0-9])",RegexOptions.IgnoreCase);
        var key=Key(word);
        if(key!=null&&table.TryGetValue(key,out pin)){word=pin.Keyword;return true;}
        if(url||explicitId||key?.StartsWith("hash:")==true||Regex.IsMatch(word,@"^\d{6,}$")){
            problem=key==null?"只支持已登记的酷狗链接或编号":"这个链接或编号还没登记";return false;
        }
        return true;
    }
}

internal sealed class Totals {
    public string Name {get;set;}="";
    public int Accepted {get;set;}
    public int Started {get;set;}
    public int Dropped {get;set;}
}
internal sealed class Statistics {
    public DateTime Since {get;set;}=DateTime.Now;
    public int Accepted {get;set;}
    public int Started {get;set;}
    public int Dropped {get;set;}
    public int Fallback {get;set;}
    public int Host {get;set;}
    public int Gifts {get;set;}
    public Dictionary<string,Totals> People {get;set;}=new();
    public Dictionary<string,Totals> Tracks {get;set;}=new();
    public void Count(Ticket t,string state){
        bool completed=state is "已播放" or "人工确认",added=state is "已收到" or "已排队",drop=state is "已撤回" or "受限移除" or "已移除" or "已清空" or "受限跳过" or "主播跳过" or "重复跳过" or "已跳过" or "放弃确认";
        if(!added&&!completed&&!drop)return;
        if(t.User=="idle"){if(completed)Fallback++;return;}
        if(t.User=="host"){if(completed)Host++;return;}
        if(added)Accepted++;if(completed)Started++;if(drop)Dropped++;
        void Include(Dictionary<string,Totals> set,string key,string name){
            if(!set.ContainsKey(key)&&set.Count>=10000){key="(others)";name="其他";}
            if(!set.TryGetValue(key,out var entry))entry=set[key]=new();
            entry.Name=name;
            if(added)entry.Accepted++;if(completed)entry.Started++;if(drop)entry.Dropped++;
        }
        Include(People,t.User,t.From);Include(Tracks,Line.Norm(t.Text),t.Text);
    }
    static IEnumerable<Totals> Sorted(Dictionary<string,Totals> items)=>items.Values.OrderByDescending(x=>x.Accepted).ThenByDescending(x=>x.Started).ThenBy(x=>x.Name);
    public object Summary()=>new{since=Since.ToString("yyyy-MM-dd HH:mm"),Accepted,Started,Dropped,Fallback,Host,Gifts,
        people=Sorted(People).Take(15).ToArray(),tracks=Sorted(Tracks).Take(15).ToArray()};
    internal static string Cell(string text){
        string safe=Line.Clean(text,160);
        if(Regex.IsMatch(safe,@"^\s*[=+\-@＝＋－＠]"))safe="'"+safe;
        return "\""+safe.Replace("\"","\"\"")+"\"";
    }
    public string Csv(string scope){
        var s=new StringBuilder();
        s.AppendLine("房间,统计起点,观众接单,确认起播,取消或跳过,主播起播,备用起播,礼物件数");
        s.AppendLine($"{Cell(scope)},{Since:yyyy-MM-dd HH:mm:ss},{Accepted},{Started},{Dropped},{Host},{Fallback},{Gifts}");
        s.AppendLine("类型,排名,名称,接单,确认起播,取消或跳过");
        foreach(var (title,items) in new[]{("观众",People),("曲目",Tracks)}){
            int i=0;foreach(var r in Sorted(items))s.AppendLine($"{title},{++i},{Cell(r.Name)},{r.Accepted},{r.Started},{r.Dropped}");
        }
        return s.ToString();
    }
}
internal sealed partial class Edition {
    public Extras Settings {get;set;}=new();
    public int Cursor {get;set;}
    public List<string> GiftIds {get;set;}=new();
    public Statistics Stats {get;set;}=new();
}
internal sealed partial class Line {
    public Edition Plus {get;private set;}=new();
    public Extras Features=>Plus.Settings;
    public TrackBook Index {get;private set;}=new();
    public long LastViewer {get;private set;}
    long coolStandby;
    public volatile bool StandbyAllowed;
    public Action<string>? ReplyOut;
    public void Configure(Extras next){
        var cfg=next.Valid();
        if(cfg.Playlist!=Features.Playlist)Plus.Cursor=0;
        Plus.Settings=cfg;Index=TrackBook.Parse(cfg.Catalog);coolStandby=Environment.TickCount64+cfg.Quiet*1000L;Touch();
    }
    string? CheckGate(string uid,Badge? proof){
        var cfg=Features;if(!cfg.Gated)return null;
        if(!Options.Uid(uid))return "未识别 UID";
        bool guard=cfg.Guard>0&&proof?.Guard is >=1 and <=3&&proof.Guard<=cfg.Guard;
        bool fans=cfg.Medal>0&&proof!=null&&proof.Medal>=cfg.Medal;
        bool qualifies=cfg.Any?guard||fans:(cfg.Guard==0||guard)&&(cfg.Medal==0||fans);
        return qualifies?null:"不符合本直播间的点歌条件";
    }
    void Account(Ticket item,string state){
        if(Features.TrackTotals)Plus.Stats.Count(item,state);
        ActiveRun?.Stats.Count(item,state);
    }
    // Fallback is prepared near the end of an existing track, never interrupting it.
    public void Standby(long now){
        if(!Features.Standby||!Auto||Unsafe||Busy!=0||Count!=0||Held.Count>=300||now<coolStandby||
            now-LastViewer<Features.Quiet*1000L||!Now.Online||!Now.Playing||Now.Song==null||Now.Total<=0||
            Now.Total-Now.Position is <8 or >35||now<retryAt)return;
        var lines=Extras.Lines(Features.Playlist);
        coolStandby=now+20000;
        for(int i=0;i<lines.Length;i++){
            string word=lines[Plus.Cursor%lines.Length];Plus.Cursor=(Plus.Cursor+1)%lines.Length;Touch();
            if(!Index.Resolve(ref word,out var pinned,out _)||Rules.Blocked(word)||Rules.ExcludedRequest(word,pinned)||
                Now.Song.Score(word)==1000||Duplicates().Any(x=>x.Score(word)==1000)||Held.Any(x=>Norm(x.Item.Text)==Norm(word)))continue;
            var t=new Ticket(++serial,"idle","备用歌单",word,DateTime.Now,pinned);
            StandbyAllowed=true;List.Add(t);Record(t,"备用待送");Log("准备播放备用歌曲："+word);return;
        }
    }
    public void YieldStandby(){
        StandbyAllowed=false;
        foreach(var x in List.Where(x=>x.User=="idle"&&x.Id!=Busy).ToArray()){List.Remove(x);Record(x,"备用让位");}
    }
    public void ResetStats(){
        if(Count!=0||Held.Count>0||Busy!=0)throw new InvalidOperationException("请等队列里的歌处理完再试");
        Plus.Stats=new();Touch();
    }
}
