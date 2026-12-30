using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;
namespace KADesk;

internal sealed partial class Desk {
    readonly LrcBank lyrics=new(Program.Home);
    object? totals,sessionTotals;
    int totalsRevision=-1;
    void BindExtra(){
        totalsRevision=-1;
        room.AdvancedMode=q.Features.Gated;
        room.ReplyGap=q.Features.ReplyGap;
        q.ReplyOut=room.EnqueueReply;
    }
    object ExtraState(){
        if(totalsRevision!=q.Revision){
            totals=q.Plus.Stats.Summary();sessionTotals=q.Plus.Current?.Stats.Summary();totalsRevision=q.Revision;
        }
        return new{stats=totals,session=sessionTotals,recaps=q.Plus.Finished,
            sessionKey=q.Plus.Current?.Key,pausedAt=q.Plus.Current?.PausedAt?.ToString("MM-dd HH:mm"),pauseReason=q.Plus.Current?.PauseReason,
            q.Features.AutoStart,q.Features.AutoSettle,q.Features.SettleOnLeave,q.Features.LearnGifts,q.Features.TrackTotals,
            gifts=q.Plus.Learned,room.Live,events=room.EventHint,replies=room.Replies,sendState=room.ReplyState,
            catalogCount=q.Index.Count,gated=q.Features.Gated,lyrics=q.Features.Lyrics,standby=q.Features.Standby};
    }
    // The full catalogue is only sent when opening settings. This view is the local, navigation-locked panel.
    void SettingsToPanel(string kind){
        if(panelReady&&!closed)view.CoreWebView2.PostWebMessageAsJson(
            JsonSerializer.Serialize(new{kind,scope=q.Scope,r=q.Features},Program.Json));
    }
    async Task ExtraCmd(string action,JsonElement data){
        string Field(string name)=>data.TryGetProperty(name,out var e)?e.ToString():"";
        if(Field("scope")!=q.Scope)return;
        switch(action){
            case "getExtras":SettingsToPanel("extraSettings");return;
            case "extras":{
                if(q.Busy!=0||remoteActive||room.Testing){Notice("请等当前操作或弹幕测试结束后再保存");return;}
                var next=(data.GetProperty("data").Deserialize<Extras>(Program.Json)??new()).Valid();
                bool change=next.Gated!=q.Features.Gated&&room.Id!="";
                if(change&&(Field("reconnect")!="yes"||room.Real!=q.Scope||!room.Online||Program.IsCheck)){
                    Notice("请先断开弹幕，再更改点歌资格");return;
                }
                if(change){startWhenConnected=true;Auto(false);room.ArmReplies(false);}
                q.Configure(next);BindExtra();
                if(!Persist(true)){Notice("设置保存失败");return;}
                if(change)await room.Retry();
                if(closed||Field("scope")!=q.Scope)return;
                SettingsToPanel("extraSaved");
                Notice(change?"设置已保存，正在重连":"已保存进阶设置");return;
            }
            case "replies":{
                bool enable=Field("consent")=="current";
                if(enable&&(Program.IsCheck||room.Real!=q.Scope||!room.Online||room.Testing||diskError!="")){
                    Notice("请先连上这个直播间，结束弹幕测试后再开启");return;
                }
                room.ArmReplies(enable);Notice(enable?"已开启自动回复":"自动回复已关闭");return;
            }
            case "importLrc":{
                var result=lyrics.Import(Field("text"),Field("title"),Field("artist"));
                Notice($"已导入 {result.Count} 行 · {result.Title} / {result.Artist}");return;
            }
            case "copyLyrics":
                if(!Program.IsCheck&&overlay){Clipboard.SetText(Output.Url+"lyrics");Notice("已复制歌词挂件地址，建议尺寸 720 × 170");}
                return;
            case "exportStats":{
                if(Program.IsCheck)return;
                var scope=q.Scope;string csv=q.Plus.Stats.Csv(scope);
                var file=new SaveFileDialog{Title="导出本房统计",Filter="CSV 文件|*.csv",DefaultExt=".csv",
                    FileName=$"点歌统计-{scope}-{DateTime.Now:yyyyMMdd-HHmmss}.csv",OverwritePrompt=true};
                if(file.ShowDialog(this)==true){
                    File.WriteAllText(file.FileName,csv,new UTF8Encoding(true));Notice("已导出 "+scope+" 的统计");
                }
                return;
            }
            case "startRun":
                if(q.Plus.Current!=null){Notice("本场统计还没结束");return;}
                q.OpenRun("手动开场");Notice(Persist(true)?"已开始统计本场数据":"未能保存本场统计，请检查磁盘空间");return;
            case "resumeRun":
                if(!q.ResumeRun(Field("key"))){Notice("场次变了，请到「本场结算」查看当前记录");return;}
                offlineAt=0;Notice(Persist(true)?"已继续本场统计":"本场状态保存失败");return;
            case "settleRun":
                if(Field("confirm")!="yes")return;
                if(q.Plus.Current?.Key!=Field("key")||!q.Settle("手动结算")){Notice("场次变了，请核对后重新结算");return;}
                Notice(Persist(true)?"本场已结算，队列不变":"结算单保存失败，稍后会自动重试");return;
            case "exportRun":{
                if(Program.IsCheck)return;
                var row=q.Plus.Finished.Find(x=>x.Key==Field("key"));if(row==null)return;
                var file=Reports.PathOf(Program.Home,q.Scope,row.Key);
                var dialog=new SaveFileDialog{FileName="本场点歌-"+q.Scope+"-"+row.Key+".csv",Filter="CSV 文件|*.csv",OverwritePrompt=true};
                if(dialog.ShowDialog(this)==true&&!string.Equals(dialog.FileName,file,StringComparison.OrdinalIgnoreCase)){
                    File.Copy(file,dialog.FileName,true);Notice("已另存本场结算单");
                }
                return;
            }
            case "resetStats":
                if(Field("confirm")!="yes")return;
                q.ResetStats();Notice(Persist(true)?"累计统计已清零，点歌历史不变":"未能保存统计，请检查磁盘空间");return;
        }
    }
}
