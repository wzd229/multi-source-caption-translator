const sources=new Map(),notices=new Map();
const API='http://127.0.0.1:18766';
async function request(state,path,method='GET',data){
  const response=await fetch(API+path,{method,headers:{Authorization:'Bearer '+state.token,'Content-Type':'application/json'},body:data?JSON.stringify(data):undefined,signal:AbortSignal.timeout(3000)});
  if(response.status===401)throw Error('配对码已失效，请从桌面软件重新复制。');
  if(!response.ok)throw Error('桌面软件返回 '+response.status+'：'+await response.text());
  return response.json();
}
async function finish(state,message){
  state.stopped=true;clearTimeout(state.timer);
  state.worklet?.disconnect();state.source?.disconnect();state.filter?.disconnect();
  const stream=state.stream;state.stream=null;stream?.getTracks().forEach(t=>t.stop());
  if(state.ws&&state.ws.readyState<2)state.ws.close();
  const ctx=state.ctx;state.ctx=null;if(ctx&&ctx.state!=='closed')await ctx.close().catch(()=>{});
  if(sources.get(state.tabId)===state)sources.delete(state.tabId);
  notices.set(state.tabId,message);if(notices.size>100)notices.delete(notices.keys().next().value);
}
async function ensureTask(state){
  const tasks=await request(state,'/tasks?compact=1');
  const old=tasks.find(t=>(state.sourceKey&&t.source_key===state.sourceKey)||t.client_key===state.clientKey);
  if(old?.stopped&&!state.firstConnect){await finish(state,'已由桌面软件停止收音。');return false;}
  if(old&&!old.stopped){if(old.connected){await finish(state,'同一网页已经在收音，复用原音源与历史。');return false;}state.taskId=old.id;state.firstConnect=false;return true;}
  const task=await request(state,'/tasks','POST',{name:state.name,language:state.language,client_key:state.clientKey,source_kind:'browser',source_key:state.sourceKey,embedded:!!state.embedded});
  state.taskId=task.id;state.firstConnect=false;if(task.connected){await finish(state,'同一网页已经在收音，复用原音源与历史。');return false;}return true;
}
async function connect(state,initial=false){
  if(state.stopped)return;
  try{
    if(!(await ensureTask(state))||state.stopped)return;
    await new Promise((resolve,reject)=>{
      const ws=new WebSocket(`ws://127.0.0.1:18766/tasks/${state.taskId}/audio?token=${encodeURIComponent(state.token)}`);state.ws=ws;
      let opened=false;
      const timeout=setTimeout(()=>{ws.close();reject(Error('连接超时'));},4000);
      ws.onopen=()=>{opened=true;clearTimeout(timeout);state.message='正在独立收音。请在桌面软件查看该网页字幕。';state.retry=0;state.disconnectedAt=null;resolve();};
      ws.onerror=()=>{if(!opened){clearTimeout(timeout);reject(Error('音频连接失败'));}};
      ws.onclose=event=>{
        clearTimeout(timeout);
        if(!opened)reject(Error('音频连接已关闭'));
        if(event.code===4001){finish(state,'已由桌面软件停止收音。');return;}
        if(opened&&!state.stopped)schedule(state);
      };
    });
  }catch(e){
    state.message=e.message;
    if(initial)throw e;
    schedule(state);
  }
}
function schedule(state){
  if(state.stopped)return;
  clearTimeout(state.timer);state.disconnectedAt??=Date.now();
  if(Date.now()-state.disconnectedAt>60000){finish(state,'连接中断超过一分钟，已停止收音并释放资源。打开软件后重新开始即可。');return;}
  state.message='等待桌面软件恢复连接…';
  state.timer=setTimeout(()=>connect(state),Math.min(10000,1000*2**Math.min(state.retry++,3)));
}
async function start(m){
  if(sources.has(m.tabId))throw Error('当前网页已经在收音。');
  const state={...m,stopped:false,firstConnect:true,message:'正在连接…',retry:0,skipped:0,bytes:0};sources.set(m.tabId,state);
  try{
    state.stream=await navigator.mediaDevices.getUserMedia({audio:{mandatory:{chromeMediaSource:'tab',chromeMediaSourceId:m.streamId}},video:false});
    if(state.stopped)throw Error('收音已取消');
    state.ctx=new AudioContext();await state.ctx.resume();
    await state.ctx.audioWorklet.addModule('pcm.js');
    state.source=state.ctx.createMediaStreamSource(state.stream);
    state.gain=state.ctx.createGain();state.source.connect(state.gain).connect(state.ctx.destination); // Preserve normal playback at native sample rate.
    state.filter=state.ctx.createBiquadFilter();state.filter.type='lowpass';state.filter.frequency.value=7200;state.filter.Q.value=.707;
    state.worklet=new AudioWorkletNode(state.ctx,'pcm');
    state.source.connect(state.filter).connect(state.worklet).connect(state.ctx.destination); // Worklet output is silence.
    state.worklet.port.onmessage=event=>{
      if(state.ws?.readyState===WebSocket.OPEN&&state.ws.bufferedAmount<128000){state.ws.send(event.data);state.bytes+=event.data.byteLength;}
      else state.skipped++;
    };
    state.stream.getAudioTracks()[0].onended=()=>finish(state,'网页音频已结束，收音资源已释放。');
    await connect(state,true);
    return{message:state.message,active:true};
  }catch(e){await finish(state,e.message);throw e;}
}
chrome.runtime.onMessage.addListener((m,s,reply)=>{
  if(m.target!=='offscreen')return;
  (async()=>{
    if(m.action==='summary')return {sources:Array.from(sources.values()).map(s=>({tabId:s.tabId,sourceKey:s.sourceKey,taskId:s.taskId,clientKey:s.clientKey,message:s.message}))};
    if(m.action==='configure'){for(const state of sources.values()){const task=m.tasks.find(t=>(state.sourceKey&&t.source_key===state.sourceKey)||t.client_key===state.clientKey);if(task&&state.gain)state.gain.gain.value=task.monitor_volume;}return {ok:true};}
    if(m.action==='status'){const state=sources.get(m.tabId);return{active:!!state,taskId:state?.taskId||null,message:state?.message||notices.get(m.tabId)||'这个网页尚未收音。'};}
    if(m.action==='stop'){const state=sources.get(m.tabId);if(state)await finish(state,'已停止收音，网页继续正常播放。');return{message:'已停止收音，网页继续正常播放。'};}
    if(m.action==='start')return start(m);
    throw Error('扩展面板和收音模块版本不一致，请在扩展管理页重新加载。');
  })().then(reply).catch(e=>reply({error:e.message}));return true;
});

setInterval(()=>chrome.runtime.sendMessage({target:'background',action:'sync'}).catch(()=>{}),1500);
