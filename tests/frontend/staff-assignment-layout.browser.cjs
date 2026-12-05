// Real-browser layout fixture using the page's actual CSS; no API/business E2E.
const fs=require('node:fs'),path=require('node:path'),http=require('node:http'),assert=require('node:assert/strict');
const {spawn}=require('node:child_process');const {once}=require('node:events');
const root=path.resolve(__dirname,'../..'),out=path.join(root,'artifacts/staff-assignment-layout');fs.mkdirSync(out,{recursive:true});
const read=p=>fs.readFileSync(path.join(root,p),'utf8'),wait=ms=>new Promise(r=>setTimeout(r,ms));
const label=process.env.PROPFLOW_LAYOUT_LABEL||'after';
const css=read('src/PropFlow.Web/wwwroot/app.css')+read('src/PropFlow.Web.Client/Layout/Shared/AppShell.razor.css')+read('src/PropFlow.Web.Client/Features/ServiceRequests/Pages/ManagerServiceRequestDetail.razor.css');
const markup=read('src/PropFlow.Web.Client/Features/ServiceRequests/Pages/ManagerServiceRequestDetail.razor');
const wrapped=markup.includes('class="assignment-body"');
const rows=Array.from({length:40},(_,i)=>`<button type="button"><span class="staff-initial">NV</span><span><strong>Nhân viên thử nghiệm ${i+1}</strong><small>staff${i+1}</small></span><span class="availability">Sẵn sàng</span></button>`).join('');
const body=`<div class="dialog-search"><span>⌕</span><input aria-label="Tìm nhân sự" placeholder="Tìm theo tên hoặc username…"></div><div class="staff-options">${rows}</div><p class="assignment-hint">Công việc tại khu vực chung không thu phí cư dân.</p><label class="note-field"><span>Ghi chú phân công (không bắt buộc)</span><textarea rows="3" placeholder="Thông tin cần lưu ý cho Staff…"></textarea></label><p class="ui-notice" role="alert" hidden>Vui lòng chọn nhân viên.</p>`;
const html=`<!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><style>*{box-sizing:border-box}body{margin:0}${css}</style></head><body class="app-shell"><div class="dialog-backdrop"><section class="manager-dialog${wrapped?' assign-dialog':''}" role="dialog"><header><div><span class="dialog-icon">♙</span><div><h2>Phân công nhân sự</h2><p>Chọn Staff phụ trách phiếu #YC-TEST-01234567890123456789</p></div></div><button aria-label="Đóng">×</button></header>${wrapped?'<div class="assignment-body">'+body+'</div>':body}<footer><button class="dialog-cancel">Hủy</button><button class="dialog-confirm">Xác nhận phân công</button></footer></section></div></body></html>`;
const binary=['C:/Program Files/Google/Chrome/Application/chrome.exe','C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe','/usr/bin/google-chrome'].find(fs.existsSync);assert.ok(binary,'Browser required');
const profile=fs.mkdtempSync(path.join(out,'profile-'));let browser,socket,serverPort,debugPort,sequence=0;const pending=new Map(),checks=[];
const server=http.createServer((req,res)=>{res.setHeader('Content-Type','text/html; charset=utf-8');res.end(html);});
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
 for(let i=0;i<100&&!await evaluate('!!document.querySelector(".manager-dialog")');i++)await wait(50);
 for(const [width,height] of [[1440,900],[1366,650],[768,700],[390,700],[320,480],[960,480],[640,320]])for(const theme of ['light','dark'])for(const count of [1,9,40]){
  await send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:false},session);
  await evaluate(`document.documentElement.dataset.theme=${JSON.stringify(theme)};document.documentElement.classList.toggle('dark',${theme==='dark'});document.querySelectorAll('.staff-options button').forEach((b,i)=>b.hidden=i>=${count});document.querySelector('.staff-options').scrollTop=0`);
  // Author CSS display:grid overrides the UA hidden rule, so hide test rows explicitly.
  await evaluate(`document.querySelectorAll('.staff-options button').forEach((b,i)=>b.style.display=i>=${count}?'none':'')`);await wait(30);
  const result=await evaluate(`(()=>{const d=document.querySelector('.manager-dialog').getBoundingClientRect(),f=document.querySelector('.manager-dialog footer').getBoundingClientRect(),h=document.querySelector('.manager-dialog header').getBoundingClientRect(),l=document.querySelector('.staff-options'),r=l.getBoundingClientRect();return {fits:d.top>=0&&d.bottom<=innerHeight+1&&d.left>=0&&d.right<=innerWidth+1,footerVisible:f.top>=0&&f.bottom<=innerHeight+1,headerVisible:h.top>=0&&h.bottom<=innerHeight+1,horizontalOverflow:document.documentElement.scrollWidth>innerWidth+1,listScrollable:l.scrollHeight>l.clientHeight+1,listHeight:r.height,footerTop:f.top}})()`);
  if(count===40&&result.listHeight>0){
   await evaluate('document.querySelector(".staff-options").scrollTop=0');
   const point=await evaluate('(()=>{const r=document.querySelector(".staff-options").getBoundingClientRect();return {x:r.left+r.width/2,y:r.top+Math.min(r.height/2,30)}})()');
   await send('Input.dispatchMouseEvent',{type:'mouseWheel',...point,deltaX:0,deltaY:400},session);await wait(80);
   result.wheelScrolled=await evaluate('document.querySelector(".staff-options").scrollTop>0');
   result.footerStayed=await evaluate(`Math.abs(document.querySelector('.manager-dialog footer').getBoundingClientRect().top-${result.footerTop})<1`);
   await evaluate('document.querySelector(".staff-options").scrollTop=100000');
   result.lastReachable=await evaluate(`(()=>{const l=document.querySelector('.staff-options'),b=l.lastElementChild.getBoundingClientRect(),r=l.getBoundingClientRect();return b.bottom<=r.bottom+1})()`);
  }
  checks.push({width,height,theme,count,...result});
  if([1440,390].includes(width)&&count===9){const shot=await send('Page.captureScreenshot',{format:'png'},session);fs.writeFileSync(path.join(out,`${label}-${width}-${theme}.png`),Buffer.from(shot.data,'base64'));}
 }
 const failed=checks.filter(c=>!c.fits||!c.footerVisible||!c.headerVisible||c.horizontalOverflow||(c.count===40&&(!c.listScrollable||!c.wheelScrolled||!c.footerStayed||!c.lastReachable)));
 fs.writeFileSync(path.join(out,label+'.json'),JSON.stringify({passed:!failed.length,checks},null,2));console.log(JSON.stringify({passed:!failed.length,cases:checks.length,failed:failed.slice(0,4)}));if(failed.length)process.exitCode=1;
}catch(e){console.error(e);process.exitCode=1;}finally{
 if(socket?.readyState===WebSocket.OPEN){try{await send('Browser.close');}catch{}socket.close();}
 if(browser&&browser.exitCode===null){await Promise.race([once(browser,'exit'),wait(5000)]);if(browser.exitCode===null)browser.kill();}
 server.closeAllConnections();await new Promise(r=>server.close(r));
 if(browser?.exitCode!==null&&path.dirname(path.resolve(profile))===path.resolve(out))fs.rmSync(profile,{recursive:true,force:true,maxRetries:5,retryDelay:100});
 console.log(JSON.stringify({cleanupComplete:true,browserPid:browser?.pid,serverPort,debugPort}));
}})();
