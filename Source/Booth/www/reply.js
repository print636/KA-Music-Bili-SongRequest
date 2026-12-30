(opts=>{
  const {room,shortId,text}=opts;
  const id=location.pathname.match(/^\/(?:blanc\/)?([1-9]\d*)\/?$/)?.[1];
  if(location.origin!=='https://live.bilibili.com'||!id||![room,shortId].includes(id))return '直播页打开的不是这个直播间';
  if(!text.startsWith('【回】')||text.length>20)return '回复格式不符';
  const box=document.querySelector('#chat-control-panel-vm textarea.chat-input,.chat-control-panel textarea.chat-input,.chat-input-ctnr textarea,textarea.chat-input');
  const btn=document.querySelector('#chat-control-panel-vm .send-btn,.chat-control-panel .send-btn,.chat-input-ctnr .send-btn,button.send-btn,.bl-button.send-btn');
  if(!box||!btn||box.disabled||box.readOnly||!/^(发送|发送弹幕)$/.test(btn.textContent.trim())||/登录|禁言/.test(box.placeholder))return '请检查登录和弹幕输入栏';
  if(document.activeElement===box||box.value!=='')return '你正在写弹幕，已保留原文';
  if(box.maxLength>0&&box.maxLength<text.length)return '回复超过字数限制';
  const set=Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype,'value').set;
  set.call(box,text);box.dispatchEvent(new Event('input',{bubbles:true}));
  if(box.value!==text||btn.disabled||btn.getAttribute('aria-disabled')==='true'||btn.classList.contains('disabled')){
    if(box.value===text){set.call(box,'');box.dispatchEvent(new Event('input',{bubbles:true}));}
    return '发送按钮不可用';
  }
  btn.click();return 'clicked';
})(/*ARGS*/)
