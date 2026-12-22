const {chromium}=require('playwright'),fs=require('fs');(async()=>{const b=await chromium.launch();const p=await b.newPage({viewport:{width:512,height:512}});
for(const n of ['openai','deepseek','anthropic','mistral','gemini']){const s=fs.readFileSync(__dirname+'/../../../web/public/logos/'+n+'.svg','utf8');
await p.setContent('<style>body{margin:0;background:transparent}svg{width:440px;height:440px;margin:36px;display:block}</style>'+s);
await p.evaluate(()=>{for(const e of document.querySelectorAll('svg *')){if(getComputedStyle(e).fill!=='none')e.style.fill='#fff'} document.querySelector('svg').style.color='#fff'});
await p.screenshot({path:n+'.png',omitBackground:true})}await b.close()})()
