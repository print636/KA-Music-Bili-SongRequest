using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using KaBridge;

namespace KADesk;

internal static partial class KaPlayer {
    const string Name="KugouAvaloniaPlayer";
    const string Missing="没连上 KA，请打开和点歌姬一起更新的补丁版 KA";
#if BRIDGE_TEST
    internal static readonly string PipeName="KA.Bili.Test."+Guid.NewGuid().ToString("N");
#else
    static readonly string PipeName=Wire.Name;
#endif

    static async Task<Reply> Call(Request request){
        using var timeout=new CancellationTokenSource(request.Action=="search"?14500:4700);
        using var pipe=new NamedPipeClientStream(".",PipeName,PipeDirection.InOut,
            PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly,TokenImpersonationLevel.Identification);
        await pipe.ConnectAsync(700,timeout.Token).ConfigureAwait(false);
        await Wire.Write(pipe,request,WireJson.Default.Request,2048,timeout.Token).ConfigureAwait(false);
        var reply=await Wire.Read(pipe,WireJson.Default.Reply,512*1024,timeout.Token).ConfigureAwait(false);
        if(reply.Version!=2)throw new InvalidDataException("补丁版本不符");
        return reply;
    }

    static Song Track(TrackInfo row)=>new(row.Title,row.Artist,row.Seconds);

    public static async Task<Media> Read(){
        if(Program.IsCheck)return Media.Gone("离线自检");
        try{
            var reply=await Call(new("status")).ConfigureAwait(false);
            if(reply.Code!="ok"||reply.State is not Snapshot s)return Media.Gone(Missing);
            var hint=s.Problem!=""?s.Problem:s.Song==null?"请先在 KA 放一首歌":s.Playing?"正在播放":"已暂停";
            return new Media(true,s.Playing,s.Song==null?null:Track(s.Song),s.Position,s.Total,hint){Entry=s.Entry,SongId=s.Song?.SongId??0,Pending=s.Pending,Current=s.Current,Removed=s.Removed};
        }catch{return Media.Gone(Missing);}
    }

    public static async Task<Reply> Remove(Guid order,Guid entry){
        if(Program.IsCheck||entry==Guid.Empty||order==Guid.Empty)return new("invalid");
        try{
            var result=await Call(new("remove",Expected:entry,Order:order)).ConfigureAwait(false);
            if(result.Code!="ok")return result;
            return result.Removed?.Order==order&&result.Removed.Entry==entry?result:new("unknown");
        }catch{return new("unknown");}
    }

    public static async Task<bool> Transport(bool skip){
        if(Program.IsCheck)return false;
        try{return (await Call(new(skip?"skip":"toggle")).ConfigureAwait(false)).Code=="ok";}
        catch{return false;}
    }

    // Only the explicit "打开播放器" action can start KA. Polling and requests never launch it.
    public static void Launch(){
        if(Program.IsCheck)return;
        var path=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"..","KA",Name+".exe"));
        if(!File.Exists(path))throw new IOException("没找到补丁版 KA，请按 README 安装");
        var running=Process.GetProcessesByName(Name);
        try{
            if(running.Any(p=>!string.Equals(p.MainModule?.FileName,path,StringComparison.OrdinalIgnoreCase)))
                throw new IOException("请从托盘退出原版 KA，再打开补丁版");
        }finally{foreach(var p in running)p.Dispose();}
        Process.Start(new ProcessStartInfo(path){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(path)!});
    }

    internal static bool CanQueue(Song? before,Media live,double elapsed=0)=>
        live.Online&&live.Playing&&before!=null&&before.Same(live.Song)&&
        (live.Total<=0||live.Total-live.Position-elapsed>1.0);

    public static Outcome Search(string word,Options rules,Song? before,Func<bool>? permit,Song[]? recent=null,
        Pin? exact=null,Action<ResultRow[]>? inspect=null,bool lookupOnly=false,Func<bool>? commit=null,Guid entry=default,Guid order=default,Guid after=default){
        if(Program.IsCheck)return new(Delivery.Cancelled,"自检不连接播放器");
        var query=Versions.PlayerQuery(word);
        if(query.Length is 0 or >128)return new(Delivery.NoMatch,"请检查歌名长度");
        bool sending=false;
        Song? chosen=null;
        try{
            Reply Ask(Request cmd)=>Call(cmd).GetAwaiter().GetResult();
            var saved=exact?.Pick??Guid.Empty;
            var response=saved!=Guid.Empty?Ask(new("reuse",Token:saved)):Ask(new("search",query));
            if(response.Code=="expired"){
                saved=Guid.Empty;
                response=Ask(new("search",query));
            }
            if(response.Code=="timeout")return new(Delivery.Busy,"KA 搜歌超时，稍后重试");
            if(response.Code=="busy")return new(Delivery.Busy,"KA 正在搜歌，稍后再试");
            if(response.Code!="ok"||response.Items is not TrackInfo[] hits)
                return new(Delivery.Busy,"KA 搜歌失败，请检查网络和登录状态");
            var records=hits.Select(t=>new ResultRow(Track(t),t.Album,t.Available){SongId=t.SongId}).ToArray();
            if(inspect!=null){inspect(records);return new(Delivery.Preview,$"找到 {records.Length} 个版本");}
            int index=Versions.Choose(records,word,rules,exact,out var why);
            if(index<0)return exact!=null&&exact.Pick!=Guid.Empty&&why is ("未找到已选版本" or "没有搜到歌曲")
                ?new(Delivery.Unavailable,"原来的搜索结果已失效，暂时找不到这首歌"):new(Delivery.NoMatch,why);
            chosen=records[index].Song;
            var selection=records[index].Selection;
            Outcome Preview(string note)=>new(Delivery.Preview,note,chosen){Selected=selection};
            if(permit==null)return Preview($"找到：{chosen.Title} / {chosen.Artist}，未加歌");
            if(!permit())return new(Delivery.Cancelled,"搜索已取消");
            if(chosen.Same(before))return new(Delivery.Duplicate,"这首歌正在播放",chosen);
            if(recent?.Any(chosen.Same)==true)return new(Delivery.Duplicate,"这首歌刚播过或已在排队",chosen);
            if(saved==Guid.Empty){
                var kept=Ask(new("keep",Token:hits[index].Token));
                if(kept.Code!="ok"||kept.Items is not {Length:1})return new(Delivery.Busy,"搜索结果已过期，稍后重试");
                saved=kept.Items[0].Token;
            }
            selection=selection with{Pick=saved};
            if(lookupOnly)return Preview("已找到歌曲");

            // Recheck the actual playing queue entry, not just the title. The server
            // checks that ID again on KA's UI thread immediately before the insertion.
            var live=Read().GetAwaiter().GetResult();
            if(!live.Online)return new(Delivery.Unavailable,live.Hint);
            if(entry==Guid.Empty||live.Entry!=entry||!CanQueue(before,live))return Preview("KA 正在换歌");
            if(!permit()||commit==null||!commit()||!permit())return new(Delivery.Cancelled,"队列有变化，未加歌");
            sending=true;
            var reply=Call(new("next",Token:hits[index].Token,Expected:entry,Order:order,After:after)).GetAwaiter().GetResult();
            return reply.Code switch{
                "ok" when reply.Inserted!=Guid.Empty&&(selection.SongId==0||selection.SongId==reply.SongId)
                    =>new(Delivery.Sent,"已排进 KA",chosen){Selected=selection,Entry=reply.Inserted},
                "changed" or "expired"=>Preview("KA 正在换歌"),
                "mode"=>new(Delivery.Unavailable,"请在 KA 退出私人 FM，选择列表循环"),
                "occupied"=>new(Delivery.Unavailable,"KA 的播放顺序变了，请先检查播放列表"),
                "full"=>new(Delivery.Unavailable,"KA 待播队列已满"),
                "duplicate"=>new(Delivery.Duplicate,"这首歌正在播放或已排队",chosen),
                "unavailable"=>new(Delivery.NoMatch,"KA 返回的歌曲信息不可用"),
                _=>new(Delivery.Unknown,"请检查 KA 的播放列表，避免重复添加",chosen)
            };
        }catch(OperationCanceledException) when(!sending){
            return new(Delivery.Busy,"KA 响应超时，稍后重试");
        }catch{
            return sending?new(Delivery.Unknown,"没收到 KA 确认，请检查播放列表",chosen):new(Delivery.Unavailable,Missing);
        }
    }
}
