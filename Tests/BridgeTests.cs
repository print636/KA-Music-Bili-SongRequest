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
    private int searches;
    public async Task<Track[]> Find(string query, CancellationToken ct)
    {
        Interlocked.Increment(ref searches);
        if(query=="慢")await Task.Delay(1500);
        if(query=="丁曲")return [SongData(5,"丁曲")];
        return query=="空"?[]:[SongData(query.StartsWith("丙曲") ? 3 : 2, query.StartsWith("丙曲") ? "丙曲" : "乙曲"), SongData(4,"乙曲")];
    }

    private Snapshot State() => new(queue.CurrentEntry!.Id,playing,position,180,Describe(queue.CurrentTrack!),
        invalidMode ? "mode" : "",insert.Pending,insert.Current,insert.Removed);

    public Task<Reply> Read(bool all, CancellationToken ct) =>
        Task.FromResult(new Reply("ok",all ? queue.Items.Select(Describe).ToArray() : null,State()));

    public Task<Reply> Control(string cmd, Track? song, Guid expected, CancellationToken ct, Guid order = default, Guid after = default)
    {
        if(cmd == "skip"){queue.SelectIndex(queue.CurrentIndex+1);return Task.FromResult(new Reply("ok"));}
        if(cmd == "toggle"){playing=!playing;return Task.FromResult(new Reply("ok"));}
        lock(queue)
        {
            if(cmd=="remove"){
                var removed=insert.Remove(queue,order,expected,queue.RemoveEntry,ct);
                if(loseReply)throw new IOException("Lost deletion receipt");
                return Task.FromResult(removed);
            }
            var result=insert.Next(queue,State(),expected,song!.AlbumAudioId,
                ()=>PlaybackQueueEntry.Create(song), entry=>{inserts++;return queue.AddEntryToNext(entry);},ct,order,after,e=>{inserts++;queue.AddEntriesToEnd([e]);},queue.Move);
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

    private void CheckExistingTracks()
    {
        // Existing track IDs must be MOVED, not copied. One-based rows are printed for diagnosis.
        var items = Enumerable.Range(1,445).Select(n=>PlaybackQueueEntry.Create(SongData(n,"fixture"+n))).ToArray();
        queue.RestoreEntries(items,38);
        var guard=new BridgeInsert();
        string Move(PlaybackQueueEntry target){
            var before=queue.CurrentIndex;
            var oldIndex=queue.IndexOfEntry(target.Id);
            var current=queue.CurrentEntry!.Id;
            var reply=guard.Next(queue,State(),current,target.Track.AlbumAudioId,()=>target,queue.AddEntryToNext,CancellationToken.None);
            Console.WriteLine($"target={oldIndex+1} current={before+1}->{queue.CurrentIndex+1} actual={queue.IndexOfEntry(target.Id)+1} next={queue.CurrentIndex+2} reply={reply.Code}");
            return reply.Code;
        }
        var first=Move(items[24]);
        Check(queue.CurrentEntry==items[38] && queue.Entries[queue.CurrentIndex+1]==items[24],"first existing item moved to actual next");
        var second=Move(items[15]);
        Check(first=="ok" && second=="occupied" && queue.Entries[queue.CurrentIndex+1]==items[24],"confirm moved entry and do not overwrite pending song");
        queue.SelectIndex(queue.CurrentIndex+1);
        Check(Move(items[15])=="ok" && queue.Entries[queue.CurrentIndex+1]==items[15] && queue.Count==445,"second earlier item follows first after advancing");
        queue.SelectIndex(queue.CurrentIndex+1);
        Check(Move(items[111])=="ok" && queue.Entries[queue.CurrentIndex+1]==items[111],"later existing song");
        queue.RestoreEntries(items,444);
        guard=new BridgeInsert();
        Check(Move(items[0])=="ok" && queue.Entries[^1]==items[0],"move first after last");
        queue.RestoreEntries(items,10);
        guard=new BridgeInsert();
        Check(Move(items[11])=="ok","already next");
        var mismatched=new BridgeInsert().Next(queue,State(),queue.CurrentEntry!.Id,items[7].Track.AlbumAudioId,
            ()=>items[7],entry=>entry,CancellationToken.None);
        Check(mismatched.Code=="unknown","still reject a false acknowledgement");
    }

    private static void CheckPositions()
    {
        int count=0, appended=0;
        foreach(int n in Enumerable.Range(1,32).Concat(new[]{100,300,445,1000}))
        {
            var rows=Enumerable.Range(1,n).Select(i=>PlaybackQueueEntry.Create(SongData(i,"曲"+i))).ToArray();
            var cases=n<=32?Enumerable.Range(0,n).ToArray():new[]{0,1,n/2,n-2,n-1};
            foreach(int pos in cases)foreach(int target in cases.Append(n))
            {
                var instance=new BridgeTests();
                var q=instance.queue;
                q.RestoreEntries(rows,pos);
                var song=target<n?rows[target]:PlaybackQueueEntry.Create(SongData(n+1,"新歌"));
                var result=instance.Queue(song,default);
                var reference=rows.ToList();
                if(target!=pos){
                    reference.Remove(song);reference.Insert(reference.IndexOf(rows[pos])+1,song);
                }
                if(result.Code!=(target==pos?"duplicate":"ok")||!reference.SequenceEqual(q.Entries)||q.CurrentEntry!=rows[pos])
                    throw new Exception($"position {n}/{pos}/{target}");
                count++;
                if(target==pos)continue;
                var last=target>0?rows[0]:rows[^1];
                if(last==rows[pos]||last==song)last=PlaybackQueueEntry.Create(SongData(n+2,"另一首"));
                var tail=instance.Queue(last,result.Inserted);
                reference.Remove(last);reference.Insert(reference.IndexOf(song)+1,last);
                if(tail.Code!="ok"||!reference.SequenceEqual(q.Entries)||q.CurrentEntry!=rows[pos])
                    throw new Exception($"append {n}/{pos}/{target}");
                appended++;
            }
        }
        Check(count==12088&&appended>11000,$"verify {count} first positions and {appended} immediate appends");
        var ex=new BridgeTests();
        var original=Enumerable.Range(1,445).Select(i=>PlaybackQueueEntry.Create(SongData(i,"曲"+i))).ToArray();
        ex.queue.RestoreEntries(original,38);
        var head=ex.Queue(original[24],default);
        var next=ex.Queue(original[15],head.Inserted);
        Check(next.Code=="ok"&&ex.queue.Count==445&&ex.queue.CurrentEntry==original[38]&&
            ex.queue.Entries.Skip(ex.queue.CurrentIndex+1).Take(2).SequenceEqual([original[24],original[15]]),
            "rows 25 and 16 both moved in order before playback advances");
        ex.queue.SelectEntry(original[24].Id);ex.queue.SelectEntry(original[15].Id);ex.queue.SelectEntry(original[38].Id);
        Check(ex.Queue(original[14],default).Code=="ok","revisiting parent has no stale lock");
        var sameHash=new PlaybackQueue();
        var siblings=new[]{41,90,42}.Select(i=>PlaybackQueueEntry.Create(new Track{AlbumAudioId=i,Hash=i==90?"other":"same"})).ToArray();
        sameHash.RestoreEntries(siblings,1);
        Check(BridgeInsert.Resolve(sameHash,42,()=>siblings[0],()=>throw new Exception())==siblings[2],
            "prefer exact album audio ID over matching hash");
        int trials=0;
        var rand=new Random(611);
        foreach(int size in new[]{1,2,10,32,100,445,1000})for(int run=0;run<10;run++){
            var sim=new BridgeTests();
            var q=sim.queue;
            var list=Enumerable.Range(1,size).Select(i=>PlaybackQueueEntry.Create(SongData(i,"曲"+i))).ToList();
            int pos=rand.Next(size),id=size;q.RestoreEntries(list,pos);
            for(int step=0;step<100;step++){
                var parent=list[pos];bool create=list.Count==1||rand.Next(5)==0;
                int t=rand.Next(list.Count-1);if(t>=pos)t++;
                var wanted=create?PlaybackQueueEntry.Create(SongData(++id,"新曲")):list[t];
                var reply=sim.Queue(wanted,default);
                list.Remove(wanted);pos=list.IndexOf(parent)+1;list.Insert(pos,wanted);
                if(reply.Code!="ok"||!list.SequenceEqual(q.Entries)||q.CurrentEntry!=parent||
                   sim.Queue(parent,default).Code!="occupied"||!q.SelectEntry(wanted.Id)||q.CurrentIndex!=pos)
                    throw new Exception($"sequence {size}/{run}/{step}");
                trials++;
            }
        }
        Check(trials==7000,"7000 continuous queue transitions");
    }
    private Reply Queue(PlaybackQueueEntry e,Guid after)=>insert.Next(queue,State(),queue.CurrentEntry!.Id,e.Track.AlbumAudioId,
        ()=>e,queue.AddEntryToNext,CancellationToken.None,Guid.NewGuid(),after,x=>queue.AddEntriesToEnd([x]),queue.Move);

    private async Task Run()
    {
        CheckExistingTracks();
        CheckPositions();
        Check(CallsBridge(Environment.GetEnvironmentVariable("KA_TEST_OUT")!), "patched desktop assembly references bridge startup");
        Check(KaPlayer.PipeName.StartsWith("KA.Bili.Test.") && KaPlayer.PipeName!=Wire.Name,"isolated test pipe");
        queue.RestoreEntries([PlaybackQueueEntry.Create(SongData(1,"甲曲")),PlaybackQueueEntry.Create(SongData(9,"原曲"))],0);
        using var server=new BridgeHost<Track>(KaPlayer.PipeName,this){SearchTimeoutMs=500};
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
        var line=new Line();line.Arm(true);line.Observe(initial,1000);
        line.Add("host","主播","乙曲",1010);line.Add("host","主播","丙曲",1020);
        int before=searches;
        for(int i=0;i<2;i++){
            var task=line.BeginWork(1100+i*100)!;
            var result=KaPlayer.Search(task.Text,line.Rules,initial.Song,()=>true,line.Conflicts(task),task.Target,
                commit:()=>line.CommitHead(task),entry:initial.Entry,order:task.Order,after:line.Tail);
            line.Finish(task,initial.Song,result,1150+i*100);
            Check(result.Result==Delivery.Sent&&result.Entry!=Guid.Empty&&line.Response.Contains($"第 {i+1} 位")&&
                  queue.CurrentIndex==0&&inserts==i+1,"direct KA confirmation "+(i+1));
        }
        Check(searches-before==2&&line.Count==2&&line.List.Count==0,"one search per song, both in KA before A ends");
        Check(Submit(initial,"丙曲",()=>true).Result==Delivery.Unavailable&&inserts==2,"do not displace pending next");
        var list=(await Rpc(new("queue"))).Items!;
        Check(list.Select(x=>x.SongId).SequenceEqual(new long[]{1,2,3,9}),"A B C original: correct order");
        var wrong=initial with{Entry=Guid.NewGuid(),Song=line.Sent!.Song,SongId=777};
        var archive=System.Text.Json.JsonSerializer.Deserialize<Archive>(System.Text.Json.JsonSerializer.Serialize(line.Snapshot()));
        var copy=Line.Open("local",new(),archive);
        copy.Observe(wrong,1400);
        Check(copy.Played==0&&copy.Count==2&&copy.Tail==line.Tail,"same title wrong entry cannot acknowledge; restore full queue");
        copy=Line.Open("local",new(),archive);
        copy.Observe(await KaPlayer.Read(),1500);copy.Arm(true);
        for(int i=0;i<245;i++)copy.Observe(copy.Now with{Position=20+i%120},2000+1000*i);
        Check(copy.Auto&&!copy.Unsafe&&copy.Count==2,"seek backward on same entry does not pause queue");
        Check(await KaPlayer.Transport(true)&&queue.CurrentTrack?.AlbumAudioId==2,"advance fake playback");
        var second=await KaPlayer.Read();
        line.Observe(second with{Song=second.Song! with{Seconds=183}},260000);
        Check(line.Played==1&&line.Count==1&&line.Playing?.Id==1,"receipt tolerates duration drift");
        line.Observe(second with{Entry=Guid.NewGuid(),SongId=777},260200);
        Check(line.Playing==null,"clear requester for another recording");
        Check(Submit(initial,"丙曲",()=>true).Result==Delivery.Preview&&inserts==2,"stale client entry");
        Check(await KaPlayer.Transport(false)&&!playing,"toggle fake playback");
        playing=true;queue.SelectIndex(2);
        var third=await KaPlayer.Read();
        line.Observe(third,261100);
        Check(line.Played==2&&line.Count==0&&line.Playing?.Id==2,"second track confirmed without new search");
        var timed=KaPlayer.Search("慢",rules,null,null);
        Check(timed.Result==Delivery.Busy&&timed.Note.Contains("超时")&&(await KaPlayer.Read()).Online&&
            KaPlayer.Search("乙曲",rules,null,null).Result==Delivery.Preview,"timeout does not misreport an offline player or block next search");
        var retry=new Line();retry.Observe(third,10);retry.Arm(true);retry.Add("host","主播","乙曲",11);
        var task2=retry.BeginWork(20)!;
        var cached=KaPlayer.Search(task2.Text,rules,third.Song,()=>true,lookupOnly:true);
        retry.Finish(task2,third.Song,cached,30);
        Check(!retry.Response.Contains("点歌成功")&&retry.Count==1,"search alone is not a queue confirmation");
        task2=retry.BeginWork(1500)!;before=searches;loseReply=true;
        var lost=KaPlayer.Search(task2.Text,rules,third.Song,()=>true,exact:task2.Target,commit:()=>retry.CommitHead(task2),
            entry:third.Entry,order:task2.Order);
        retry.Finish(task2,third.Song,lost,1600);
        Check(lost.Result==Delivery.Unknown&&inserts==3&&searches==before,"reuse pick after transition, do not retry ambiguous insertion");
        var recovered=Line.Open("local",new(),retry.Snapshot());
        Check(recovered.Unsafe&&recovered.Add("host","主播","乙曲",1700)!=null,"uncertain request survives restart");
        recovered.Observe(await KaPlayer.Read(),1800);
        Check(!recovered.Unsafe&&recovered.Sent?.Item.Id==task2.Id&&inserts==3,"recover lost receipt by order ID without reinserting");
        server.Dispose();
        await Task.Delay(120);
        Check(!(await KaPlayer.Read()).Online,"missing bridge: no UI fallback");
    }
    private static void CheckRestart(Line original,PlaybackQueue prior){
        var dir=Directory.CreateTempSubdirectory("KA-Resume-").FullName;
        var shelf=new Shelf(dir);shelf.Save(original);shelf.Select(original.Scope);
        var saved=BridgeInsert.ReadSaved(Path.Combine(dir,"Queues-v02"));
        Check(saved.Length==3,"startup reads exact saved orders from isolated snapshot");
        PlaybackQueue Fresh(IEnumerable<Track> list){
            var q=new PlaybackQueue();q.Restore(list.ToList());q.SelectIndex(0);return q;
        }
        var tracks=prior.Items.ToArray();
        var guard=new BridgeInsert();
        var changed=Fresh([tracks[0],tracks[2],tracks[1],tracks[3],tracks[4]]);
        Check(!guard.Restore(changed,saved)&&guard.Pending.Length==0,"refuse reordered block, no partial adoption");
        Check(!guard.Restore(Fresh(tracks.Append(tracks[1])),saved),"refuse ambiguous duplicate recording IDs");
        Check(!guard.Restore(Fresh(tracks.Take(3)),saved),"refuse truncated queue");
        Check(!guard.Restore(Fresh(tracks),[saved[0],saved[1] with{SongId=700},saved[2]]),"same title with wrong recording rejected");
        Check(!guard.Restore(Fresh(tracks),[saved[0],saved[1] with{Order=saved[0].Order},saved[2]]),"duplicate order ID rejected");
        var q=Fresh(tracks);
        var before=q.Entries.Select(x=>x.Id).ToArray();
        Check(guard.Restore(q,saved)&&!guard.Restore(q,saved)&&q.CurrentIndex==0&&
            q.Entries.Select(x=>x.Id).SequenceEqual(before),"KA cold start: restore receipts once without queue mutation");
        Media Frame(bool play)=>new Media(true,play,new(q.CurrentTrack!.DisplayTitle,"测试",180),10,180,""){
            SongId=q.CurrentTrack.AlbumAudioId,Entry=q.CurrentEntry!.Id,Pending=guard.Pending,Current=guard.Current};
        var line=shelf.Load(original.Scope,new());
        line.Observe(Media.Gone("offline"),100);line.Observe(Media.Gone("offline"),130000);
        Check(line.Count==3&&!line.Unsafe,"starting desk before KA keeps saved requests");
        var oldTail=line.Tail;
        line.Observe(Frame(false) with{Pending=guard.Pending.Reverse().ToArray()},130100);
        Check(line.Tail==oldTail,"out of order receipts cannot relink any song");
        line.Observe(Frame(false),130200);
        Check(line.Tail!=oldTail&&line.Queued.Select(x=>x.Parent).SequenceEqual(before.Take(3))&&
            line.Queued.Select(x=>x.Entry).SequenceEqual(before.Skip(1).Take(3)),"paused cold start relinks whole pending chain");
        line.Arm(true);line.Observe(Frame(true),131000);line.Observe(Frame(true),139000);
        Check(line.Auto&&line.Count==3&&line.Played==0&&!line.Unsafe,"no false quarantine or playback credit after cold start");
        var target=line.Queued.ElementAt(1);
        Check(guard.Remove(q,target.Item.Order,saved[1].Entry,q.RemoveEntry,default).Code=="changed"&&q.Count==5,
            "stale entry ID cannot delete the new copy");
        q.SelectIndex(1);
        var late=shelf.Load(original.Scope,new());
        late.Observe(Frame(true),100);
        Check(late.Played==1&&late.Sent?.Entry==before[2]&&late.Playing?.Order==saved[0].Order,
            "first song started before desk reconnects: current and remaining IDs matched");
        var reply=guard.Remove(q,target.Item.Order,target.Entry,q.RemoveEntry,default);
        Check(reply.Code=="ok"&&late.ConfirmRemoval(reply.Removed!,200)&&late.Sent?.Entry==before[3]&&
            late.Sent.Parent==before[1]&&q.CurrentEntry!.Id==before[1]&&q.Entries[^1].Id==before[4],
            "delete after cold start keeps current and original tail intact");
    }
    private async Task DeleteTests()
    {
        var original=PlaybackQueueEntry.Create(SongData(9,"原曲"));
        var a=PlaybackQueueEntry.Create(SongData(1,"甲曲"));
        queue.RestoreEntries([a,original],0);
        using var server=new BridgeHost<Track>(KaPlayer.PipeName,this);
        server.Start();
        var line=new Line();line.Arm(true);line.Observe(await KaPlayer.Read(),100);
        int time=200;
        Slot Add(string name){
            if(line.Add("host","主播",name,time++)!=null)throw new Exception("add "+name);
            var t=line.BeginWork(time++)!;
            var match=KaPlayer.Search(t.Text,line.Rules,line.Now.Song,()=>true,line.Conflicts(t),t.Target,
                commit:()=>line.CommitHead(t),entry:line.Now.Entry,order:t.Order,after:line.Tail);
            line.Finish(t,line.Now.Song,match,time++);
            if(match.Result!=Delivery.Sent)throw new Exception("queue "+name+": "+match.Note);
            return line.Queued.Last();
        }
        async Task Delete(Slot slot){
            var reply=await KaPlayer.Remove(slot.Item.Order,slot.Entry);
            if(reply.Code!="ok"||reply.Removed==null||!line.ConfirmRemoval(reply.Removed,time++))
                throw new Exception("delete: "+reply.Code);
        }
        bool Synced(params long[] expected)=>queue.Items.Select(x=>x.AlbumAudioId).SequenceEqual(expected)&&
            queue.CurrentEntry==a&&queue.Entries.Last()==original&&
            line.Queued.Select(x=>x.Entry).SequenceEqual(insert.Pending.Select(x=>x.Entry))&&
            line.Queued.Select(x=>x.Parent).SequenceEqual(queue.Entries.Take(line.Count).Select(x=>x.Id));
        var b=Add("乙曲");var c=Add("丙曲");var d=Add("丁曲");
        Check(Synced(1,2,3,5,9),"three pending, original tail intact");
        CheckRestart(line,queue);
        Check((await Rpc(new("remove"))).Code=="invalid"&&
            (await KaPlayer.Remove(b.Item.Order,c.Entry)).Code!="ok"&&
            (await KaPlayer.Remove(b.Item.Order,original.Id)).Code!="ok"&&
            (await KaPlayer.Remove(b.Item.Order,a.Id)).Code=="playing"&&Synced(1,2,3,5,9),
            "reject empty, mismatched, original and playing entries without mutation");
        playing=false;
        await Delete(c);
        Check(Synced(1,2,5,9)&&line.Tail==d.Entry,"remove middle while paused and repair successor");
        await Delete(d);
        Check(Synced(1,2,9)&&line.Tail==b.Entry&&line.WidgetFeedback(Environment.TickCount64)=="",
            "remove tail and clear stale success");
        playing=true;c=Add("丙曲");d=Add("丁曲");
        await Delete(b);
        Check(Synced(1,3,5,9)&&line.Sent?.Entry==c.Entry,"remove next and promote the correct successor");
        Check((await KaPlayer.Remove(b.Item.Order,b.Entry)).Code=="ok"&&Synced(1,3,5,9),"duplicate remove is idempotent");
        line.Observe(await KaPlayer.Read(),1000);line.Observe(await KaPlayer.Read(),8000);
        Check(line.Auto&&!line.Unsafe&&Synced(1,3,5,9),"no false queue-change warning after deletion");
        b=Add("乙曲");
        Check(Synced(1,3,5,2,9),"immediate re-request appends after surviving tail");
        loseReply=true;var lost=await KaPlayer.Remove(d.Item.Order,d.Entry);loseReply=false;
        Check(lost.Code!="ok"&&line.Count==3,"lost receipt never removes locally on speculation");
        line=Line.Open("local",new(),line.Snapshot());line.Arm(true);
        line.Observe(await KaPlayer.Read(),9100);line.Observe(await KaPlayer.Read(),15100);
        Check(Synced(1,3,2,9)&&line.Count==2&&!line.Unsafe,"recover deletion from status after restart");
        await KaPlayer.Transport(true);
        Check((await KaPlayer.Remove(c.Item.Order,c.Entry)).Code=="playing"&&queue.CurrentEntry?.Id==c.Entry,
            "track advanced while confirming: no deletion or skip");
        line.Observe(await KaPlayer.Read(),15200);
        await Delete(b);
        Check(line.Count==0&&line.Tail==Guid.Empty&&line.Played==1&&queue.CurrentEntry?.Id==c.Entry&&queue.Entries.Last()==original,
            "remove final waiting entry without touching playback or original tail");
        line.Add("host","主播","丁曲",16000);
        var search=line.BeginWork(16100)!;
        Check(line.RemoveLocal(search.Id,search.Order)&&!line.CommitHead(search),"remove during lookup closes commit gate");
        line.Finish(search,line.Now.Song,new(Delivery.Cancelled,"取消"),16200);
        Check(line.Count==0&&!line.Unsafe&&line.Busy==0,"late lookup cannot resurrect deleted request");
        line.Add("host","主播","丁曲",16500);
        var locked=line.BeginWork(16600)!;
        Check(line.CommitHead(locked)&&!line.RemoveLocal(locked.Id,locked.Order),"cannot delete during committed insertion");
    }
    public static async Task<int> Main()
    {
        try{await new BridgeTests().Run();await new BridgeTests().DeleteTests();return 0;}
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
