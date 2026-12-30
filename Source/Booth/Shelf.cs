using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace KADesk;

// Each room owns one atomic snapshot. Profiles and login data are never written into the app directory.
internal sealed class Shelf {
    readonly string root;
    public Shelf(string home){root=Path.Combine(home,"Queues-v02");Directory.CreateDirectory(root);}
    static bool Valid(string key)=>key=="local"||Regex.IsMatch(key??"",@"^[1-9][0-9]{0,17}$");
    string PathOf(string key)=>Valid(key)?Path.Combine(root,key+".json"):throw new InvalidDataException("队列名称无效");
    public string[] Keys()=>Directory.GetFiles(root,"*.json").Select(f=>Path.GetFileNameWithoutExtension(f)!)
        .Where(Valid).Append("local").Distinct().OrderBy(x=>x).ToArray();
    public string Last(){
        var f=Path.Combine(root,"last.txt");
        var key=File.Exists(f)?File.ReadAllText(f).Trim():"local";
        return Valid(key)?key:"local";
    }
    public void Select(string key){if(!Valid(key))throw new InvalidDataException();Write(Path.Combine(root,"last.txt"),key);}
    static void Write(string path,string text){
        string temp=path+".new";
        using(var stream=new FileStream(temp,FileMode.Create,FileAccess.Write,FileShare.None)){
            stream.Write(System.Text.Encoding.UTF8.GetBytes(text));stream.Flush(true);
        }
        if(File.Exists(path))File.Replace(temp,path,path+".bak",true);else File.Move(temp,path);
    }
    public void Save(Line line){
        var path=PathOf(line.Scope);
        void Store()=>Write(path,JsonSerializer.Serialize(line.Snapshot(),Program.Json));
        Store();
        if(line.Plus.Outbox.Count!=0){Reports.Flush(Path.GetDirectoryName(root)!,line);Store();}
    }
    static Archive Read(string f,string key){
        var a=JsonSerializer.Deserialize<Archive>(File.ReadAllText(f),Program.Json)??throw new InvalidDataException();
        if(a.Scope!=key||a.Rules==null||a.Pending==null||a.Held==null||a.History==null||
           a.Pending.Length+a.Held.Length>300||a.History.Length>200||
           (a.Busy>0&&!a.Pending.Any(t=>t.Id==a.Busy)))throw new InvalidDataException();
        var tickets=a.Pending.Concat(a.Held.Select(x=>x.Item)).ToList();
        if(a.Sent!=null)tickets.Add(a.Sent.Item);
        if(a.Following is {Length:>0} more){
            if(a.Sent==null||a.Sent.Entry==Guid.Empty||more.Length>299)throw new InvalidDataException();
            tickets.AddRange(more.Select(x=>x.Item));
        }
        if(tickets.Select(x=>x.Id).Distinct().Count()!=tickets.Count||
            tickets.Any(t=>t.Id<=0||t.Id>a.Serial||string.IsNullOrEmpty(t.Text)||string.IsNullOrEmpty(t.User)))throw new InvalidDataException();
        return a;
    }
    public Line Load(string key,Options defaults){
        var file=PathOf(key);
        if(!File.Exists(file)&&!File.Exists(file+".bak"))return Line.Open(key,defaults);
        try{return Line.Open(key,defaults,Read(file,key));}
        catch(Exception ex) when (ex is JsonException or InvalidDataException or FileNotFoundException){
            if(!File.Exists(file+".bak"))throw new InvalidDataException("队列无法读取，原文件未覆盖："+file);
            var safe=Read(file+".bak",key);
            // The backup might predate a click. Do not silently replay any old orders.
            var held=safe.Held.Concat(safe.Pending.Select(x=>new Review(x,"已从备份恢复，请检查 KA 的下一首",true,null))).ToArray();
            var result=Line.Open(key,defaults,safe with{Held=held,Pending=[],Busy=0});
            if(File.Exists(file))File.Move(file,file+"."+Guid.NewGuid().ToString("N")+".damaged");
            result.Stop("已从备份恢复。未确认的歌曲已跳过，避免重复播放");result.Touch();
            return result;
        }
    }
}
internal enum StaffAction { Ignored, Edited, Stop, Skip }
internal static class StaffCommands {
    public static StaffAction Run(Line q,string uid,string text){
        if(!q.Rules.Moderator(uid))return StaffAction.Ignored;
        if(text is "暂停收歌" or "恢复收歌"){q.SetReceive(text=="恢复收歌");return StaffAction.Edited;}
        if(text=="暂停送歌")return StaffAction.Stop;
        if(text is "下一首" or "切歌")return q.Rules.RemoteSkip&&q.Auto&&q.Busy==0?StaffAction.Skip:StaffAction.Ignored;
        return StaffAction.Ignored;
    }
}
