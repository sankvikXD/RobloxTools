const buttons=[...document.querySelectorAll('[data-tab]')];
function select(name,focus=false){
 for(const b of buttons){const active=b.dataset.tab===name;b.setAttribute('aria-selected',String(active));b.tabIndex=active?0:-1;document.getElementById('panel-'+b.dataset.tab).hidden=!active;if(active&&focus)b.focus();}
}
buttons.forEach((b,index)=>{b.addEventListener('click',()=>select(b.dataset.tab));b.addEventListener('keydown',e=>{let next;if(e.key==='ArrowRight')next=(index+1)%buttons.length;if(e.key==='ArrowLeft')next=(index+buttons.length-1)%buttons.length;if(e.key==='Home')next=0;if(e.key==='End')next=buttons.length-1;if(next!==undefined){e.preventDefault();select(buttons[next].dataset.tab,true);}})});
select('resources');
document.querySelectorAll('[data-show]').forEach(b=>b.addEventListener('click',()=>{select(b.dataset.show,true);document.querySelector('.showcase').scrollIntoView({block:'center',behavior:matchMedia('(prefers-reduced-motion: reduce)').matches?'auto':'smooth'});}));
const trans=[...document.querySelectorAll('[data-ru]')];trans.forEach(el=>el.dataset.en=el.innerHTML);
let current='en';const lng=document.getElementById('lang');
function applyLanguage(l){current=l;document.documentElement.lang=l;document.title=l==='ru'?'RobloxTools — Сделайте вашу игру легче':'RobloxTools — Make your game lighter';trans.forEach(el=>{if(l==='ru')el.textContent=el.dataset.ru;else el.innerHTML=el.dataset.en;});lng.textContent=l==='en'?'RU':'EN';lng.setAttribute('aria-label',l==='en'?'Переключить на русский':'Switch to English');try{localStorage.setItem('robloxtools-language',l)}catch{}}
let saved;try{saved=localStorage.getItem('robloxtools-language')}catch{};applyLanguage(saved==='ru'?'ru':'en');lng.addEventListener('click',()=>applyLanguage(current==='en'?'ru':'en'));

// Resolve the current published stable release; the links remain useful even
// when GitHub is rate-limited, unreachable, or an asset naming convention changes.
const latestReleasePage='https://github.com/sankvikXD/RobloxTools/releases/latest';
const latestReleaseApi='https://api.github.com/repos/sankvikXD/RobloxTools/releases/latest';
function chooseReleaseAsset(release,type){
 if(!release || release.draft || release.prerelease || !Array.isArray(release.assets))return null;
 const matcher=type==='checksums'?/^SHA256SUMS\.txt$/i:new RegExp('^RobloxTools-[0-9][0-9A-Za-z.+_-]*-win-x64\\.'+type+'$','i');
 const candidates=release.assets.filter(a=>typeof a.name==='string'&&matcher.test(a.name)&&a.state==='uploaded');
 if(candidates.length!==1)return null;
 const a=candidates[0];
 try{
   const url=new URL(a.browser_download_url);
   const prefix='/sankvikXD/RobloxTools/releases/download/';
   if(url.protocol!=='https:'||url.hostname!=='github.com'||url.port||url.username||url.password||url.search||url.hash||!url.pathname.startsWith(prefix))return null;
   const path=url.pathname.slice(prefix.length).split('/');
   if(path.length!==2||decodeURIComponent(path[0])!==release.tag_name||decodeURIComponent(path[1])!==a.name)return null;
   return url.href;
 }catch{return null;}
}
async function resolveDownloads(){
 const anchors=[...document.querySelectorAll('[data-release-asset]')];
 try{
  const response=await fetch(latestReleaseApi,{credentials:'omit',signal:AbortSignal.timeout(6000),headers:{Accept:'application/vnd.github+json'}});
  if(!response.ok)return;
  const release=await response.json();
  anchors.forEach(a=>{const url=chooseReleaseAsset(release,a.dataset.releaseAsset);if(url)a.href=url;});
 }catch{/* Keep the official release page links as a fallback. */}
}
resolveDownloads();
