// Measure the dashboard's actual global and isolated CSS with unequal content lengths.
const fs=require('node:fs'),path=require('node:path'),os=require('node:os'),http=require('node:http');
const {spawn,execFile}=require('node:child_process');const {once}=require('node:events');
const root=path.resolve(__dirname,'../..'),wait=ms=>new Promise(r=>setTimeout(r,ms));
const read=f=>fs.readFileSync(path.join(root,f),'utf8');
const scopedRoot=process.env.PROPFLOW_SCOPED_CSS_ROOT||'src/PropFlow.Web.Client/obj/Debug/net8.0/scopedcss';
const isolated=read(scopedRoot+'/Features/Communication/Components/ResidentAnnouncementCard.razor.rz.scp.css');
const scope=isolated.match(/\[(b-[a-z0-9]+)\]/)[1];
const notices='<article class="announcement-card glass-panel"><header><h2>Thông báo mới nhất</h2></header><div class="notice-list">'+Array.from({length:12},(_,i)=>'<a class="notice" href="#"><span><em>Thông báo cá nhân</em><time>04/12/2026</time></span><strong>Thông báo '+(i+1)+'</strong><p>Nội dung thông báo dành cho cư dân về dịch vụ và hợp đồng.</p></a>').join('')+'</div><footer><a href="#">Xem tất cả thông báo ›</a></footer></article>';
const scoped=notices.replace(/<([a-z][\w-]*)(?=[\s>])/g,'<$1 '+scope);
const requests='<article class="resident-dashboard-card glass-panel" data-purpose="request-status-card"><div><header class="card-heading"><h2>Tiến độ xử lý yêu cầu</h2><span class="badge badge-sky">Đã xong 6/15</span></header><div class="request-progress"><span></span></div><div class="resident-card-list">'+Array.from({length:12},(_,i)=>'<button class="request-list-item"><span class="request-list-copy"><strong>Yêu cầu hỗ trợ số '+(i+1)+'</strong><small>Mã phiếu: #YC-TEST-'+i+'</small></span><span class="request-list-meta"><em class="badge badge-sky">Đã hoàn tất</em><small>04/12/2026</small></span></button>').join('')+'</div></div><footer class="card-actions"><button class="resident-text-action">Xem tất cả yêu cầu ›</button><button class="resident-primary-action">+ Tạo yêu cầu mới</button></footer></article>';
const styles=read('src/PropFlow.Web/wwwroot/app.css')+'\n'+read('src/PropFlow.Web.Client/wwwroot/css/resident-portal.css')+'\n'+isolated;
const html='<!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><style>*{box-sizing:border-box}body{margin:0}'+styles+'</style></head><body id="app-body"><main class="resident-portal"><div class="resident-page-frame"><div class="resident-card-grid"><article class="resident-dashboard-card glass-panel" data-purpose="services-catalog-card">Dịch vụ cư dân</article>'+requests+scoped+'</div></div></main></body></html>';
const browserPath=[process.env.RESIDENT_TEST_BROWSER,'C:/Program Files/Google/Chrome/Application/chrome.exe','C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe','/usr/bin/google-chrome'].find(file=>file&&fs.existsSync(file));
if(!browserPath)throw Error('No browser available.');
const profileRoot=path.join(root,'artifacts','browser-profiles');fs.mkdirSync(profileRoot,{recursive:true});
const profile=fs.mkdtempSync(path.join(profileRoot,'propflow-dashboard-layout-'));
const server=http.createServer((req,res)=>{res.setHeader("Content-Type","text/html; charset=utf-8");res.end(html);});
let browser,socket,port,debugPort,sequence=0;const pending=new Map();
function send(method,params={},sessionId){return new Promise((resolve,reject)=>{const id=++sequence;const timer=setTimeout(()=>{pending.delete(id);reject(Error('Browser timeout'));},15000);pending.set(id,{resolve:value=>{clearTimeout(timer);resolve(value);},reject:error=>{clearTimeout(timer);reject(error);}});socket.send(JSON.stringify({id,method,params,...(sessionId?{sessionId}:{})}));});}
(async()=>{try{
 server.listen(0,'127.0.0.1');await once(server,'listening');port=server.address().port;
 browser=spawn(browserPath,['--headless=new','--remote-debugging-port=0','--remote-debugging-address=127.0.0.1','--user-data-dir='+profile,'--no-first-run','--no-default-browser-check','--disable-background-networking','--disable-sync','about:blank'],{windowsHide:true,stdio:'ignore'});
 console.log(JSON.stringify({browserPid:browser.pid,serverPort:port}));
 const active=path.join(profile,'DevToolsActivePort');for(let i=0;i<300&&!fs.existsSync(active);i++)await wait(50);
 const [portText,endpoint]=fs.readFileSync(active,'utf8').trim().split(/\r?\n/);debugPort=Number(portText);socket=new WebSocket('ws://127.0.0.1:'+debugPort+endpoint);await once(socket,'open');
 socket.addEventListener('message',event=>{const message=JSON.parse(event.data),callback=pending.get(message.id);if(callback){pending.delete(message.id);message.error?callback.reject(Error(message.error.message)):callback.resolve(message.result);}});
 const target=await send('Target.createTarget',{url:'http://127.0.0.1:'+port});const session=(await send('Target.attachToTarget',{targetId:target.targetId,flatten:true})).sessionId;
 const evaluate=async expression=>{const result=await send('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true},session);if(result.exceptionDetails)throw Error(result.exceptionDetails.exception?.description??result.exceptionDetails.text);return result.result.value;};
 for(let i=0;i<100&&!await evaluate('!!document.querySelector(".resident-card-grid")');i++)await wait(50);
 const checks=[];
 for(const width of [1440,1024,820,760,390,320])for(const mode of ['light','dark'])for(const content of ['standard','few','long-requests','long-notices']){
  await send('Emulation.setDeviceMetricsOverride',{width,height:1000,deviceScaleFactor:1,mobile:false},session);
  await evaluate('document.documentElement.className='+JSON.stringify(mode)+';document.documentElement.dataset.theme='+JSON.stringify(mode));
  const result=await evaluate('('+function(content){
   document.querySelectorAll('.request-list-item,.notice').forEach((el,i)=>el.style.display=content==='few'&&i%12>0?'none':'');
   document.querySelectorAll('.request-list-copy strong').forEach((el,i)=>el.textContent=content==='long-requests'?'Yêu cầu kiểm tra và sửa chữa các thiết bị, đường ống nước trong căn hộ. '.repeat(5):'Yêu cầu hỗ trợ số '+(i+1));
   document.querySelectorAll('.notice p').forEach(el=>el.textContent=content==='long-notices'?'Thông báo dịch vụ, đơn giá và hợp đồng. '.repeat(12):'Nội dung thông báo dành cho cư dân về dịch vụ và hợp đồng.');
   const a=document.querySelector('[data-purpose="request-status-card"]').getBoundingClientRect(),b=document.querySelector('.announcement-card').getBoundingClientRect();
   const af=document.querySelector('.card-actions').getBoundingClientRect(),bf=document.querySelector('.announcement-card footer').getBoundingClientRect();
   const desktop=innerWidth>760;
   const list=document.querySelector('.resident-card-list'),notices=document.querySelector('.notice-list');
   const visibleRequests=[...list.children].filter(el=>{const r=el.getBoundingClientRect(),l=list.getBoundingClientRect();return r.height&&r.top>=l.top&&r.bottom<=l.bottom+1}).length;
   const usableLists=list.clientHeight>50&&notices.clientHeight>50;
   list.scrollTop=list.scrollHeight;notices.scrollTop=notices.scrollHeight;
   const last=list.lastElementChild,reachLast=content==='few'||last.getBoundingClientRect().bottom<=list.getBoundingClientRect().bottom+1;
   list.scrollTop=0;notices.scrollTop=0;
   return {a:{width:a.width,height:a.height},b:{width:b.width,height:b.height},sameWidth:Math.abs(a.width-b.width)<1,sameHeight:!desktop||Math.abs(a.height-b.height)<1,alignedFooters:!desktop||Math.abs(af.bottom-bf.bottom)<1,stacked:desktop||b.top>=a.bottom,overflow:document.documentElement.scrollWidth>innerWidth+1,usableLists,reachLast,visibleRequests,fillsAvailableSpace:!desktop||content!=='standard'||visibleRequests>3};
  }.toString()+')('+JSON.stringify(content)+')');
  checks.push({width,mode,content,...result});
  if([1440,390].includes(width)&&content==='standard'){
   for(const selector of ['.resident-card-list','.notice-list']){
    const before=await evaluate(`(()=>{const el=document.querySelector(${JSON.stringify(selector)});el.scrollIntoView({block:'center'});el.scrollTop=0;const r=el.getBoundingClientRect();return {x:r.left+r.width/2,y:Math.max(1,r.top)+Math.min(r.height,innerHeight-Math.max(1,r.top))/2,footer:el.closest('article').querySelector('footer').getBoundingClientRect().top}})()`);
    await send('Input.dispatchMouseEvent',{type:'mouseMoved',x:before.x,y:before.y},session);
    await send('Input.dispatchMouseEvent',{type:'mouseWheel',x:before.x,y:before.y,deltaX:0,deltaY:240},session);
    await wait(200);
    const down=await evaluate(`(()=>{const el=document.querySelector(${JSON.stringify(selector)});return {top:el.scrollTop,footer:el.closest('article').querySelector('footer').getBoundingClientRect().top}})()`);
    await send('Input.dispatchMouseEvent',{type:'mouseWheel',x:before.x,y:before.y,deltaX:0,deltaY:-160},session);
    await wait(200);
    const up=await evaluate(`document.querySelector(${JSON.stringify(selector)}).scrollTop`);
    if(!(down.top>0&&up<down.top&&Math.abs(down.footer-before.footer)<1))throw Error(`Mouse wheel failed: ${width}/${mode}/${selector}: ${JSON.stringify({before,down,up})}`);
    await evaluate(`document.querySelector(${JSON.stringify(selector)}).scrollTop=0`);
   }
   await evaluate('window.scrollTo(0,0)');
  }
  if([1440,390].includes(width)&&content==='standard'){
   const shot=await send('Page.captureScreenshot',{format:'png',captureBeyondViewport:true},session);
   fs.writeFileSync(path.join(root,'artifacts',`dashboard-filled-${width}-${mode}.png`),Buffer.from(shot.data,'base64'));
  }
 }
 const passed=checks.every(c=>c.sameWidth&&c.sameHeight&&c.alignedFooters&&c.stacked&&!c.overflow&&c.usableLists&&c.reachLast&&c.fillsAvailableSpace);
 console.log(JSON.stringify({passed,checks}));if(!passed)process.exitCode=1;
}catch(error){console.error(error.message);process.exitCode=1;}finally{
 if(socket?.readyState===WebSocket.OPEN){try{await send('Browser.close');}catch{}socket.close();}
 if(browser&&browser.exitCode===null){await Promise.race([once(browser,'exit'),wait(5000)]);if(browser.exitCode===null){if(process.platform==='win32')await new Promise(resolve=>execFile('taskkill',['/PID',String(browser.pid),'/T','/F'],{windowsHide:true},resolve));else browser.kill('SIGKILL');}}
 server.closeAllConnections();await new Promise(resolve=>server.close(resolve));for(const callback of pending.values())callback.reject(Error('Browser closed'));pending.clear();
 const resolved=path.resolve(profile);if(resolved.startsWith(path.resolve(profileRoot)+path.sep)&&path.basename(resolved).startsWith('propflow-dashboard-layout-'))fs.rmSync(resolved,{recursive:true,force:true,maxRetries:5,retryDelay:100});
 console.log(JSON.stringify({cleanupComplete:true,browserPid:browser?.pid,serverPort:port,debugPort}));
}})();
