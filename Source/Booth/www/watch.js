(()=>{
  if(window!==top||window.__kaSongReader)return;
  window.__kaSongReader=true;
  const tell=(kaWatch,data={})=>chrome.webview.postMessage({kaWatch,...data});
  const selector='.danmaku-item, .chat-item[data-danmaku]';
  const rootSelector='#chat-history-list .chat-items,#chat-items,.chat-history-list .chat-items,.chat-items';
  let root=null,observer,ready=0,live=false,count=0,lastPulse=0;
  const seen=new WeakMap(), ids=new Map(), dirty=new Set();
  let timer=0;
  function inspect(row,initial=false){
    const text=(row.getAttribute('data-danmaku')||row.querySelector('.danmaku-content,.danmaku-item-right .dialog-content,.danmaku-item-right')?.textContent||'').trim();
    if(!text)return;
    const raw=row.getAttribute('data-dmid')||row.getAttribute('data-dm-id')||row.getAttribute('data-id')||'';
    const id=/^(0|undefined|null)$/.test(raw)?'':raw.slice(0,90);
    const mark=id||('text:'+text);
    if(seen.get(row)===mark)return;
    seen.set(row,mark);
    if(id){
      if(ids.has(id))return;
      ids.set(id,true);
      if(ids.size>3000)ids.delete(ids.keys().next().value);
    }
    if(initial||!live||row.matches('.history-item,.is-history,[data-history="true"]'))return;
    count++;
    if(text.startsWith("【回】"))return;
    if(!(window.__kaAlias&&text.startsWith(window.__kaAlias))&&!/^(?:[!！#＃]?点歌|取消点歌|撤回点歌|查歌|我的点歌|查询点歌|暂停收歌|恢复收歌|暂停送歌|移除|置顶|下一首|切歌)/.test(text)||text.length>560)return;
    const uid=row.dataset.uid||row.querySelector('.user-name[data-uid],.username[data-uid],[data-uname][data-uid]')?.getAttribute('data-uid')||'';
    const name=row.dataset.uname||row.querySelector('[data-uname]')?.getAttribute('data-uname')||row.querySelector('.user-name,.username')?.textContent||'匿名观众';
    tell('song',{uid,name:name.slice(0,32),text,id});
  }
  function flush(){
    timer=0;
    for(const row of dirty)if(root&&root.contains(row))inspect(row);
    dirty.clear();
  }
  function attach(){
    const next=document.querySelector(rootSelector)||document.querySelector('#chat-history-list');
    if(!next&&root&&live)tell('gone');
    if(next!==root){
      observer?.disconnect();dirty.clear();root=next;live=false;
      if(!root)return;
      root.querySelectorAll(selector).forEach(el=>inspect(el,true));
      ready=Date.now()+2200;
      observer=new MutationObserver(batch=>{
        for(const m of batch){
          const row=(m.target.nodeType===1?m.target:m.target.parentElement)?.closest?.(selector);
          if(row)dirty.add(row);
          for(const el of m.addedNodes){
            if(el.nodeType!==1)continue;
            if(el.matches(selector))dirty.add(el);
            el.querySelectorAll(selector).forEach(e=>dirty.add(e));
          }
        }
        if(!live){for(const row of dirty)inspect(row,true);dirty.clear();}
        else if(!timer&&dirty.size)timer=setTimeout(flush,65);
      });
      observer.observe(root,{childList:true,subtree:true,attributes:true,characterData:true,attributeFilter:['data-danmaku','data-id','data-dm-id','data-dmid']});
    }
    if(root&&!live&&Date.now()>=ready){live=true;lastPulse=Date.now();tell('ready');}
    if(root&&live&&Date.now()-lastPulse>=4000){lastPulse=Date.now();tell('pulse');}
    if(count){tell('count',{n:count});count=0;}
  }
  window.addEventListener('offline',()=>tell('offline'));
  window.addEventListener('online',()=>tell('network'));
  window.__kaCheckRoom=()=>{attach();return !!root&&live;};
  attach();setInterval(attach,800);
})()
