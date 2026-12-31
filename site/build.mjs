import {readFileSync, writeFileSync, copyFileSync, mkdirSync} from 'node:fs';
import {fileURLToPath} from 'node:url';
import assert from 'node:assert/strict';
process.chdir(fileURLToPath(new URL('..', import.meta.url)));
const preview = process.argv[2] === '--preview';
const releaseFile = process.argv[preview ? 3 : 2];
const release = releaseFile && JSON.parse(readFileSync(releaseFile,'utf8'));
const version = release ? release.tagName.slice(1) : readFileSync('src/Version.cs','utf8').match(/AssemblyFileVersion\("(\d+\.\d+\.\d+)\.0"\)/)[1];
assert(/^\d+\.\d+\.\d+$/.test(version));
const home = 'https://screenpick.krusofiya.fun/';
const repo = 'https://github.com/Akulaepta13/Krusofiya-ScreenPick';
const files = repo+'/releases/latest/download/';
const pkg = files+'Krusofiya-ScreenPick-x64-';
const out = preview ? 'out/site-lang-test/' : 'out/site/';
mkdirSync(out+'en',{recursive:true});
mkdirSync(out+'media',{recursive:true});
const lessons = [
  ['edge','Панель','Toolbar','Win + Shift + S','Открой панель поверх любого окна. Выделять область можно сразу, пока по краям экрана бежит волна.','Open the toolbar over any window. You can start selecting an area while the wave travels around the screen.'],
  ['capture','Снимок','Capture','ЛКМ','Выдели область левой кнопкой мыши. Снимок уже в буфере обмена. Чтобы отредактировать его, нажми на миниатюру.','Drag to select an area. The screenshot goes straight to your clipboard. Click the thumbnail to edit it.'],
  ['edit','Редактор','Edit','Shift + ЛКМ','Удерживай Shift при выделении, чтобы сразу открыть редактор. Нарисуй стрелку и добавь подпись инструментом «Текст».','Hold Shift as you drag to open the editor right away. Draw an arrow and use the Text tool to add a caption.'],
  ['copy','Текст','Text','ПКМ по тексту','Зажми правую кнопку на букве N, выдели «Northern lights» и нажми «Копировать». Если начать с фона, фрагмент может уйти в Google Lens. Для работы только с текстом нажми Win + Shift + T.','Hold the right mouse button on the N in “Northern lights”, drag across both words and choose Copy. Starting on the background can send the image to Google Lens. For text only, press Win + Shift + T.'],
  ['lens','Google Lens','Google Lens','ПКМ','Щёлкни правой кнопкой по горе. ScreenPick отправит фрагмент в Google Lens. Чтобы проверить границы перед отправкой, удерживай Ctrl при щелчке.','Right-click the mountain to send a crop to Google Lens. Hold Ctrl as you right-click to preview the area before sending it.'],
  ['search','Поиск','Search','Enter','Открой панель, набери «северное сияние» и нажми Enter. Google получит только текст запроса.','Open the toolbar, type “Northern lights” and press Enter. Only your search terms go to Google.'],
  ['translate','Перевод','Translate','Перевести экран','Нажми «Перевести экран». ScreenPick распознает несколько языков на одном экране и покажет перевод поверх текста. Онлайн-перевод отправляет распознанный текст в Google.','Click Translate screen to read text in several languages on the same screen. The translation appears over the original. Online translation sends the recognized text to Google.'],
  ['record','Видео','Record','Win + Shift + R','Выдели область и начни запись. Звук по умолчанию выключен. Нажми «Стоп» и перетащи миниатюру в чат или щёлкни по ней, чтобы посмотреть видео.','Select an area and start recording. Audio is off by default. Click Stop, then drag the thumbnail into a chat to attach the MP4 or click it to play the video.']
];
copyFileSync('docs/media/practice.jpg',out+'media/practice.jpg');
for(const file of ['Dove.png','Dove.ico'])copyFileSync('src/'+file,out+'media/'+file);
for(const file of ['style.css','demo.js'])copyFileSync('site/'+file,out+file);
const svg=(d,fill='none')=>`<svg viewBox="0 0 24 24" aria-hidden="true" fill="${fill}" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round">${d}</svg>`;
const win=svg('<path stroke="none" d="M2 2h9v9H2zm11 0h9v9h-9zM2 13h9v9H2zm11 0h9v9h-9z"/>','currentColor');
const play=svg('<circle cx="12" cy="12" r="10"/><path d="M10 8.5v7l5.5-3.5z" fill="currentColor" stroke-width="1"/>');
const arrow=svg('<path d="M6 18 18 6M6 6h12v12"/>');
const close=svg('<path d="M6 6l12 12M18 6 6 18"/>');
const template=readFileSync('site/page.html','utf8');
for(const en of [false,true]){
 const tr=(ru,eng)=>en?eng:ru;
 const url=home+(en?'en/':'');
 const lang=tr('ru','en');
 const media='media/'+lang+'/';
 mkdirSync(out+media,{recursive:true});
 for(const file of ['ScreenPick.mp4',...lessons.flatMap(([id])=>[id+'.jpg',id+'.mp4'])])
   copyFileSync('site/'+media+file,out+media+file);
 const title=tr('Krusofiya ScreenPick — скриншоты, текст и Google Lens для Windows','Krusofiya ScreenPick — Windows screenshots, OCR and Google Lens');
 const description=tr('Скачать ScreenPick для Windows 10 и 11. Сделай скриншот, скопируй текст из видео, найди предмет через Google Lens или запиши экран. Бесплатно, с открытым кодом.','Download ScreenPick for Windows 10 and 11. Take screenshots, copy text from videos, search with Google Lens and record your screen. Free and open source.');
 const tabs=lessons.map(([id,ru,eng,key,txt,english],i)=>{
  const shortcut=en ? ({capture:'Drag',edit:'Shift + drag',copy:'Right-click + drag',lens:'Right-click',translate:'Translate screen'})[id]||key : key;
  return `<button type="button" data-demo="${id}" aria-pressed="${i===0}" aria-controls="stage"><span>${tr(ru,eng)}</span><span class="shortcut">${shortcut}</span><span class="explain">${tr(txt,english)}</span></button>`;
 }).join('\n');
 const schema=JSON.stringify({'@context':'https://schema.org','@type':'SoftwareApplication',name:'Krusofiya ScreenPick',alternateName:'ScreenPick',url,description,operatingSystem:'Windows 10, Windows 11 (x64)',applicationCategory:'UtilitiesApplication',softwareVersion:version,downloadUrl:pkg+'Setup.exe',image:home+media+'edge.jpg',offers:{'@type':'Offer',price:'0',priceCurrency:'USD'}});
 const path=tr('./','../');
 const links=lessons.map(([id,ru,eng])=>`<a href="${path+media+id}.mp4">${tr(ru,eng)}</a>`).join(' · ');
 const fields={title,description,lang,url,home,path,media,links,repo,version,setup:pkg+'Setup.exe',zip:pkg+'Portable.zip',sums:files+'SHA256SUMS.txt',tabs,schema,win,play,arrow,close};
 if(release) for(const link of [fields.setup,fields.zip,fields.sums]){
   const name=link.slice(files.length);
   const asset=release.assets.find(a=>a.name===name);
   assert(asset?.size>0,'Missing release file '+link);
   if(link!==fields.sums){
     const pinned=name.replace('-x64-',`-${version}-x64-`);
     assert(release.assets.some(a=>a.name===pinned && a.size===asset.size),'Missing or mismatched '+pinned);
   }
 }
 const html=template.replace(/\{\{([^{}]+)\}\}/g,(_,id)=>{
   if(id.includes('|'))return tr(...id.split('|'));
   assert(Object.hasOwn(fields,id),id);return fields[id];
 }).replace(/<(h2|summary) id="([a-z-]+)">([^<]+)<\/\1>/g,(_,tag,id,text)=>{
   const title=tr('Ссылка на раздел «'+text+'»','Link to “'+text+'”');
   return `<${tag} id="${id}"><span>${text}<a class="anchor" href="#${id}" title="${title}" aria-label="${title}">#</a></span></${tag}>`;
 });
 for(const id of ['in-action','getting-started','setup','offline','translation','self-capture','requirements','updates']){
   assert(html.split('id="'+id+'"').length===2 && html.includes('class="anchor" href="#'+id+'"'));
 }
 assert(html.includes(fields.setup)&&html.includes(fields.zip)&&!html.includes('{{'));
 if(en) assert(!/[а-яё]/i.test(html.replace(/<[^>]*>/g,'')),'Untranslated Russian text on English page');
 writeFileSync(out+(en?'en/':'')+'index.html',html);
}
writeFileSync(out+'robots.txt','User-agent: *\nAllow: /\nSitemap: '+home+'sitemap.xml\n');
writeFileSync(out+'sitemap.xml','<?xml version="1.0" encoding="UTF-8"?>\n<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9"><url><loc>'+home+'</loc></url><url><loc>'+home+'en/</loc></url></urlset>');
console.log('Built Russian and English pages for',version);
