using System.IO;
using System.Text.Json;
namespace KADesk;

internal static partial class Checks {
    static void SwitchTests(){
        var home=Path.Combine(Program.Home,"switch-test");
        var shelf=new Shelf(home);
        var q=Line.Open("401",new(Gap:0));
        var legacy=JsonSerializer.SerializeToNode(q.Snapshot(),Program.Json)!.AsObject();
        var settings=legacy["plus"]!["settings"]!.AsObject();
        foreach(string k in new[]{"autoStart","autoSettle","settleOnLeave","learnGifts","trackTotals"})settings.Remove(k);
        var flags=Line.Open("401",new(),legacy.Deserialize<Archive>(Program.Json)).Features;
        Assert(flags.AutoStart&&flags.AutoSettle&&flags.SettleOnLeave&&flags.LearnGifts&&flags.TrackTotals,
            "0.4.0 缺少开关的旧存档沿用原行为");
        var manual=flags with{AutoStart=false,AutoSettle=false,SettleOnLeave=true};
        q.Configure(manual);
        Assert(!q.StartFromSignal(true)&&!q.StartFromSignal(null)&&q.Plus.Current==null&&q.OpenRun("手动开场"),
            "关闭自动开场忽略开播与未知状态，仍可手动开场");
        var key=q.ActiveRun!.Key;
        q.Chat("12","测试","点歌 测试甲","401",10);
        q.Gift(new("1","12","测试","花",1));
        var stop=DateTime.Now;
        q.EndFromSignal("收到下播事件",false,stop);
        q.EndFromSignal("退出点歌姬",true,stop.AddHours(1));
        q.Chat("13","乙","点歌 测试乙","401",20);
        q.Gift(new("2","13","乙","花",2));
        Assert(q.ActiveRun==null&&q.Plus.Current is {Stats.Accepted:1,Stats.Gifts:1,RemainingAtPause:1}&&q.Plus.Stats.Accepted==2&&q.Plus.Current.PausedAt==stop,
            "关自动结算后下播只暂停；不再累计本场，未结单与截止时间冻结");
        shelf.Save(q);q=shelf.Load("401",new());Desk.RecoverRun(q);
        Assert(!q.Features.AutoSettle&&!q.Features.AutoStart&&q.Plus.Current?.Key==key&&q.ActiveRun==null&&
            q.Plus.Finished.Count==0&&q.Plus.Outbox.Count==0&&!Directory.Exists(Path.Combine(home,"Sessions")),
            "退出再进仍未结算，不生成任何 CSV 或历史场次");
        q.Configure(flags);q.EndFromSignal("下播",false);
        Assert(!q.StartFromSignal(true)&&q.Plus.Current?.Key==key&&q.ActiveRun==null&&q.Plus.Outbox.Count==0,
            "打开开关不会追溯结算，下一次开播不覆盖暂停场次");
        q.Configure(manual);q.Settle("手动结算");shelf.Save(q);
        var recap=q.Plus.Finished.Single();
        Assert(recap.End==stop&&recap.Remaining==1&&recap.Accepted==1&&File.Exists(Reports.PathOf(home,"401",key))&&q.Count==2,
            "关闭自动结算仍能手动结算，使用暂停时数据且不改队列");
        var fresh=shelf.Load("402",new());
        Assert(fresh.Features.AutoStart&&fresh.Features.AutoSettle&&fresh.Plus.Current==null,"各房间开关及暂停统计隔离");
        foreach(bool auto in new[]{false,true})foreach(bool leave in new[]{false,true})foreach(bool leaving in new[]{false,true}){
            var x=new Line();x.Configure(new(AutoSettle:auto,SettleOnLeave:leave));
            x.StartFromSignal(true);x.EndFromSignal("模拟结束",leaving);x.EndFromSignal("重复结束",leaving);
            bool settle=auto&&(!leaving||leave);
            Assert(settle?x.Plus.Finished.Count==1&&x.Plus.Outbox.Count==1&&x.Plus.Current==null:
                   x.Plus.Current?.PausedAt!=null&&x.Plus.Finished.Count==0&&x.Plus.Outbox.Count==0,
                $"结算组合：自动={auto} 离开也结算={leave} 事件={(leaving?"离开":"下播")} → {(settle?"结算一次":"只暂停")}");
        }
        fresh.Configure(new(SettleOnLeave:false));fresh.OpenRun("手动开场");shelf.Save(fresh);
        fresh=shelf.Load("402",new());Desk.RecoverRun(fresh);
        var previous=fresh.Plus.Current!.Key;
        Assert(fresh.Plus.Current.PausedAt!=null&&!fresh.ResumeRun("wrong")&&fresh.ResumeRun(previous)&&!fresh.ResumeRun(previous)
            &&fresh.ActiveRun?.Key==previous,"中断恢复尊重离开开关，只能继续对应的未结场次");
        fresh.EndFromSignal("收到下播事件",false);
        Assert(fresh.Plus.Finished.Single().Key==previous,"继续本场后仍可在正式下播时结算");
        var g=Line.Open("403",new(Gap:0));
        var rate=new Extras(LearnGifts:false,TrackTotals:false);
        g.Configure(rate);g.OpenRun("手动开场");g.LearnOnly("新礼物","3");
        g.Gift(new("A","12","甲","测试花",3,"31"));
        Assert(g.Plus.Learned.Count==0&&g.Plus.Stats.Gifts==0&&g.ActiveRun!.Stats.Gifts==3,
            "关闭记录与累计，仍保留单场礼物统计");
        g.Configure(rate with{LearnGifts=true});
        var pausedGift=new Present("B","12","甲","测试花",7,"31");
        g.Gift(pausedGift);
        Assert(g.Plus.Learned.Single().Units==7&&g.ActiveRun is {Stats.Gifts:10},"礼物记录与累计开关独立");
        Assert(!g.Features.Gated&&g.Chat("13","乙","点歌 测试丙","403",20)==null&&g.Count==1,
            "没有送礼的观众也能直接点歌");
        g.Chat("13","乙","撤回点歌","403",22);
        Assert(g.Plus.Stats.Accepted==0&&g.Plus.Stats.Dropped==0&&g.ActiveRun?.Stats is {Accepted:1,Dropped:0}&&g.Count==1,
            "关闭累计统计仍记录本场，旧撤歌指令无效");
        shelf.Save(g);g=shelf.Load("403",new());
        g.Configure(rate with{TrackTotals=true});g.Gift(pausedGift);g.Gift(new("C","12","甲","测试花",1,"31"));
        g.Chat("12","甲","点歌 测试丁","403",24);
        Assert(g.Plus.Learned.Single().Units==7&&g.Plus.Stats is {Gifts:1,Accepted:1}&&g.ActiveRun!.Stats.Gifts==11,
            "恢复累计统计只计新事件，不补记、不重复、不清空旧记录");
    }

    static async Task CheckSwitchPanel(Desk desk,Func<string,string,string,Task> expect){
        await expect("proPage('session');$('pAutoStart').click();$('pAutoSettle').click()",
            "$('pSettleOnLeave').disabled&&last.advanced.autoStart&&last.advanced.autoSettle","开关调整为草稿，尚未保存不改变运行状态");
        await expect("proPage('gifts');$('pLearnGifts').click();proPage('totals');$('pTrackTotals').click();$('savePlus').click()",
            "!last.advanced.autoStart&&!last.advanced.autoSettle&&!last.advanced.learnGifts&&!last.advanced.trackTotals&&last.advanced.gated",
            "正式面板关闭自动化并保存，仍保留点歌门槛");
        await expect("$('plus').close();$('advanced').click()","$('plus').open&&!$('pAutoSettle').checked&&!$('pTrackTotals').checked&&!$('pLearnGifts').checked",
            "再次打开进阶面板，开关状态正确");
        desk.DiagnosticBroadcast(true);
        await expect("proPage('session')","!last.advanced.session&&last.advanced.live===true","面板关闭自动开场后开播不新建场次");
        await expect("$('runSwitch').click()","!!last.advanced.session&&!last.advanced.pausedAt","手动开场不受开关影响");
        desk.DiagnosticBroadcast(false);
        await expect("void 0","!!last.advanced.pausedAt&&!$('resumeRun').hidden&&last.advanced.recaps.length===2",
            "面板关闭自动结算后收到下播信号，提示暂停而非归档");
        await expect("$('resumeRun').click()","!!last.advanced.session&&!last.advanced.pausedAt","正式面板可继续本场");
        desk.DiagnosticDisconnectTime();
        await expect("void 0","last.advanced.pauseReason==='已连续掉线 5 分钟'&&last.advanced.recaps.length===2","持续掉线满五分钟同样遵守自动结算开关");
        await expect("$('runSwitch').click();$('yes').click()","!last.advanced.session&&last.advanced.recaps.length===3","不开自动结算也能手动归档");
        await expect("$('pAutoStart').click();$('pAutoSettle').click();$('pSettleOnLeave').click();$('savePlus').click()",
            "last.advanced.autoStart&&last.advanced.autoSettle&&!last.advanced.settleOnLeave","正式面板设置仅在下播时自动结算");
        desk.DiagnosticBroadcast(true);
        await expect("post('disconnect')","last.advanced.pausedAt&&last.advanced.pauseReason==='手动断开'&&last.advanced.recaps.length===3","仅下播模式：手动断开不会提前结算");
        var x=new Shelf(Program.Home).Load("local",new());
        Assert(!x.Features.SettleOnLeave&&!x.Features.TrackTotals&&!x.Features.LearnGifts&&x.Plus.Current?.PausedAt!=null&&
            !File.Exists(Reports.PathOf(Program.Home,"local",x.Plus.Current.Key))&&x.Count==2&&!x.Auto,
            "暂停现场与独立开关写入隔离存档，无额外 CSV，不动两笔模拟订单");
    }
}
internal sealed partial class Desk {
    internal void DiagnosticDisconnectTime(){
        if(!Program.IsCheck||q.Scope!="local")throw new InvalidOperationException();
        room.Status="等待重连";long now=Clock;
        UpdateRun(now);UpdateRun(now+299999);
        if(q.ActiveRun==null)throw new InvalidOperationException("短暂掉线不应结束本场");
        UpdateRun(now+300000);Push();
    }
}
