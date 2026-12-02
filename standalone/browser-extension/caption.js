if(!globalThis.wzdCaptionListener){
  globalThis.wzdCaptionListener=true;
  const host=document.createElement('div');host.id='wzd-bilingual-caption';host.style.cssText='position:fixed;left:8%;right:8%;bottom:7%;z-index:2147483647;pointer-events:none;display:none;text-align:center';
  const shadow=host.attachShadow({mode:'closed'});const box=document.createElement('div');box.style.cssText='display:inline-block;max-width:100%;padding:10px 18px;background:rgba(0,0,0,.35);border-radius:6px;font:22px/1.5 "Microsoft YaHei",sans-serif;color:white;text-shadow:1px 1px 2px black,-1px -1px 2px black';
  const original=document.createElement('div'),translated=document.createElement('div');original.style.cssText='font-size:16px;color:#dce6ee';translated.style.whiteSpace='pre-line';box.append(original,translated);shadow.append(box);document.documentElement.append(host);document.addEventListener('fullscreenchange',()=>{const target=document.fullscreenElement;if(target&&target.tagName!=='VIDEO')target.append(host);else document.documentElement.append(host);});
  chrome.runtime.onMessage.addListener(m=>{if(m.type!=='wzd-caption')return;host.style.display=m.enabled&&(m.text||m.translation)?'block':'none';original.textContent=(m.text||'');translated.textContent=(m.translation||'');});
}
