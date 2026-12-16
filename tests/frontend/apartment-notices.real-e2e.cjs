// Real published Web -> real HTTPS Kestrel API -> owned PostgreSQL fixture.
// No fetch replacement, request interception, fake tokens or API doubles.
const fs=require('node:fs'),path=require('node:path'),os=require('node:os'),readline=require('node:readline');
const {spawn,execFile}=require('node:child_process'),{once}=require('node:events'),assert=require('node:assert/strict');
const web=process.env.PROPFLOW_E2E_WEB,api=process.env.PROPFLOW_E2E_API,password=process.env.PROPFLOW_E2E_PASSWORD,out=process.env.PROPFLOW_E2E_ARTIFACTS;
for(const url of [web,api])assert.match(url||'',/^https:\/\/127\.0\.0\.1:\d+$/,'Only owned loopback HTTPS fixture endpoints allowed');
assert.ok(password&&out);
const profile=fs.mkdtempSync(path.join(os.tmpdir(),'propflow-real-browser-'));
const chrome=[process.env.RESIDENT_TEST_BROWSER,'C:/Program Files/Google/Chrome/Application/chrome.exe','C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'].find(p=>p&&fs.existsSync(p));
const wait=ms=>new Promise(r=>setTimeout(r,ms));
const replies=[];readline.createInterface({input:process.stdin}).on('line',line=>{const reply=replies.shift();if(reply)reply(JSON.parse(line));});
async function rpc(message){const result=new Promise(resolve=>replies.push(resolve));process.stdout.write(JSON.stringify(message)+'\n');assert.ok((await result).ok);}
let browser,socket,sequence=0,debugPort;const pending=new Map(),pages=[],requests=new Map(),loginRequests=new Map(),network=[],jsErrors=[],consoleErrors=[],checks=[],scenarios=[];
function send(method,params={},sessionId){return new Promise((resolve,reject)=>{const id=++sequence,t=setTimeout(()=>{pending.delete(id);reject(Error('CDP timeout: '+method));},25000);pending.set(id,{resolve:v=>{clearTimeout(t);resolve(v)},reject:e=>{clearTimeout(t);reject(e)}});socket.send(JSON.stringify({id,method,params,...(sessionId?{sessionId}:{})}));});}
async function evaluate(p,expression){const r=await send('Runtime.evaluate',{expression,awaitPromise:true,returnByValue:true},p.session);if(r.exceptionDetails)throw Error('Browser evaluation failed ('+p.name+'): '+(r.exceptionDetails.exception?.description||r.exceptionDetails.text));return r.result.value;}
async function until(p,expression){for(let n=0;n<200;n++){if(await evaluate(p,expression))return;await wait(100);}await shot(p,'failure-'+p.name);throw Error('UI timeout ('+p.name+'): '+expression);}
async function shot(p,name){const s=await send('Page.captureScreenshot',{format:'png',captureBeyondViewport:false},p.session);fs.writeFileSync(path.join(out,name+'.png'),Buffer.from(s.data,'base64'));}
async function navigate(p,route){await send('Page.navigate',{url:web+route},p.session);}
async function input(p,id,value){await evaluate(p,`(()=>{const e=document.getElementById(${JSON.stringify(id)});e.value=${JSON.stringify(value)};e.dispatchEvent(new Event('input',{bubbles:true}));e.dispatchEvent(new Event('change',{bubbles:true}));})()`);}
async function click(p,label){await evaluate(p,`(()=>{const b=[...(document.querySelector('.notice-dialog')||document).querySelectorAll('button')].find(e=>e.textContent.trim()===${JSON.stringify(label)});if(!b||b.matches(':disabled'))throw Error('Button unavailable: '+${JSON.stringify(label)});b.focus();b.click();})()`);}
async function newPage(name){
 const context=await send('Target.createBrowserContext'),target=await send('Target.createTarget',{url:'about:blank',browserContextId:context.browserContextId});
 const attached=await send('Target.attachToTarget',{targetId:target.targetId,flatten:true});const p={name,context:context.browserContextId,target:target.targetId,session:attached.sessionId,token:null};pages.push(p);
 await send('Page.enable',{},p.session);await send('Runtime.enable',{},p.session);await send('Network.enable',{},p.session);return p;
}
async function login(p,role){
 await navigate(p,'/login');await until(p,"!!document.getElementById('username')");
 await input(p,'username','e2e_'+role.toLowerCase());await input(p,'password',password);
  await evaluate(p,"document.querySelector('.auth-login-form form button[type=submit]').click()");
 await until(p,"location.pathname!='/login'");
 for(let n=0;n<100&&!p.token;n++)await wait(100);assert.ok(p.token,'Real login did not return an access token');
 assert.ok(network.some(x=>x.page===p.name&&x.path==='/api/v1/auth/login'&&x.status===200),'Missing actual HTTPS login response');
 await rpc({action:'progress',phase:'real-login-'+role});
}
async function apiRequest(p,method,route,body,authenticated=true){
 // Ordinary network request to the real API; token captured from its actual login response.
 return evaluate(p,`(async()=>{const r=await fetch(${JSON.stringify(api+route)},{method:${JSON.stringify(method)},credentials:'include',headers:{'Content-Type':'application/json',${authenticated?`Authorization:${JSON.stringify('Bearer '+p.token)}`:''}},${body===undefined?'':`body:JSON.stringify(${JSON.stringify(body)}),`}});return {status:r.status,body:await r.json().catch(()=>null)};})()`);
}
const apartment=process.env.PROPFLOW_E2E_APARTMENT;assert.match(apartment||'',/^[a-f0-9-]{36}$/i);
(async()=>{
 try{
  assert.ok(chrome,'Chrome/Edge is required');
  browser=spawn(chrome,['--headless=new','--ignore-certificate-errors','--remote-debugging-address=127.0.0.1','--remote-debugging-port=0','--user-data-dir='+profile,'--no-first-run','--no-default-browser-check','--disable-background-networking','--disable-sync','about:blank'],{windowsHide:true,stdio:'ignore'});
  const activeFile=path.join(profile,'DevToolsActivePort');for(let n=0;n<300&&!fs.existsSync(activeFile);n++)await wait(50);
  const active=fs.readFileSync(activeFile,'utf8').trim().split(/\r?\n/);debugPort=Number(active[0]);
  fs.writeFileSync(path.join(out,'browser-process.json'),JSON.stringify({pid:browser.pid,debugPort,ownedProfile:true}));
  socket=new WebSocket('ws://127.0.0.1:'+debugPort+active[1]);await once(socket,'open');
  socket.addEventListener('message',async event=>{
   const m=JSON.parse(event.data),callback=pending.get(m.id);if(callback){pending.delete(m.id);m.error?callback.reject(Error(m.error.message)):callback.resolve(m.result);return;}
   const page=pages.find(p=>p.session===m.sessionId);if(!page)return;
   if(m.method==='Runtime.exceptionThrown')jsErrors.push({page:page.name,message:m.params.exceptionDetails.text});
   if(m.method==='Runtime.consoleAPICalled'&&m.params.type==='error')consoleErrors.push({page:page.name,message:m.params.args.map(x=>typeof x.value==='string'?x.value:'[object]').join(' ')});
   if(m.method==='Network.requestWillBeSent')requests.set(m.sessionId+':'+m.params.requestId,m.params.request.method);
   if(m.method==='Network.responseReceived'){
    const r=m.params.response;if(r.url.startsWith(api+'/')){
     const pathname=new URL(r.url).pathname;network.push({page:page.name,method:requests.get(m.sessionId+':'+m.params.requestId),path:pathname,status:r.status});
     if(pathname==='/api/v1/auth/login'&&r.status===200)loginRequests.set(m.sessionId+':'+m.params.requestId,true);
    }
   }
   if(m.method==='Network.loadingFinished'&&loginRequests.has(m.sessionId+':'+m.params.requestId)){
    loginRequests.delete(m.sessionId+':'+m.params.requestId);
    try{const r=await send('Network.getResponseBody',{requestId:m.params.requestId},m.sessionId);page.token=JSON.parse(r.base64Encoded?Buffer.from(r.body,'base64').toString():r.body).accessToken;}catch{jsErrors.push({page:page.name,message:'Could not read real login result'});}
   }
  });

  const resident=await newPage('resident');await login(resident,'RESIDENT');
  await navigate(resident,'/resident?tab=notifications&category=personal');
  await until(resident,"!!document.querySelector('.notification-center')");
  const manager=await newPage('manager');await login(manager,'MANAGER');
  await navigate(manager,'/apartments/'+apartment);
  await until(manager,"!!document.querySelector('.apartment-notice-panel')");
  await click(manager,'Gửi thông báo');
  await until(manager,"!!document.querySelector('.notice-dialog input')");
  assert.ok(await evaluate(manager,"document.querySelector('.notice-dialog').textContent.includes('NOTICE-P01')"));
  assert.equal(await evaluate(manager,"document.querySelector('.notice-dialog input').disabled || document.querySelector('.notice-dialog textarea').disabled || document.querySelector('.notice-dialog header button').disabled"),false);
  assert.ok(await evaluate(manager,"document.querySelector('.notice-dialog').textContent.includes('Fixture Owner')"));
  await evaluate(manager,"(()=>{const e=document.querySelector('.notice-dialog input');e.value='Notice fixture UI';e.dispatchEvent(new Event('input',{bubbles:true}));const t=document.querySelector('.notice-dialog textarea');t.value='Meter inspection <script>unsafe</script> — căn NOTICE-P01';t.dispatchEvent(new Event('input',{bubbles:true}));})()");
  for(const width of [390,768,1440])for(const theme of ['light','dark']){
   await send('Emulation.setDeviceMetricsOverride',{width,height:800,deviceScaleFactor:1,mobile:width<600},manager.session);
   await evaluate(manager,`document.documentElement.dataset.theme=${JSON.stringify(theme)};document.documentElement.classList.toggle('dark',${theme==='dark'})`);await wait(700);
   assert.ok(await evaluate(manager,"(()=>{const d=document.querySelector('.notice-dialog'),r=d.getBoundingClientRect();return r.left>=0&&r.right<=innerWidth+1&&r.top>=0&&r.bottom<=innerHeight+1&&d.scrollWidth<=d.clientWidth+1})()"),'Dialog must fit the viewport');
   await shot(manager,'composer-'+width+'-'+theme);checks.push({page:'composer',width,theme,fits:true});
  }
  await evaluate(manager,"document.querySelector('.notice-dialog header button').click()");
  await until(manager,"!document.querySelector('.notice-dialog')");
  await click(manager,'Gửi thông báo');await until(manager,"!!document.querySelector('.notice-dialog input')");
  assert.equal(await evaluate(manager,"document.querySelector('.notice-dialog input').value"),'Notice fixture UI');
  assert.ok(await evaluate(manager,"document.querySelector('.notice-dialog textarea').value.includes('Meter inspection')"));
  // A pointer on the backdrop must preserve the composer and its draft.
  await evaluate(manager,"document.querySelector('.notice-overlay').click()");
  assert.ok(await evaluate(manager,"!!document.querySelector('.notice-dialog textarea')"));
  scenarios.push('real-ui-draft-close-reopen-and-backdrop');
  await click(manager,'Gửi thông báo');
  await until(manager,"document.querySelector('.notice-dialog')?.textContent.includes('Người liên quan tại thời điểm gửi')");
  await until(resident,"document.querySelector('.notification-center')?.textContent.includes('NOTICE-P01')");
  assert.ok(!await evaluate(resident,"document.querySelector('.notification-center').textContent.includes('Fixture Other Resident')"));
  // Read through the visible notification action, not a direct URL.
  await evaluate(resident,`(()=>{const b=document.querySelector('.inbox-notice-action[href*="notice="]');if(!b)throw Error('Missing apartment notice action');b.click()})()`);
  await until(resident,"!!document.querySelector('.reader-dialog h3')");
  assert.equal(await evaluate(resident,"document.querySelector('.reader-dialog h3').textContent"),'Notice fixture UI');
  assert.ok(await evaluate(resident,"document.querySelector('.reader-content').textContent.includes('<script>unsafe</script>')"));
  assert.equal(await evaluate(resident,"document.querySelector('.reader-content script')!==null"),false);
  await shot(resident,'resident-realtime-reader');
  const noticeId=await evaluate(resident,"new URL(location.href).searchParams.get('notice')");
  assert.match(noticeId||'',/^[a-f0-9-]{36}$/i);
  const own=await apiRequest(resident,'GET','/api/v1/apartment-notices/'+noticeId);
  assert.equal(own.status,200);assert.equal(own.body.context,null);assert.deepEqual(own.body.recipients,[]);
  const stranger=await newPage('other-resident');await login(stranger,'RESIDENT2');
  assert.equal((await apiRequest(stranger,'GET','/api/v1/apartment-notices/'+noticeId)).status,404);
  assert.equal((await apiRequest(resident,'GET','/api/v1/apartment-notices/apartments/'+apartment+'/history')).status,403);
  scenarios.push('real-realtime-reader-and-private-recipient-scope');
  await rpc({action:'db',phase:'persisted-read-and-smtp'});
  await click(manager,'Cập nhật kết quả');
  await until(manager,"document.querySelector('.notice-dialog')?.textContent.includes('SMTP đã chấp nhận')");
  assert.ok(await evaluate(manager,"document.querySelector('.notice-dialog').textContent.includes('Đã đọc')"));
  await shot(manager,'manager-delivery-results');
  await click(manager,'Lịch sử');await until(manager,"!!document.querySelector('.notice-history-item')");
  assert.equal(await evaluate(manager,"document.querySelectorAll('.notice-history-item').length"),1);
  await shot(manager,'manager-history');scenarios.push('real-postgresql-history-and-smtp-status');
  await click(manager,'Đóng');await click(manager,'Gửi thông báo');await until(manager,"!!document.querySelector('.notice-dialog input')");
  await evaluate(manager,"(()=>{const e=document.querySelector('.notice-dialog input');e.value='Discard draft';e.dispatchEvent(new Event('input',{bubbles:true}));})()");
  await click(manager,'Hủy bỏ');await click(manager,'Gửi thông báo');await until(manager,"!!document.querySelector('.notice-dialog input')");
  assert.equal(await evaluate(manager,"document.querySelector('.notice-dialog input').value"),'');
  scenarios.push('real-ui-explicit-cancel-clears-draft');
  assert.equal(jsErrors.length,0,'Unexpected browser JS exception');
  await rpc({action:'complete',passed:true,scenarios,checks,jsErrors,consoleErrors,actualLogin:true,apiDoubles:false,requestInterception:false,actualSmtpLoopback:true});
 }catch(error){for(const page of pages){try{await shot(page,'failure-'+page.name)}catch{}}fs.writeFileSync(path.join(out,'browser-failure.txt'),error.message);console.error(error.message);process.exitCode=1;}
 finally{
  fs.writeFileSync(path.join(out,'network-evidence.json'),JSON.stringify(network,null,2));
  fs.writeFileSync(path.join(out,'javascript-evidence.json'),JSON.stringify({jsErrors,consoleErrors},null,2));
  if(socket?.readyState===WebSocket.OPEN){try{await send('Browser.close')}catch{}socket.close();}
  if(browser&&browser.exitCode===null){if(process.platform==='win32')await new Promise(resolve=>execFile('taskkill',['/PID',String(browser.pid),'/T','/F'],{windowsHide:true},resolve));else browser.kill('SIGKILL');if(browser.exitCode===null)await Promise.race([once(browser,'exit'),wait(5000)]);}
  if(browser)fs.writeFileSync(path.join(out,'browser-cleanup.json'),JSON.stringify({pid:browser.pid,stopped:browser.exitCode!==null,debugPort}));
  if(path.resolve(profile).startsWith(path.resolve(os.tmpdir())+path.sep)&&path.basename(profile).startsWith('propflow-real-browser-'))fs.rmSync(profile,{recursive:true,force:true,maxRetries:5,retryDelay:100});
  process.stdin.destroy();
 }
})();
