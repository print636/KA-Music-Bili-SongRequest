using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.IO.Pipes;
using KaBridge;
using KADesk;
using KaMusic.Core.Contracts;
using KaMusic.Core.Playback;

// No KA process or account. Uses KA's actual queue and the patch's host, protocol,
// insertion guard and the shipping client's request logic on a unique test pipe.
internal sealed class BridgeTests : IPlayer<Track>
{
    private readonly PlaybackQueue queue = new();
    private readonly BridgeInsert insert = new();
    private bool playing = true;
    private bool invalidMode;
    private double position = 20;
    private int inserts;
    private bool loseReply;
    private static Track SongData(long id, string title) =>
        new() { AlbumAudioId = id, Name = title, Singer = "测试", AlbumName = "专辑", DurationSeconds = 180 };
    public TrackInfo Describe(Track t) => new(t.Name, t.Singer, t.AlbumName, 180, t.AlbumAudioId);
    public Task<Track[]> Find(string query, CancellationToken ct) =>
        Task.FromResult<Track[]>(query == "空" ? [] :
            [SongData(query.StartsWith("丙曲") ? 3 : 2, query.StartsWith("丙曲") ? "丙曲" : "乙曲"), SongData(4,"乙曲")]);

    private Snapshot State() => new(queue.CurrentEntry!.Id,playing,position,180,Describe(queue.CurrentTrack!),
        invalidMode ? "mode" : "");

    public Task<Reply> Read(bool all, CancellationToken ct) =>
        Task.FromResult(new Reply("ok",all ? queue.Items.Select(Describe).ToArray() : null,State()));

    public Task<Reply> Control(string cmd, Track? song, Guid expected, CancellationToken ct)
    {
        if(cmd == "skip"){queue.SelectIndex(queue.CurrentIndex+1);return Task.FromResult(new Reply("ok"));}
        if(cmd == "toggle"){playing=!playing;return Task.FromResult(new Reply("ok"));}
        lock(queue)
        {
            var result=insert.Next(queue,State(),expected,song!.AlbumAudioId,
                ()=>PlaybackQueueEntry.Create(song), entry=>{inserts++;return queue.AddEntryToNext(entry);},ct);
            if(loseReply)throw new IOException("Simulated failure after queue mutation.");
            return Task.FromResult(result);
        }
    }

    private static async Task<Reply> Rpc(Request request)
    {
        using var timeout=new CancellationTokenSource(5000);
        using var pipe=new NamedPipeClientStream(".",KaPlayer.PipeName,PipeDirection.InOut,
            PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(timeout.Token);
        await Wire.Write(pipe,request,WireJson.Default.Request,2048,timeout.Token);
        return await Wire.Read(pipe,WireJson.Default.Reply,512*1024,timeout.Token);
    }
    private static void Check(bool value,string label)
    {
        if(!value)throw new Exception(label);
        Console.WriteLine("PASS "+label);
    }
    private static bool CallsBridge(string output)
    {
        using var dll=File.OpenRead(Path.Combine(output,"KA","KugouAvaloniaPlayer.dll"));
        using var pe=new PEReader(dll);
        var md=pe.GetMetadataReader();
        return md.MemberReferences.Any(h=>md.GetString(md.GetMemberReference(h).Name)=="StartSongRequests");
    }

    private async Task Run()
    {
        Check(CallsBridge(Environment.GetEnvironmentVariable("KA_TEST_OUT")!), "patched desktop assembly references bridge startup");
        Check(KaPlayer.PipeName.StartsWith("KA.Bili.Test.") && KaPlayer.PipeName!=Wire.Name,"isolated test pipe");
        queue.RestoreEntries([PlaybackQueueEntry.Create(SongData(1,"甲曲")),PlaybackQueueEntry.Create(SongData(9,"原曲"))],0);
        using var server=new BridgeHost<Track>(KaPlayer.PipeName,this);
        server.Start();
        var rules=new Options();
        var initial=await KaPlayer.Read();
        Check(initial.Playing&&initial.Entry==queue.CurrentEntry!.Id&&initial.Song?.Title=="甲曲","status including queue entry ID");
        Check((await Rpc(new("unknown"))).Code=="invalid"&&(await Rpc(new("skip",Version:99))).Code=="version","reject unknown action and protocol");
        Check((await Rpc(new("search",new string('a',129)))).Code=="invalid","reject long query");
        using(var bad=new NamedPipeClientStream(".",KaPlayer.PipeName,PipeDirection.InOut,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly))
        {
            await bad.ConnectAsync(3000);
            await bad.WriteAsync(BitConverter.GetBytes(int.MaxValue));
            using var limit=new CancellationTokenSource(4000);
            try{Check(await bad.ReadAsync(new byte[1],limit.Token)==0,"reject oversized frame");}
            catch(IOException){Check(true,"reject oversized frame");}
        }
        Check((await Rpc(new("next",Token:Guid.NewGuid(),Expected:initial.Entry))).Code=="expired","reject invented track token");
        var preview=KaPlayer.Search("乙曲",rules,null,null);
        Check(preview.Result==Delivery.Preview&&preview.Selected?.SongId==2&&inserts==0,"search only: first result, no queue mutation");
        Check(KaPlayer.Search("空",rules,null,null).Result==Delivery.NoMatch,"no match");
        ResultRow[] rows=[];
        KaPlayer.Search("乙曲",rules,null,null,inspect:r=>rows=r);
        Check(rows.Length==2&&Versions.Choose(rows,"乙曲",rules,rows[1].Selection,out _)==1,"manual selection pins the song ID");
        Check(KaPlayer.Search("丙曲",rules,initial.Song,()=>true,lookupOnly:true).Selected?.SongId==3&&inserts==0,"lookup only");
        Outcome Submit(Media media,string keyword,Func<bool> commit) =>
            KaPlayer.Search(keyword,rules,media.Song,()=>true,commit:commit,entry:media.Entry);
        Check(Submit(initial,"乙曲",()=>false).Result==Delivery.Cancelled&&inserts==0,"cancel before commit");
        var ticket=(await Rpc(new("search","乙曲"))).Items![0];
        var cmd=new Request("next",Token:ticket.Token,Expected:Guid.NewGuid());
        Check((await Rpc(cmd)).Code=="changed"&&(await Rpc(cmd)).Code=="expired","wrong entry and one-use token");
        invalidMode=true;
        Check(Submit(initial,"乙曲",()=>true).Result==Delivery.Unavailable&&inserts==0,"wrong mode");
        invalidMode=false;
        position=179.5;
        Check(Submit(initial,"乙曲",()=>true).Result==Delivery.Preview&&inserts==0,"near end");
        position=20;
        Check(Submit(initial,"乙曲",()=>{playing=false;return true;}).Result==Delivery.Preview&&inserts==0,"paused after final client check");
        playing=true;
        Check(Submit(initial,"乙曲",()=>true).Result==Delivery.Sent&&inserts==1,"insert next through client and real KA queue");
        Check(Submit(initial,"丙曲",()=>true).Result==Delivery.Unavailable&&inserts==1,"do not displace pending next");
        Check(await KaPlayer.Transport(true)&&queue.CurrentTrack?.AlbumAudioId==2,"advance fake playback");
        var second=await KaPlayer.Read();
        Check(Submit(initial,"丙曲",()=>true).Result==Delivery.Preview&&inserts==1,"stale client entry");
        Check(Submit(second,"丙曲",()=>true).Result==Delivery.Sent&&inserts==2,"second insert after track change");
        var list=(await Rpc(new("queue"))).Items!;
        Check(list.Select(x=>x.SongId).SequenceEqual(new long[]{1,2,3,9}),"A B C original: correct order");
        Check(await KaPlayer.Transport(false)&&!playing,"toggle fake playback");
        playing=true;queue.SelectIndex(2);loseReply=true;
        Check(Submit(await KaPlayer.Read(),"乙曲",()=>true).Result==Delivery.Unknown&&inserts==3,"no automatic retry after ambiguous result");
        server.Dispose();
        await Task.Delay(120);
        Check(!(await KaPlayer.Read()).Online,"missing bridge: no UI fallback");
    }
    public static async Task<int> Main()
    {
        try{await new BridgeTests().Run();return 0;}
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
