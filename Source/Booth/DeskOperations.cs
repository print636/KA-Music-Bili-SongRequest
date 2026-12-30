using System.IO;
using System.Text.Json;
using Microsoft.Win32;
namespace KADesk;

internal sealed partial class Desk {
    long offlineAt;
    string playlistFile="";
    sealed record Offers(string Token,Line Owner,int Id,long At,ResultRow[] Rows,CheckedRow[] Verdicts);
    Offers? choices;
    internal ResultRow[]? DiagnosticRows {get;set;}
    internal string? DiagnosticDb {get;set;}
    internal static void RecoverRun(Line line){
        if(line.ActiveRun is Broadcast prior)line.EndFromSignal("上次退出时统计还没结束",true,prior.LastSeen);
        else if(line.Plus.Current!=null)line.Log("上次统计已暂停，请到「本场结算」继续统计或结算","warn");
    }
    bool startWhenConnected;
    internal static bool StartsPlayback(bool requested,bool? live,string source,bool alreadyRunning,bool testing,bool blocked)=>
        !alreadyRunning&&!testing&&!blocked&&(source=="房间就绪"?requested:live==true);
    void BroadcastChanged(bool? live,string source){
        if(closed||room.Real!=q.Scope||!room.Online)return;
        offlineAt=0;
        bool ready=source=="房间就绪";
        if(!Program.IsCheck&&StartsPlayback(startWhenConnected,live,source,q.Auto,room.Testing,
            q.Unsafe||q.Banner!=""||diskError!="")&&Persist(true))Auto(true);
        if(ready)startWhenConnected=false;
        if(live==false){
            q.EndFromSignal(source=="直播事件"?"直播已结束":"房间已下播",false);
            if(!ready&&q.Auto)Auto(false);
        }else q.StartFromSignal(live);
        Push();
    }
    void UpdateRun(long now){
        if((q.ActiveRun==null&&!q.Auto)||room.Id==""){offlineAt=0;return;}
        if(room.Online&&room.Real==q.Scope){offlineAt=0;q.Heartbeat(DateTime.Now);return;}
        if(offlineAt==0)offlineAt=now;
        if(now-offlineAt>=300000){
            q.EndFromSignal("已连续掉线 5 分钟",true);if(q.Auto)Auto(false);offlineAt=0;
        }
    }
    void SendToPanel(object payload){
        if(panelReady&&!closed)view.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(payload,Program.Json));
    }
    async Task VersionCmd(string action,int id,JsonElement data){
        if(!data.TryGetProperty("scope",out var scope)||scope.ToString()!=q.Scope||remoteActive||q.Busy!=0||room.Testing)return;
        if(q.EditableVersion(id) is not Ticket t){Notice("只能给还没加到 KA 的歌选版本");return;}
        if(Program.IsCheck&&DiagnosticRows==null)return;
        var target=q;var rules=q.Rules;
        if(action=="versions"){
            choices=null;
            if(!q.BeginPreview())return;Push();
            ResultRow[] rows=[];
            Outcome scan;
            try{
                if(Program.IsCheck){rows=DiagnosticRows!;scan=new(Delivery.Preview,"本地模拟候选");}
                else scan=await Task.Run(()=>KaPlayer.Search(t.Text,rules,null,null,inspect:r=>rows=r));
            }catch{scan=new(Delivery.Unavailable,"读取搜索结果失败");}
            if(closed||target!=q)return;
            q.Finish(null,null,scan,Clock);
            if(q.EditableVersion(id)!=t||rows.Length==0){Notice(rows.Length==0?scan.Note+"，没找到歌":"点歌记录有变化");return;}
            var original=t.Exact?.Key=="manual"?null:t.Exact;
            var verdicts=Versions.Check(rows,t.Text,rules,original,q.Now.Song,q.Duplicates());
            choices=new(Guid.NewGuid().ToString("N"),q,id,Clock,rows,verdicts);
            SendToPanel(new{kind="versions",scope=q.Scope,id,t.Text,choices.Token,rows=verdicts.OrderBy(x=>x.Error!="").ThenByDescending(x=>x.Exact)});
            return;
        }
        var c=choices;
        if(c==null||c.Owner!=q||c.Id!=id||Clock-c.At>120000||data.GetProperty("token").ToString()!=c.Token||
            !data.GetProperty("index").TryGetInt32(out int which)||which<0||which>=c.Rows.Length||c.Verdicts[which].Error!=""){
            Notice("这个版本暂时选不了，请重新搜索");return;
        }
        choices=null;var pick=c.Rows[which];
        if(!q.BeginPreview())return;
        Push();Outcome probe;
        try{
            probe=Program.IsCheck?new(Delivery.Preview,"模拟搜索通过",pick.Song):
                await Task.Run(()=>KaPlayer.Search(pick.Selection.Keyword,rules,null,null,null,pick.Selection));
        }catch{probe=new(Delivery.Unavailable,"没能确认 KA 能否添加，仍用原来的版本");}
        if(closed||target!=q)return;
        q.Finish(null,null,probe,Clock);
        if(probe.Result!=Delivery.Preview||probe.Song==null){Notice("没能更换版本："+probe.Note);return;}
        if(q.EditableVersion(id)!=t){Notice("该点歌记录有变化");return;}
        string? problem=q.ChooseVersion(id,pick);
        if(problem!=null){Notice(problem);return;}
        choices=null;
        Notice(Persist(true)?"已选："+pick.Song.Title+" · "+pick.Song.Artist:"没能保存所选版本，请检查磁盘空间");
    }
    async Task ImportCmd(string action,JsonElement data){
        if(data.GetProperty("scope").ToString()!=q.Scope||q.Busy!=0||importing)return;
        if(Program.IsCheck&&DiagnosticDb==null)return;
        var owner=q;importing=true;
        try{
            if(action=="listSource"){
                string file=Program.IsCheck?DiagnosticDb!:PlaylistReader.DefaultPath;
                if(!Program.IsCheck&&data.TryGetProperty("pick",out var ask)&&ask.ValueKind==JsonValueKind.True){
                    var d=new OpenFileDialog{Title="选择 KA 本地歌单库",Filter="KA 本地数据库|kugou-player.db;*.db;*.sqlite|数据库|*.sqlite3",CheckFileExists=true};
                    if(d.ShowDialog(this)!=true)return;
                    file=d.FileName;
                }
                playlistFile="";
                var lists=await Task.Run(()=>PlaylistReader.Lists(file));
                if(closed||owner!=q)return;
                playlistFile=file;
                SendToPanel(new{kind="listSource",scope=q.Scope,lists});
                return;
            }
            string id=action=="readList"?data.GetProperty("list").ToString():"";
            string path=playlistFile;
            if(action=="readList"&&path==""){Notice("请重新点「读取本地歌单」");return;}
            var preview=await Task.Run(()=>action=="readList"?PlaylistReader.Playlist(path,id):KaPlayer.VisiblePlaylist());
            if(closed||owner!=q)return;
            SendToPanel(new{kind="importPreview",scope=q.Scope,preview});
        }finally{importing=false;if(!closed)SendToPanel(new{kind="importDone",scope=owner.Scope});}
    }
    bool importing;
}
