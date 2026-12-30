using System.IO;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
namespace KADesk;

internal static partial class Checks {
    static void WidgetStorage(){
        var style=new WidgetStyle(Width:2000,Scale:1,Rows:99,Corner:-3,Opacity:-9,Background:"bad",Ink:"#AaBBcC",
            HintText:"  测试\n提示   ",Font:"other").Valid();
        Assert(style is {Width:1920,Scale:75,Rows:8,Corner:0,Opacity:0,Background:"#132a3b",Ink:"#aabbcc",HintText:"测试\n提示",Font:"system"},
            "信息框样式范围、颜色、字体与自定义文案校验");
        var legacy=JsonSerializer.Deserialize<WidgetStyle>("""{"rows":5,"hintText":"旧说明","progress":false}""",Program.Json)!.Valid();
        Assert(legacy is {Height:0,Rows:5,HintText:"旧说明",Scroll:true,Next:false,Progress:false},"已有信息框保留说明和开关，缺少高度时自动适配");
        Assert(new WidgetStyle(Height:12,HintText:"  一\r\n 二\n\n三\n四 ").Valid() is {Height:140,HintText:"一\n二\n三 四"}&&
            new WidgetStyle(Height:3000,HintText:new string('字',95)+"🎧").Valid() is {Height:2160,HintText.Length:95},
            "说明保留三行、合并额外换行、截断不产生半个表情，高度有边界");
        var shelf=new Shelf(Path.Combine(Program.Home,"widget-test"));
        var q=shelf.Load("520",new());q.Plus.Widget=style;shelf.Save(q);
        Assert(shelf.Load("520",new()).Plus.Widget==style&&shelf.Load("521",new()).Plus.Widget==new WidgetStyle(),
            "挂件按房间存储、重启保留，新房间使用默认样式");
        var old=JsonSerializer.SerializeToNode(q.Snapshot(),Program.Json)!.AsObject();
        old["plus"]!.AsObject().Remove("widget");
        var prior=Line.Open("520",new(),old.Deserialize<Archive>(Program.Json));
        Assert(prior.Plus.Widget is {Width:960,Scale:200,Rows:3,Names:true,Opacity:94},"兼容没有挂件配置的旧房间");
        long start=Environment.TickCount64;
        q.Feedback("模拟点歌结果");
        Assert(q.ResponseUntil>=start+5000&&q.ResponseUntil<=Environment.TickCount64+5000,
            "挂件点歌提示从收到反馈起显示 5 秒");
        var live=new Line();live.Arm(true);
        var background=new Media(true,true,new("背景","演示",190),15,190,"");
        live.Observe(background,100);
        live.Chat("778899","小明","点歌 Odd Dice","520",150);
        var order=live.BeginWork(200)!;live.CommitHead(order);
        var chosen=new ResultRow(new("Odd Dice","演示歌手",248),"Odd Dice");
        live.Finish(order,background.Song,new(Delivery.Sent,"模拟",chosen.Song){Selected=chosen.Selection},300);
        string Result()=>live.WidgetFeedback(Environment.TickCount64,false);
        long end=live.ResponseUntil;
        live.Chat("778899","小明","我的点歌","520",320);
        Assert(Result()=="小明点歌成功：Odd Dice · 第 1 位"&&live.ResponseUntil==end&&live.Response.Contains("第1位")
            &&live.WidgetFeedback(end-1,false)==Result()&&live.WidgetFeedback(end,false)=="",
            "查询不挤掉带昵称的点歌结果，不延长五秒，提示不含 UID");
        live.Rules=live.Rules with{Limit=1};
        live.Chat("778890","小雨","点歌 Odd Dice","520",350);
        Assert(Result()=="小雨点歌失败：这首歌已在队列里","队满时点同一首，优先说明已在队列里");
        live.Chat("778890","小雨","点歌 别首","520",400);
        Assert(Result()=="小雨点歌失败：队列已满","点别的歌时显示队满和点歌人");
        live.Observe(new(true,true,chosen.Song,0,248,""),800);
        Assert(Result()=="小雨点歌失败：队列已满","换歌不覆盖刚收到的点歌结果");
        live.Chat("778890","小雨","点歌 Odd Dice","520",900);
        Assert(Result()=="小雨点歌失败：这首歌正在播放","正在播放与排队重复分开提示");
        live.Chat("778890","小雨","点歌 别首","520",950);
        live.Finish(live.BeginWork(1000),chosen.Song,new(Delivery.NoMatch,"没有搜到歌曲"),1050);
        Assert(Result()=="小雨点歌失败：没有搜到歌曲","搜索失败提示保留点歌人");
        live.SetReceive(false);live.Chat("778890","小雨","点歌 其他","520",1100);
        Assert(Result()=="小雨点歌失败：暂不收歌","暂停收歌有明确反馈");
        var safe=style with{Names=false,Artist=false,Rows=1,Hint=false,Numbers=false};
        var media=new Media(true,true,new("标题","模拟歌手",200),60,200,"");
        using var muted=JsonDocument.Parse(safe.PublicState(new(Feedback:false),media,"",Result(),null,0,[],true,Result()));
        Assert(muted.RootElement.GetProperty("feedback").GetString()=="","关闭点歌结果后不发布昵称和结果");
        var json=safe.PublicState(new(Alias:"试听"),media,"测试昵称","测试昵称 · 已排队",null,2,
            [new(78,"第一曲","甲乙丙"),new(79,"第二曲","丁戊己")]);
        using var doc=JsonDocument.Parse(json);
        var data=doc.RootElement;
        Assert(data.GetProperty("items").GetArrayLength()==1&&data.GetProperty("items")[0].GetProperty("id").GetInt32()==0&&
            data.GetProperty("current").GetProperty("artist").GetString()==""&&data.GetProperty("items")[0].GetProperty("from").GetString()==""&&
            data.GetProperty("feedback").GetString()==""&&data.GetProperty("from").GetString()==""&&
            data.GetProperty("widget").GetProperty("hintText").GetString()==""&&data.GetProperty("alias").GetString()=="",
            "隐藏项从只读数据源移除：昵称、普通查询消息、歌手、提示、额外队列行和编号");
    }
    static async Task CheckProgressPreview(CoreWebView2 web){
        Assert(await web.ExecuteScriptAsync("""
            (()=>{const root=$('widgetView').shadowRoot;
              const rail=root.getElementById('rail');
              const times=()=>root.getElementById('track').getAttribute('aria-valuetext');
              const toggle=document.querySelector('[data-w=progress]');
              if(!toggle.checked||!rail.offsetHeight||times()!=='01:31 / 03:53')return false;
              $('wContent').click();toggle.click();
              if(rail.offsetHeight||$('wApply').disabled)return false;
              toggle.click();$('wReal').click();
              if(!rail.offsetHeight||times()!=='01:23 / 04:14')return false;
              $('wIdle').click();const idle=rail.offsetHeight===0;
              $('wDemo').click();
              return idle&&rail.offsetHeight>0&&$('wApply').disabled;
            })()
            """)=="true","歌曲进度条默认开启，示例与当前队列分别读数，可切换且空闲不留空条");
    }
    static async Task CheckNoticePreview(CoreWebView2 web,Func<string,Task> shot){
        await web.ExecuteScriptAsync("""
            const sampleRoot=$('widgetView').shadowRoot,wField=k=>document.querySelector('[data-w='+k+']');
            const previewPart=id=>sampleRoot.getElementById(id);
            const wSet=(key,v)=>{const el=wField(key);el.value=v;el.dispatchEvent(new Event('input',{bubbles:true}));};
            previewPart('tip').click();
            """);
        Assert(await web.ExecuteScriptAsync("!$('notePage').hidden&&document.activeElement===$('wHint')&&$('wApply').disabled")=="true",
            "点预览右上角直达说明框，打开时不改草稿");
        await web.ExecuteScriptAsync("$('wUseExample').click();show()");
        await shot("desk-widget-note");
        Assert(await web.ExecuteScriptAsync("""
            previewPart('tip').textContent==='点歌 歌名，歌手选填\n收歌中 · 排队 8 首'&&!$('wApply').disabled
            """)=="true","换行与三个动态字段渲染，状态推送不覆盖说明草稿");
        await web.ExecuteScriptAsync("""
            frame.receiving=false;frame.rules.alias='来首';show();$('wReal').click();
            """);
        Assert(await web.ExecuteScriptAsync("""
            previewPart('tip').textContent==='来首 歌名，歌手选填\n暂停收歌 · 排队 4 首'
            """)=="true","当前队列、收歌开关及口令变化实时同步");
        await web.ExecuteScriptAsync("""
            frame.receiving=true;delete frame.rules.alias;show();$('wDemo').click();
            wSet('hintText','首：<b>说明</b>');$('wHint').setSelectionRange(0,1);
            document.querySelector('[data-token="口令"]').click();
            """);
        Assert(await web.ExecuteScriptAsync("previewPart('tip').textContent==='点歌：<b>说明</b>'&&!previewPart('tip').children.length")=="true",
            "按光标选区插入口令，说明中的标签仅作为普通文本");
        await web.ExecuteScriptAsync("""
            $('wContent').click();wField('hint').click();$('wNote').click();
            """);
        Assert(await web.ExecuteScriptAsync("previewPart('tip').hidden&&$('wHint').disabled&&!$('wEnableHint').hidden")=="true",
            "关闭右上角说明后可直接从说明页恢复");
        await web.ExecuteScriptAsync("""
            $('wEnableHint').click();$('wUseExample').click();$('wContent').click();
            wSet('scale',100);wSet('width',290);wSet('height',300);wSet('rows',8);wField('next').click();
            """);
        await shot("desk-widget-fit");
        Assert(await web.ExecuteScriptAsync("""
            !$('wAutoHeight').checked&&$('wSize').textContent==='290 × 300'&&previewPart('songs').children.length>=3&&
            $('wCapacity').textContent.includes(previewPart('songs').children.length+' / 8')&&previewPart('songs').textContent.startsWith('下一首')&&wField('rows').value==='8'
            """)=="true","缩窄并限制高度时待播仅显示完整行，保留行数上限及下一首标记");
        await web.ExecuteScriptAsync("wSet('width',600);wSet('height',450);wSet('scale',75)");
        Assert(await web.ExecuteScriptAsync("previewPart('songs').children.length===8&&$('wCapacity').textContent.includes('8 / 8')")=="true",
            "增大可用空间后恢复未显示的队列");
        await web.ExecuteScriptAsync("""
            wSet('width',260);wSet('scale',150);wSet('height',140);wSet('hintText','{口令} '+'说明'.repeat(44));
            """);
        Assert(await web.ExecuteScriptAsync("""
            $('wCapacity').textContent.includes('缩至')&&previewPart('songs').hidden&&previewPart('tip').scrollWidth<=previewPart('tip').clientWidth+1
            """)=="true","极小高度优先保留说明与在播信息，提示缩放");
        await web.ExecuteScriptAsync("$('wAutoHeight').click()");
        Assert(await web.ExecuteScriptAsync("previewPart('songs').children.length===8&&$('wHeight').nextElementSibling.textContent==='自动'")=="true",
            "自动高度按说明和字号调整，可恢复全部待播");
        await web.ExecuteScriptAsync("$('wNote').click();$('wClearNote').click();$('wReset').click();$('wLook').click()");
        Assert(await web.ExecuteScriptAsync("previewPart('tip').textContent==='点歌 歌名（歌手选填）'&&$('wApply').disabled")=="true",
            "恢复默认说明和尺寸后无残余草稿");
        Assert(await web.ExecuteScriptAsync("""
            (()=>{
              const view=$('previewScreen'),canvas=$('canvasSize'),card=sampleRoot.querySelector('article');
              if(view.clientWidth!==1920||view.clientHeight!==1080||$('wSize').textContent!=='960 × 400')return false;
              if(Math.abs(card.getBoundingClientRect().width/view.getBoundingClientRect().width-0.5)>0.01)return false;
              for(const v of ['1080x1920','1280x720','desktop','fit','1920x1080']){
                canvas.value=v;canvas.dispatchEvent(new Event('change'));
                const stage=$('widgetStage').getBoundingClientRect(),box=view.getBoundingClientRect();
                if(box.left<stage.left-1||box.right>stage.right+1||box.top<stage.top-1||box.bottom>stage.bottom+1)return false;
                if(v==='desktop'&&view.clientWidth!==Math.round(window.screen.width*devicePixelRatio))return false;
                if(v!=='fit'&&v!=='desktop'&&view.clientWidth+'x'+view.clientHeight!==v)return false;
              }
              return $('wApply').disabled;
            })()
            """)=="true","默认 1920 × 1080 画布按真实比例显示，切换预览尺寸不改样式");
        await web.ExecuteScriptAsync("""
            window.dragBox=(edge,dx,dy)=>{
              const f=$('wFrame'),src=edge?f.querySelector('[data-edge="'+edge+'"]'):$('widgetView');
              const c=$('previewScreen'),k=c.getBoundingClientRect().width/c.clientWidth;
              function fire(el,name,x,y){el.dispatchEvent(new PointerEvent(name,{bubbles:true,composed:true,
                cancelable:true,button:0,pointerId:13,clientX:110+x*k,clientY:160+y*k}));}
              fire(src,'pointerdown',0,0);fire(f,'pointermove',dx,dy);fire(f,'pointerup',dx,dy);
            };
            dragBox('',-250,-110);widgetEditor.refresh();
            """);
        Assert(await web.ExecuteScriptAsync("""
            Math.abs(parseFloat($('wFrame').style.left)-230)<5&&Math.abs(parseFloat($('wFrame').style.top)-230)<5&&
            $('wApply').disabled&&$('wFrame').querySelectorAll('.grip').length===8
            """)=="true","缩放画布下拖动位置，刷新保留，不误改直播样式");
        await web.ExecuteScriptAsync("dragBox('se',180,110);$('wContent').click()");
        Assert(await web.ExecuteScriptAsync("""
            Math.abs(wField('width').valueAsNumber-1140)<=10&&Math.abs(wField('height').valueAsNumber-510)<=10&&
            wField('scale').valueAsNumber>210&&!$('wAutoHeight').checked&&!$('wApply').disabled
            """)=="true","拉右下角同步调整宽高、字号和滑块，切换为手动高度");
        await shot("desk-widget-drag");
        Assert(await web.ExecuteScriptAsync("""
            (()=>{
             const f=$('wFrame'),before=f.getBoundingClientRect().right,scale=wField('scale').value;
             dragBox('w',140,0);
             if(Math.abs(f.getBoundingClientRect().right-before)>2||wField('scale').value!==scale)return false;
             dragBox('n',0,120);dragBox('',4000,4000);
             const c=$('previewScreen').getBoundingClientRect(),b=f.getBoundingClientRect();
             if(Math.abs(b.bottom-c.bottom)>2||Math.abs(b.right-c.right)>2)return false;
             $('wCenter').click();const mid=f.getBoundingClientRect();
             return Math.abs(mid.left+mid.right-c.left-c.right)<3&&Math.abs(mid.top+mid.bottom-c.top-c.bottom)<3;
            })()
            """)=="true","拖边保持对边和文字大小，拖动到边缘可一键居中");
        await web.ExecuteScriptAsync("""
            $('wReset').click();$('wLook').click();
            $('canvasSize').value='1080x1920';$('canvasSize').dispatchEvent(new Event('change'));dragBox('',-900,300);
            """);
        Assert(await web.ExecuteScriptAsync("parseFloat($('wFrame').style.left)<1&&parseFloat($('wFrame').style.top)>920&&$('wApply').disabled")=="true",
            "竖屏画布换算和边界限制正确，预览位置不影响保存");
        await web.ExecuteScriptAsync("$('wCenter').click();$('canvasSize').value='1920x1080';$('canvasSize').dispatchEvent(new Event('change'))");
        await web.ExecuteScriptAsync("wSet('width',480);wSet('scale',100);wSet('hintText','自定义');$('defaultSize').click()");
        Assert(await web.ExecuteScriptAsync("wField('width').value==='960'&&wField('scale').value==='200'&&previewPart('tip').textContent==='自定义'")=="true",
            "旧样式只更新尺寸，保留自定义说明");
        await web.ExecuteScriptAsync("$('wReset').click()");
        await CheckCardLayouts(web);
    }
    static async Task CheckCardLayouts(CoreWebView2 web){
        string result=await web.ExecuteScriptAsync("""
            (()=>{
              const make=()=>{const e=document.createElement('div');e.style.cssText='position:fixed;visibility:hidden;left:0;top:0;width:360px;height:380px';document.body.append(e);return e;};
              const host=make(),stage=make(),live=MusicCard.mount(host),sample=MusicCard.mount(stage,true);
              const root=host.shadowRoot,q=id=>root.getElementById(id);
              const items=Array.from({length:8},(_,i)=>({id:100+i,text:'待播'.repeat(25),from:'模拟听众'.repeat(6)}));
              const data={title:'当前歌曲有很长的名字'.repeat(16),current:{artist:'模拟歌手'},from:'模拟昵称',feedback:'模拟提示',
                playing:true,total:7200,position:3601,items,count:32,alias:'来首'};
              let count=0;
              try{
                for(const width of [260,310,320,480,800,960,1920])for(const height of [0,140,290,540])for(const scale of [75,100,150,200,250]){
                  for(const [i,hintText] of ['','请发 {口令} 歌名\n{收歌状态} · 共 {排队数} 首','字'.repeat(96),'X'.repeat(96)].entries()){
                    const widget={width,height,scale,hintText,rows:8,names:i!==1,numbers:i!==1,progress:i!==3,status:i!==2,next:true};
                    const state={...data,widget},ideal=sample.draw(state);
                    host.style.width=ideal.width+'px';host.style.height=ideal.height+'px';
                    const drawn=live.draw(state),box=root.querySelector('article'),tip=q('tip'),r=box.getBoundingClientRect(),view=host.getBoundingClientRect();
                    const fail=reason=>({reason,width,height,scale,i,drawn,ideal,card:[r.width,r.height],tip:[tip.scrollWidth,tip.clientWidth]});
                    if(drawn.capacity!==ideal.capacity||q('songs').children.length!==drawn.capacity||(!height&&drawn.capacity!==8))return fail('rows');
                    if(r.right>view.right+1||r.bottom>view.bottom+1||box.scrollHeight>box.clientHeight+1)return fail('box');
                    if(tip.scrollWidth>tip.clientWidth+1||Math.abs(tip.getBoundingClientRect().right-root.querySelector('header').getBoundingClientRect().right)>1)return fail('notice');
                    if(!q('title').classList.contains('moving'))return fail('long title');
                    const title=q('title').getBoundingClientRect(),artist=q('detail').getBoundingClientRect(),note=q('response').getBoundingClientRect();
                    if(title.width<=0||artist.width<=0||title.right>artist.left+1||Math.abs(title.top+title.bottom-artist.top-artist.bottom)>2)return fail('artist');
                    const first=q('songs').firstElementChild;
                    if(!q('response').offsetHeight||q('response').textContent!==data.feedback)return fail('missing feedback');
                    if(first&&first.offsetHeight)return fail('first visibility');
                    if(note.width<=0||note.top<title.bottom-1||note.right>r.right+1||note.bottom>r.bottom+1)return fail('note');
                    if(first){
                      const second=first.nextElementSibling,secondTop=second?.getBoundingClientRect().top;
                      live.draw({...state,feedback:''});
                      const restored=first.getBoundingClientRect();
                      if(Math.abs(note.top-restored.top)>1||Math.abs(note.height-restored.height)>1||
                         secondTop!==second?.getBoundingClientRect().top)return fail('restore position');
                    }
                    if(q('songs').lastElementChild?.getBoundingClientRect().bottom>r.bottom+1)return fail('queue');
                    const em=q('songs').querySelector('em');
                    if(em&&em.scrollWidth>em.clientWidth+1)return fail('order number');
                    count++;
                  }
                }
                live.draw({...data,widget:{scroll:false}});
                if(q('title').classList.contains('moving'))return 'scroll off';
                live.draw({...data,title:'短曲名'});
                if(q('title').classList.contains('moving'))return 'short title';
                host.style.cssText+=';width:960px;height:400px';
                const standard={...data,title:'月光航线',from:'小北',feedback:'点歌成功：晚风 · 小夏（云朵，第 8 位）'};
                const info=live.draw(standard),article=root.querySelector('article');
                if(info.height!==400||info.capacity!==3||article.offsetHeight!==190||q('by').textContent!=='小北 点播')return 'compact height';
                if(q('title').classList.contains('moving')||q('detail').scrollWidth>q('detail').clientWidth+1)return 'normal song clipped';
                const top=q('rail').offsetTop;
                for(const feedback of ['','小北 · 没有搜到歌曲','点歌成功：'+'超长标题'.repeat(18)]){
                  const after=live.draw({...standard,feedback});
                  if(after.height!==info.height||after.capacity!==3||q('rail').offsetTop!==top||article.offsetHeight!==190||
                     q('response').textContent!==feedback||q('response').hidden!==!feedback)return 'feedback shift';
                }
                if(!q('response').classList.contains('moving')||parseFloat(q('response').style.getPropertyValue('--time'))>4)return 'long feedback';
                const next={...standard,items:[{id:301,text:'新排第一'}],widget:{next:true}};
                live.draw(next);
                const first=q('songs').firstElementChild;
                if(first.offsetHeight||q('response').hidden)return 'replacement';
                live.draw({...next,feedback:''});
                if(!first.offsetHeight||!first.textContent.startsWith('下一首')||!first.textContent.includes('新排第一'))return 'stale next';
                const empty={...standard,count:0,items:[],feedback:'没有搜到歌曲'};
                live.draw(empty);
                if(!q('response').offsetHeight||!q('songs').hidden)return 'empty feedback';
                live.draw({...empty,feedback:''});
                if(!q('pending').hidden)return 'empty gap';
                live.draw({...standard,widget:{rows:0}});
                if(!q('response').offsetHeight||!q('songs').hidden)return 'notice only';
                live.draw({...standard,widget:{artist:false},feedbackEnabled:false});
                if(!q('detail').hidden||!q('response').hidden||q('title').textContent!==standard.title)return 'hidden fields';
                return count;
              }finally{host.remove();stage.remove();}
            })()
            """);
        Write("UI    widget dimensions="+result);
        Assert(result=="560","560 组宽高、字号、换行和超长说明压力测试，预览与浏览器源一致、开关和短歌名停止滚动");
    }
    static async Task CheckWidgetSource(CoreWebView2 web,Output output){
        var style=new WidgetStyle(Width:480,Scale:100,Rows:1,HintText:"{口令} <示例>",Names:false);
        var now=new Media(true,true,new("合成测试","示例歌手",200),50,200,"");
        string Render(WidgetStyle settings)=>settings.PublicState(new(Alias:"来首"),now,"测试用户","测试用户已点歌",null,2,
            [new(42,"示例 A","听众"),new(43,"示例 B","听众")]);
        output.Publish(Render(style),true);
        using(var http=new System.Net.Http.HttpClient{Timeout=TimeSpan.FromSeconds(4)}){
            using var first=await http.GetAsync(Output.Url+"state");
            var previous=first.Headers.GetValues("X-KA-Style").Single();
            Assert(first.Headers.CacheControl?.NoStore==true&&first.Headers.GetValues("X-KA-Build").Single()==Program.Version&&output.Applied==null,
                "普通状态读取不算挂件回执，附带版本且禁止缓存");
            output.Publish(Render(style),true);
            using var stale=await http.GetAsync(Output.Url+"state?watch="+previous+"&w=400&h=300");
            Assert(output.Applied==null&&stale.Headers.GetValues("X-KA-Style").Single()!=previous,
                "切换存档后即使样式相同，旧页面迟到的回执也不会误报已应用");
        }
        web.Navigate(Output.Url);
        async Task WaitFor(string expression,string description){
            for(int i=0;i<36;i++){
                await Task.Delay(160);
                if(await web.ExecuteScriptAsync("(()=>{const root=document.getElementById('onAir')?.shadowRoot;return !!root&&("+expression+");})()")=="true"){
                    Assert(true,description);return;
                }
            }
            throw new Exception(description+" 未通过");
        }
        await WaitFor("root.getElementById('title').textContent==='合成测试'&&root.getElementById('tip').textContent==='来首 <示例>'&&"+
            "root.getElementById('songs').children.length===1&&root.getElementById('fill').style.width==='25%'&&root.getElementById('response').hidden",
            "实际本机挂件网页渲染队列、进度及纯文本提示，无昵称回显");
        await WaitFor("root.getElementById('elapsed').textContent==='00:50'&&root.getElementById('duration').textContent==='03:20'&&"+
            "root.getElementById('track').clientWidth>200&&root.getElementById('track').getAttribute('aria-valuenow')==='25.00'",
            "本机浏览器源显示歌曲已播时间、总时长和进度");
        var compact=style with{Height=200,Scale=145,Status=false,Numbers=false,Next=true,Opacity=0};
        string Named(string text,string next)=>compact.PublicState(new(),now,"当前观众",text,null,1,[new(42,next,"其他观众")],true,text);
        output.Publish(Named("小明点歌成功：Odd Dice · 第 1 位","示例 A"),true);
        await WaitFor("""
            root.getElementById('response').textContent==='小明点歌成功：Odd Dice · 第 1 位'&&
            root.getElementById('response').offsetHeight>0&&!root.getElementById('by').textContent&&
            !root.getElementById('songs').textContent.includes('其他观众')&&!root.getElementById('songs').firstElementChild.offsetHeight
            ""","480 × 200、145% 字号、隐藏队列昵称：成功提示带点歌人、歌名和排位");
        output.Publish(Named("小雨点歌失败：队列已满","示例 B"),feedbackChanged:true);
        await WaitFor("root.getElementById('response').textContent==='小雨点歌失败：队列已满'&&!root.getElementById('songs').firstElementChild.offsetHeight",
            "同一个位置显示新点歌人和失败原因");
        output.Publish(Named("","示例 B"),feedbackChanged:true);
        await WaitFor("root.getElementById('response').hidden&&root.getElementById('songs').firstElementChild.offsetHeight>0&&root.getElementById('songs').textContent.includes('示例 B')",
            "恢复最新的下一首，不显示待播昵称");
        output.Publish(Render(style with{Names=true}),true);
        await WaitFor("""
            root.getElementById('response').textContent==='测试用户已点歌'&&
            root.getElementById('detail').textContent==='示例歌手'&&root.getElementById('by').textContent==='测试用户 点播'&&
            root.getElementById('now').offsetHeight===30&&root.getElementById('response').offsetHeight===28&&
            root.getElementById('pending').contains(root.getElementById('response'))&&!root.getElementById('songs').firstElementChild.offsetHeight
            ""","点歌结果临时替换第一行待播歌曲，歌名、歌手和点歌人不动");
        output.Publish((style with{Names=true,Next=true}).PublicState(new(),now,"测试用户","没有搜到歌曲",null,1,[new(43,"示例 B","听众")]),feedbackChanged:true);
        await WaitFor("""
            root.getElementById('response').textContent==='没有搜到歌曲'&&!root.getElementById('songs').firstElementChild.offsetHeight&&
            root.getElementById('songs').textContent.includes('示例 B')
            ""","连续提示时待播队列仍会更新");
        output.Publish((style with{Names=true,Next=true}).PublicState(new(),now,"测试用户","",null,1,[new(43,"示例 B","听众")]),feedbackChanged:true);
        await WaitFor("""
            root.getElementById('response').hidden&&root.getElementById('songs').firstElementChild.offsetHeight===28&&
            root.getElementById('songs').textContent.startsWith('下一首')&&root.getElementById('songs').textContent.includes('示例 B')
            ""","提示结束后自动显示最新的下一首");
        now=now with{Position=51.2};output.Publish(Render(style));
        await WaitFor("root.getElementById('elapsed').textContent==='00:51'&&root.getElementById('fill').classList.contains('advance')",
            "同曲正常播放平滑跟随进度");
        now=now with{Playing=false,Position=64};output.Publish(Render(style));
        await WaitFor("root.getElementById('phase').textContent.startsWith('已暂停')&&root.getElementById('elapsed').textContent==='01:04'&&"+
            "root.getElementById('fill').style.width==='32%'&&!root.getElementById('fill').classList.contains('advance')",
            "暂停时停在播放器报告的位置");
        now=now with{Playing=true,Song=new("模拟换曲","乙",180),Position=0,Total=180};output.Publish(Render(style));
        await WaitFor("root.getElementById('track').getAttribute('aria-valuetext')==='00:00 / 03:00'&&root.getElementById('fill').style.width==='0%'",
            "换曲立即清除上一首进度");
        now=now with{Position=120,Total=0};output.Publish(Render(style));
        await WaitFor("root.getElementById('track').getAttribute('aria-valuetext')==='02:00 / --:--'&&"+
            "!root.getElementById('track').hasAttribute('aria-valuenow')&&root.getElementById('fill').style.width==='0%'",
            "总时长未知时保留已播时间，不猜百分比");
        now=now with{Position=3900,Total=7200};output.Publish(Render(style with{Width=260,Scale=150}));
        await WaitFor("root.getElementById('track').getAttribute('aria-valuetext')==='01:05:00 / 02:00:00'&&"+
            "root.getElementById('track').clientWidth>20&&root.getElementById('rail').scrollWidth<=root.getElementById('rail').clientWidth",
            "最窄宽度和最大字号下，小时级进度不溢出");
        now=now with{Position=601,Total=600};output.Publish(Render(style));
        await WaitFor("root.getElementById('track').getAttribute('aria-valuetext')==='10:00 / 10:00'&&root.getElementById('fill').style.width==='100%'",
            "超过曲长时进度封顶，不撑出轨道");
        output.Publish((style with{HintText="{口令} 歌名\n{收歌状态} · 等待 {排队数} 首",Next=true}).PublicState(
            new(Alias:"来首"),now,"测试用户","",null,2,[new(42,"示例 A","听众")],false),true);
        await WaitFor("""
            root.getElementById('tip').textContent==='来首 歌名\n暂停收歌 · 等待 2 首'&&
            !root.getElementById('tip').hasAttribute('role')&&root.getElementById('songs').textContent.startsWith('下一首')
            ""","正式挂件只读，多行说明、暂停收歌、下一首均来自实际本地接口");
        await web.ExecuteScriptAsync("document.getElementById('onAir').style.cssText='width:210px;height:115px'");
        await WaitFor("""
            root.getElementById('songs').hidden&&root.querySelector('article').getBoundingClientRect().bottom<=116&&
            root.querySelector('article').getBoundingClientRect().right<=211&&root.getElementById('tip').textContent.includes('暂停收歌')
            ""","浏览器源实际缩小时重新排版，不裁切说明或保留半行");
        await web.ExecuteScriptAsync("document.getElementById('onAir').style.cssText='width:480px;height:300px'");
        await WaitFor("!root.getElementById('songs').hidden&&root.getElementById('songs').children.length===1",
            "浏览器源放大后无需刷新即可重新显示原待播项");
        await web.ExecuteScriptAsync("document.getElementById('onAir').style.cssText=''");
        output.Publish(Render(style with{Rows=0,Opacity=0,Corner=0,Progress=false,Artist=false,Hint=false,Status=false}),true);
        await WaitFor("root.getElementById('songs').hidden&&root.getElementById('rail').hidden&&root.getElementById('detail').hidden&&"+
            "root.querySelector('header').hidden&&getComputedStyle(root.querySelector('article')).backgroundColor==='rgba(19, 42, 59, 0)'",
            "同一浏览器源不刷新即可切换到透明单行模式");
        output.Publish((style with{HideIdle=true}).PublicState(new(),Media.Gone("模拟"),"","",null,0,[]),true);
        await WaitFor("root.querySelector('article').hidden","空闲时隐藏整个直播信息框");
        await web.ExecuteScriptAsync("location.replace('about:blank')");
    }
    static async Task CheckWidgetEditor(Func<string,string,string,Task> expect,CoreWebView2 source){
        async Task OnAir(string condition,string label){
            for(int i=0;i<40;i++){
                await Task.Delay(140);
                if(await source.ExecuteScriptAsync("(()=>{const root=document.getElementById('onAir')?.shadowRoot;return !!root&&("+condition+");})()")=="true"){
                    Assert(true,label);return;
                }
            }
            throw new Exception("挂件页："+label);
        }
        using var http=new System.Net.Http.HttpClient(){Timeout=TimeSpan.FromSeconds(3)};
        await expect("$('output').click()","$('obs').open&&$('wApply').disabled&&$('wSize').textContent==='960 × 400'&&$('link').value===last.obs",
            "直播挂件直接打开编辑器，保留默认尺寸");
        await expect("","last.obs.includes('?v=')&&!last.applied&&$('wHelp').textContent.includes('未收到')",
            "版本化地址，未连接挂件页时不声称已同步");
        source.Navigate(Output.WidgetUrl+"&preview=1");
        await OnAir("location.search.includes('preview=1')&&root.getElementById('songs').textContent.includes('离线订单')",
            "已保存效果单独预览真实挂件");
        await Task.Delay(1350);
        await expect("","!last.applied&&$('wHelp').textContent.includes('未收到')","仅打开已保存效果不算外部挂件页回执");
        source.Navigate(Output.WidgetUrl);
        await OnAir("!location.search.includes('preview=1')&&root.getElementById('songs').textContent.includes('离线订单')",
            "将复制的版本地址作为独立网页源打开");
        await source.ExecuteScriptAsync("window.samePage=true;document.getElementById('onAir').style.cssText='width:420px;height:250px'");
        await expect("","last.applied?.width===420&&last.applied.height===250&&$('wHelp').textContent.includes('挂件已更新')&&$('wHelp').textContent.includes('偏小')",
            "接收挂件实际尺寸回执并提示网页源偏小");
        await expect("$('wThemes').children[2].click();$('wContent').click();document.querySelector('[data-w=names]').click();"+
            "$('wRows').value=5;$('wRows').dispatchEvent(new Event('input',{bubbles:true}));$('wReal').click()",
            "!$('wApply').disabled&&!document.querySelector('[data-w=feedback]').disabled&&$('widgetView').shadowRoot.getElementById('songs').textContent.includes('离线订单')",
            "预览当前订单与匿名模式，修改仅限草稿");
        using(var snapshot=JsonDocument.Parse(await http.GetStringAsync(Output.Url+"state"))){
            Assert(snapshot.RootElement.GetProperty("widget").GetProperty("rows").GetInt32()==3&&
                snapshot.RootElement.GetProperty("items")[0].GetProperty("from").GetString()=="主播",
                "未保存的草稿不会出现在直播画面");
        }
        await expect("$('wCancel').click();$('output').click()","$('wApply').disabled&&$('wRows').value==='3'&&document.querySelector('[data-w=names]').checked",
            "取消编辑丢弃草稿");
        await expect("$('wThemes').lastElementChild.click();$('wContent').click();document.querySelector('[data-w=names]').click();"+
            "document.querySelector('[data-w=progress]').click();$('wRows').value=5;$('wRows').dispatchEvent(new Event('input',{bubbles:true}));"+
            "$('wHeight').value=400;$('wHeight').dispatchEvent(new Event('input',{bubbles:true}));$('wNote').click();$('wUseExample').click();$('wApply').click()",
            "last.widget.rows===5&&!last.widget.names&&!last.widget.progress&&last.widget.height===400&&last.widget.opacity===0&&$('wStatus').textContent.includes('已保存')",
            "正式面板保存透明样式并关闭昵称和歌曲进度条");
        await OnAir("""
            window.samePage&&root.getElementById('tip').textContent.includes('歌手选填\n')&&
            root.getElementById('rail').hidden&&getComputedStyle(root.querySelector('article')).backgroundColor==='rgba(19, 42, 59, 0)'
            ""","正式保存后，已打开的独立网页源无需刷新就更新说明、透明背景和进度开关");
        await expect("","last.applied?.width===420&&$('wHelp').textContent.includes('挂件已更新')","收到新样式的挂件页回执");
        using(var snapshot=JsonDocument.Parse(await http.GetStringAsync(Output.Url+"state"))){
            var data=snapshot.RootElement;
            var reloaded=new Shelf(Program.Home).Load("local",new());
            Assert(data.GetProperty("widget").GetProperty("rows").GetInt32()==5&&!data.GetProperty("widget").GetProperty("progress").GetBoolean()&&
                data.GetProperty("items")[0].GetProperty("from").GetString()==""&&
                data.GetProperty("feedback").GetString()==""&&reloaded.Plus.Widget is {Rows:5,Names:false,Progress:false,Opacity:0,Height:400}&&
                reloaded.Plus.Widget.HintText.Contains("\n{收歌状态}")&&data.GetProperty("widget").GetProperty("hintText").GetString()==reloaded.Plus.Widget.HintText&&
                reloaded.List.Single().Text=="离线订单"&&!reloaded.Auto&&reloaded.Rules.DenySongs=="不可加入",
                "挂件设置写回存档，隐藏待播昵称，提示到时清空，不改队列、自动排队和点歌限制");
        }
        await expect("$('wCancel').click();$('output').click();$('wReset').click()","$('wRows').value==='3'&&last.widget.rows===5&&!$('wApply').disabled",
            "恢复默认也需手动保存");
        await expect("$('wApply').click()","$('wStatus').textContent.includes('已保存')&&last.widget.rows===3&&last.widget.names&&last.widget.progress",
            "应用默认样式");
        await OnAir("""
            window.samePage&&root.getElementById('tip').textContent==='点歌 歌名（歌手选填）'&&
            getComputedStyle(root.querySelector('article')).backgroundColor!=='rgba(19, 42, 59, 0)'
            ""","同一网页源连续保存恢复默认，旧布局没有回写");
        source.Navigate("about:blank");
        await Task.Delay(5300);
        await expect("","!last.applied&&$('wHelp').textContent.includes('未收到')","关闭独立挂件页后旧回执过期，提示刷新来源");
        await expect("$('wCancel').click();post('saveWidget',{scope:'9999',widget:{rows:1},feedback:false})",
            "last.widget.rows===3&&last.rules.feedback&&last.notice.includes('房间已切换')",
            "拒绝旧房间挂件编辑消息");
    }
}
