import {readFileSync, writeFileSync, copyFileSync, mkdirSync} from 'node:fs';
import {fileURLToPath} from 'node:url';
import assert from 'node:assert/strict';
process.chdir(fileURLToPath(new URL('..', import.meta.url)));
const release = process.argv[2] && JSON.parse(readFileSync(process.argv[2],'utf8'));
const version = release ? release.tagName.slice(1) : readFileSync('src/Version.cs','utf8').match(/AssemblyFileVersion\("(\d+\.\d+\.\d+)\.0"\)/)[1];
assert(/^\d+\.\d+\.\d+$/.test(version));
const home = 'https://screenpick.krusofiya.fun/';
const repo = 'https://github.com/Akulaepta13/Krusofiya-ScreenPick';
const files = repo+'/releases/download/v'+version+'/';
const pkg = files+'Krusofiya-ScreenPick-'+version+'-x64-';
const out = 'out/site/';
mkdirSync(out+'en',{recursive:true});
mkdirSync(out+'media',{recursive:true});
const lessons = [
  ['edge','Панель','Overlay','Win + Shift + S','Вызови панель поверх игры, видео или переписки. Начни выделять сразу, пока бежит свет.','Bring up the toolbar over a game, video or chat. Start selecting while the light travels around the screen.'],
  ['capture','Снимок','Capture','ЛКМ','Протяни рамку левой кнопкой. Снимок уже в буфере. Нажми Ctrl + V, чтобы вставить его в чат.','Drag with the left mouse button to copy the region. Press Ctrl + V to paste it into a chat.'],
  ['edit','Редактор','Edit','Shift + ЛКМ','Зажми Shift и выдели область левой кнопкой. Нарисуй стрелку или скрой имя кистью размытия.','Hold Shift and drag with the left mouse button. Draw an arrow or brush over a name to blur it.'],
  ['copy','Текст','Text','Win + Shift + T','Выдели субтитры или надпись на фото. Распознавание текста работает на компьютере.','Select subtitles or words in a photo. Windows recognizes the text locally.'],
  ['lens','Google Lens','Google Lens','ПКМ','Начни выделение правой кнопкой рядом с предметом. Отпусти её, чтобы отправить фрагмент в Google Lens.','Right-drag from an empty spot around an object. Release to send the crop to Google Lens.'],
  ['search','Поиск','Search','Enter','Открой панель и сразу печатай. Enter отправит запрос в Google. Esc вернёт к выделению.','Open the toolbar and type. Press Enter to search Google and Esc to return to the selection.'],
  ['translate','Перевод','Translate','Перевести экран','Выбери перевод на панели. ScreenPick отправит распознанный текст в Google и покажет перевод поверх кадра.','Choose screen translation on the toolbar. ScreenPick sends the recognized text to Google and overlays the translation on the frame.'],
  ['record','Видео','Record','Win + Shift + R','Выбери область или весь экран, при желании включи звук компьютера или микрофон. Нажми квадрат, чтобы сохранить MP4.','Select a region or the full screen, with optional system audio or microphone. Press the stop square to save the MP4.']
];
for(const file of ['practice.jpg','cover.jpg','ScreenPick.mp4',...lessons.map(([id])=>id+'.webp')])
  copyFileSync('docs/media/'+file,out+'media/'+file);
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
 const title=tr('Krusofiya ScreenPick — скриншоты, текст и Google Lens для Windows','Krusofiya ScreenPick — Windows screenshots, OCR and Google Lens');
 const description=tr('Скачать ScreenPick для Windows 10 и 11. Сделай скриншот, скопируй текст из видео, найди предмет через Google Lens или запиши экран. Бесплатно, с открытым кодом.','Download ScreenPick for Windows 10 and 11. Take screenshots, copy text from videos, search with Google Lens and record your screen. Free and open source.');
 const tabs=lessons.map(([id,ru,eng,key,txt,english],i)=>{
  const shortcut=en ? ({capture:'Left drag',edit:'Shift + drag',lens:'Right drag',translate:'Translate screen'})[id]||key : key;
  return `<button type="button" data-demo="${id}" aria-pressed="${i===0}" aria-controls="stage"><span>${tr(ru,eng)}</span><span class="shortcut">${shortcut}</span><span class="explain">${tr(txt,english)}</span></button>`;
 }).join('\n');
 const schema=JSON.stringify({'@context':'https://schema.org','@type':'SoftwareApplication',name:'Krusofiya ScreenPick',alternateName:'ScreenPick',url,description,operatingSystem:'Windows 10, Windows 11 (x64)',applicationCategory:'UtilitiesApplication',softwareVersion:version,downloadUrl:pkg+'Setup.exe',image:home+'media/cover.jpg',offers:{'@type':'Offer',price:'0',priceCurrency:'USD'}});
 const fields={title,description,lang,url,home,repo,version,setup:pkg+'Setup.exe',zip:pkg+'Portable.zip',sums:files+'SHA256SUMS.txt',tabs,schema,win,play,arrow,close};
 if(release) for(const link of [fields.setup,fields.zip,fields.sums])
   assert(release.assets.some(asset=>asset.name===link.slice(files.length) && asset.size>0),'Missing release file '+link);
 const html=template.replace(/\{\{([^{}]+)\}\}/g,(_,id)=>{
   if(id.includes('|'))return tr(...id.split('|'));
   assert(Object.hasOwn(fields,id),id);return fields[id];
 }).replace(/<(h2|summary) id="([a-z-]+)">([^<]+)<\/\1>/g,(_,tag,id,text)=>{
   const title=tr('Ссылка на раздел','Link to section')+' «'+text+'»';
   return `<${tag} id="${id}"><span>${text}<a class="anchor" href="#${id}" title="${title}" aria-label="${title}">#</a></span></${tag}>`;
 });
 for(const id of ['in-action','getting-started','setup','offline','self-capture','requirements','updates']){
   assert(html.split('id="'+id+'"').length===2 && html.includes('class="anchor" href="#'+id+'"'));
 }
 assert(html.includes(fields.setup)&&html.includes(fields.zip)&&!html.includes('{{'));
 writeFileSync(out+(en?'en/':'')+'index.html',html);
}
writeFileSync(out+'robots.txt','User-agent: *\nAllow: /\nSitemap: '+home+'sitemap.xml\n');
writeFileSync(out+'sitemap.xml','<?xml version="1.0" encoding="UTF-8"?>\n<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9"><url><loc>'+home+'</loc></url><url><loc>'+home+'en/</loc></url></urlset>');
console.log('Built Russian and English pages for',version);
