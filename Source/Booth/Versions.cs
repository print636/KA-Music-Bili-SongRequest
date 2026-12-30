using System.Text.RegularExpressions;
namespace KADesk;

internal sealed record ResultRow(Song Song,string Album,bool Enabled=true,string Hint=""){
    public long SongId {get;init;}
    public Pin Selection=>new("manual",Song.Title,Song.Artist,Song.Seconds,Album){SongId=this.SongId};
}
internal sealed record CheckedRow(int Index,Song Song,string Album,bool Exact,string Error);
internal static class Versions {
    // This is a check of what the installed player exposes. It cannot grant rights or prove that audio will start.
    public static string Reason(ResultRow item,Options rules){
        var s=item.Song;
        if(!item.Enabled)return "KA 返回的歌曲信息不可用";
        if(Regex.IsMatch(item.Hint,@"无版权|暂无版权|暂不支持播放|暂不可用|不可播|无法播放|已下架|区域限制|地区限制|仅可试听|仅限试听|需要购买|开通会员后|登录后播放"))
            return "KA 限制播放，请查看版权、试听或登录提示";
        if(s.Seconds<=0)return "没读到歌曲时长";
        if(s.Seconds>rules.Minutes*60)return "超过时长上限";
        if(rules.Blocked(s.Title+" "+s.Artist)||rules.Excluded(s.Title,s.Artist))return "不符合点歌规则";
        if(Line.Norm(s.Title)==""||Line.Norm(s.Artist)=="")return "歌曲信息不全";
        if(item.Selection.Keyword.Length>60)return "歌名和歌手过长";
        return "";
    }
    public static CheckedRow[] Check(ResultRow[] rows,string word,Options rules,Pin? pin,Song? current,Song[] recent){
        return rows.Select((r,i)=>{
            string reason=Reason(r,rules);
            bool match=pin==null?r.Song.Score(word)==1000:pin.Matches(r.Song,r.Album);
            if(reason==""&&pin!=null&&!match)reason="不是登记的版本";
            if(reason==""&&r.Song.Same(current))reason="正在播放";
            if(reason==""&&recent.Any(r.Song.Same))reason="这首歌刚播过或已在排队";
            return new CheckedRow(i,r.Song,r.Album,match,reason);
        }).ToArray();
    }
    public static int Choose(ResultRow[] rows,string word,Options rules,Pin? pin,out string note){
        // A request uses KA's first row. Never silently replace a blocked first row.
        // A saved version is a lookup by identity, not a new ranking decision.
        note="没有搜到歌曲";
        if(rows.Length==0||string.IsNullOrWhiteSpace(word))return -1;
        if(pin==null){
            var first=rows[0];
            note=Reason(first,rules);
            if(note!="")return -1;
            if(word.IndexOfAny(['|','｜'])>=0&&first.Song.Score(word)!=1000){
                note="第一首与指定歌手或歌名不符";return -1;
            }
            return 0;
        }
        note="未找到已选版本";
        for(int i=0;i<rows.Length;i++){
            if(pin.SongId>0&&pin.SongId!=rows[i].SongId)continue;
            if(!pin.Matches(rows[i].Song,rows[i].Album))continue;
            note=Reason(rows[i],rules);
            if(note=="")return i;
        }
        return -1;
    }
    public static string SearchWord(Ticket item)=>item.Target?.Keyword??item.Text.Trim();
    // Only flatten the separator for KA search; score against the original request.
    public static string PlayerQuery(string word)=>Regex.Replace(word,@"\s*[|｜]\s*"," ").Trim();
}
internal sealed partial class Line {
    public bool LookupOnly {get;private set;}
    // The queue stays editable until the UI thread validates the head and journals the click.
    public bool Preparing {get;private set;}
    public int LockedId=>LookupOnly||Preparing?0:Math.Max(0,Busy);
    public bool CommitHead(Ticket t){
        if(!Preparing||Busy!=t.Id||!Auto||Unsafe||Sent!=null||List.FirstOrDefault()!=t||
           t.AwaitingPriority||Restricted(t)||t.User=="idle"&&!StandbyAllowed)return false;
        Preparing=false;Touch();return true;
    }
    bool EarlierUnresolved(Ticket t)=>List.Any(x=>x.User!="idle"&&x.Id<t.Id&&!x.Ready);
    void SettlePriority(){
        if(!Auto||Unsafe||Busy!=0)return;
        foreach(var t in List.Where(x=>x.AwaitingPriority).OrderBy(x=>x.Id).ToArray()){
            if(EarlierUnresolved(t)||t.Target is not Pin p)continue;
            var song=new Song(p.Title,p.Artist,p.Seconds);
            if(song.Same(Now.Song)||Conflicts(t).Any(song.Same)){
                List.Remove(t);Record(t,"重复跳过","已经有人点了这首歌",song);
                Log($"#{t.Id} 已有人先点了 {t.Label}");continue;
            }
            int i=List.IndexOf(t);
            var ready=t with{AwaitingPriority=false};
            List[i]=ready;Record(ready,"已匹配",p.Album,song);
            Success(ready,i+(Sent==null?1:2));
        }
    }
    int lookupAttempts,lookupId;
    long lookupRetry;
    public bool NeedsSearch=>Auto&&List.Any(t=>!t.Ready&&t.User!="idle");
    public Ticket? BeginWork(long now){
        if(!Auto||Unsafe||Busy!=0||List.Count==0)return null;
        // One KA search at a time. If the next slot is free, resolve and submit the
        // head in the same pass. A full slot never blocks the rest of the searches.
        SettlePriority();
        if(List.Count==0)return null;
        var first=List[0];
        if(!first.AwaitingPriority&&(first.Ready||!EarlierUnresolved(first))&&
           (first.Id!=lookupId||now>=lookupRetry)&&Begin(now) is Ticket head){
            Preparing=true;return head;
        }
        var t=List.Where(x=>x.User!="idle"&&!x.Ready&&
            !(x.Id==failedId&&Attempts>0&&now<retryAt)).MinBy(x=>x.Id);
        if(t==null||t.Id==lookupId&&now<lookupRetry)return null;
        if(Restricted(t)){
            List.Remove(t);Record(t,"受限跳过");Feedback(t.From+" · 不符合规则，已跳过");return null;
        }
        if(lookupId!=t.Id){lookupId=t.Id;lookupAttempts=0;}
        LookupOnly=true;Busy=t.Id;return t;
    }
    public Song[] Conflicts(Ticket t){
        var songs=Duplicates().ToList();
        if(Sent!=null)songs.Add(Sent.Song);
        foreach(var other in List)
            if(other.Id!=t.Id&&other.Ready&&(!other.AwaitingPriority||other.Id<t.Id)&&other.Target is Pin p)
                songs.Add(new(p.Title,p.Artist,p.Seconds));
        return songs.ToArray();
    }
    void Success(Ticket t,int position){
        Feedback($"点歌成功：{t.Label}（{t.From}，第 {position} 位）");
        Log(Response,"song");
        if(t.User is not ("idle" or "host"))ReplyOut?.Invoke(Response);
    }
    void FinishLookup(Ticket t,Outcome result,long now){
        int i=List.IndexOf(t);
        if(i<0||!Auto||result.Result==Delivery.Cancelled)return;
        if(result.Result is Delivery.Unavailable or Delivery.Busy){
            lookupRetry=now+3500L*++lookupAttempts;
            Log($"#{t.Id} 第 {lookupAttempts}/{Rules.Retries} 次：{result.Note}","warn");
            if(lookupAttempts>=Rules.Retries){
                if(result.Result==Delivery.Unavailable)PlayerUnavailable(result.Note);
                else{
                    Hold(t,"多次失败："+result.Note,false);
                    if(++timedOutSongs>=2)Stop("连续两首搜歌超时。请检查网络和 KA 登录状态，再点「继续排歌」");
                }
            }
            return;
        }
        lookupAttempts=lookupId=0;lookupRetry=0;timedOutSongs=0;
        if(result.Result==Delivery.Duplicate){
            List.RemoveAt(i);Record(t,"重复跳过",result.Note,result.Song);
            Feedback(t.From+" · 这首歌已点过");return;
        }
        if(result.Result!=Delivery.Preview||result.Song is not Song song||result.Selected is not Pin selection){
            Hold(t,result.Note,false);return;
        }
        // A later match may belong to a still-retrying earlier request. Reserve it without
        // announcing success or giving it duplicate priority until that request resolves.
        var found=t with{Found=selection,AwaitingPriority=EarlierUnresolved(t)};
        List[i]=found;
        if(found.AwaitingPriority){Log($"#{t.Id} 已找到，正在检查前面有没有人点过");return;}
        Record(found,"已匹配",selection.Album,song);
        Success(found,i+(Sent==null?1:2));
    }
    public Ticket? EditableVersion(int id)=>List.Find(t=>t.Id==id&&t.User!="idle");
    public string? ChooseVersion(int id,ResultRow chosen){
        var t=EditableVersion(id);if(t==null||Busy!=0)return "请等搜索结束后再试";
        if(Restricted(t))return "这首歌不符合规则";
        var why=Versions.Reason(chosen,Rules);if(why!="")return why;
        if(t.Exact is {Key:not "manual"} required&&!required.Matches(chosen.Song,chosen.Album))return "歌名、歌手或版本与登记信息不符";
        if(chosen.Song.Same(Now.Song)||Duplicates().Any(chosen.Song.Same))return "这首歌正在播或刚播过";
        if(List.Any(o=>o.Id!=id&&(o.Target?.Matches(chosen.Song,chosen.Album)==true||chosen.Song.Score(o.Text)==1000)))return "这首歌已经在排队";
        var pin=chosen.Selection;
        if(t.Exact is {Key:not "manual"} original)pin=pin with{Key=original.Key,Seconds=original.Seconds>0?original.Seconds:pin.Seconds};
        var fixedTicket=t with{Exact=pin,Found=chosen.Selection,AwaitingPriority=false};
        int i=List.FindIndex(x=>x.Id==id);
        if(i<0)return "这首歌已不在队列";
        List[i]=fixedTicket;
        Record(fixedTicket,"已指定版本",chosen.Album,chosen.Song);
        Log($"#{id} 已选 {pin.Keyword}（{pin.Seconds} 秒），排队顺序不变");
        if(!t.Ready||t.AwaitingPriority)Success(fixedTicket,List.IndexOf(fixedTicket)+(Sent==null?1:2));
        return null;
    }
}
