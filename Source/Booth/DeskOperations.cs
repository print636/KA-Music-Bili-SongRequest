using System.IO;
using System.Text.Json;
using Microsoft.Win32;
namespace KADesk;

internal sealed partial class Desk {
    long offlineAt;
    string playlistFile="";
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
