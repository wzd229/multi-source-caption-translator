importScripts('identity.js');
let creating;
const pending=new Set(),pendingSources=new Set();
async function ensureDocument(){
  if(await chrome.offscreen.hasDocument())return;
  if(!creating)creating=chrome.offscreen.createDocument({url:'offscreen.html',reasons:['USER_MEDIA'],justification:'分别获取用户选中的网页音频并保留正常播放'}).finally(()=>creating=null);
  await creating;
}
async function handleBackgroundMessage(m){
    if(m.action==='hello')return {version:'0.5.2',protocol:3};
    if(!['pair','sync','status','start','stop','quick-mode'].includes(m.action))throw Error('扩展指令版本不一致，请重新加载扩展');
    if(m.action==='quick-mode'){
      if(typeof m.enabled!=='boolean')throw Error('一键收音设置无效');
      const previous=await chrome.storage.local.get(['quickCapture']);
      try{await applyQuickCaptureMode(m.enabled);await chrome.storage.local.set({quickCapture:m.enabled});}
      catch(error){await applyQuickCaptureMode(previous.quickCapture===true).catch(()=>{});throw error;}
      return{enabled:m.enabled,message:m.enabled?'已启用一键收音。以后点击网页上的扩展图标即可开始；右键图标→选项可更改设置。':'已关闭一键收音，点击图标会打开正常面板。'};
    }
    if(m.action==='pair')return synchronize();
    if(m.action==='sync')return synchronize();
    if(m.action==='status'&&!(await chrome.offscreen.hasDocument()))return{message:'尚未收音。打开桌面软件后，点击开始。'};
    await ensureDocument();
    if(m.action!=='start')return chrome.runtime.sendMessage({...m,target:'offscreen'});
    const tab=await chrome.tabs.get(m.tabId);m.sourceKey=await pageSourceKey(tab.url);
    if(pendingSources.has(m.sourceKey))throw Error('同一个网页正在连接，已合并本次重复请求。');
    if(pending.has(m.tabId))throw Error('这个网页正在连接，请稍候。');
    pending.add(m.tabId);pendingSources.add(m.sourceKey);
    try{
      const active=await chrome.runtime.sendMessage({target:'offscreen',action:'status',tabId:m.tabId});
      if(active.active)return{active:true,reused:true,taskId:active.taskId||null,message:active.message||'这个网页已经在收音，继续使用原音源与历史。'};
      let response;
      try{response=await fetch('http://127.0.0.1:18766/tasks?compact=1',{headers:{Authorization:'Bearer '+m.token},signal:AbortSignal.timeout(3000)});}catch{throw Error('无法连接桌面软件。请先打开“多源字幕时间轴助手”，等待本地识别就绪。');}
      if(response.status===401)throw Error('配对码不正确，请重新从软件复制。');
      if(!response.ok)throw Error('桌面软件暂时不可用：'+response.status);
      const tasks=await response.json();const duplicate=tasks.find(t=>t.source_key===m.sourceKey&&t.connected);
      if(duplicate)return {active:true,reused:true,taskId:duplicate.id,message:'这个网页已在收音，已复用原音源、字幕窗和历史。'};
      const streamId=await chrome.tabCapture.getMediaStreamId({targetTabId:m.tabId});
      return await chrome.runtime.sendMessage({...m,target:'offscreen',streamId,clientKey:crypto.randomUUID()});
    }finally{pending.delete(m.tabId);pendingSources.delete(m.sourceKey);}
}
chrome.runtime.onMessage.addListener((m,s,reply)=>{
  if(m?.target!=='background')return;
  handleBackgroundMessage(m).then(reply).catch(e=>reply({error:e.message}));return true;
});

async function applyQuickCaptureMode(enabled){
  if(enabled===undefined){const saved=await chrome.storage.local.get(['quickCapture']);enabled=saved.quickCapture===true;}
  if(chrome.action?.setPopup)await chrome.action.setPopup({popup:enabled?'':'popup.html'});
  if(chrome.action?.setTitle)await chrome.action.setTitle({title:enabled?'点击开始当前网页收音；右键图标→选项可更改设置':'网页独立收音'});
  return enabled;
}
async function reportQuickAction(tabId,message,ok){
  if(Number.isInteger(tabId))notes.set(tabId,message);
  await chrome.storage.local.set({lastQuickAction:{state:ok?'success':'error',message,tabId:Number.isInteger(tabId)?tabId:null,time:Date.now()}});
  if(Number.isInteger(tabId)&&chrome.action){
    const badge={tabId,text:ok?'✓':'!'};
    if(chrome.action.setBadgeText)await chrome.action.setBadgeText(badge).catch(()=>{});
    if(chrome.action.setBadgeBackgroundColor)await chrome.action.setBadgeBackgroundColor({tabId,color:ok?'#357B64':'#A33B42'}).catch(()=>{});
    if(chrome.action.setTitle)await chrome.action.setTitle({tabId,title:'最近一键操作：'+message}).catch(()=>{});
  }
}
async function captureFromToolbar(tab){
  const saved=await chrome.storage.local.get(['quickCapture','token','language']);
  // No tab event, timer or background sync can opt the user into audio capture.
  if(saved.quickCapture!==true)return;
  try{
    if(!Number.isInteger(tab?.id)||tab.id<0||!/^https?:/.test(tab.url||''))throw Error('请在普通视频或直播网页上点击扩展图标。');
    if(!String(saved.token||'').trim()){
      await reportQuickAction(tab.id,'请先在扩展选项中保存软件配对码。',false);
      if(chrome.runtime.openOptionsPage)await chrome.runtime.openOptionsPage();return;
    }
    const result=await handleBackgroundMessage({target:'background',action:'start',tabId:tab.id,name:tab.title||'网页音源',token:String(saved.token).trim(),language:saved.language||'auto'});
    if(result?.error)throw Error(result.error);
    await reportQuickAction(tab.id,result?.message||'已开始当前网页收音，请在软件中查看字幕。',true);
    await synchronize();
  }catch(error){await reportQuickAction(tab?.id,error.message,false);}
}
chrome.action?.onClicked?.addListener(tab=>captureFromToolbar(tab));
applyQuickCaptureMode().catch(()=>{});

let syncing=false,reconnectAttempts=0;
const notes=new Map(),injected=new Set();
async function synchronize(){
  if(syncing)return {message:'正在同步'};
  syncing=true;let reconnectable=false;
  try{
    const saved=await chrome.storage.local.get(['token','browserClient']);
    if(!saved.token){const message='尚未配对：请从桌面软件复制配对码，粘贴后点击保存连接。';await chrome.storage.local.set({lastSync:{state:'unpaired',message,time:Date.now()}});return {message};}
    const allowed=await chrome.permissions.contains({permissions:['tabs']});
    if(!allowed)throw Error('网页列表尚未授权：请在扩展面板点击“授权并同步网页列表”。');
    reconnectable=true;
    const client=saved.browserClient||crypto.randomUUID();
    if(!saved.browserClient)await chrome.storage.local.set({browserClient:client});
    const tabs=(await chrome.tabs.query({})).filter(t=>/^https?:/.test(t.url||''));
    let current={sources:[]};
    try{if(await chrome.offscreen.hasDocument()){const summary=await chrome.runtime.sendMessage({target:'offscreen',action:'summary'});if(summary?.sources)current=summary;}}catch{}
    const rows=await Promise.all(tabs.map(async t=>{const sourceKey=await pageSourceKey(t.url);const source=current.sources.find(x=>x.sourceKey===sourceKey||x.tabId===t.id);return{sourceKey,key:client+':'+t.id,tabId:t.id,title:t.title||'网页',host:new URL(t.url).hostname,audible:!!t.audible,active:!!t.active,capturing:!!source,taskId:source?.taskId||null,note:notes.get(t.id)||source?.message||''};}));
    const response=await fetch('http://127.0.0.1:18766/browser/sync',{method:'POST',headers:{Authorization:'Bearer '+saved.token,'Content-Type':'application/json'},body:JSON.stringify({client,tabs:rows,version:chrome.runtime.getManifest().version}),signal:AbortSignal.timeout(3000)});
    if(response.status===401)throw Error('配对码不匹配：请重新从桌面软件复制。');
    if(response.status===404)throw Error('桌面服务版本过旧，请关闭旧版后重新打开新版。');
    if(!response.ok)throw Error('软件返回错误 '+response.status);
    const data=await response.json();
    ensureControl(saved.token,client);reconnectAttempts=0;
    if(current.sources.length)await chrome.runtime.sendMessage({target:'offscreen',action:'configure',tasks:data.tasks}).catch(()=>{});
    for(const command of data.commands){
      const tab=rows.find(t=>t.key===command.key);if(!tab)continue;
      if(command.action==='stop'){if(current.sources.some(s=>s.sourceKey===tab.sourceKey||s.tabId===tab.tabId))await chrome.runtime.sendMessage({target:'offscreen',action:'stop',tabId:current.sources.find(s=>s.sourceKey===tab.sourceKey||s.tabId===tab.tabId)?.tabId||tab.tabId}).catch(()=>{});notes.set(tab.tabId,'已停止');continue;}
      if(command.action==='authorize'){notes.set(tab.tabId,'请在这个网页点击扩展，再点开始收音。');continue;}
      if(current.sources.some(s=>s.sourceKey===tab.sourceKey||s.tabId===tab.tabId)){notes.set(tab.tabId,'同一网页已在收音，复用原音源与历史。');continue;}
      try{
        const live=data.tasks.find(t=>t.source_key===tab.sourceKey&&t.connected);if(live){notes.set(tab.tabId,'同一网页已在收音，复用原音源与历史。');continue;}
        await ensureDocument();
        const id=await chrome.tabCapture.getMediaStreamId({targetTabId:tab.tabId});
        const result=await chrome.runtime.sendMessage({target:'offscreen',action:'start',tabId:tab.tabId,sourceKey:tab.sourceKey,name:tab.title,token:saved.token,language:command.options?.language||'auto',streamId:id,clientKey:crypto.randomUUID()});
        notes.set(tab.tabId,result.error||result.message);
      }catch(e){notes.set(tab.tabId,'需要首次授权：请在所选网页点击扩展并开始收音。');}
    }
    for(const tabId of Array.from(injected)){if(!current.sources.some(s=>s.tabId===tabId)){try{await chrome.tabs.sendMessage(tabId,{type:'wzd-caption',enabled:false,text:'',translation:''});}catch{}injected.delete(tabId);}}
    for(const source of current.sources){
      const task=data.tasks.find(t=>(source.sourceKey&&t.source_key===source.sourceKey)||t.client_key===source.clientKey);if(!task)continue;
      const row=task.active?.text?task.active:task.latest;
      try{
        if(task.embedded&&!injected.has(source.tabId)){await chrome.scripting.executeScript({target:{tabId:source.tabId},files:['caption.js']});injected.add(source.tabId);}
        if(injected.has(source.tabId))await chrome.tabs.sendMessage(source.tabId,{type:'wzd-caption',enabled:task.embedded,text:row?.text||'',translation:Object.values(row?.translations||{}).join('\n')});
      }catch{injected.delete(source.tabId);}
    }
    const message='已连接软件，已同步 '+rows.length+' 个网页。';await chrome.storage.local.set({lastSync:{state:'connected',message,time:Date.now(),tabs:rows.length}});return {message};
  }catch(e){if(reconnectable)scheduleControlRetry();const message='网页同步未完成：'+e.message;await chrome.storage.local.set({lastSync:{state:'error',message,time:Date.now()}}).catch(()=>{});return {message};}finally{syncing=false;}
}
chrome.tabs.onRemoved.addListener(id=>{notes.delete(id);injected.delete(id);});
chrome.tabs.onUpdated.addListener((id,change)=>{if(change.status==='loading')injected.delete(id);});

chrome.runtime.onStartup.addListener(()=>{installAlarm();applyQuickCaptureMode().catch(()=>{});synchronize();});
chrome.runtime.onInstalled.addListener(()=>{installAlarm();applyQuickCaptureMode().catch(()=>{});synchronize();});

let tabSyncTimer;
function scheduleTabSync(){clearTimeout(tabSyncTimer);tabSyncTimer=setTimeout(()=>synchronize(),300);}
async function installAlarm(){try{await chrome.alarms.create('wzd-browser-heartbeat',{periodInMinutes:1});}catch{}}
chrome.alarms?.onAlarm.addListener(alarm=>{if(alarm.name==='wzd-browser-heartbeat')synchronize();});
chrome.tabs.onCreated.addListener(scheduleTabSync);
chrome.tabs.onActivated.addListener(scheduleTabSync);
chrome.tabs.onRemoved.addListener(scheduleTabSync);
chrome.tabs.onUpdated.addListener((id,change)=>{if(change.status||change.title||'audible' in change)scheduleTabSync();});
installAlarm();

// The control channel is independent of the audio offscreen document.
// Server messages every 20s keep Chrome 116+ workers responsive with no audio capture.
// https://developer.chrome.com/docs/extensions/how-to/web-platform/websockets
let controlSocket=null,controlIdentity='',controlRetry;
function ensureControl(token,client){
  const identity=token+':'+client;
  if(controlSocket&&controlIdentity===identity&&controlSocket.readyState<2)return;
  if(controlSocket){controlSocket.onclose=null;controlSocket.close();}
  controlIdentity=identity;clearTimeout(controlRetry);
  const socket=new WebSocket('ws://127.0.0.1:18766/browser/control?client='+encodeURIComponent(client)+'&token='+encodeURIComponent(token));
  controlSocket=socket;
  socket.onmessage=()=>scheduleTabSync();
  socket.onerror=()=>{};
  socket.onclose=()=>{if(controlSocket===socket){controlSocket=null;scheduleControlRetry();}};
}

function scheduleControlRetry(){
  clearTimeout(controlRetry);
  if(reconnectAttempts++<12)controlRetry=setTimeout(()=>synchronize(),5000);
  // Alarm is the low-frequency fallback once the desktop has been absent for a minute.
}
