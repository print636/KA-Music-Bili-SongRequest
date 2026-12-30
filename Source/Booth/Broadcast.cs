using System.IO;
using System.Text;
using System.Text.RegularExpressions;
namespace KADesk;

internal sealed record LearnedGift(string Id,string Name,int Units,DateTime Seen);
internal sealed class Broadcast {
    public string Key {get;set;}=DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..10];
    public string StartReason {get;set;}="";
    public Statistics Stats {get;set;}=new();
    public Dictionary<string,long> GiftDetails {get;set;}=new();
    public int OpeningQueue {get;set;}
    public DateTime LastSeen {get;set;}=DateTime.Now;
    public DateTime? PausedAt {get;set;}
    public string PauseReason {get;set;}="";
    public int? RemainingAtPause {get;set;}
}
internal sealed record Recap(string Key,DateTime Since,DateTime End,string Why,int Accepted,int Started,int Dropped,
    int Gifts,int Remaining);
internal sealed record LedgerRow(Recap Summary,string Csv);
internal sealed partial class Edition {
    public List<LearnedGift> Learned {get;set;}=new();
    public Broadcast? Current {get;set;}
    public List<Recap> Finished {get;set;}=new();
    // Persist outbox before exporting. An interrupted write is safe to replay with the same unique key.
    public List<LedgerRow> Outbox {get;set;}=new();
}
internal static class Reports {
    public static string PathOf(string home,string scope,string key){
        if(scope!="local"&&!Options.Uid(scope)||!Regex.IsMatch(key,@"^\d{8}-\d{6}-[a-f0-9]{10}$"))throw new InvalidDataException("无效的结算编号");
        return Path.Combine(home,"Sessions",scope,key+".csv");
    }
    public static void Flush(string home,Line line){
        while(line.Plus.Outbox.FirstOrDefault() is LedgerRow item){
            var file=PathOf(home,line.Scope,item.Summary.Key);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            if(!File.Exists(file)){
                File.WriteAllText(file+".new",item.Csv,new UTF8Encoding(true));
                File.Move(file+".new",file);
            }
            line.Plus.Outbox.RemoveAt(0);
        }
    }
}
internal sealed partial class Line {
    // A gift is an observation, never a condition for requesting music.
    public void LearnOnly(string name,string id){
        if(!Features.LearnGifts)return;
        string gid=Options.Uid(id)?id:"";name=Clean(name,30);
        if(name==""||Plus.Learned.Any(g=>gid!=""?g.Id==gid:g.Id==""&&g.Name==name))return;
        Plus.Learned.Insert(0,new(gid,name,0,DateTime.Now));
        if(Plus.Learned.Count>40)Plus.Learned.RemoveAt(40);
        Touch();
    }
    public bool Gift(Present p){
        if(!Options.Uid(p.Uid)||Rules.Denied(p.Uid)||p.Units<1||p.Units>99999||
            string.IsNullOrWhiteSpace(p.Id)||p.Id=="0"||p.Id.Length>160||Plus.GiftIds.Contains(p.Id))return false;
        string name=Clean(p.Gift,30),gid=Options.Uid(p.GiftId)?p.GiftId:"";
        if(name=="")return false;
        Plus.GiftIds.Add(p.Id);if(Plus.GiftIds.Count>4096)Plus.GiftIds.RemoveAt(0);
        if(Features.LearnGifts){
            var known=Plus.Learned.Find(g=>gid!=""?g.Id==gid:g.Id==""&&g.Name==name);
            if(known!=null)Plus.Learned.Remove(known);
            Plus.Learned.Insert(0,new(gid,name,(int)Math.Min(int.MaxValue,(long)(known?.Units??0)+p.Units),DateTime.Now));
            if(Plus.Learned.Count>40)Plus.Learned.RemoveAt(40);
        }
        var run=ActiveRun;
        if(run!=null){
            run.Stats.Gifts+=p.Units;
            var k=gid==""?name:name+" #"+gid;
            run.GiftDetails[k]=run.GiftDetails.GetValueOrDefault(k)+p.Units;
        }
        Touch();
        if(Features.TrackTotals)Plus.Stats.Gifts+=p.Units;
        return true;
    }
    public Broadcast? ActiveRun=>Plus.Current is {PausedAt:null} run?run:null;
    public bool StartFromSignal(bool? live)=>live!=false&&Features.AutoStart&&OpenRun(live==true?"直播中":"连接计时");
    public bool OpenRun(string why){
        if(Plus.Current!=null)return false;
        Plus.Current=new(){StartReason=why,OpeningQueue=Count+Held.Count};
        Touch();Log("已开始统计本场数据 · "+why);return true;
    }
    // Only automatic boundaries go through this gate. Manual settlement is always available.
    public void EndFromSignal(string why,bool leaving,DateTime? at=null){
        if(ActiveRun is not Broadcast run)return;
        if(Features.AutoSettle&&(!leaving||Features.SettleOnLeave)){Settle(why,at);return;}
        run.PausedAt=at??DateTime.Now;run.PauseReason=why;run.RemainingAtPause=Count+Held.Count;
        Touch();Log(why+" · 统计已暂停，可到「本场结算」继续统计或结算","warn");
    }
    public bool ResumeRun(string key){
        if(Plus.Current is not {PausedAt:not null} run||run.Key!=key)return false;
        run.PausedAt=null;run.PauseReason="";run.RemainingAtPause=null;run.LastSeen=DateTime.Now;
        Touch();Log("已继续统计，暂停期间的数据不计入本场");return true;
    }
    public bool Settle(string why,DateTime? at=null){
        if(Plus.Current is not Broadcast run)return false;
        var s=run.Stats;var end=run.PausedAt??at??DateTime.Now;
        if(end<s.Since)end=s.Since;
        var info=new Recap(run.Key,s.Since,end,why,s.Accepted,s.Started,s.Dropped,s.Gifts,run.RemainingAtPause??(Count+Held.Count));
        var csv=new StringBuilder(s.Csv(Scope));
        csv.AppendLine("结束时间,开场方式,结算原因,开场未结,结算未结");
        csv.AppendLine($"{end:yyyy-MM-dd HH:mm:ss},{run.StartReason},{why},{run.OpeningQueue},{info.Remaining}");
        csv.AppendLine("礼物,件数");
        foreach(var gift in run.GiftDetails.OrderByDescending(p=>p.Value))
            csv.AppendLine(Statistics.Cell(gift.Key)+","+gift.Value);
        Plus.Outbox.Add(new(info,csv.ToString()));Plus.Finished.Insert(0,info);
        if(Plus.Finished.Count>20)Plus.Finished.RemoveAt(20);
        Plus.Current=null;Touch();Log($"已结算 · {why} · 点歌 {info.Accepted} / 播放 {info.Started}","song");
        return true;
    }
    public void Heartbeat(DateTime now){
        if(ActiveRun is Broadcast run&&(now-run.LastSeen).TotalSeconds>=60){run.LastSeen=now;Touch();}
    }
}
