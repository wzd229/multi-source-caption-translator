// Keep page identifiers; discard only known tracking/seek decorations.
function canonicalPageUrl(raw){
  const url=new URL(raw);if(!/^https?:$/.test(url.protocol))throw Error('请选择普通视频或直播网页');
  for(const key of [...url.searchParams.keys()]){
    if(/^utm_/i.test(key)||['fbclid','gclid','spm','spm_id_from','share_source'].includes(key))url.searchParams.delete(key);
    if(/(^|\.)youtube\.com$|(^|\.)youtu\.be$/.test(url.hostname)&&['t','start','si','feature'].includes(key))url.searchParams.delete(key);
  }
  url.searchParams.sort();if(/^#(?:t=|\d+(?:s)?$)/.test(url.hash))url.hash='';
  return url.href;
}
async function pageSourceKey(raw){
  const hash=await crypto.subtle.digest('SHA-256',new TextEncoder().encode(canonicalPageUrl(raw)));
  return 'web:'+Array.from(new Uint8Array(hash),x=>x.toString(16).padStart(2,'0')).join('');
}
