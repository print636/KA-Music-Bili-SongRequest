using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using KaBridge;

namespace KADesk;

internal static partial class KaPlayer {
    const string Name="KugouAvaloniaPlayer";
    const string Missing="请退出原版 KA，打开补丁版 KA Music";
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
        if(reply.Version!=1)throw new InvalidDataException("补丁版本不符");
        return reply;
    }

    static Song Track(TrackInfo row)=>new(row.Title,row.Artist,row.Seconds);

    public static async Task<Media> Read(){
        if(Program.IsCheck)return Media.Gone("离线自检");
        try{
            var reply=await Call(new("status")).ConfigureAwait(false);
            if(reply.Code!="ok"||reply.State is not Snapshot s)return Media.Gone(Missing);
            var hint=s.Problem!=""?s.Problem:s.Song==null?"请先在 KA 放一首歌":s.Playing?"正在播放":"已暂停";
            return new Media(true,s.Playing,s.Song==null?null:Track(s.Song),s.Position,s.Total,hint){Entry=s.Entry};
        }catch{return Media.Gone(Missing);}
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
        Pin? exact=null,Action<ResultRow[]>? inspect=null,bool lookupOnly=false,Func<bool>? commit=null,Guid entry=default){
        if(Program.IsCheck)return new(Delivery.Cancelled,"自检不连接播放器");
        var query=Versions.PlayerQuery(word);
        if(query.Length is 0 or >128)return new(Delivery.NoMatch,"请检查歌名长度");
        bool sending=false;
        Song? chosen=null;
        try{
            var response=Call(new("search",query)).GetAwaiter().GetResult();
            if(response.Code=="busy")return new(Delivery.Busy,"KA 正在搜歌，稍后再试");
            if(response.Code!="ok"||response.Items is not TrackInfo[] hits)
                return new(Delivery.Busy,"KA 搜歌失败，请检查网络和登录状态");
            var records=hits.Select(t=>new ResultRow(Track(t),t.Album,t.Available){SongId=t.SongId}).ToArray();
            if(inspect!=null){inspect(records);return new(Delivery.Preview,$"找到 {records.Length} 个版本");}
            int index=Versions.Choose(records,word,rules,exact,out var why);
            if(index<0)return new(Delivery.NoMatch,why);
            chosen=records[index].Song;
            var selection=records[index].Selection;
            Outcome Preview(string note)=>new(Delivery.Preview,note,chosen){Selected=selection};
            if(permit==null)return Preview($"找到：{chosen.Title} / {chosen.Artist}，未加歌");
            if(!permit())return new(Delivery.Cancelled,"搜索已取消");
            if(chosen.Same(before))return new(Delivery.Duplicate,"这首歌正在播放",chosen);
            if(recent?.Any(chosen.Same)==true)return new(Delivery.Duplicate,"这首歌刚播过或已在排队",chosen);
            if(lookupOnly)return Preview("已找到歌曲");

            // Recheck the actual playing queue entry, not just the title. The server
            // checks that ID again on KA's UI thread immediately before the insertion.
            var live=Read().GetAwaiter().GetResult();
            if(!live.Online)return new(Delivery.Unavailable,live.Hint);
            if(entry==Guid.Empty||live.Entry!=entry||!CanQueue(before,live))return Preview("KA 正在换歌");
            if(!permit()||commit==null||!commit()||!permit())return new(Delivery.Cancelled,"队列有变化，未加歌");
            sending=true;
            var reply=Call(new("next",Token:hits[index].Token,Expected:entry)).GetAwaiter().GetResult();
            return reply.Code switch{
                "ok"=>new(Delivery.Sent,"已设为 KA 的下一首",chosen){Selected=selection},
                "changed" or "expired"=>Preview("KA 正在换歌"),
                "mode"=>new(Delivery.Unavailable,"请在 KA 退出私人 FM，选择列表循环"),
                "occupied"=>new(Delivery.Unavailable,"KA 已排好下一首，请等它开始播放"),
                "duplicate"=>new(Delivery.Duplicate,"这首歌正在播放",chosen),
                "unavailable"=>new(Delivery.NoMatch,"KA 返回的歌曲信息不可用"),
                _=>new(Delivery.Unknown,"请确认 KA 的下一首，避免重复添加",chosen)
            };
        }catch{
            return sending?new(Delivery.Unknown,"没收到 KA 确认，请核对下一首",chosen):new(Delivery.Unavailable,Missing);
        }
    }
}
