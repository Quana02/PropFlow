// Real Chrome fixture for the actual timeline module and page CSS; no API double.
const fs=require('node:fs'),path=require('node:path'),http=require('node:http'),assert=require('node:assert/strict');
const {spawn}=require('node:child_process');const {once}=require('node:events');
const root=path.resolve(__dirname,'../..'),out=path.join(root,'artifacts/request-timeline-layout');fs.mkdirSync(out,{recursive:true});
const read=p=>fs.readFileSync(path.join(root,p),'utf8'),wait=ms=>new Promise(r=>setTimeout(r,ms));const label='after';
const css=read('src/PropFlow.Web/wwwroot/app.css')+read('src/PropFlow.Web.Client/Layout/Shared/AppShell.razor.css')+read('src/PropFlow.Web.Client/Features/ServiceRequests/Pages/ManagerServiceRequestDetail.razor.css');
const entry=i=>`<li class="is-complete" data-activity-id="${i}"><span class="timeline-node">✓</span><button class="timeline-entry"><header><strong>Cập nhật ${i}</strong><time>12:30</time></header><p>Thông tin xử lý yêu cầu và kết quả công việc số ${i}.</p><footer><small>05/12/2026</small><span>Xem chi tiết ›</span></footer></button></li>`;
const html=`<!doctype html><html><head><meta charset="utf-8"><style>*{box-sizing:border-box}body{margin:0}.manager-request-page{padding:20px}.request-overview{box-sizing:border-box;border:1px solid var(--app-line);border-radius:20px;padding:20px;background:var(--app-surface)}${css}</style></head><body class="app-shell"><div class="manager-request-page" data-request-id="one"><div class="request-workspace"><div class="request-main-column"><section class="request-overview" style="height:620px"><h2>Thông tin yêu cầu</h2><p>Nội dung yêu cầu cư dân và phương án xử lý</p><p>Chiều cao có thể thay đổi sau khi phân tích AI.</p></section><section class="glass-card" style="height:140px">Thông tin khác</section></div><aside class="request-side-column"><section class="glass-card timeline-card"><header class="card-header compact-header"><div><h2>Tiến độ xử lý</h2><p>Lịch sử được ghi trong database</p></div></header><ol class="timeline" tabindex="0">${Array.from({length:16},(_,i)=>entry(i)).join('')}</ol></section><section class="glass-card" style="height:140px">Nhân sự phụ trách</section></aside></div></div><script type="module">import {attach} from '/timeline.js';window.timelineHandle=attach(document.querySelector('.manager-request-page'));</script></body></html>`;
const binary=['C:/Program Files/Google/Chrome/Application/chrome.exe','C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe','/usr/bin/google-chrome'].find(fs.existsSync);assert.ok(binary,'Browser required');
const profile=fs.mkdtempSync(path.join(out,'profile-'));let browser,socket,serverPort,debugPort,sequence=0;const pending=new Map(),checks=[];
const server=http.createServer((req,res)=>{if(req.url==='/timeline.js'){res.setHeader('Content-Type','text/javascript');res.end(read('src/PropFlow.Web.Client/wwwroot/js/service-request-timeline.js'));}else{res.setHeader('Content-Type','text/html; charset=utf-8');res.end(html);}});
function send(method,params={},sessionId){return new Promise((resolve,reject)=>{const id=++sequence;const timer=setTimeout(()=>{pending.delete(id);reject(Error('CDP timeout'));},15000);pending.set(id,{resolve:x=>{clearTimeout(timer);resolve(x);},reject:e=>{clearTimeout(timer);reject(e);}});socket.send(JSON.stringify({id,method,params,...(sessionId?{sessionId}:{})}));});}
(async()=>{try{
 server.listen(0,'127.0.0.1');await once(server,'listening');serverPort=server.address().port;
 browser=spawn(binary,['--headless=new','--remote-debugging-port=0','--remote-debugging-address=127.0.0.1','--user-data-dir='+profile,'--no-first-run','--disable-background-networking','about:blank'],{windowsHide:true,stdio:'ignore'});
 console.log(JSON.stringify({browserPid:browser.pid,serverPort}));
 const active=path.join(profile,'DevToolsActivePort');for(let i=0;i<300&&!fs.existsSync(active);i++)await wait(50);
 const [port,endpoint]=fs.readFileSync(active,'utf8').trim().split(/\r?\n/);debugPort=Number(port);socket=new WebSocket('ws://127.0.0.1:'+port+endpoint);await once(socket,'open');
 socket.addEventListener('message',e=>{const m=JSON.parse(e.data),cb=pending.get(m.id);if(cb){pending.delete(m.id);m.error?cb.reject(Error(m.error.message)):cb.resolve(m.result);}});
 const target=await send('Target.createTarget',{url:'http://127.0.0.1:'+serverPort});const session=(await send('Target.attachToTarget',{targetId:target.targetId,flatten:true})).sessionId;
 const evaluate=async expression=>{const r=await send('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true},session);if(r.exceptionDetails)throw Error(r.exceptionDetails.text);return r.result.value;};
 for(let i=0;i<100&&!await evaluate('!!window.timelineHandle');i++)await wait(50);assert.ok(await evaluate('!!window.timelineHandle'),'Actual module attached');

 await wait(400);
 const errors=[];await send('Runtime.enable',{},session);socket.addEventListener('message',e=>{const m=JSON.parse(e.data);if(m.method==='Runtime.exceptionThrown')errors.push(m.params.exceptionDetails.text);});
 for(const width of [1440,1024,768,390,320])for(const theme of ['light','dark'])for(const height of [500,900]){
  await send('Emulation.setDeviceMetricsOverride',{width,height:900,deviceScaleFactor:1,mobile:false},session);
  await evaluate(`document.documentElement.dataset.theme=${JSON.stringify(theme)};document.querySelector('.request-overview').style.height='${height}px';document.querySelector('.timeline').innerHTML=${JSON.stringify(Array.from({length:16},(_,i)=>entry(i)).join(''))}`);await wait(200);
  const result=await evaluate(`(()=>{const a=document.querySelector('.request-overview').getBoundingClientRect(),b=document.querySelector('.timeline-card').getBoundingClientRect(),l=document.querySelector('.timeline');return {sameHeight:Math.abs(a.height-b.height)<=1,latestVisible:l.scrollHeight-l.clientHeight-l.scrollTop<=2,scrollable:l.scrollHeight>l.clientHeight,horizontalOverflow:document.documentElement.scrollWidth>innerWidth+1}})()`);
  await evaluate('document.querySelector(".timeline").scrollTop=0');await wait(30);
  result.oldHistoryReachable=await evaluate('document.querySelector(".timeline").scrollTop===0');
  await evaluate('document.querySelector(".request-overview p").textContent="Updated unrelated information"');await wait(50);
  result.unrelatedRenderPreserved=await evaluate('document.querySelector(".timeline").scrollTop===0');
  await evaluate(`document.querySelector('.timeline').insertAdjacentHTML('beforeend',${JSON.stringify(entry('realtime-new'))})`);await wait(200);
  result.newActivityForcedBottom=await evaluate('(()=>{const l=document.querySelector(".timeline");return l.scrollHeight-l.clientHeight-l.scrollTop<=2})()');
  await evaluate('document.querySelector(".request-overview").style.height="680px"');await wait(200);
  result.resizeMatched=await evaluate('Math.abs(document.querySelector(".request-overview").getBoundingClientRect().height-document.querySelector(".timeline-card").getBoundingClientRect().height)<=1');
  await evaluate('document.querySelector(".timeline").scrollIntoView({block:"center"})');
  const point=await evaluate('(()=>{const r=document.querySelector(".timeline").getBoundingClientRect();return {x:r.left+r.width/2,y:Math.max(1,r.top)+Math.min(r.height,innerHeight-Math.max(1,r.top))/2}})()');
  await send('Input.dispatchMouseEvent',{type:'mouseWheel',...point,deltaX:0,deltaY:-300},session);await wait(200);
  result.wheelUp=await evaluate('(()=>{const l=document.querySelector(".timeline");return l.scrollHeight-l.clientHeight-l.scrollTop>2})()');
  await evaluate(`document.querySelector('.timeline').insertAdjacentHTML('beforeend',${JSON.stringify(entry('realtime-second'))})`);await wait(200);
  result.secondActivityForcedBottom=await evaluate('(()=>{const l=document.querySelector(".timeline");return l.scrollHeight-l.clientHeight-l.scrollTop<=2})()');
  checks.push({width,theme,height,...result});
  if([1440,390].includes(width)&&height===500){await evaluate('window.scrollTo(0,0)');const shot=await send('Page.captureScreenshot',{format:'png',captureBeyondViewport:true},session);fs.writeFileSync(path.join(out,`${width}-${theme}.png`),Buffer.from(shot.data,'base64'));}
 }
 await evaluate('window.timelineHandle.dispose();document.querySelector(".timeline").scrollTop=0');
 await evaluate(`document.querySelector('.timeline').insertAdjacentHTML('beforeend',${JSON.stringify(entry('disposed'))})`);await wait(200);
 assert.equal(await evaluate('document.querySelector(".timeline").scrollTop'),0,'Disposed observer must stop scrolling');
 const failed=checks.filter(c=>Object.entries(c).some(([k,v])=>k==='horizontalOverflow'?v:typeof v==='boolean'&&!v));
 const report={passed:!failed.length&&!errors.length,cases:checks.length,errors,checks,disposedObserverVerified:true};fs.writeFileSync(path.join(out,'receipt.json'),JSON.stringify(report,null,2));console.log(JSON.stringify({passed:report.passed,cases:checks.length,failed:failed.slice(0,4),errors}));if(!report.passed)process.exitCode=1;
}catch(e){console.error(e);process.exitCode=1;}finally{
 if(socket?.readyState===WebSocket.OPEN){try{await send('Browser.close');}catch{}socket.close();}
 if(browser&&browser.exitCode===null){await Promise.race([once(browser,'exit'),wait(5000)]);if(browser.exitCode===null)browser.kill();}
 server.closeAllConnections();await new Promise(r=>server.close(r));
 if(browser?.exitCode!==null&&path.dirname(path.resolve(profile))===path.resolve(out))fs.rmSync(profile,{recursive:true,force:true,maxRetries:5,retryDelay:100});
 console.log(JSON.stringify({cleanupComplete:true,browserPid:browser?.pid,serverPort,debugPort}));
}})();
