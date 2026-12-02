const token=document.querySelector('#token'),language=document.querySelector('#language'),status=document.querySelector('#status');
const start=document.querySelector('#start'),stop=document.querySelector('#stop'),quickCapture=document.querySelector('#quick-capture');
let tab,protocolReady=false,captureAllowed=false,captureBusy=false;
function updateCaptureButtons(){start.disabled=stop.disabled=!protocolReady||!captureAllowed||captureBusy;}
function replyMessage(result){return result?.error||result?.message||'操作已完成。';}
async function saveConnection(){await chrome.storage.local.set({token:token.value.trim(),language:language.value});}
updateCaptureButtons();
(async()=>{
  const hello=await chrome.runtime.sendMessage({target:'background',action:'hello'});
  if(hello?.protocol!==3)throw Error('扩展面板与后台版本不一致，请在扩展管理页重新加载。');
  protocolReady=true;
  const saved=await chrome.storage.local.get(['token','language','lastSync','quickCapture','lastQuickAction']);
  token.value=saved.token||'';language.value=saved.language||'auto';quickCapture.checked=saved.quickCapture===true;
  [tab]=await chrome.tabs.query({active:true,currentWindow:true});
  captureAllowed=Number.isInteger(tab?.id)&&tab.id>=0&&/^https?:/.test(tab.url||'');updateCaptureButtons();
  const messages=[];
  if(captureAllowed){const result=await chrome.runtime.sendMessage({target:'background',action:'status',tabId:tab.id});messages.push(replyMessage(result));}
  else messages.push('这是扩展设置页。保存设置后，回到视频或直播网页点击扩展图标收音。');
  if(token.value){const sync=await chrome.runtime.sendMessage({target:'background',action:'pair'});messages.push(replyMessage(sync));}
  else if(saved.lastSync?.message)messages.push(saved.lastSync.message);
  if(saved.lastQuickAction?.message)messages.push('最近一键操作：'+saved.lastQuickAction.message);
  status.textContent=messages.filter(Boolean).join('\n');
})().catch(error=>{status.textContent=error.message;updateCaptureButtons();});

for(const action of ['start','stop'])document.querySelector('#'+action).onclick=async()=>{
  captureBusy=true;updateCaptureButtons();
  try{
    if(!protocolReady)throw Error('扩展后台未更新，请在扩展管理页重新加载。');
    if(!captureAllowed)throw Error('请回到普通视频或直播网页，再使用收音按钮。');
    if(action==='start'&&!token.value.trim())throw Error('请先在软件中复制网页配对码，再粘贴到这里。');
    await saveConnection();
    await chrome.runtime.sendMessage({target:'background',action:'pair'});
    const result=await chrome.runtime.sendMessage({target:'background',action,tabId:tab.id,name:tab.title||'网页音源',token:token.value.trim(),language:language.value});
    status.textContent=replyMessage(result);
  }catch(error){status.textContent=error.message;}finally{captureBusy=false;updateCaptureButtons();}
};

token.addEventListener('change',async()=>{
  try{await saveConnection();if(protocolReady){const result=await chrome.runtime.sendMessage({target:'background',action:'pair'});status.textContent=replyMessage(result);}}
  catch(error){status.textContent=error.message;}
});
language.addEventListener('change',async()=>{
  try{await saveConnection();status.textContent='识别语言已保存，下次开始收音时使用。';}catch(error){status.textContent=error.message;}
});

document.querySelector('#pair').onclick=async()=>{
  try{
    if(!protocolReady)throw Error('扩展后台未更新，请在扩展管理页重新加载。');
    const granted=await chrome.permissions.request({permissions:['tabs','scripting']});
    if(!granted){status.textContent='未授权，软件暂时不能列出网页。可稍后再点击此按钮。';return;}
    await saveConnection();
    const result=await chrome.runtime.sendMessage({target:'background',action:'pair'});
    status.textContent=replyMessage(result);
  }catch(error){status.textContent='授权失败：'+error.message+'。请确认扩展管理页显示版本0.5.2。';}
};
quickCapture.onchange=async()=>{
  const desired=quickCapture.checked;quickCapture.disabled=true;
  try{
    if(!protocolReady)throw Error('扩展后台未更新，请在扩展管理页重新加载。');
    await saveConnection();
    const result=await chrome.runtime.sendMessage({target:'background',action:'quick-mode',enabled:desired});
    if(result?.error)throw Error(result.error);
    quickCapture.checked=result.enabled===true;status.textContent=replyMessage(result);
  }catch(error){quickCapture.checked=!desired;status.textContent=error.message;}
  finally{quickCapture.disabled=false;}
};
