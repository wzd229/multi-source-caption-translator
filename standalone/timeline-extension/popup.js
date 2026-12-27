function fill(rows){
 const table=document.querySelector('#table-body'), list=()=>[...table.querySelectorAll('.table-row')];
 if(!table||typeof calculateAll!=='function'||typeof addRow!=='function')return '请打开时间轴编辑器';
 const fields=['.w-orig','.w-trans','.w-singer','.anime-orig','.anime-trans','.in-start','.in-end'];
 if(list().some(r=>r.dataset.ocrPending||fields.some(f=>r.querySelector(f)?.value.trim())))return '当前草稿有内容，未覆盖。请先保存并新建空白草稿。';
 for(let i=list().length;i<rows.length;i++)addRow();
 const targets=list().slice(0,rows.length).map(r=>fields.map(f=>r.querySelector(f)));
 if(targets.length!==rows.length||targets.flat().some(x=>!x))return '网页字段不兼容，未填写';
 targets.forEach((inputs,i)=>inputs.forEach((el,j)=>el.value=rows[i][j]));
 calculateAll();
 targets.at(-1)[6].dispatchEvent(new Event('input',{bubbles:true}));
 return '已填入 '+rows.length+' 行。请核对计算结果，再手动保存。';
}
function parseDraft(text){
 const data=JSON.parse(text);
 if(data.format!=='wzd.timeline.1'||!Array.isArray(data.rows)||!data.rows.length||data.rows.length>300)throw Error('请粘贴字幕助手复制的时间轴');
 return data.rows.map((r,i)=>{
 const valid=t=>typeof t==='string'&&/^\d\d:[0-5]\d:[0-5]\d$/.test(t);
 const names=[r.original,r.translated,r.singer,r.anime,r.animeCN];
 if(!names.every(s=>typeof s==='string'&&s.length<500)||!r.original.trim()||!valid(r.start)||!valid(r.end)||r.end<=r.start)throw Error('第 '+(i+1)+' 行无效');
 return [...names,r.start.replaceAll(':',''),r.end.replaceAll(':','')];
 });
}
if(typeof module!=='undefined')module.exports={fill,parseDraft};
else document.querySelector('button').onclick=async()=>{
 const note=document.querySelector('#note');
 try{
 const rows=parseDraft(document.querySelector('textarea').value);
 const [tab]=await chrome.tabs.query({active:true,currentWindow:true});
 const url=new URL(tab.url);
 if(!['wzdisora.me','www.wzdisora.me'].includes(url.hostname)||url.protocol!=='https:')throw Error('仅支持 wzdisora.me 的 HTTPS 时间轴页面');
 const [res]=await chrome.scripting.executeScript({target:{tabId:tab.id},world:'MAIN',func:fill,args:[rows]});
 note.textContent=res.result||'请检查页面版本及字段';
 }catch(e){note.textContent=e.message}
};
