'use strict';
const $=id=>document.getElementById(id);
const post=(action,data={})=>window.chrome.webview.postMessage({action,scope:last?.scope||'',...data});
const el=(tag,cls,text)=>{const node=document.createElement(tag);node.className=cls||'';if(text!=null)node.textContent=text;return node;};
const txt=(id,value)=>{let v=String(value??''); if($(id).textContent!==v)$(id).textContent=v;};
const stamp=t=>Math.floor((t||0)/60)+':'+String(Math.floor((t||0)%60)).padStart(2,'0');
let last,queueKey='',logKey='',timer,notice=0,confirmAction=null,activeTab='pending',detailKey='',dialogScope='';
const toast=msg=>{txt('toast',msg);$('toast').classList.add('pop');clearTimeout(timer);timer=setTimeout(()=>$('toast').classList.remove('pop'),4300);};
function ask(title,message,yes,act){
 txt('subject',title);txt('question',message);txt('yes',yes);confirmAction=act;$('confirm').showModal();
}
function op(text,icon,callback){
 let b=el('button','',icon?'':text); b.title=text;b.setAttribute('aria-label',text);
 if(icon)b.innerHTML='<svg class="ic"><use href="#'+icon+'"/></svg>';
 b.onclick=callback;return b;
}
function orderMenu(t){
 const open=$('orderAction');
 txt('orderTitle','#'+t.id+' · '+t.text);
 txt('orderUser',t.from+' · '+(t.uid?'UID '+t.uid:'未识别到 UID'));
 const editable=last.items.some(i=>i.id===t.id&&i.state==='待送')&&t.from!=='备用歌单';
 $('pickVersion').hidden=!editable;$('pickVersion').disabled=!!last.busy||last.room.testing;
 $('pickVersion').onclick=()=>{open.close();versionsFor(t);};
 $('banUser').disabled=!t.uid||!!last.busy;$('banSong').disabled=!!last.busy;
 const handle=(kind,label,msg)=>{open.close();ask(label+'？',msg,'确认',()=>post('restrict',{id:t.id,kind}));};
 $('banSong').onclick=()=>handle('song','禁点这首',(t.ban||t.text)+' 将从待播列表移除，以后也不能再点。');
 $('banUser').onclick=()=>handle('user','屏蔽 UID '+t.uid,'移除这位观众的待播歌曲，并禁止其点歌和使用房管指令。');
 open.showModal();
}
function orderLink(t){
 const node=op('#'+t.id+'  '+t.from+(t.at?'  ·  '+t.at:''),'',()=>orderMenu(t));
 node.className='orderLink';node.title='选版本、禁歌或屏蔽观众';
 return node;
}
function row(t,i){
 let waiting=['待送','待查重','搜索中'].includes(t.state),sent=t.state==='等候换曲';
 let r=el('div','record'+(waiting?'':' locked')),track=el('div','track'),ops=el('div','ops');
 const title=el('b','',t.text); title.title=t.text;
 track.append(title,orderLink(t));
 if(t.state==='待查重')r.title='正在检查前面有没有人点过这首歌';
 if(t.state==='提交中')r.title='正在加到 KA，不能撤回';
 r.append(el('span','num',String(i+1).padStart(2,'0')),track,el('span','state',t.state==='待送'?(t.ready?'已排队':'待搜索'):sent?'下一首':t.state==='待查重'?'检查中':t.state==='提交中'?'添加中':t.state),ops);
 if(waiting){
  const top=op('移到最前','up',()=>post('top',{id:t.id}));top.disabled=i===0||(i===1&&['等候换曲','提交中'].includes(last.items[0]?.state));
  ops.append(top,op('移除','omit',()=>post('remove',{id:t.id})));
 }
 return r;
}
function tab(name){
 activeTab=name;
 for(const [k,v] of [['pending','body'],['history','historyList']]){
   $(k+'Tab').setAttribute('aria-pressed',String(k===name));$(v).hidden=k!==name;
 }
 $('columns').hidden=name!=='pending';$('clear').hidden=name!=='pending';$('clearHistory').hidden=name!=='history';
}
const space=k=>!k||k==='local'?'本地队列':'房间 '+k;
function detail(t){
 const section=el('article','detail');
 const b=el('b','',t.text);b.title=t.text;
 const summary=el('div','bar');summary.append(b,el('strong','',t.state));
 section.append(summary,orderLink(t));
 let line=t.reason||t.why||'';
 if(t.matched)line+='  ·  '+t.matched+(t.artist?' / '+t.artist:'');
 if(line)section.append(el('p','',line));
 return section;
}
function extra(s){
 const history=s.history||[],r=s.room;
 txt('rooms',space(s.scope));$('rooms').title=space(s.scope)+' · 切换队列';
 txt('warning',s.banner||'');$('warning').hidden=!s.banner;
 $('clearHistory').disabled=!history.length;
 const token=JSON.stringify([history,s.scope]);
 if(token!==detailKey){
   detailKey=token;
   $('historyList').replaceChildren(...(history.length?history.map(x=>detail(x)):[el('p','blank','还没有点歌记录')]));
 }
 txt('healthTarget',r.id?'直播间 '+(r.real||r.id)+'  ·  '+$('status').textContent:'请先回到主界面，点「连接弹幕」');
 txt('healthPulse',r.pulse||'—');txt('healthLast',r.lastText||'—');txt('healthN',r.received||0);txt('healthRetries',r.reconnects||0);
 txt('healthInfo',(r.info||'')+(r.retrySeconds?' · '+r.retrySeconds+' 秒后重连':''));
 $('challenge').hidden=!r.testing;txt('code',r.testPhrase||'');txt('timeLeft','剩余 '+(r.testSeconds||0)+' 秒 · 暂停点歌');
 txt('healthResult',r.testResult||(!r.online?'连上直播间后就能测试':s.busy||s.items.some(x=>x.state==='等候换曲')?'请等 KA 换完歌或搜完歌再试':'收到测试词就算通过'));
 $('startTest').disabled=!r.testing&&(!r.online||!!s.busy||s.items.some(x=>x.state==='等候换曲'));
 txt('startTest',r.testing?'结束测试':'开始 60 秒测试');$('reconnectNow').disabled=!r.id||!!r.testing||['加载页面','连接中'].includes(r.status);
 txt('diagnose',r.testing?'测试 '+r.testSeconds+' 秒':'弹幕测试');
 $('resume').hidden=!!s.auto||!!r.testing||(!s.banner&&!s.items.length&&!(r.online&&r.real===s.scope));
 $('resume').disabled=!!s.busy||!!s.diskError||!!r.id&&(!r.online||r.real!==s.scope);
 $('prefs').querySelector('.primary').disabled=!!s.busy;
}
let welcomeChecked=false;
function showWelcome(){
 $('noIntro').checked=!!last.skipIntro;
 $('welcome').showModal();
}
$('gotIt').onclick=()=>{
 const skip=$('noIntro').checked;
 $('welcome').close();
 if(skip!==!!last.skipIntro)post('welcome',{skip});
};
$('openIntro').onclick=showWelcome;
function draw(s){
 if(!last||last.scope!==s.scope){
   $('room').value=s.room.id||s.rules.room||'';
   tab('pending');
   for(const id of ['rules','archives','confirm','orderAction','versions','listImport','plus','obs'])if($(id).open)$(id).close();
   confirmAction=null;
 }
 if(s.show.feedback?.startsWith('点歌成功：')&&s.show.feedback!==last?.show.feedback)toast(s.show.feedback);
 last=s;
 if(!welcomeChecked&&typeof s.skipIntro==='boolean'){
   welcomeChecked=true;
   if(!s.skipIntro)showWelcome();
 }
 const {media:m,room:r}=s, active=Boolean(r.id);
 const playing=Boolean(m.playing&&m.song);
 txt('connect',active?'断开':'连接弹幕');$('room').disabled=active;
 $('join').classList.toggle('linked',active); $('view').hidden=!active;
 const verified=r.online&&r.received>0&&r.fresh!==false;
 txt('status',r.online?'已连接':r.status);$('status').classList.toggle('on',verified);
 const hint=r.retrySeconds?r.retrySeconds+' 秒后重试':r.online?(verified?'已收 '+r.received+' 条'+(r.lastText?' · '+r.lastText:''):'等待新弹幕'):r.info;
 txt('hint',hint);$('hint').title=hint;
 txt('title',m.song?.title||'等待 KA Music'); $('title').title=m.song?.title||'';
 txt('artist',m.song?((m.song.artist||'未知歌手')+(s.show.from?'  ·  '+s.show.from+' 点播':'')):m.hint);
 $('artist').title=$('artist').textContent;
 $('deck').classList.toggle('playing',playing);$('player').classList.toggle('on',m.online);
 $('player').title=m.hint; $('playicon').setAttribute('href',playing?'#pause':'#play');
 $('toggle').disabled=$('nextbtn').disabled=!m.online||!m.song||!!s.busy;
 $('test').disabled=!!s.busy;txt('test',s.checking?'检测中…':'测试搜歌');
 txt('pos',stamp(m.position));txt('total',stamp(m.total));
 $('fill').style.width=(m.total>0?Math.min(100,100*m.position/m.total):0)+'%';
 txt('count',s.items.length);txt('played','已播 '+s.played+' 首');
 txt('receive',s.receiving?'暂停收歌':'恢复收歌');$('receive').classList.toggle('off',!s.receiving);
 extra(s);drawPlus(s);
 txt('mode',r.testing?'正在测试弹幕':s.auto&&s.retry>0?s.retry+' 秒后重试':s.busy?'正在搜歌':!s.auto?(s.items.length||s.banner?'已暂停排歌':'连接后自动排歌'):!playing?'请先在 KA 播一首歌':'按点歌顺序播放');
 $('clear').disabled=!s.items.some(x=>['待送','搜索中','待查重'].includes(x.state));
 let key=JSON.stringify(s.items);
 if(key!==queueKey){queueKey=key;$('empty').hidden=!!s.items.length;$('queueRows').replaceChildren(...s.items.map(row));}
 key=JSON.stringify(s.logs);
 if(key!==logKey){logKey=key;$('logs').replaceChildren(...s.logs.map(log=>{
   const p=el('div','event '+log.kind);p.append(el('time','',log.time),el('div','',log.message));return p;
 }));}
 if(notice!==s.noticeId){notice=s.noticeId;if(s.notice){if($('obs').open)txt('wStatus',s.notice);else if($('listImport').open)txt('importStatus',s.notice);else if($('plus').open)txt('plusMsg',s.notice);else toast(s.notice);}}
 widgetEditor.refresh();
}
$('join').onsubmit=e=>{
 e.preventDefault();if(last?.room.id){post('disconnect');return;}
 const room=$('room').value.trim();
 if(last?.items?.length)
   ask('连接直播间？','会先保存当前队列，再按新房间的队列排歌。','连接',()=>post('connect',{room}));
 else post('connect',{room});
};
$('manual').onsubmit=e=>{
 e.preventDefault();let text=$('song').value.trim().replace(/^[!！#＃]?点歌[：:\s]+/,'');
 if(!text)return toast('请输入歌名，歌手可以不填');
 tab('pending');post('add',{text});$('song').value='';$('song').focus();
};
$('test').onclick=()=>post('test',{text:$('song').value.trim()});
$('resume').onclick=()=>post('resume');
$('clear').onclick=()=>ask('清空待播歌曲？','正在搜的歌也会清除。正在添加或已经加到 KA 的歌不会撤回。','清空待播',()=>post('clear'));
$('nextbtn').onclick=()=>post('next');
$('yes').onclick=()=>{$('confirm').close();confirmAction?.();confirmAction=null;};
document.querySelectorAll('[data-close]').forEach(b=>b.onclick=()=>b.closest('dialog').close());
for(const id of ['launch','toggle','receive','view'])$(id).onclick=()=>post(id);
for(const k of ['pending','history'])$(k+'Tab').onclick=()=>tab(k);
$('clearHistory').onclick=()=>ask('清除点歌历史？','清除后，播过的歌可以提前再点。待播队列不会变。','清除历史',()=>post('clearHistory'));
$('rooms').onclick=()=>{
 if(!last)return;
 const locked=!!last.room.id||!!last.busy||last.unsafe||last.items.some(x=>x.state==='等候换曲');
 $('roomChoices').replaceChildren(...(last.keys||['local']).map(k=>{
  const b=op(space(k)+(k===last.scope?' · 当前':''),'',()=>{
   $('archives').close();
   ask('切换至'+space(k)+'？','会保存当前队列，不会打断 KA 播放。','切换队列',()=>post('select',{key:k}));
  });
  b.disabled=locked||k===last.scope;return b;
 }));
 txt('roomHint',locked?'请先断开弹幕，等 KA 操作结束再切换。':'首次连接直播间时，会自动创建队列。');
 $('archives').showModal();
};
$('diagnose').onclick=()=>$('health').showModal();
$('startTest').onclick=()=>post(last?.room?.testing?'stopTest':'startTest');
$('copyTest').onclick=()=>post('copyTest');
$('reconnectNow').onclick=()=>post('reconnect');
const keys=['alias','allowIds','gap','perUser','limit','minutes','block','denyIds','denySongs','staff','requireUid','remoteSkip','retries','grace','repeatMinutes','feedback','reconnect'];
function page(id){
 document.querySelectorAll('.rpage').forEach(n=>n.hidden=n.id!==id);
 document.querySelectorAll('[data-page]').forEach(n=>n.setAttribute('aria-pressed',String(n.dataset.page===id)));
}
document.querySelectorAll('[data-page]').forEach(n=>n.onclick=()=>page(n.dataset.page));
$('settings').onclick=()=>{
 if(!last)return;
 dialogScope=last.scope;
 txt('scopeLabel',space(last.scope)+(last.scope==='local'?' · 新直播间沿用本地规则，房管另设':' · 只对这个直播间生效'));
 keys.forEach(k=>{const n=$(k); if(n.type==='checkbox')n.checked=!!last.rules[k];else n.value=last.rules[k]??'';});
 page('basic');$('rules').showModal();
};
$('prefs').noValidate=true;
$('prefs').onsubmit=e=>{
 e.preventDefault();let data={};
 for(const k of keys){
   const n=$(k);
   n.setCustomValidity('');
   if(k==='alias'&&n.value){
     const reserved=['点歌','取消点歌','撤回点歌','查歌','我的点歌','查询点歌','暂停收歌','恢复收歌','暂停送歌','置顶','移除','切歌','下一首'];
     if(!/^\p{L}[\p{L}\p{N}]{0,7}$/u.test(n.value)||reserved.some(v=>n.value.startsWith(v)||v.startsWith(n.value)))n.setCustomValidity('请用 1–8 个汉字、字母或数字，不能以数字开头或与已有口令冲突。');
   }
   if(k==='staff'||k==='denyIds'||k==='allowIds'){
     const ids=n.value.split(/[,，、|；;\s]+/).filter(Boolean);
     if(ids.length>200||ids.some(x=>!/^[1-9][0-9]{0,20}$/.test(x)))n.setCustomValidity('请填写最多 200 个数字 UID，用逗号分隔。');
   }
   if(!n.checkValidity()){page(n.closest('.rpage').id);n.reportValidity();return;}
   data[k]=n.type==='checkbox'?n.checked:n.type==='number'?Number(n.value):n.value;
 }
 if(dialogScope!==last.scope)return;
 $('rules').close();
 if(data.remoteSkip&&(!last.rules.remoteSkip||data.staff!==last.rules.staff)){
   ask('授权房管切歌？','这些房管发「切歌」就能打断正在播放的歌。请核对 UID。','授权并保存',()=>post('config',{data}));
 }else post('config',{data});
};
/* WIDGET_EDITOR */
const plusKeys=['guard','medal','any','replyGap','standby','quiet','playlist','catalog','lyrics','shift','firstLineOnly',
 'autoStart','autoSettle','settleOnLeave','learnGifts','trackTotals'];
const inputFor=k=>$('p'+k[0].toUpperCase()+k.slice(1));
let rank='people',statsKey='',proScope='',lastTab='access';
function proPage(name){
 if(lastTab!==name)txt('plusMsg','');lastTab=name;
 document.querySelectorAll('.ppage').forEach(n=>n.hidden=n.id!==name);
 document.querySelectorAll('[data-pro]').forEach(n=>n.setAttribute('aria-pressed',String(n.dataset.pro===name)));
 $('plusScroll').scrollTop=0;
}
function renderStats(stats){
 if(!stats)return;
 const key=JSON.stringify([stats,rank]);if(key===statsKey)return;statsKey=key;
 txt('since',stats.since+' 起');
 const metrics=[['观众点歌','accepted'],['已播放','started'],['取消或跳过','dropped'],['主播点播','host'],['备用歌曲','fallback'],['礼物件数','gifts']];
 $('metrics').replaceChildren(...metrics.map(([label,k])=>{
   const n=el('div','',label);n.append(el('strong','',Number(stats[k]||0).toLocaleString('zh-CN')));return n;
 }));
 document.querySelectorAll('[data-rank]').forEach(n=>n.setAttribute('aria-pressed',String(n.dataset.rank===rank)));
 txt('rankTitle',rank==='people'?'观众':'曲目');
 const rows=(stats[rank]||[]).map((x,i)=>{
    const row=el('tr');for(const v of [i+1,x.name,x.accepted,x.started,x.dropped]){
      const cell=el('td','',v);cell.title=v;row.append(cell);
    }return row;
 });
 if(!rows.length){const r=el('tr'),cell=el('td','','暂无观众点歌记录');cell.colSpan=5;r.append(cell);rows.push(r);}
 $('ranking').replaceChildren(...rows);
}
function drawPlus(s){
 const x=s.advanced;if(!x)return;
 txt('deskLyric',s.show.lyric?.current);$('deskLyric').hidden=!s.show.lyric?.current;
 $('advanced').classList.toggle('live',!!x.replies);txt('advancedLabel','进阶设置');$('advanced').title=x.replies?'自动回复已开启':'进阶设置';
 if(!$('plus').open)return;
 const online=s.room.online&&s.room.real===s.scope&&!s.room.testing;
 $('savePlus').disabled=!!s.busy||!!s.room.testing;
 $('authorize').disabled=!x.replies&&(!online||!!s.diskError);
 txt('authorize',x.replies?'立即关闭回复':'开启自动回复');
 txt('replyState',x.replies?x.sendState:!online?'请先连接直播间并结束测试':x.sendState);
 txt('eventSource',(x.gated?'有身份要求 · ':'不限身份 · ')+(x.events||'等待连接'));
 drawGifts(x);drawRuns(x);
 txt('catalogSize','已登记 '+x.catalogCount+' 首');
 $('useCurrent').disabled=!s.media.song;
 $('copyLyrics').disabled=!s.obs;
 txt('lyricHint',!s.obs?'挂件无法启动，请检查端口 17862':!x.lyrics?'歌词显示已关闭':s.show.lyric?'已找到这首歌的歌词':'请检查 KA 是否正在播放，以及歌词的歌名和歌手是否一致');
 $('resetStats').disabled=!!(s.busy||s.items.length);
 renderStats(boardStats(x));
}
function explainPolicy(){
 const start=$('pAutoStart').checked,settle=$('pAutoSettle').checked,leave=$('pSettleOnLeave');
 leave.disabled=!settle;
 const open=start?'开播时开始统计。无法判断是否开播时，从连接成功算起。':'点「开始统计」后才会计数。';
 const stop=!settle?'下播后保留本场记录，点「立即结算」才会生成结算单。':
   leave.checked?'下播或离开时生成结算单。':'只有下播才会自动结算，换房或断开只暂停统计。';
 txt('runPolicy',open+stop);
}
document.querySelectorAll('.toggles input').forEach(n=>n.onchange=()=>{
 explainPolicy();txt('plusMsg','保存后生效');
});
function settingsMessage(m){
 if(!last||m.scope!==last.scope)return;
 proScope=m.scope;
 for(const k of plusKeys){
   const input=inputFor(k);
   if(input.type==='checkbox')input.checked=!!m.r[k];else input.value=m.r[k]??'';
 }
 explainPolicy();
 if(m.kind==='extraSettings'){
   txt('plusScope',space(proScope)+' · 设置按房间保存');
   txt('plusMsg','');$('lrcTitle').value='';$('lrcArtist').value='';
   proPage(lastTab);
   if(!$('plus').open)$('plus').showModal();
 }
 drawPlus(last);
}
$('advanced').onclick=()=>post('getExtras');
document.querySelectorAll('[data-pro]').forEach(n=>n.onclick=()=>proPage(n.dataset.pro));
document.querySelectorAll('[data-rank]').forEach(n=>n.onclick=()=>{rank=n.dataset.rank;renderStats(boardStats(last.advanced));});
$('savePlus').onclick=()=>{
 if(last.scope!==proScope)return;
 let data={};
 for(const k of plusKeys){
    const n=inputFor(k);
    if(!n.checkValidity()){proPage(n.closest('.ppage').id);n.reportValidity();return;}
    data[k]=n.type==='checkbox'?n.checked:n.type==='number'||k==='guard'?Number(n.value):n.value;
 }
 const reconnect=last.room.id&&!!(data.guard||data.medal)!==last.advanced.gated;
 if(reconnect)ask('保存并重新连接？','会重新连接直播间，不切歌也不清空队列。自动回复需要重新开启。','保存并重连',()=>post('extras',{data,reconnect:'yes'}));
 else post('extras',{data});
};
$('authorize').onclick=()=>{
 if(last.advanced.replies)return post('replies');
 ask('开启自动回复？','将用「直播页」里登录的账号在 '+space(last.scope)+' 公开发弹幕。请先保存发送间隔。重连或测试后会自动关闭。','同意并开启',()=>post('replies',{consent:'current'}));
};
$('exportStats').onclick=()=>post('exportStats');
$('resetStats').onclick=()=>ask('清空累计统计？','将清空累计数据和排行，不影响本场统计和点歌历史。需要保留数据请先导出。','重新计数',()=>post('resetStats',{confirm:'yes'}));
$('useCurrent').onclick=()=>{const song=last.media.song;if(song){$('lrcTitle').value=song.title;$('lrcArtist').value=song.artist;}};
$('copyLyrics').onclick=()=>post('copyLyrics');
$('pickLyrics').onclick=()=>$('lrcFile').click();
$('addTable').onclick=()=>$('tableFile').click();
for(const id of ['lrcFile','tableFile'])$(id).onchange=async()=>{
 const file=$(id).files[0],scope=proScope;$(id).value='';if(!file)return;
 if(file.size>(id==='lrcFile'?262144:600000))return txt('plusMsg','文件过大，请检查后重试');
 try{
  const text=new TextDecoder('utf-8',{fatal:true}).decode(await file.arrayBuffer());
  if(last.scope!==scope||!$('plus').open)return;
  if(id==='lrcFile'){
    const title=$('lrcTitle').value,artist=$('lrcArtist').value;
    ask('导入本地歌词？','歌名和歌手都相同时会替换旧歌词，并保留一份备份。','导入',()=>post('importLrc',{text,title,artist}));
  }else{
    $('pCatalog').value=[$('pCatalog').value.trim(),text.trim()].filter(Boolean).join('\n');
    txt('plusMsg','已追加，请核对后保存');
  }
 }catch{txt('plusMsg','文件读取失败，请使用 UTF-8 文本');}
};
let boardCurrent=false,runKey='',giftKey='',importData=[];
function versionsFor(t){
 txt('toast','');toast('正在用 KA 搜歌…');post('versions',{id:t.id});
}
$('versions').addEventListener('close',()=>{if(!$('confirm').open)post('closeVersions');});
function showChoices(data){
 if(!last||last.scope!==data.scope)return;
 txt('choiceTitle','#'+data.id+' · '+data.text);
 $('toast').classList.remove('pop');
 $('choiceRows').replaceChildren(...data.rows.map(v=>{
   const line=el('div','selectRow'),info=el('div');
   const caption=el('strong','',v.song.title+' · '+v.song.artist);
   info.append(caption,el('small','',stamp(v.song.seconds)+'　'+(v.album||'未知专辑')));
   const reason=el('small',v.error?'bad':'good',v.error|| (v.exact?'匹配':'其他版本'));
   info.append(reason);
   const choose=op(v.error?'不可选':'选这首','',()=>{
      if(v.error)return;
      post('chooseVersion',{id:data.id,index:v.index,token:data.token});
      $('versions').close();toast('正在检查能否加到 KA…');
   });
   choose.disabled=!!v.error;choose.className='soft';line.append(info,choose);return line;
 }));
 if(!$('versions').open)$('versions').showModal();
}
function boardStats(x){return boardCurrent&&x.session?x.session:x.stats;}
function drawRuns(x){
 if(!x.session)boardCurrent=false;
 $('thisRun').disabled=!x.session;
 $('thisRun').setAttribute('aria-pressed',String(boardCurrent));$('allTime').setAttribute('aria-pressed',String(!boardCurrent));
 $('resetStats').hidden=$('exportStats').hidden=boardCurrent;
 txt('runSwitch',x.session?'立即结算':'开始统计');
 $('resumeRun').hidden=!x.pausedAt;$('runBanner').classList.toggle('paused',!!x.pausedAt);
 txt('runState',x.pausedAt?'已暂停 · '+x.pauseReason+'　'+x.pausedAt:x.session?'统计中　'+x.session.since+' 起':'本场尚未开始');
 txt('runCount',x.session?'点歌 '+x.session.accepted+'　播放 '+x.session.started+'　礼物 '+x.session.gifts:
   x.autoStart?'等待开播，也可以点「开始统计」':'点「开始统计」记录本场数据');
 const key=JSON.stringify(x.recaps||[]);if(key===runKey)return;runKey=key;
 const rows=(x.recaps||[]).map(b=>{
   const row=el('div','selectRow'),label=el('div');
   const date=t=>t.replace('T',' ').slice(0,16);
   label.append(el('strong','',date(b.since)+' — '+date(b.end).slice(5)),el('small','',b.why+' · 点歌 '+b.accepted+' / 播放 '+b.started+' / 礼物 '+b.gifts+' / 未播 '+b.remaining));
   const save=op('另存 CSV','',()=>post('exportRun',{key:b.key}));save.className='soft';row.append(label,save);return row;
 });
 $('runHistory').replaceChildren(...(rows.length?rows:[el('p','blank','还没有结算记录')]));
}
$('resumeRun').onclick=()=>post('resumeRun',{key:last.advanced.sessionKey});
$('runSwitch').onclick=()=>{
 const key=last.advanced.sessionKey;
 if(last.advanced.session)ask('结束本场统计？','生成本场结算单。不会切歌，也不会清空队列和历史。','结算本场',()=>post('settleRun',{confirm:'yes',key}));
 else post('startRun');
};
for(const id of ['thisRun','allTime'])$(id).onclick=()=>{boardCurrent=id==='thisRun';drawPlus(last);};
function drawGifts(x){
 txt('giftSignal',x.learnGifts===false?'已暂停更新礼物清单':x.events||'等待新礼物');
 const key=JSON.stringify([x.learnGifts,x.gifts||[]]);if(key===giftKey)return;giftKey=key;
 const rows=(x.gifts||[]).map(g=>{
   const row=el('div','selectRow'),label=el('div','',g.name);
   if(g.id)label.append(el('small','','ID '+g.id));
   row.append(label,el('span','good',g.units?g.units+' 件':'件数未知'));return row;
 });
 $('seenGifts').replaceChildren(...(rows.length?rows:[el('p','blank',x.learnGifts===false?'已暂停记录':'还没收到礼物')]));
}
function setImportBusy(flag){
 for(const id of ['loadLocal','chooseDb','loadVisible','readList'])$(id).disabled=flag;
}
$('importKA').onclick=()=>{
 importData=[];$('listChoose').hidden=$('previewList').hidden=$('importOps').hidden=true;
 txt('importStatus','先在 KA 打开歌单，再点「读取当前歌单页」。只能读到已加载的歌，翻页后可以继续添加。');
 setImportBusy(false);$('listImport').showModal();
};
function loadList(action,args={}){
 importData=[];$('previewList').hidden=$('importOps').hidden=true;
 if(action!=='readList')$('listChoose').hidden=true;
 setImportBusy(true);txt('importStatus','正在读取歌单信息…');post(action,args);
}
$('loadLocal').onclick=()=>loadList('listSource');
$('chooseDb').onclick=()=>loadList('listSource',{pick:true});
$('loadVisible').onclick=()=>loadList('readVisible');
$('readList').onclick=()=>loadList('readList',{list:$('lists').value});
$('lists').onchange=()=>{importData=[];$('previewList').hidden=$('importOps').hidden=true;txt('importStatus','选好歌单后点「预览」');};
function imported(data){
 if(!last||last.scope!==data.scope||!$('listImport').open)return;
 if(data.kind==='importDone'){
    setImportBusy(false);
    if($('importStatus').textContent==='正在读取歌单信息…')txt('importStatus','没读到歌曲，请等歌单加载完再试');
    return;
 }
 if(data.kind==='listSource'){
    $('lists').replaceChildren(...data.lists.map(v=>new Option(v.name+'　· '+v.count+' 首',v.id)));
    $('listChoose').hidden=!data.lists.length;
    txt('importStatus',data.lists.length?'已读取 '+data.lists.length+' 个歌单，请选择并预览':'没找到本地歌单，请在 KA 打开歌单后点「读取当前歌单页」');
    return;
 }
 const p=data.preview;
 importData=p.lines;
 txt('importStatus',(p.partial?'只读到部分歌曲 · ':'')+'可导入 '+p.lines.length+' 首，已跳过重复或无效歌曲 '+p.ignored+' 首。最多保留 300 首。');
 $('previewList').replaceChildren(...p.lines.map(line=>el('li','',line)));
 $('previewList').hidden=$('importOps').hidden=!importData.length;
}
function applyList(replace){
 const input=$('pPlaylist'),old=replace?[]:input.value.split('\n').map(v=>v.trim()).filter(Boolean);
 const merged=[...new Set([...old,...importData])];
 if(merged.length>300)return txt('importStatus','最多 300 首。请删掉一些，或替换原歌单。');
 input.value=merged.join('\n');$('listImport').close();txt('plusMsg','备用歌单共 '+merged.length+' 首。请点「保存进阶设置」，不会改动 KA 歌单。');
}
$('appendList').onclick=()=>applyList(false);
$('replaceList').onclick=()=>ask('替换备用歌单？','先替换编辑框里的内容。点「保存进阶设置」后才生效，不会修改 KA 歌单。','替换备用歌单',()=>applyList(true));
window.chrome.webview.addEventListener('message',e=>{
 const m=e.data;
 if(m.kind==='extraSettings'||m.kind==='extraSaved')settingsMessage(m);
 else if(m.kind==='widgetSaved')widgetEditor.saved(m);
 else if(m.kind==='versions')showChoices(m);
 else if(m.kind)imported(m);
 else draw(m);
});
post('ready');
