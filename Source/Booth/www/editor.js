// Live data may change once a second. Never replace the open editor's draft on a state push.
const widgetEditor=(()=>{
 const modal=$('obs'),controls=$('wControls'),inputs=[...controls.querySelectorAll('[data-w]')];
 const fields=Object.fromEntries(inputs.map(input=>[input.dataset.w,input]));
 const renderer=MusicCard.mount($('widgetView'),true,editNote);
 const presets=[
   ['深海','#132a3b','#ffffff','#9ef3d7','#ffcc91',94,false],
   ['晴雪','#f7fbfc','#17384b','#096f65','#984619',98,false],
   ['暮紫','#35264e','#fff6fa','#f0b4ff','#ffdaa6',92,false],
   ['透明','#132a3b','#ffffff','#a0ffe9','#ffe69b',0,true]
 ];
 const demoSongs=['山间来信','河岸的晚风','橘色天台','海边电台','西街散步','十月候鸟','凌晨一刻','晚风 · 小夏'];
 const demo={title:'月光航线',playing:true,current:{artist:'南岛乐队'},from:'小北',position:91,total:233,
   count:8,items:demoSongs.map((text,i)=>({id:i+11,text,from:['云杉','青柠','秋日旅人','小圆','白帆','苏打','晚星','云朵'][i]}))};
 let scope='',initial='',saving=false,mode='wDemo',waitUntil=0;
 function status(msg,error=false){
   txt('wStatus',msg);$('wStatus').classList.toggle('error',error);
 }
 function read(){
   const obj={};
   for(const n of inputs)obj[n.dataset.w]=n.type==='checkbox'?n.checked:n.type==='range'?n.valueAsNumber:n.value;
   if($('wAutoHeight').checked)obj.height=0;
   return obj;
 }
 function fill(values){
   for(const n of inputs){
     if(!(n.dataset.w in values))continue;
     const v=values[n.dataset.w];
     if(n===fields.height)$('wAutoHeight').checked=!v;
     if(n.type==='checkbox')n.checked=!!v;else n.value=v;
   }
 }
 function visible(page){
   for(const [id,name] of [['wLook','look'],['wContent','content'],['wNote','note']]){
     $(name+'Page').hidden=name!==page;
     $(id).setAttribute('aria-pressed',String(name===page));
   }
   controls.scrollTop=0;
 }
 function editNote(){
   if(saving)return;
   visible('note');
   (fields.hint.checked?fields.hintText:$('wEnableHint')).focus();
 }
 function syncHint(result){
   const page=last.applied;
   let hint;
   if(!last.obs)hint='挂件无法启动。请检查端口 17862 是否被占用，再重启点歌姬。';
   else if(!page)hint=Date.now()<waitUntil?'已保存，正在等挂件更新…':'未收到挂件回应。请在直播软件里添加或刷新网页源。';
   else{
     const small=page.width<result.width||page.height<result.height;
     const applied=!saving&&$('wApply').disabled?'挂件已更新':'挂件还在用原来的样式';
     hint=applied+' · '+page.width+' × '+page.height+'。'+(small?'网页源偏小，请在直播软件里调大宽高。':'');
   }
   txt('wHelp',hint);
 }
 const stage=$('widgetStage'),screen=$('previewScreen');
 const frame=$('wFrame'),positions=new Map();
 let drag=null,layout=null,source=null;
 const clamp=(v,min,max)=>Math.max(min,Math.min(max,v));
 const key=()=>scope+':'+$('canvasSize').value;
 function place(){
   if(!source||!screen.clientWidth||!screen.clientHeight||!modal.open)return;
   const {width:w,height:h,hidden}=source,W=screen.clientWidth,H=screen.clientHeight;
   const k=screen.getBoundingClientRect().width/W,z=Math.min(1,W/w,H/h);
   if(!k)return;
   const [px,py]=positions.get(key())||[.5,.5],spanX=Math.max(0,W-w*z),spanY=Math.max(0,H-h*z);
   const x=px*spanX,y=py*spanY;
   layout={w,h,x,y,k,z,spanX,spanY};
   frame.hidden=hidden;
   Object.assign(frame.style,{width:w+'px',height:h+'px',left:x+'px',top:y+'px',transform:'scale('+z+')'});
   for(const [prop,v] of Object.entries({hair:1.25,hit:20,dot:9,stroke:1.7}))frame.style.setProperty('--'+prop,v/(k*z)+'px');
   txt('wXY',z<1?'· 等比缩小':'· X '+Math.round(x)+'  Y '+Math.round(y));
   $('wXY').title='位置仅供预览，直播位置在直播姬或 OBS 里设置';
 }
 function move(x,y){
   const {spanX,spanY}=layout;
   positions.set(key(),[spanX?clamp(x/spanX,0,1):.5,spanY?clamp(y/spanY,0,1):.5]);
   place();
 }
 for(const d of ['n','e','s','w','nw','ne','sw','se']){
   const grip=el('span','grip','');grip.dataset.edge=d;
   Object.assign(grip.style,{left:d.includes('w')?'0':d.includes('e')?'100%':'50%',
     top:d.includes('n')?'0':d.includes('s')?'100%':'50%',cursor:d+'-resize'});
   grip.title=d.length===2?'拖动边角，连文字一起缩放':'拖动边框，调整宽度或高度';
   frame.append(grip);
 }
 frame.addEventListener('pointerdown',e=>{
   if(saving||drag||!layout||e.button!==0||e.composedPath().some(n=>n.id==='tip'))return;
   const edge=e.target.dataset.edge||'';
   drag={...layout,id:e.pointerId,x0:e.clientX,y0:e.clientY,edge,scale:fields.scale.valueAsNumber};
   if(frame.setPointerCapture&&e.isTrusted)frame.setPointerCapture(e.pointerId);
   frame.classList.toggle('moving',!edge);e.preventDefault();frame.focus({preventScroll:true});
 });
 frame.addEventListener('pointermove',e=>{
   const d=drag;
   if(!d||d.id!==e.pointerId||saving)return;
   const dx=(e.clientX-d.x0)/d.k,dy=(e.clientY-d.y0)/d.k;
   if(!d.edge){move(d.x+dx,d.y+dy);return;}
   const left=d.edge.includes('w'),top=d.edge.includes('n'),hor=left||d.edge.includes('e'),vert=top||d.edge.includes('s');
   if(hor)fields.width.value=Math.round((d.w+(left?-dx:dx)/d.z)/10)*10;
   if(vert){
     $('wAutoHeight').checked=false;
     fields.height.value=Math.round((d.h+(top?-dy:dy)/d.z)/10)*10;
   }
   if(hor&&vert)fields.scale.value=Math.round(d.scale*Math.min(fields.width.valueAsNumber/d.w,fields.height.valueAsNumber/d.h)/5)*5;
   change();
   move(d.x+(left?d.w*d.z-layout.w*layout.z:0),d.y+(top?d.h*d.z-layout.h*layout.z:0));
 });
 function release(e){
   if(!drag||e?.pointerId!=null&&e.pointerId!==drag.id)return;
   drag=null;frame.classList.remove('moving');
 }
 for(const ev of ['pointerup','pointercancel','lostpointercapture'])frame.addEventListener(ev,release);
 modal.addEventListener('close',release);
 frame.addEventListener('keydown',e=>{
   const step=e.shiftKey?10:1,delta={ArrowLeft:[-step,0],ArrowRight:[step,0],ArrowUp:[0,-step],ArrowDown:[0,step]}[e.key];
   if(!delta||!layout||e.target!==frame)return;
   e.preventDefault();move(layout.x+delta[0],layout.y+delta[1]);
 });
 $('wCenter').onclick=()=>{positions.delete(key());place();};

 function fitScreen(){
   if(!modal.open)return;
   const areaW=stage.clientWidth,areaH=stage.clientHeight;
   if(!areaW||!areaH)return;
   const option=$('canvasSize').value;
   const desktop=window.screen,ratio=window.devicePixelRatio||1;
   const [w,h]=option==='fit'?[areaW-16,areaH-16]:option==='desktop'?
     [Math.max(1,Math.round(desktop.width*ratio)),Math.max(1,Math.round(desktop.height*ratio))]:option.split('x').map(Number);
   $('canvasSize').title=option==='fit'?'放大看挂件':'预览画布 '+w+' × '+h;
   const k=Math.min(areaW/w,areaH/h,1);
   Object.assign(screen.style,{width:w+'px',height:h+'px',transform:'translate(-50%,-50%) scale('+k+')',
     backgroundSize:16/k+'px '+16/k+'px'});
   place();
 }
 new ResizeObserver(fitScreen).observe(stage);
 $('canvasSize').onchange=()=>{fitScreen();refresh();};
 $('defaultSize').onclick=()=>{
   const {width,height,scale,corner}=MusicCard.defaults;
   fill({width,height,scale,corner});change();
 };
 function refresh(){
   if(!modal.open||!last||last.scope!==scope)return;
   const {feedback,...widget}=read(),m=last.media;
   const data=mode==='wDemo'?demo:mode==='wIdle'?{items:[],count:0}:{title:m.song?.title||'',current:m.song,playing:m.playing,position:m.position,total:m.total,
     from:last.show.from,items:last.items,count:last.items.length,feedback:last.show.feedback};
   const result=renderer.draw({...data,widget,feedbackEnabled:feedback,alias:last.rules.alias||'点歌',accepting:last.receiving});
   source=result;place();
   txt('wSize',result.width+' × '+result.height);
   syncHint(result);
   if(!widget.height)fields.height.value=result.height;
   const tight=result.capacity<widget.rows||result.reduction<1;
   const count=widget.rows?'可显示 '+result.capacity+' / '+widget.rows+' 首':'已隐藏待播列表';
   txt('wCapacity',count+(result.reduction<1?' · 缩至 '+Math.floor(result.reduction*100)+'%':''));
   $('wCapacity').classList.toggle('tight',tight);
   $('wHidden').hidden=!result.hidden;
 }
 function change(){
   const draft=read(),dirty=JSON.stringify(draft)!==initial;
   $('wApply').disabled=saving||!dirty;
   fields.feedback.disabled=!draft.names;
   fields.emptyText.title='点「空闲」预览这个标题';
   fields.numbers.disabled=fields.next.disabled=!draft.rows;
   fields.hintText.disabled=!draft.hint;
   $('wEnableHint').hidden=draft.hint;
   txt('wLength',fields.hintText.value.length+' / 96');
   for(const button of $('notePage').querySelectorAll('button:not(#wEnableHint)'))button.disabled=!draft.hint;
   $('wPrivacy').hidden=draft.names;
   const size=draft.height?draft.height+' px':'自动';
   fields.height.nextElementSibling.textContent=size;
   fields.height.setAttribute('aria-valuetext',size);
   for(const key of ['scale','opacity','width','corner','rows']){
     const value=draft[key];
     fields[key].nextElementSibling.textContent=key==='rows'?(value?value+' 首':'隐藏'):value+(['scale','opacity'].includes(key)?'%':' px');
   }
   for(const [i,button] of [...$('wThemes').children].entries()){
     const [,background,ink,accent,highlight,opacity,shadow]=presets[i];
     const matches=Object.entries({background,ink,accent,highlight,opacity,shadow}).every(([k,v])=>draft[k]===v);
     button.setAttribute('aria-pressed',String(matches));
   }
   if(!saving)status(dirty?'保存后尺寸和样式生效，位置只供预览':'拖动改位置，拉边改大小，拉角连文字一起缩放');
   refresh();
 }
 for(const [label,background,ink,accent,highlight,opacity,shadow] of presets){
   const b=el('button','',label);
   b.style.background=opacity?background:'repeating-conic-gradient(#455765 0 25%,#526673 0 50%) 0 0/12px 12px';
   b.style.color=ink;b.style.setProperty('--palette',accent);b.prepend(el('i'));
   b.onclick=()=>{fill({background,ink,accent,highlight,opacity,shadow});change();};
   $('wThemes').append(b);
 }
 let demoTimer;
 function preview(id){
   mode=id;
   clearTimeout(demoTimer);
   if(mode==='wDemo'){
     demo.feedback='点歌成功：晚风 · 小夏（云朵，第 8 位）';
     demoTimer=setTimeout(()=>{demo.feedback='';refresh();},/* FEEDBACK_MS */);
   }
   for(const tab of ['wDemo','wReal','wIdle'])$(tab).setAttribute('aria-pressed',String(tab===mode));
   refresh();
 }
 function savingState(busy){
   saving=busy;
   controls.inert=busy;
   $('wApply').disabled=busy;
   for(const id of ['wClose','wCancel','wReset'])$(id).disabled=busy;
 }
 function current(){
   fill({...MusicCard.defaults,...last.widget,feedback:last.rules.feedback!==false});
   initial=JSON.stringify(read());
 }
 $('output').onclick=()=>{
   if(!last)return;
   scope=last.scope;current();savingState(false);
   txt('widgetScope',space(scope));$('link').value=last.obs||'本机端口不可用';
   $('copy').disabled=$('preview').disabled=!last.obs;
   waitUntil=0;
   visible('look');modal.showModal();fitScreen();preview('wDemo');change();
 };
 for(const id of ['wDemo','wReal','wIdle'])$(id).onclick=()=>preview(id);
 $('wLook').onclick=()=>visible('look');$('wContent').onclick=()=>visible('content');
 $('wNote').onclick=editNote;
 $('wEnableHint').onclick=()=>{fields.hint.checked=true;change();editNote();};
 for(const b of $('notePage').querySelectorAll('[data-token]'))b.onclick=()=>{
   const field=fields.hintText,token='{'+b.dataset.token+'}';
   if(field.value.length-field.selectionEnd+field.selectionStart+token.length>field.maxLength){
     status('说明太长了，请删掉几个字再插入。',true);field.focus();return;
   }
   field.setRangeText(token,field.selectionStart,field.selectionEnd,'end');field.focus();change();
 };
 $('wUseExample').onclick=()=>{
   fields.hintText.value='{口令} 歌名，歌手选填\n{收歌状态} · 排队 {排队数} 首';change();editNote();
 };
 $('wClearNote').onclick=()=>{fields.hintText.value='';change();editNote();};
 fields.height.addEventListener('input',()=>{$('wAutoHeight').checked=false;});
 $('wMat').onclick=()=>{
   const night=$('widgetStage').classList.toggle('night');
   $('wMat').setAttribute('aria-pressed',String(night));
 };
 fields.feedback.addEventListener('input',()=>{if(mode==='wDemo'&&fields.feedback.checked)preview(mode);});
 controls.addEventListener('input',change);
 controls.addEventListener('change',change);
 $('wReset').onclick=()=>{positions.delete(key());fill({...MusicCard.defaults,feedback:true});change();};
 $('wCancel').onclick=$('wClose').onclick=()=>modal.close();
 modal.addEventListener('cancel',e=>{if(saving)e.preventDefault();});
 $('copy').onclick=()=>post('obs');
 $('preview').onclick=()=>post('previewObs');
 $('wApply').onclick=()=>{
   if(saving||scope!==last.scope)return;
   const {feedback,...widget}=read();
   savingState(true);status('正在保存…');
   post('saveWidget',{scope,widget,feedback});
 };
 function saved(m){
   if(!modal.open||m.scope!==scope||last.scope!==scope)return;
   savingState(false);
   if(m.ok){current();waitUntil=Date.now()+3500;}
   change();
   if(!m.ok)status('没能保存，修改还在。请检查磁盘空间后重试。',true);
   else status(last.obs?'已保存到'+space(scope):'已保存，挂件重启后生效');
 }
 return {refresh,saved};
})();
