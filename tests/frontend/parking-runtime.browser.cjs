// Real WASM, SVG pointer events and dialogs. API responses are isolated in browser memory; no real database/AI writes.
const fs=require('node:fs'),path=require('node:path'),os=require('node:os'),net=require('node:net'),assert=require('node:assert/strict');
const {spawn,execFile}=require('node:child_process'),{once}=require('node:events');
const wait=ms=>new Promise(r=>setTimeout(r,ms)),root=path.resolve(__dirname,'../..'),profile=fs.mkdtempSync(path.join(os.tmpdir(),'propflow-parking-ui-'));
const chrome=[process.env.RESIDENT_TEST_BROWSER,'C:/Program Files/Google/Chrome/Application/chrome.exe','C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'].find(x=>x&&fs.existsSync(x));
let host,browser,socket,port,debugPort,sequence=0,hostOutput='';const pending=new Map();
const sourceFixture=process.env.PARKING_GEOMETRY_FIXTURE?JSON.parse(fs.readFileSync(process.env.PARKING_GEOMETRY_FIXTURE,'utf8')):null;
const expectedSpaces=sourceFixture?sourceFixture.shapes.filter(s=>s.kind==='SPACE').length:2;
const listingRole=process.env.PARKING_LISTING_ROLE;
const publishFeedback=process.env.PARKING_PUBLISH_FEEDBACK_ONLY==='1';
const publishAiPreview=process.env.PARKING_PUBLISH_AI_PREVIEW_ONLY==='1';
const residentPurchase=process.env.PARKING_RESIDENT_PURCHASE_ONLY==='1';
const residentOwned=process.env.PARKING_RESIDENT_OWNED_ONLY==='1';
const publishedWeb=process.env.PROPFLOW_TEST_WEB_PUBLISH?path.resolve(process.env.PROPFLOW_TEST_WEB_PUBLISH):null;
const fakes=`(()=>{
 const sourceFixture=${JSON.stringify(sourceFixture)};
 const listingRole=${JSON.stringify(listingRole || '')};
 const publishFeedback=${publishFeedback};
 const publishAiPreview=${publishAiPreview};
 const residentPurchase=${residentPurchase};
 const residentOwned=${residentOwned};
 const native=fetch.bind(window),id='083485b5-2dcc-45cb-bae4-92fec9b89625',areas=[],requests=[];window.parkingTest={areas,requests,holdRecognition:${process.env.PARKING_FEEDBACK_ONLY==='1'}};
 const png=Uint8Array.from(atob('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/l9sAAAAASUVORK5CYII='),x=>x.charCodeAt(0));
 const shape=(kind,label,x,y,w,h)=>({id:crypto.randomUUID(),kind,label,x,y,width:w,height:h,rotation:0});
 if(listingRole){
  const shapes=[shape('SPACE','P-01',100,100,100,180),shape('SPACE','P-02',240,100,100,180),shape('SPACE','P-03',380,100,100,180),shape('WALL','Tường',100,70,380,10),shape('ENTRANCE','',20,130,60,40),shape('LABEL','Tầng hầm B1',220,305,150,20)];
  const drawing={width:10000,height:9000,shapes,infiniteCanvas:false};
  const spaces=shapes.slice(0,3).map((item,i)=>({id:item.id,number:i+1,status:'AVAILABLE',listingStatus:['AVAILABLE','PROCESSING','SOLD'][i],priceVnd:[12500000,15000000,17000000][i],isForSale:residentPurchase&&i===0}));
  if(residentOwned)spaces[2].purchase={buyerName:'Cư dân kiểm thử',apartmentNumber:'HGT-P01',agreedPriceVnd:17000000,soldAt:'2026-12-01T00:00:00Z',vehiclePlate:'TEST-12345',handedOver:true};
  areas.push({id,name:'Bãi đỗ B1',version:crypto.randomUUID(),draft:drawing,published:drawing,spaces,publishedAt:new Date().toISOString()});
  areas.push({id:crypto.randomUUID(),name:'B2 bản nháp',version:crypto.randomUUID(),draft:drawing,published:null,spaces:[]});
  if(listingRole==='RESIDENT')areas.push({id:crypto.randomUUID(),name:'Bãi đỗ B3',published:{...drawing,shapes:[shape('WALL','Tường',100,70,380,10)]},spaces:[]});
 }
 window.fetch=async(input,init)=>{
  const url=new URL(typeof input==='string'?input:input.url,location.href),p=url.pathname,method=init?.method||'GET';
  if(p.startsWith('/appsettings'))return new Response(JSON.stringify({Api:{BaseUrl:'https://parking-test.invalid/'}}),{headers:{'Content-Type':'application/json'}});
  if(!p.startsWith('/api/')&&!p.startsWith('/hubs/'))return native(input,init);
  requests.push({path:p,method});let value,status=200;
  if(p.endsWith('/auth/csrf'))value={token:'test-only'};
  else if(p.endsWith('/auth/refresh'))value={accessToken:'test-only.invalid.signature',expiresAt:new Date(Date.now()+3600000).toISOString(),user:{id,username:'parking-test',displayName:'Kiểm thử bãi đỗ',role:listingRole||'MANAGER',permissions:listingRole==='RESIDENT'?[]:['MANAGE_OPERATIONS'],emailVerified:true,status:'ACTIVE'}};
  else if(p.includes('/current')&&p.includes('building'))value={id,name:'Test condominium',timeZoneId:'Asia/Ho_Chi_Minh'};
  else if(p==='/api/v1/resident/parking-areas')value=areas.filter(area=>area.published).map(area=>({id:area.id,name:area.name}));
  else if(p.startsWith('/api/v1/resident/parking-areas/')){
   const area=areas.find(item=>p.split('/')[5]===item.id);
   if(p.endsWith('/purchases')&&method==='POST'){
    const payload=JSON.parse(await new Response(init.body).text());
    const space=area.spaces.find(item=>item.id===payload.spaceId);
    if(!space?.isForSale||space.listingStatus!=='AVAILABLE'||space.priceVnd!==payload.expectedPriceVnd){status=409;value={title:'Ô không thể giữ chỗ.'};}
    else{
     space.listingStatus='RESERVED';space.isForSale=false;
     parkingTest.purchase={id:crypto.randomUUID(),areaId:area.id,spaceId:space.id,spaceLabel:'P-01',residentName:'Cư dân thử',apartmentId:crypto.randomUUID(),priceVnd:space.priceVnd,status:'REQUESTED',expiresAt:new Date(Date.now()+172800000).toISOString(),canCancel:true};
     value=parkingTest.purchase;
    }
   }
   else value={id:area.id,name:area.name,drawing:area.published,spaces:area.spaces.map(({status,...space})=>space.listingStatus==='SOLD'?{...space,priceVnd:null}:space)};
  }
  else if(p==='/api/v1/resident/parking-purchases')value=parkingTest.purchase?[parkingTest.purchase]:[];
  else if(p.startsWith('/api/v1/parking-areas')){
   const parts=p.split('/'),area=areas.find(x=>x.id===parts[4]);
   let body;if(init?.body&&!(p.endsWith('/import'))){try{body=JSON.parse(await new Response(init.body).text());}catch{}}
   if(parts[5]==='import'||parts[5]==='recognize'){
    if(parkingTest.holdRecognition)await new Promise(resolve=>parkingTest.releaseRecognition=resolve);
    if(parkingTest.recognitionFailure==='http')return new Response(JSON.stringify({title:'Dịch vụ nhận diện chưa sẵn sàng.',detail:'Không thể kết nối dịch vụ AI. Vui lòng thử lại sau.',status:503}),{status:503,headers:{'Content-Type':'application/problem+json'}});
    if(parkingTest.recognitionFailure==='unrecognized')return new Response(JSON.stringify({area,recognized:false,message:'Dịch vụ AI tạm thời không sẵn sàng. Tệp gốc và bản nháp hiện tại được giữ nguyên; bạn có thể thử lại hoặc vẽ thủ công.'}),{headers:{'Content-Type':'application/json'}});
    if(['overlap','partial','local'].includes(parkingTest.recognitionFailure)){
     const localPreview=parkingTest.recognitionFailure==='local';
     const partial=parkingTest.recognitionFailure==='partial'||localPreview;
     const shapes=localPreview&&sourceFixture?sourceFixture.shapes:partial?[shape('RECT','Mặt nước',100,100,100,180)]:[{...shape('SPACE','P-005',100,100,100,180),needsReview:true},{...shape('SPACE','P-006',185,100,100,180),needsReview:true}];
     if(publishAiPreview)shapes.push({...shape('SPACE','P-01',210,100,100,180),needsReview:true});
     const issues=partial?[]:[{code:'overlap',message:'Ô P-005 và P-006 chồng nhau.',shapeIds:shapes.map(item=>item.id)}];
     const reviewDrawing={...(localPreview&&sourceFixture?sourceFixture:area.draft),shapes,recognitionReview:{checkedObjects:shapes.length,sourceCheckedObjects:shapes.length,refinedObjects:0,unreadRegions:0,stale:false,issues}};
     area.draftSource={id:crypto.randomUUID(),fileName:'parking.png',contentType:'image/png',page:1};
     const message=localPreview?'Đã dựng trực tiếp từ nét ảnh.':partial?'AI đã dựng một phần sơ đồ.':'AI vừa dựng 2 ô đỗ. Bạn có thể mở bản AI để chỉnh.';
     return new Response(JSON.stringify({area,recognized:false,message,reviewDrawing,localPreview}),{headers:{'Content-Type':'application/json'}});
    }
   }
   if(parts.length===4&&method==='GET')value=areas.map(a=>({id:a.id,name:a.name,published:!!a.published,total:a.spaces.length,available:a.spaces.filter(x=>x.status==='AVAILABLE').length,inUse:a.spaces.filter(x=>x.status==='IN_USE').length,maintenance:a.spaces.filter(x=>x.status==='MAINTENANCE').length}));
   else if(parts.length===4&&method==='POST'){
    const shapes=publishFeedback?[{...shape('SPACE','P-005',100,100,100,180),needsReview:true},shape('SPACE','P-006',185,100,100,180)]:[];
    value={id:crypto.randomUUID(),name:body.name,version:crypto.randomUUID(),draft:{width:1600,height:1000,shapes,infiniteCanvas:true,scale:{start:{x:0,y:0},end:{x:100,y:0},length:1,unit:"m",confirmed:true}},published:null,spaces:[],draftSource:null,publishedSource:null,publishedAt:null};areas.push(value);
   }
   else if(!area){status=404;value={title:'Không tìm thấy bãi đỗ'};}
   else if(parts[5]==='sources')return new Response(png,{headers:{'Content-Type':'image/png'}});
   else if(parts[5]==='history')value=[];
   else if(parts[5]==='draft'&&method==='DELETE'){
    if(url.searchParams.get('expectedVersion')!==area.version||area.published){status=409;value={title:'Bãi đỗ không thể xóa bản nháp.'};}
    else{areas.splice(areas.indexOf(area),1);return new Response(null,{status:204});}
   }
   else if(parts[5]==='draft'){area.draft=structuredClone(body.drawing);area.name=body.name;area.version=crypto.randomUUID();value=area;}
   else if(parts[5]==='publish'){
    const [first,second]=area.draft.shapes;
    if(publishFeedback&&second&&first.x+first.width>second.x){status=400;value={title:'Ô đỗ P-005 và P-006 đang chồng lên nhau.',code:'parking_drawing_invalid',status,errors:{shapeIds:[first.id,second.id]}};}
    else{area.published=structuredClone(area.draft);area.spaces=area.published.shapes.filter(x=>x.kind==='SPACE').map(x=>area.spaces.find(s=>s.id===x.id)||{id:x.id,status:'AVAILABLE'});area.version=crypto.randomUUID();area.publishedAt=new Date().toISOString();area.publishedSource=area.draftSource;value=area;}
   }
   else if(parts[5]==='published'&&method==='DELETE'){
    if(url.searchParams.get('expectedVersion')!==area.version){status=409;value={title:'Bãi đỗ đã được cập nhật ở phiên khác.'};}
    else if(area.spaces.some(s=>s.status!=='AVAILABLE')){status=409;value={title:'Chuyển các ô đang sử dụng hoặc bảo trì về Trống trước khi xóa sơ đồ.'};}
    else{area.published=null;area.publishedSource=null;area.publishedAt=null;area.spaces=[];area.version=crypto.randomUUID();value=area;}
   }
   else if(parts[5]==='spaces'&&parts[6]==='prices'){
    area.spaces.filter(space=>!['SOLD','RESERVED','ASSIGNED_USAGE'].includes(space.listingStatus)).forEach(space=>space.priceVnd=body.priceVnd);area.version=crypto.randomUUID();value=area;
   }
   else if(parts[5]==='spaces'){
    const space=area.spaces.find(x=>x.id===parts[6]);
    if(parts[7]==='sale'){
     space.isForSale=body.open;space.usageMonths=body.open?body.usageMonths:null;
     if(body.open&&body.details)Object.assign(space,body.details);
     area.version=crypto.randomUUID();return new Response(null,{status:204});
    }
    if(parts[7]==='listing'){space.priceVnd=body.priceVnd;space.listingStatus=body.listingStatus;}
    else space.status=body.status;
    area.version=crypto.randomUUID();value=area;
   }
   else if(parts[5]==='recognize')value={area,recognized:true,message:'Đã dựng bản nháp. Kiểm tra bản gốc trước khi xuất bản.'};
   else if(parts[5]==='import'){area.draft=sourceFixture||{width:1000,height:600,digitization:{sourceWidth:1000,sourceHeight:600,threshold:235,candidates:2,retainedInkRatio:1},shapes:[{...shape('SPACE','A-01',100,100,100,180),needsReview:true,outline:[{x:0,y:0},{x:1,y:.1},{x:1,y:1},{x:0,y:.9}]},{...shape('SPACE','A-02',250,100,100,180),needsReview:true},{...shape('TRACE','',50,400,250,100),contours:[[{x:0,y:0},{x:1,y:0},{x:1,y:1},{x:0,y:1}],[{x:.1,y:.1},{x:.1,y:.9},{x:.9,y:.9},{x:.9,y:.1}]]},shape('LANE','Lối đi',50,330,850,100),shape('GATE','Cổng',750,480,150,60),shape('WALL','Tường',30,30,900,15)]};area.draftSource={id:crypto.randomUUID(),fileName:'parking.png',contentType:'image/png',page:1};area.version=crypto.randomUUID();value={area,recognized:true,message:'Đã trích nét nguồn; đối chiếu ô trước khi xuất bản.'};}
   else value=area;
   if(p.endsWith('/import')&&${process.env.PARKING_QUALITY_ONLY==='1'}&&value?.area){const shapes=value.area.draft.shapes;value.area.draft.recognitionReview={checkedObjects:shapes.filter(s=>s.kind!=='TRACE').length,sourceCheckedObjects:3,refinedObjects:0,unreadRegions:1,stale:false,issues:[{code:'source_edges',message:'Đường bao cần đối chiếu lại với nét nguồn.',shapeIds:[shapes.find(s=>s.kind==='SPACE').id,shapes.find(s=>s.kind==='WALL').id]}]};}
  }else{status=503;value={title:'Không thuộc kiểm thử này'};}
  return new Response(JSON.stringify(value),{status,headers:{'Content-Type':'application/json'}});
 };
})()`;
function send(method,params={},sessionId){return new Promise((resolve,reject)=>{const id=++sequence,t=setTimeout(()=>{pending.delete(id);reject(Error('Browser command timeout: '+method));},20000);pending.set(id,{resolve:v=>{clearTimeout(t);resolve(v);},reject:e=>{clearTimeout(t);reject(e);}});socket.send(JSON.stringify({id,method,params,...(sessionId?{sessionId}:{})}));});}
async function stop(child){if(!child||child.exitCode!==null)return;if(process.platform==='win32')await new Promise(r=>execFile('taskkill',['/PID',String(child.pid),'/T','/F'],{windowsHide:true},r));else child.kill('SIGTERM');if(child.exitCode===null)await Promise.race([once(child,'exit'),wait(5000)]);}
(async()=>{try{
 assert.ok(chrome,'Chromium required');const free=net.createServer();free.listen(0,'127.0.0.1');await once(free,'listening');port=free.address().port;await new Promise(r=>free.close(r));
 if(publishedWeb)assert.ok(fs.existsSync(path.join(publishedWeb,'PropFlow.Web.dll')),'Published Web is required');
 const hostArgs=publishedWeb?[path.join(publishedWeb,'PropFlow.Web.dll'),'--urls','http://127.0.0.1:'+port]:['run','--project','src/PropFlow.Web/PropFlow.Web.csproj','--no-build','-c',process.env.PROPFLOW_TEST_CONFIGURATION||'LiveVerification','--no-launch-profile','--','--urls','http://127.0.0.1:'+port];
 host=spawn('dotnet',hostArgs,{cwd:publishedWeb||root,windowsHide:true,env:{...process.env,ASPNETCORE_ENVIRONMENT:'Testing',E2E__DataProtectionKeyRing:path.join(profile,'keys'),MSBUILDDISABLENODEREUSE:'1'},stdio:['ignore','pipe','pipe']});
 host.stdout.on('data',x=>hostOutput+=x);host.stderr.on('data',x=>hostOutput+=x);console.log(JSON.stringify({hostPid:host.pid,port}));
 for(let i=0;i<300&&!hostOutput.includes('Now listening on:');i++){if(host.exitCode!==null)throw Error('Host exited: '+hostOutput.trim().slice(-1000));await wait(100);}assert.ok(hostOutput.includes('Now listening on:'));
 browser=spawn(chrome,['--headless=new','--ignore-certificate-errors','--remote-debugging-port=0','--remote-debugging-address=127.0.0.1','--user-data-dir='+profile,'--no-first-run','--no-default-browser-check','--disable-background-networking','--disable-sync','about:blank'],{windowsHide:true,stdio:'ignore'});
 const active=path.join(profile,'DevToolsActivePort');for(let i=0;i<300&&!fs.existsSync(active);i++)await wait(50);const info=fs.readFileSync(active,'utf8').trim().split(/\r?\n/);debugPort=Number(info[0]);console.log(JSON.stringify({browserPid:browser.pid,debugPort}));
 socket=new WebSocket('ws://127.0.0.1:'+debugPort+info[1]);await once(socket,'open');socket.addEventListener('message',e=>{const m=JSON.parse(e.data),c=pending.get(m.id);if(c){pending.delete(m.id);m.error?c.reject(Error(m.error.message)):c.resolve(m.result);}if(listingRole&&m.method==='Runtime.consoleAPICalled'&&m.params.type==='error')console.error(m.params.args.map(arg=>arg.value??arg.description).join(' '));});
 const target=await send('Target.createTarget',{url:'about:blank'}),session=(await send('Target.attachToTarget',{targetId:target.targetId,flatten:true})).sessionId;
 const evaluate=async expression=>{const r=await send('Runtime.evaluate',{expression,awaitPromise:true,returnByValue:true,userGesture:true},session);if(r.exceptionDetails)throw Error(`${r.exceptionDetails.exception?.description||r.exceptionDetails.text} [${expression}]`);return r.result.value;};
 await send('Page.enable',{},session);if(listingRole)await send('Runtime.enable',{},session);await send('Emulation.setDeviceMetricsOverride',{width:1440,height:1000,deviceScaleFactor:1,mobile:false},session);await send('Page.addScriptToEvaluateOnNewDocument',{source:fakes},session);await send('Page.navigate',{url:'http://127.0.0.1:'+port+(listingRole==='RESIDENT'?'/resident/parking':'/operations/parking')},session);
 async function until(expression){for(let i=0;i<400;i++){if(await evaluate(`Boolean((${expression}))`))return;await wait(100);}throw Error('DOM wait timed out: '+expression+'; '+await evaluate('document.body.innerText.slice(-1200)'));}
 const click=async text=>{await until(`[...document.querySelectorAll('button')].some(x=>x.innerText.trim()===${JSON.stringify(text)}&&!x.disabled)`);const ok=await evaluate(`(()=>{const b=[...document.querySelectorAll('button')].find(x=>x.innerText.trim()===${JSON.stringify(text)}&&!x.disabled);if(!b)return false;b.click();return true})()`);assert.ok(ok,'Button available: '+text);await wait(180);};
 async function field(selector,value){await evaluate(`(()=>{const e=document.querySelector(${JSON.stringify(selector)});Object.getOwnPropertyDescriptor(e instanceof HTMLSelectElement?HTMLSelectElement.prototype:HTMLInputElement.prototype,'value').set.call(e,${JSON.stringify(value)});e.dispatchEvent(new Event('change',{bubbles:true}));})()`);await wait(80);}
 if(listingRole){
  await until("document.querySelectorAll('.parking-canvas .kind-space').length===3");
  if(listingRole==='RESIDENT'){
   assert.equal(await evaluate("document.querySelector('.resident-parking-areas [aria-pressed=true]').textContent.includes('Bãi đỗ B1')"),true);
   await evaluate("document.querySelector('.resident-parking-areas [aria-pressed=false]').click()");
   await until("document.querySelector('#parking-map-title')?.textContent==='Bãi đỗ B3'");
   assert.match(await evaluate("document.querySelector('.resident-parking-info').textContent"),/Sơ đồ này chưa có ô đỗ/);
   await evaluate("document.querySelector('.resident-parking-areas [aria-pressed=false]').click()");
   await until("document.querySelectorAll('.parking-canvas .kind-space').length===3");
   await evaluate("document.documentElement.dataset.theme='dark'");
   assert.equal(await evaluate("getComputedStyle(document.querySelector('.parking-refresh')).color"),'rgb(241, 247, 255)');
   const expectedDarkFill=residentPurchase?'rgb(21, 60, 52)':'rgb(30, 58, 92)';
   assert.equal(await evaluate("getComputedStyle(document.querySelector('.kind-space .parking-body')).fill"),expectedDarkFill);
   await evaluate("document.documentElement.classList.remove('dark');document.documentElement.dataset.theme='light'");
  }
  const mapFrame=()=>evaluate("document.querySelector('.published-map svg').getAttribute('viewBox')");
  const originalFrame=await mapFrame();
  assert.ok(Number(originalFrame.split(' ')[2])<650,'Fits actual geometry even for a drawing with a large saved sheet');
  assert.equal(await evaluate("document.querySelector('.kind-entrance text').textContent"),'Lối vào');
  assert.equal(await evaluate("getComputedStyle(document.querySelector('.kind-label text')).visibility"),'visible');
  await until("!!document.querySelector('.parking-symbol-legend')");
  assert.match(await evaluate("document.querySelector('.parking-symbol-legend').innerText"),/Lối vào/);
  assert.match(await evaluate("document.querySelector('.parking-symbol-legend').innerText"),/Tường \/ vật cản/);
  assert.equal(await evaluate("document.querySelector('.published-map svg').dispatchEvent(new WheelEvent('wheel',{deltaY:350,cancelable:true,bubbles:true}))"),true);
  assert.equal(await mapFrame(),originalFrame);
  const info=listingRole==='RESIDENT'?'.resident-parking-info':'.space-detail';
  const text=()=>evaluate(`document.querySelector('${info}')?.innerText ?? ''`);
  const select=(selector,key='Enter')=>evaluate(`document.querySelector('${selector}').dispatchEvent(new KeyboardEvent('keydown',{key:${JSON.stringify(key)},bubbles:true}))`);
  const pointer=selector=>evaluate(`(()=>{const body=document.querySelector('${selector} .parking-body'),r=body.getBoundingClientRect();body.dispatchEvent(new PointerEvent('pointerdown',{button:0,bubbles:true,clientX:r.x+r.width/2,clientY:r.y+r.height/2}));})()`);
  if(residentOwned){
   assert.equal(listingRole,'RESIDENT');
   await pointer('.listing-sold');await until("document.querySelector('.resident-parking-info')?.innerText.includes('P-03')");
   const ownedInfo=await text();
   assert.match(ownedInfo,/Đã mua/);assert.match(ownedInfo,/Cư dân kiểm thử/);assert.match(ownedInfo,/HGT-P01/);
   assert.match(ownedInfo,/Giá đã mua\s+17[.\s]000[.\s]000/);
   assert.doesNotMatch(ownedInfo,/Biển số|Bàn giao|TEST-12345|Đã bàn giao/);
   console.log(JSON.stringify({passed:true,residentOwnedSpaceDetails:true,vehicleAndHandoverHidden:true}));return;
  }
  await pointer(residentPurchase?'.listing-on-sale':'.listing-available');await until(`document.querySelector('${info}')?.innerText.includes('P-01')`);
  if(listingRole==='RESIDENT'){
  assert.match(await text(),/STT ô đỗ\s+1/);assert.match(await text(),/12[.\s]500[.\s]000/);
  if(residentPurchase){
   await evaluate("document.querySelector('.parking-buy').click()");await click('Gửi yêu cầu');
   await until("document.querySelector('.listing-reserved')&&document.querySelector('.resident-parking-info')?.innerText.includes('Đang giữ chỗ')");
   assert.equal(await evaluate("parkingTest.purchase.priceVnd"),12500000);
   assert.equal(await evaluate("!!document.querySelector('.parking-buy')"),false);
   await evaluate("document.querySelector('a[href=\"/resident/parking/purchases\"]').click()");
   await until("document.querySelector('.purchase-row')?.innerText.includes('Chờ Chủ đầu tư xử lý')");
   console.log(JSON.stringify({passed:true,residentCanRequestParking:true,reservationVisible:true,purchaseListVisible:true}));return;
  }
  await select('.listing-processing',' ');await until(`document.querySelector('${info}')?.innerText.includes('P-02')`);
  assert.equal(await mapFrame(),originalFrame);
  assert.match(await text(),/STT ô đỗ\s+2/);assert.match(await text(),/Đang xử lý/);
  await pointer('.listing-sold');await select('.listing-sold');await select('.kind-wall');
   assert.match(await text(),/P-02/);assert.doesNotMatch(await text(),/P-03/);
   assert.equal(await evaluate("document.querySelector('.listing-sold').getAttribute('aria-disabled')"),'true');
   assert.equal(await evaluate("document.querySelector('.listing-sold').hasAttribute('tabindex')"),false);
   assert.equal(await evaluate("parkingTest.requests.some(r=>r.path.startsWith('/api/v1/parking-areas'))"),false);
  }else{
   const priceValue=selector=>evaluate(`document.querySelector(${JSON.stringify(selector)}).value`);
   const enterPrice=async(selector,value)=>{
    await evaluate(`(()=>{const input=document.querySelector(${JSON.stringify(selector)});input.focus();input.select();})()`);
    await send('Input.insertText',{text:value},session);
   };
   await until("document.querySelector('.space-location .parking-shape.is-highlighted')?.getAttribute('aria-current')==='true'");
   assert.ok(await evaluate("location.pathname.includes('/spaces/')"));
   assert.ok(await evaluate("document.querySelector('.space-location').getBoundingClientRect().bottom<=document.querySelector('.space-overview').getBoundingClientRect().top"));
   const mapCentered="(()=>{const location=document.querySelector('.space-location').getBoundingClientRect(),map=document.querySelector('.space-map .parking-canvas').getBoundingClientRect();return Math.abs(location.left+location.width/2-map.left-map.width/2)<2;})()";
   await until(mapCentered);
   await send('Emulation.setDeviceMetricsOverride',{width:390,height:844,deviceScaleFactor:1,mobile:false},session);
   await until("document.documentElement.scrollWidth<=innerWidth+2");
   await until(mapCentered);
   await send('Emulation.setDeviceMetricsOverride',{width:1440,height:1000,deviceScaleFactor:1,mobile:false},session);
   await select('.listing-sold');
   await until("document.querySelector('.space-position')?.textContent==='P-03'");
   assert.match(await text(),/Đã mua/);
   assert.equal(await evaluate("!!document.querySelector('[aria-labelledby=parking-listing] header button')"),false);
   await until("document.querySelector('.space-location .parking-shape.is-highlighted.listing-sold')");
   await select('.listing-available');
   await until("document.querySelector('.space-position')?.textContent==='P-01'");
   const editOffer=()=>evaluate("document.querySelector('[aria-labelledby=parking-listing] header button').click()");
   const chooseMode=mode=>evaluate(`document.querySelector('.space-mode[data-mode="${mode}"] input').click()`);
   await editOffer();
   await until("document.querySelectorAll('.space-mode').length===3");
   await chooseMode('rental');
   await until("!!document.querySelector('#parking-offer-price')&&!!document.querySelector('#parking-usage-period')");
   await evaluate("document.querySelector('#parking-usage-period').click()");
   await until("[...document.querySelectorAll('[role=option]')].some(option=>option.textContent.includes('12 tháng'))");
   await evaluate("[...document.querySelectorAll('[role=option]')].find(option=>option.textContent.includes('12 tháng')).click()");
   await until("!document.querySelector('#parking-usage-months')");
   await evaluate("document.querySelector('#parking-usage-period').click()");
   await until("[...document.querySelectorAll('[role=option]')].some(option=>option.textContent.trim()==='Theo tháng')");
   await evaluate("[...document.querySelectorAll('[role=option]')].find(option=>option.textContent.trim()==='Theo tháng').click()");
   await until("!!document.querySelector('#parking-usage-months')");
   await evaluate("document.querySelector('#parking-usage-months').click()");
   await until("[...document.querySelectorAll('[role=option]')].some(option=>option.textContent.trim()==='6 tháng')");
   await evaluate("[...document.querySelectorAll('[role=option]')].find(option=>option.textContent.trim()==='6 tháng').click()");
   assert.equal(await priceValue('#parking-offer-price'),'12.500.000');
   await enterPrice('#parking-offer-price','18000000');
   await enterPrice('#parking-offer-deposit','500000');
   await evaluate("(()=>{const terms=document.querySelector('#parking-offer-terms');terms.value='Điều khoản kiểm thử';terms.dispatchEvent(new Event('input',{bubbles:true}));})()");
   await click('Lưu niêm yết');
   await until(`document.querySelector('${info}')?.innerText.includes('18.000.000')`);
   assert.ok(await evaluate("parkingTest.areas[0].spaces[0].usageMonths===6&&parkingTest.areas[0].spaces[0].depositVnd===500000&&parkingTest.areas[0].spaces[0].terms==='Điều khoản kiểm thử'"));
   await editOffer();
   await until("document.querySelector('.space-mode[data-mode=sale] input')");
   assert.match(await evaluate("document.querySelector('#parking-usage-months').textContent"),/6 tháng/);
   await chooseMode('sale');
   await until("!document.querySelector('#parking-usage-period')");
   await click('Lưu niêm yết');
   await until("!document.querySelector('.space-modes')&&parkingTest.areas[0].spaces[0].usageMonths===null");
   await editOffer();
   await until("document.querySelector('.space-mode[data-mode=internal] input')");
   await chooseMode('internal');
   await click('Lưu niêm yết');
   await until("!document.querySelector('.space-modes')&&!parkingTest.areas[0].spaces[0].isForSale");
   await evaluate("document.querySelector('a.space-back').click()");
   await until("!!document.querySelector('.parking-lot.active')&&!!document.querySelector('.published-map svg')");
   await click('Đặt giá cho tất cả ô');
   await until("!!document.querySelector('dialog[open] #parking-bulk-price')");
   await click('Áp dụng giá');
   await until("!!document.querySelector('dialog[open] .parking-price-error')");
   await enterPrice('#parking-bulk-price','9999999999999999999');
   assert.equal(await priceValue('#parking-bulk-price'),'9.999.999.999.999.999.999');
   await click('Áp dụng giá');
   assert.equal(await evaluate("parkingTest.requests.some(r=>r.method==='PUT'&&r.path.endsWith('/prices'))"),false);
   await enterPrice('#parking-bulk-price','828282828');
   assert.equal(await priceValue('#parking-bulk-price'),'828.282.828');
   await click('Áp dụng giá');
   await until("parkingTest.areas[0].spaces.slice(0,2).every(space=>space.priceVnd===828282828)&&parkingTest.areas[0].spaces[2].priceVnd===17000000&&!document.querySelector('dialog[open]')");
   assert.equal(await mapFrame(),originalFrame);
  }
  await evaluate("document.documentElement.classList.remove('dark');document.documentElement.dataset.theme='light'");
  const palette=await evaluate("['available','processing','sold'].map(state=>getComputedStyle(document.querySelector('.listing-'+state+' .parking-body')).fill)");
  assert.deepEqual(palette,['rgb(219, 234, 254)','rgb(254, 243, 199)','rgb(254, 226, 226)']);
  if(listingRole==='RESIDENT'){
   await send('Emulation.setDeviceMetricsOverride',{width:1180,height:900,deviceScaleFactor:1,mobile:false},session);
   await until("document.querySelector('.resident-parking').getBoundingClientRect().right<document.querySelector('.resident-floating-nav').getBoundingClientRect().left");
  }
  await send('Emulation.setDeviceMetricsOverride',{width:390,height:844,deviceScaleFactor:1,mobile:false},session);
  await until("document.documentElement.scrollWidth<=innerWidth+2");
  if(listingRole==='RESIDENT')assert.equal(await evaluate("document.querySelector('.resident-parking-info').getBoundingClientRect().top>=document.querySelector('.resident-parking-map').getBoundingClientRect().bottom"),true);
  if(listingRole==='MANAGER'){
   await evaluate("[...document.querySelectorAll('.parking-lot')].find(button=>button.textContent.includes('B2 bản nháp')).click()");
   await click('Xóa bản nháp');
   await click('Giữ bản nháp');
   assert.equal(await evaluate("parkingTest.areas.length"),2);
   await click('Xóa bản nháp');
   await click('Xác nhận xóa bản nháp');
   await until("document.querySelectorAll('.parking-lot').length===1");
   assert.equal(await evaluate("parkingTest.areas[0].name"),'Bãi đỗ B1');
  }
  console.log(JSON.stringify({passed:true,role:listingRole,accessibleSelection:true,lockedMap:true,legends:true,bulkPrices:listingRole==='MANAGER',draftDeletion:listingRole==='MANAGER',statusColors:palette,mobile:true}));return;
 }
 await until("!!document.querySelector('#parking-new')");await field('#parking-new','Bãi đỗ kiểm thử');await click('+ Tạo bãi đỗ');await until("!!document.querySelector('.parking-canvas svg')");
 if(publishFeedback){
  await click('Xuất bản sơ đồ');
  await until("document.querySelector('dialog[open]')?.innerText.includes('Còn 1 ô đỗ cần đối chiếu')");
  assert.ok(await evaluate("document.querySelector('dialog[open] .pf-dialog__primary').disabled"));
  assert.equal(await evaluate("parkingTest.requests.filter(r=>r.path.endsWith('/publish')).length"),0);
  await click('Về bản vẽ');
  await click('Xác nhận các ô đã đối chiếu');await click('Tôi đã kiểm tra');
  await until("document.querySelectorAll('.parking-canvas .needs-review').length===0");
  await click('Xuất bản sơ đồ');await click('Xuất bản');
  const reason='Ô đỗ P-005 và P-006 đang chồng lên nhau.';
  await until(`document.body.innerText.includes(${JSON.stringify(reason)})`);
  assert.ok(await evaluate(`document.querySelector('dialog[open] [role=alert]')?.textContent.includes(${JSON.stringify(reason)})`),'API reason must be visible in the active dialog');
  assert.ok(await evaluate("document.querySelector('dialog[open] .pf-dialog__primary').disabled"));
  assert.ok(await evaluate('parkingTest.areas[0].draft.shapes.length===2&&parkingTest.areas[0].published===null'));
  await click('Chọn ô bị chồng');
  await until("document.querySelectorAll('.kind-space.is-selected').length===2");
  await evaluate("[...document.querySelectorAll('.parking-canvas .kind-space')].at(-1).dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true}))");
  await click('Xóa');await until("document.querySelectorAll('.parking-canvas .kind-space').length===1");
  await click('Xuất bản sơ đồ');await click('Xuất bản');
  await until("!!document.querySelector('.published-map')");
  assert.equal(await evaluate('parkingTest.areas[0].published.shapes.length'),1);
  console.log(JSON.stringify({passed:true,unreviewedSpacesBlockedLocally:true,publishErrorVisible:true,republishAfterCorrection:true}));return;
 }
 const localReview=process.env.PARKING_LOCAL_REVIEW_ONLY==='1';
 const partialReview=localReview||publishAiPreview||process.env.PARKING_PARTIAL_REVIEW_ONLY==='1';
 if(partialReview||process.env.PARKING_OVERLAP_REVIEW_ONLY==='1'){
  const actualLocal=localReview&&sourceFixture;
  const localKind=sourceFixture?.shapes.find(shape=>shape.kind==='CROSSWALK')?.kind||sourceFixture?.shapes.find(shape=>shape.kind!=='TRACE')?.kind;
  const selector=actualLocal?`.kind-${localKind.toLowerCase()}`:partialReview?'.kind-rect':'.kind-space';
  await evaluate(`parkingTest.recognitionFailure='${localReview?'local':partialReview?'partial':'overlap'}';document.querySelector('.parking-import').open=true`);
  const fixture=path.join(profile,'parking.png');
  fs.writeFileSync(fixture,Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/l9sAAAAASUVORK5CYII=','base64'));
  const doc=await send('DOM.getDocument',{},session);
  const input=await send('DOM.querySelector',{nodeId:doc.root.nodeId,selector:'.parking-import input[type=file]'},session);
  await send('DOM.setFileInputFiles',{nodeId:input.nodeId,files:[fixture]},session);
  await click('Tải tệp và nhận diện');
  if(localReview){
   await until("!document.querySelector('dialog[open]')&&document.querySelector('.parking-notice[role=status]')?.textContent.includes('trực tiếp từ nét ảnh')");
  }else{
   await until("document.querySelector('dialog[open]')?.textContent.includes('Cần kiểm tra')");
   assert.equal(await evaluate(`document.querySelectorAll('${selector}').length`),0);
   await click('Mở bản AI để chỉnh');
  }
  await until(actualLocal?`document.querySelectorAll('.parking-canvas .parking-shape').length===${sourceFixture.shapes.length}`:partialReview?"document.querySelectorAll('.kind-rect').length===1":"document.querySelectorAll('.kind-space.has-source-issue').length===2");
  assert.equal(await evaluate("parkingTest.areas[0].draft.shapes.length"),0);
  if(actualLocal){
   for(const kind of new Set(sourceFixture.shapes.map(shape=>shape.kind)))
    assert.equal(await evaluate(`document.querySelectorAll('.kind-${kind.toLowerCase()}').length`),sourceFixture.shapes.filter(shape=>shape.kind===kind).length);
   const expectedNotes=sourceFixture.shapes.filter(shape=>shape.kind==='LABEL').map(shape=>shape.label).sort();
   const visibleNotes=await evaluate("[...document.querySelectorAll('.kind-label text')].filter(label=>getComputedStyle(label).visibility==='visible'&&Number(label.getAttribute('font-size'))*Math.hypot(label.getScreenCTM().a,label.getScreenCTM().b)>10).map(label=>label.textContent).sort()");
   assert.deepEqual(visibleNotes,expectedNotes);
   if(process.env.PARKING_SCREENSHOT_DIR){
    fs.mkdirSync(process.env.PARKING_SCREENSHOT_DIR,{recursive:true});
    const screenshot=await send('Page.captureScreenshot',{format:'png'},session);
    fs.writeFileSync(path.join(process.env.PARKING_SCREENSHOT_DIR,'editor.png'),Buffer.from(screenshot.data,'base64'));
   }
   await evaluate(`document.querySelector('${selector}').dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true}))`);
   await until(`!!document.querySelector('${selector}.is-selected')`);
  }else if(partialReview){
   await evaluate("(()=>{const body=document.querySelector('.kind-rect .parking-body'),r=body.getBoundingClientRect();body.dispatchEvent(new PointerEvent('pointerdown',{button:0,bubbles:true,clientX:r.x+r.width/2,clientY:r.y+r.height/2}));})()");
   await until("!!document.querySelector('.kind-rect.is-selected')");
  }else{
   await click('Chọn đối tượng cần kiểm tra');await until("document.querySelectorAll('.kind-space.is-selected').length===2");
  }
  await click('Xuất bản sơ đồ');
  if(publishAiPreview){
   await until("document.querySelector('dialog[open]')?.innerText.includes('Còn 1 ô đỗ cần đối chiếu')");
   assert.ok(await evaluate("document.querySelector('dialog[open] .pf-dialog__primary').disabled"));
   await click('Về bản vẽ');
   await click('Xác nhận các ô đã đối chiếu');await click('Tôi đã kiểm tra');
   await until("document.querySelectorAll('.parking-canvas .needs-review').length===0");
   await click('Xuất bản sơ đồ');
   assert.ok(await evaluate("[...document.querySelectorAll('dialog[open] button')].some(button=>button.textContent.trim()==='Lưu nháp và xuất bản'&&!button.disabled)"),'An editable AI preview should offer an explicit save-and-publish confirmation');
   assert.equal(await evaluate("parkingTest.requests.some(r=>r.path.endsWith('/publish')||r.path.endsWith('/draft'))"),false);
   await click('Lưu nháp và xuất bản');
   await until("!!document.querySelector('.published-map')");
   const calls=await evaluate("parkingTest.requests.filter(r=>r.path.endsWith('/publish')||r.path.endsWith('/draft')).map(r=>[r.method,r.path.split('/').at(-1)])");
   assert.deepEqual(calls,[['PUT','draft'],['POST','publish']]);
   assert.deepEqual(await evaluate("parkingTest.areas[0].published.shapes.map(shape=>[shape.kind,shape.needsReview??false])"),[['RECT',false],['SPACE',false]]);
   console.log(JSON.stringify({passed:true,aiPreviewSavedAndPublished:true}));return;
  }
  await until("!!document.querySelector('dialog[open]')");
  await click(await evaluate("document.querySelector('dialog[open] .pf-dialog__secondary').textContent.trim()"));
  assert.equal(await evaluate("parkingTest.requests.some(r=>r.path.endsWith('/publish')||r.path.endsWith('/draft'))"),false);
  await click('Về bản nháp đã lưu');await until(`document.querySelectorAll('${selector}').length===0`);
  console.log(JSON.stringify({passed:true,localReview,partialReview,resultSelectable:true,publishBlocked:true,savedDraftPreserved:true}));return;
 }
 if(process.env.PARKING_REMOVE_PUBLISHED_ONLY==='1'){
  await evaluate(`(()=>{
   const area=parkingTest.areas[0],id=crypto.randomUUID();
   area.draft.shapes=[{id,kind:'SPACE',label:'P-001',x:100,y:100,width:100,height:180,rotation:0}];
   area.published=structuredClone(area.draft);area.publishedAt=new Date().toISOString();
   area.spaces=[{id,status:'IN_USE'}];
   document.querySelector('button[aria-label="Về màn hình quản lý"]').click();
  })()`);
  await until("!!document.querySelector('.parking-map .kind-space')");
  await click('Xóa sơ đồ đã xuất bản');await until("!!document.querySelector('dialog[open]')");
  await click('Hủy');await until("!document.querySelector('dialog[open]')");
  assert.equal(await evaluate("parkingTest.requests.filter(r=>r.method==='DELETE').length"),0);

  await click('Xóa sơ đồ đã xuất bản');await until("!!document.querySelector('dialog[open]')");
  await click('Xóa sơ đồ');await until("document.querySelector('.parking-notice.is-error')?.textContent.includes('về Trống')");
  assert.ok(await evaluate("!!document.querySelector('.parking-map .kind-space')"));

  await evaluate("parkingTest.areas[0].spaces[0].status='AVAILABLE'");
  await click('Tải lại');await click('Xóa sơ đồ đã xuất bản');await until("!!document.querySelector('dialog[open]')");
  await click('Xóa sơ đồ');await until("document.querySelector('.parking-notice[role=status]')?.textContent.includes('Đã xóa sơ đồ')");
  assert.ok(await evaluate("!document.querySelector('.parking-map')&&document.querySelector('.parking-lot.active').textContent.includes('Chưa xuất bản sơ đồ')"));
  await click('Mở trình vẽ');await until("!!document.querySelector('.parking-studio-editor .kind-space')");
  console.log(JSON.stringify({passed:true,cancellationPreservedDrawing:true,conflictShown:true,removedDrawing:true,draftPreserved:true}));return;
 }
 if(process.env.PARKING_GUIDES_ONLY==='1'){
  const clientPoints=async(a,b)=>evaluate(`(()=>{const m=document.querySelector('.parking-canvas svg').getScreenCTM(),a=new DOMPoint(${a.x},${a.y}).matrixTransform(m),b=new DOMPoint(${b.x},${b.y}).matrixTransform(m);return {a:{x:a.x,y:a.y},b:{x:b.x,y:b.y}}})()`);
  let held;const begin=async(a,b,alt=false)=>{held={...(await clientPoints(a,b)),modifiers:alt?1:0};await send('Input.dispatchMouseEvent',{type:'mousePressed',button:'left',buttons:1,clickCount:1,modifiers:held.modifiers,...held.a},session);await send('Input.dispatchMouseEvent',{type:'mouseMoved',buttons:1,modifiers:held.modifiers,...held.b},session);await wait(100);};const release=async()=>{await send('Input.dispatchMouseEvent',{type:'mouseReleased',button:'left',buttons:0,clickCount:1,modifiers:held.modifiers,...held.b},session);await wait(120);};const drag=async(a,b,alt=false)=>{await begin(a,b,alt);await release();};
  const yOf=selector=>evaluate(`Number(document.querySelector(${JSON.stringify(selector)}).getAttribute('y'))`);
  assert.equal(await evaluate("document.querySelector('[aria-label=\"Căn thông minh\"]').getAttribute('aria-pressed')"),'true');
  await click('Vật cản chữ nhật');await drag({x:100,y:100},{x:200,y:300},true);await click('Vật cản chữ nhật');await drag({x:800,y:130},{x:900,y:330},true);await until("document.querySelectorAll('.kind-wall').length===2");
  await begin({x:850,y:230},{x:850,y:203});assert.ok(await evaluate("[...document.querySelectorAll('.parking-alignment-guide')].some(g=>g.dataset.axis==='y'&&Number(g.dataset.position)===100)"),'Dashed horizontal guide spans the two walls');assert.ok(Math.abs(await evaluate("Number([...document.querySelectorAll('.kind-wall .parking-body')][1].getAttribute('y'))")-100)<.001);assert.ok(await evaluate("[...document.querySelectorAll('.parking-smart-distance text')].some(t=>t.textContent==='6 m')"),'Gap is shown in metres while dragging');
  for(const dark of[false,true]){await evaluate(`document.documentElement.dataset.theme='${dark?'dark':'light'}';document.documentElement.classList.toggle('dark',${dark})`);await wait(220);const shot=await send('Page.captureScreenshot',{format:'png',captureBeyondViewport:true},session);fs.writeFileSync(path.join(os.tmpdir(),`propflow-parking-smart-guides-${dark?'dark':'light'}.png`),Buffer.from(shot.data,'base64'));}
  await release();await until("!document.querySelector('.parking-smart-guides')");await click('↶ Hoàn tác');await until("[...document.querySelectorAll('.kind-wall .parking-body')][1].getAttribute('y')==='130'");
  await begin({x:850,y:230},{x:850,y:203},true);assert.equal(await evaluate("document.querySelectorAll('.parking-smart-guides').length"),0);assert.ok(Math.abs(await evaluate("Number([...document.querySelectorAll('.kind-wall .parking-body')][1].getAttribute('y'))")-103)<.001,'Alt bypasses guides and grid');await release();await click('↶ Hoàn tác');
  await click('Căn thông minh');await begin({x:850,y:230},{x:850,y:206});assert.equal(await evaluate("document.querySelectorAll('.parking-smart-guides').length"),0);assert.equal(await evaluate("Number([...document.querySelectorAll('.kind-wall .parking-body')][1].getAttribute('y'))"),110);await release();await click('↶ Hoàn tác');await click('Căn thông minh');
  await click('Chữ nhật');await drag({x:450,y:100},{x:550,y:300},true);await begin({x:500,y:200},{x:503,y:200});assert.ok(Math.abs(await evaluate("Number(document.querySelector('.kind-rect .parking-body').getAttribute('x'))")-450)<.001);assert.ok(await evaluate("[...document.querySelectorAll('.parking-smart-distance.is-equal text')].filter(t=>t.textContent==='2,5 m =').length===2"),'Equal gaps are highlighted on both sides');await release();
  await evaluate("document.querySelector('.kind-rect').dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true}));document.querySelectorAll('.kind-wall')[1].dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',shiftKey:true,bubbles:true}))");await until("document.querySelectorAll('.is-selected').length===2");await begin({x:500,y:200},{x:500,y:174});assert.ok(await evaluate("document.querySelectorAll('.parking-alignment-guide').length>0"));assert.ok(Math.abs(await yOf('.kind-rect .parking-body')-70)<.001);assert.ok(Math.abs(await evaluate("Number([...document.querySelectorAll('.kind-wall .parking-body')][1].getAttribute('y'))")-100)<.001);await release();await click('Lưu nháp');await until("!document.querySelector('.parking-progress')");assert.ok(Math.abs(await evaluate("parkingTest.areas[0].draft.shapes.find(s=>s.kind==='RECT').y")-70)<.001);await evaluate("document.querySelector('.parking-back').click()");await until("!!document.querySelector('.app-header')");await click('Chỉnh sửa sơ đồ');await until("document.querySelectorAll('.parking-canvas [data-id]').length===3");assert.ok(Math.abs(await yOf('.kind-rect .parking-body')-70)<.001);
  console.log(JSON.stringify({passed:true,liveAlignment:true,liveMetres:true,altBypass:true,toggleGuides:true,equalGaps:true,groupSnap:true,undo:true,persists:true}));return;
 }
 await click('Căn thông minh');
 if(process.env.PARKING_MANUAL_ONLY==='1'||process.env.PARKING_SYMBOLS_ONLY==='1'){
  assert.ok(await evaluate("location.pathname.endsWith('/editor')"),'Editing has its own route');
  assert.equal(await evaluate("document.querySelectorAll('.app-shell,.app-header,nav,footer,.parking-lots').length"),0,'Studio has no application header, navigation, footer or lot list');
  const workspace=await evaluate("(()=>{const b=document.querySelector('.parking-canvas').getBoundingClientRect();return {height:b.height,bodyScroll:document.documentElement.scrollHeight-innerHeight}})()");assert.ok(workspace.height>500&&workspace.bodyScroll<=2,'Canvas occupies the viewport without page scrolling');
  const gesture=async(a,b)=>{await evaluate("document.querySelector('.parking-canvas').scrollIntoView({block:'center',behavior:'instant'})");await wait(80);const p=await evaluate(`(()=>{const m=document.querySelector('.parking-canvas svg').getScreenCTM(),a=new DOMPoint(${a.x},${a.y}).matrixTransform(m),b=new DOMPoint(${b.x},${b.y}).matrixTransform(m);return {a:{x:a.x,y:a.y},b:{x:b.x,y:b.y}}})()`);await send('Input.dispatchMouseEvent',{type:'mousePressed',button:'left',buttons:1,clickCount:1,...p.a},session);await send('Input.dispatchMouseEvent',{type:'mouseMoved',buttons:1,...p.b},session);await send('Input.dispatchMouseEvent',{type:'mouseReleased',button:'left',buttons:0,clickCount:1,...p.b},session);};
  if(process.env.PARKING_SYMBOLS_ONLY==='1'){
   const symbols=[
    ['CROSSWALK','Vạch qua đường','path'],['SIDEWALK','Lối đi bộ / vỉa hè','rect'],
    ['TRAFFIC_ARROW','Mũi tên lưu thông','path'],['DASHED_LINE','Vạch đứt nét','path'],['TRAFFIC_SIGN','Biển báo','ellipse'],
    ['ROUNDABOUT','Vòng xuyến','ellipse'],['NO_PARKING','Vùng cấm đỗ','rect'],['WHEEL_STOP','Gờ chặn bánh','path'],
    ['PILLAR','Cột kết cấu','rect'],['GREEN_ISLAND','Đảo / dải cây xanh','rect'],['TREE','Cây bóng mát','ellipse'],
    ['BARRIER','Thanh chắn barie','path'],['GUARD_BOOTH','Chốt bảo vệ','path'],['RAMP','Dốc lên / xuống','rect'],
    ['STAIRS','Thang bộ','path'],['ELEVATOR','Thang máy','path'],['LIGHT','Đèn chiếu sáng','ellipse']
   ];
   for(const [index,[kind,label,tag]] of symbols.entries()){
    await click(label);
    const x=100+(index%6)*210,y=110+Math.floor(index/6)*245;
    await gesture({x,y},{x:x+140,y:y+100});
    const selector=`.kind-${kind.toLowerCase()}.is-selected .parking-body`;
    await until(`document.querySelector('${selector}')?.localName==='${tag}'`);
   }
   await click('Lưu nháp');
   await until(`parkingTest.areas[0].draft.shapes.length===${symbols.length}`);
   assert.deepEqual(await evaluate('parkingTest.areas[0].draft.shapes.map(s=>s.kind)'),symbols.map(([kind])=>kind));
   assert.equal(await evaluate("parkingTest.areas[0].draft.shapes.find(s=>s.kind==='DASHED_LINE').controlPoints.length"),2);
   await click('Xuất bản sơ đồ');await until("!!document.querySelector('dialog[open]')");await click('Xuất bản');
   await until(`parkingTest.areas[0].published?.shapes.length===${symbols.length}`);
   assert.equal(await evaluate('parkingTest.areas[0].spaces.length'),0);
   console.log(JSON.stringify({passed:true,editableSymbols:symbols.length,published:true,managedSpaces:0}));return;
  }
  const tools=[['Đường thẳng','LINE',80,100,300,100],['Đường cong','CURVE',400,180,620,180],['Chữ nhật','RECT',700,80,920,220],['Hình vuông','SQUARE',1000,80,1160,220],['Phân cách chữ T','DIVIDER',180,320,280,470],['Vật cản chữ nhật','WALL',400,300,620,470],['Vật cản vuông','WALL_SQUARE',720,320,850,450],['Vật cản tròn','WALL_CIRCLE',1000,320,1140,450],['Lối vào','ENTRANCE',120,620,310,710],['Lối ra','EXIT',430,620,620,710],['Cổng','GATE',750,580,1000,730]];
  let count=0;for(const [name,kind,x,y,ex,ey] of tools){await click(name);await gesture({x,y},{x:ex,y:ey});count++;await until(`document.querySelectorAll('.parking-canvas [data-id]').length===${count}`);assert.equal(await evaluate(`document.querySelectorAll('.parking-canvas .kind-${kind.toLowerCase()}').length`),1);}
  const shiftPick=async(kind,shift=true)=>{const p=await evaluate(`(()=>{const b=document.querySelector('.parking-canvas .kind-${kind} .parking-body'),r=b.getBBox(),p=new DOMPoint(r.x+r.width/2,r.y+r.height/2).matrixTransform(b.getScreenCTM());return {x:p.x,y:p.y}})()`);await send('Input.dispatchMouseEvent',{type:'mousePressed',button:'left',buttons:1,clickCount:1,modifiers:shift?8:0,...p},session);await send('Input.dispatchMouseEvent',{type:'mouseReleased',button:'left',buttons:0,clickCount:1,modifiers:shift?8:0,...p},session);};
  const bodies=()=>evaluate("[...document.querySelectorAll('.parking-canvas [data-id]')].map(g=>({id:g.dataset.id,body:g.querySelector('.parking-body').outerHTML}))");
  const fullGeometry=()=>evaluate("[...document.querySelectorAll('.parking-canvas [data-id]')].map(g=>({id:g.dataset.id,transform:g.getAttribute('transform'),body:g.querySelector('.parking-body').outerHTML}))");
  const beforeRotation=await fullGeometry();await click('Chọn vùng');await gesture({x:50,y:50},{x:1180,y:750});await until("document.querySelectorAll('.is-selected').length===11");await click('180°');await until("[...document.querySelectorAll('.parking-canvas [data-id]')].every(g=>g.getAttribute('transform').startsWith('rotate(180 '))");const afterRotation=await fullGeometry();await click('↶ Hoàn tác');await until("document.querySelectorAll('.is-selected').length===0");assert.deepEqual(await fullGeometry(),beforeRotation);await click('↷ Làm lại');assert.deepEqual(await fullGeometry(),afterRotation);await click('↶ Hoàn tác');await until("document.querySelectorAll('.is-selected').length===0");
  await click('Chọn vùng');await gesture({x:50,y:50},{x:1180,y:750});await until("document.querySelectorAll('.is-selected').length===11");await field('#parking-group-angle','37.5');await click('Xoay nhóm');await until("[...document.querySelectorAll('.parking-canvas [data-id]')].every(g=>g.getAttribute('transform').startsWith('rotate(37.5 '))");await click('↶ Hoàn tác');await until("document.querySelectorAll('.is-selected').length===0");assert.deepEqual(await fullGeometry(),beforeRotation);
  await click('Chọn vùng');await gesture({x:60,y:60},{x:950,y:250});await until("document.querySelectorAll('.is-selected').length===3");const rotationHandle=await evaluate("(()=>{const h=document.querySelector('[data-group-rotate]'),p=document.querySelector('.parking-group-pivot');return {x:+h.getAttribute('cx'),y:+h.getAttribute('cy'),cx:+p.getAttribute('cx'),cy:+p.getAttribute('cy')}})()");await gesture(rotationHandle,{x:rotationHandle.cx+rotationHandle.cy-rotationHandle.y,y:rotationHandle.cy});await until("[...document.querySelectorAll('.is-selected')].every(g=>g.getAttribute('transform').startsWith('rotate(90 '))");assert.equal(await evaluate("[...document.querySelectorAll('.parking-canvas [data-id]')].filter(g=>!g.getAttribute('transform').startsWith('rotate(0 ')).length"),3,'Rotation handle changes only the selected group');await click('↶ Hoàn tác');await until("document.querySelectorAll('.is-selected').length===0");assert.deepEqual(await fullGeometry(),beforeRotation);
  await click('Chọn vùng');await gesture({x:60,y:60},{x:950,y:250});await until("document.querySelectorAll('.is-selected').length===3");await evaluate("document.querySelector('[data-group-rotate]').focus({preventScroll:true})");await send('Input.dispatchKeyEvent',{type:'keyDown',key:'ArrowRight',code:'ArrowRight',windowsVirtualKeyCode:39,modifiers:8},session);await send('Input.dispatchKeyEvent',{type:'keyUp',key:'ArrowRight',code:'ArrowRight',windowsVirtualKeyCode:39,modifiers:8},session);await until("[...document.querySelectorAll('.is-selected')].every(g=>g.getAttribute('transform').startsWith('rotate(15 '))");await click('↶ Hoàn tác');await until("document.querySelectorAll('.is-selected').length===0");assert.deepEqual(await fullGeometry(),beforeRotation);
  const beforeSpacing=await bodies();await shiftPick('rect',false);await shiftPick('square');await until("document.querySelectorAll('.parking-canvas .is-selected').length===2");
  assert.equal(await evaluate("document.querySelector('.parking-gap').dataset.gap"),'80');assert.equal(await evaluate("[...document.querySelectorAll('.parking-spacing-controls button')].find(b=>b.textContent.trim()==='Giãn đều').disabled"),true);
  await gesture({x:810,y:150},{x:910,y:170});const shiftMoved=await bodies();assert.equal(shiftMoved.filter(s=>beforeSpacing.find(o=>o.id===s.id).body!==s.body).length,2,'Shift-selected pair moves together');await click('↶ Hoàn tác');await until("document.querySelectorAll('.parking-canvas .is-selected').length===0");assert.deepEqual(await bodies(),beforeSpacing);
  await shiftPick('rect',false);await shiftPick('square');await until("document.querySelectorAll('.parking-canvas .is-selected').length===2");await field('#parking-spacing-gap','0.3');await click('Áp dụng khe hở');await until("Math.abs(Number(document.querySelector('.parking-gap')?.dataset.gap)-30)<0.001");assert.match(await evaluate("document.querySelector('.parking-spacing-summary').textContent"),/0,3.*m/);await click('↶ Hoàn tác');await until("document.querySelectorAll('.parking-canvas .is-selected').length===0");assert.deepEqual(await bodies(),beforeSpacing);
  await shiftPick('line',false);await shiftPick('rect');await shiftPick('square');await until("document.querySelectorAll('.parking-canvas .is-selected').length===3");await shiftPick('square');await until("document.querySelectorAll('.parking-canvas .is-selected').length===2");await shiftPick('square');await until("document.querySelectorAll('.parking-canvas .is-selected').length===3");
  await click('Cùng hàng');await until("document.querySelector('.parking-canvas .kind-line .parking-body').getAttribute('d').includes(' 80L')");await click('↶ Hoàn tác');await until("document.querySelectorAll('.parking-canvas .is-selected').length===0");assert.deepEqual(await bodies(),beforeSpacing);
  await shiftPick('line',false);await shiftPick('rect');await shiftPick('square');await until("document.querySelectorAll('.parking-canvas .is-selected').length===3");await click('Giãn đều');await until("[...document.querySelectorAll('.parking-gap')].every(g=>Math.abs(Number(g.dataset.gap)-240)<0.001)");assert.match(await evaluate("document.querySelector('.parking-spacing-summary').textContent"),/Các khe hở bằng nhau/);
  for(const dark of [false,true]){await evaluate(`document.documentElement.dataset.theme='${dark?'dark':'light'}';document.documentElement.classList.toggle('dark',${dark})`);await wait(100);const shot=await send('Page.captureScreenshot',{format:'png',captureBeyondViewport:true},session);fs.writeFileSync(path.join(os.tmpdir(),`propflow-parking-spacing-${dark?'dark':'light'}.png`),Buffer.from(shot.data,'base64'));}
  for(const width of [820,390]){await send('Emulation.setDeviceMetricsOverride',{width,height:1000,deviceScaleFactor:1,mobile:false},session);await wait(120);await click('Thuộc tính');assert.ok(await evaluate("(()=>{const panel=document.querySelector('.parking-spacing-controls');return panel.getBoundingClientRect().width>200&&panel.scrollWidth<=panel.clientWidth+1&&document.documentElement.scrollWidth<=innerWidth+2&&document.querySelectorAll('.parking-gap').length===2})()"),'Spacing controls and measurements remain available on narrow screens');const shot=await send('Page.captureScreenshot',{format:'png',captureBeyondViewport:true},session);fs.writeFileSync(path.join(os.tmpdir(),`propflow-parking-spacing-${width}.png`),Buffer.from(shot.data,'base64'));await evaluate("document.querySelector('[aria-label=\"Đóng thuộc tính\"]').click()");}
  await send('Emulation.setDeviceMetricsOverride',{width:1440,height:1000,deviceScaleFactor:1,mobile:false},session);await wait(120);
  await click('Dọc');await until("document.querySelector('.parking-spacing-summary').textContent.startsWith('Dọc:')");await click('Ngang');await click('↶ Hoàn tác');await until("document.querySelectorAll('.parking-canvas .is-selected').length===0");assert.deepEqual(await bodies(),beforeSpacing);
  const snapshotRegion=await evaluate("[...document.querySelectorAll('.parking-canvas [data-id]')].map(g=>({id:g.dataset.id,body:g.querySelector('.parking-body').outerHTML}))");
  await click('Lưu nháp');await until("!document.querySelector('.parking-progress')");
  await click('Chọn vùng');await gesture({x:60,y:60},{x:950,y:250});await until("document.querySelectorAll('.parking-canvas .is-selected').length===3");await until("!!document.querySelector('.parking-region-actions')");
  assert.equal(await evaluate("document.querySelectorAll('.parking-save-dot.is-dirty').length"),0,'Selecting does not alter the saved drawing');
  assert.deepEqual(await evaluate("[...document.querySelectorAll('.parking-canvas .is-selected')].map(g=>g.classList.contains('kind-line')?'LINE':g.classList.contains('kind-curve')?'CURVE':'RECT').sort()"),['CURVE','LINE','RECT']);
  const shortcut=async(key,code)=>{await evaluate("document.querySelector('.parking-canvas svg').focus({preventScroll:true})");await send('Input.dispatchKeyEvent',{type:'keyDown',key,code:'Key'+key.toUpperCase(),windowsVirtualKeyCode:code,modifiers:2},session);await send('Input.dispatchKeyEvent',{type:'keyUp',key,code:'Key'+key.toUpperCase(),windowsVirtualKeyCode:code,modifiers:2},session);};
  await click('Sao chép');await until("document.querySelector('.parking-clipboard-status').textContent.includes('3')");assert.equal(await evaluate("document.querySelectorAll('.parking-save-dot.is-dirty').length"),0,'Copy leaves draft and history untouched');
  await shortcut('v',86);await until("document.querySelectorAll('.parking-canvas [data-id]').length===14");await until("document.querySelectorAll('.parking-canvas .is-selected').length===3");
  const pasted=await evaluate("[...document.querySelectorAll('.parking-canvas .is-selected')].map(g=>({id:g.dataset.id,x:Number(g.querySelector('.parking-body').getAttribute('x')||0),body:g.querySelector('.parking-body').outerHTML}))");assert.ok(pasted.every(s=>!snapshotRegion.some(o=>o.id===s.id)),'Pasted IDs are new');
  const groupBefore=await evaluate("[...document.querySelectorAll('.parking-canvas .is-selected')].map(g=>({id:g.dataset.id,body:g.querySelector('.parking-body').outerHTML}))");
  const linePosition=await evaluate("(()=>{const p=document.querySelector('.parking-canvas .is-selected.kind-line .parking-body'),n=p.getPointAtLength(p.getTotalLength()/2);return {x:n.x,y:n.y}})()");await gesture(linePosition,{x:linePosition.x+100,y:linePosition.y+100});
  const groupAfter=await evaluate("[...document.querySelectorAll('.parking-canvas .is-selected')].map(g=>({id:g.dataset.id,body:g.querySelector('.parking-body').outerHTML}))");assert.equal(groupAfter.length,3);assert.ok(groupAfter.every(s=>groupBefore.find(o=>o.id===s.id)?.body!==s.body),'Dragging one selected member moves every pasted object');
  await click('↶ Hoàn tác');await until("document.querySelectorAll('.parking-canvas [data-id]').length===14");assert.deepEqual(await evaluate(`[...document.querySelectorAll('.parking-canvas [data-id]')].filter(g=>${JSON.stringify(groupBefore.map(s=>s.id))}.includes(g.dataset.id)).map(g=>({id:g.dataset.id,body:g.querySelector('.parking-body').outerHTML}))`),groupBefore,'Undo restores the entire moved group');
  await click('↶ Hoàn tác');await until("document.querySelectorAll('.parking-canvas [data-id]').length===11");await shortcut('v',86);await until("document.querySelectorAll('.parking-canvas [data-id]').length===14");await click('↶ Hoàn tác');await until("document.querySelectorAll('.parking-canvas [data-id]').length===11");
  await click('Chọn vùng');await gesture({x:60,y:60},{x:950,y:250});await until("document.querySelectorAll('.parking-canvas .is-selected').length===3");await shortcut('c',67);await shortcut('d',68);await until("document.querySelectorAll('.parking-canvas [data-id]').length===14");await click('↶ Hoàn tác');await until("document.querySelectorAll('.parking-canvas [data-id]').length===11");
  await click('Chọn vùng');await gesture({x:60,y:60},{x:950,y:250});await until("document.querySelectorAll('.parking-canvas .is-selected').length===3");
  await click('Xóa vùng đã chọn');await until("document.querySelectorAll('.parking-canvas [data-id]').length===8");await click('↶ Hoàn tác');await until("document.querySelectorAll('.parking-canvas [data-id]').length===11");assert.deepEqual(await evaluate("[...document.querySelectorAll('.parking-canvas [data-id]')].map(g=>({id:g.dataset.id,body:g.querySelector('.parking-body').outerHTML}))"),snapshotRegion);
  await click('↷ Làm lại');await until("document.querySelectorAll('.parking-canvas [data-id]').length===8");await click('↶ Hoàn tác');await until("document.querySelectorAll('.parking-canvas [data-id]').length===11");
  await click('Chọn vùng');await gesture({x:950,y:250},{x:60,y:60});await until("document.querySelectorAll('.parking-canvas .is-selected').length===3");await send('Input.dispatchKeyEvent',{type:'keyDown',key:'Delete',code:'Delete',windowsVirtualKeyCode:46},session);await send('Input.dispatchKeyEvent',{type:'keyUp',key:'Delete',code:'Delete',windowsVirtualKeyCode:46},session);await until("document.querySelectorAll('.parking-canvas [data-id]').length===8");await click('↶ Hoàn tác');await until("document.querySelectorAll('.parking-canvas [data-id]').length===11");
  await click('Chọn vùng');await gesture({x:690,y:70},{x:800,y:230});assert.equal(await evaluate("document.querySelectorAll('.parking-canvas .is-selected').length"),0,'A region crossing only part of a rectangle leaves it alone');
  await gesture({x:60,y:60},{x:950,y:250});await until("document.querySelectorAll('.parking-canvas .is-selected').length===3");await send('Input.dispatchKeyEvent',{type:'keyDown',key:'Escape',code:'Escape',windowsVirtualKeyCode:27},session);await until("document.querySelectorAll('.parking-canvas .is-selected').length===0");await click('Chọn');
  await until("[...document.querySelectorAll('.parking-toolbar button')].some(b=>b.innerText.trim()==='Chọn'&&b.classList.contains('active'))");
  await evaluate("document.querySelector('.parking-canvas .kind-curve').dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true}))");
  const curveBefore=await evaluate("document.querySelector('.kind-curve .parking-body').getAttribute('d')");
  const control=await evaluate("(()=>{const p=document.querySelector('.kind-curve [data-control=\"1\"]');return {x:+p.getAttribute('cx'),y:+p.getAttribute('cy')}})()");await gesture(control,{x:control.x,y:50});
  assert.notEqual(await evaluate("document.querySelector('.kind-curve .parking-body').getAttribute('d')"),curveBefore);
  await evaluate("document.querySelector('.parking-canvas .kind-divider').dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true}))");
  const tail=await evaluate("(()=>{const p=document.querySelector('.kind-divider [data-tail]');return {x:+p.getAttribute('cx'),y:+p.getAttribute('cy')}})()");await gesture(tail,{x:tail.x,y:520});assert.match(await evaluate("document.querySelector('.kind-divider .parking-body').getAttribute('d')"),/V520/);
  const rotation=await evaluate("(()=>{const p=document.querySelector('.kind-divider [data-rotate]');return {x:+p.getAttribute('cx'),y:+p.getAttribute('cy')}})()");await gesture(rotation,{x:380,y:420});assert.match(await evaluate("document.querySelector('.kind-divider').getAttribute('transform')"),/rotate\(90 /);
  await field('#parking-shape-rotation','360');await click('Áp dụng thay đổi');assert.match(await evaluate("document.querySelector('.kind-divider').getAttribute('transform')"),/rotate\(0 /);
  await click('Nhân bản');await until("document.querySelectorAll('.kind-divider').length===2");await click('↶ Hoàn tác');await until("document.querySelectorAll('.kind-divider').length===1");
  await evaluate("document.querySelector('.parking-back').click()");await until("!!document.querySelector('dialog[open]')");await click('Ở lại');assert.ok(await evaluate("location.pathname.endsWith('/editor')"));
  assert.ok(await evaluate("document.querySelector('.parking-studio-bar').getBoundingClientRect().top>=0"),'Tool actions stay visible after drawing and closing a dialog');
  for(const width of[1440,820,390]){await send('Emulation.setDeviceMetricsOverride',{width,height:1000,deviceScaleFactor:1,mobile:false},session);for(const dark of[false,true]){
    await evaluate(`document.documentElement.classList.toggle('dark',${dark});document.documentElement.dataset.theme='${dark?'dark':'light'}'`);await wait(120);
    const studio=await evaluate("(()=>{const c=document.querySelector('.parking-canvas').getBoundingClientRect(),bar=document.querySelector('.parking-studio-bar').getBoundingClientRect(),bottom=document.querySelector('.parking-stage-controls').getBoundingClientRect();return {width:c.width,height:c.height,barTop:bar.top,bottom:bottom.bottom,viewport:innerHeight,overflow:document.documentElement.scrollWidth>innerWidth+2,chrome:document.querySelectorAll('.app-shell,.app-header,nav,footer').length}})()");assert.ok(studio.height>500&&studio.width>240&&studio.barTop>=0&&studio.bottom<=studio.viewport+1&&!studio.overflow&&studio.chrome===0,JSON.stringify(studio));
    if(width<=1100){await click('Thuộc tính');assert.ok(await evaluate("(()=>{const p=document.querySelector('.parking-studio-inspector').getBoundingClientRect();return p.width>200&&p.left>=58&&p.right<=innerWidth})()"));await evaluate("document.querySelector('[aria-label=\"Đóng thuộc tính\"]').click()");await wait(100);}
    const editorShot=await send('Page.captureScreenshot',{format:'png',captureBeyondViewport:true},session);fs.writeFileSync(path.join(os.tmpdir(),`propflow-parking-studio-editor-${width}-${dark?'dark':'light'}.png`),Buffer.from(editorShot.data,'base64'));
  }}await send('Emulation.setDeviceMetricsOverride',{width:1440,height:1000,deviceScaleFactor:1,mobile:false},session);
  await click('Lưu nháp');await until("!document.querySelector('.parking-progress')");const saved=await evaluate('parkingTest.areas[0].draft');assert.equal(saved.shapes.length,11);assert.equal(saved.shapes.find(s=>s.kind==='CURVE').controlPoints.length,3);assert.equal(saved.shapes.find(s=>s.kind==='DIVIDER').height,200);assert.equal(saved.shapes.find(s=>s.kind==='WALL_CIRCLE').width,saved.shapes.find(s=>s.kind==='WALL_CIRCLE').height);
  await click('Xuất bản sơ đồ');await until("!!document.querySelector('dialog[open]')");await click('Xuất bản');await until("!!document.querySelector('.parking-stats')");assert.equal(await evaluate('parkingTest.areas[0].published.shapes.length'),11);assert.equal(await evaluate('parkingTest.areas[0].spaces.length'),0);
  const checks=[];for(const width of[1440,820,390]){await send('Emulation.setDeviceMetricsOverride',{width,height:1000,deviceScaleFactor:1,mobile:false},session);for(const dark of[false,true]){await evaluate(`document.documentElement.classList.toggle('dark',${dark});document.documentElement.dataset.theme='${dark?'dark':'light'}';document.querySelector('.app-shell')?.classList.toggle('app-shell-dark',${dark})`);await wait(150);const check=await evaluate("({overflow:document.documentElement.scrollWidth>innerWidth+2,shapes:document.querySelectorAll('.parking-canvas [data-id]').length,hatch:getComputedStyle(document.querySelector('.kind-wall_circle .parking-body')).fill,stroke:getComputedStyle(document.querySelector('.kind-line .parking-body')).stroke})");assert.ok(!check.overflow&&check.shapes===11&&check.hatch.includes('url('));checks.push({width,dark,...check});if(width===1440||width===390){const screenshot=await send('Page.captureScreenshot',{format:'png',captureBeyondViewport:true},session);fs.writeFileSync(path.join(os.tmpdir(),`propflow-parking-manual-${width}-${dark?'dark':'light'}.png`),Buffer.from(screenshot.data,'base64'));}}}
  await click('Chỉnh sửa sơ đồ');await until("!!document.querySelector('.parking-toolbar')");await click('Chọn vùng');await gesture({x:60,y:30},{x:950,y:250});await until("document.querySelectorAll('.parking-canvas .is-selected').length===3");await until("!!document.querySelector('.parking-region-actions')");await click('Xóa vùng đã chọn');await until("document.querySelectorAll('.parking-canvas [data-id]').length===8");await click('Lưu nháp');await until("!document.querySelector('.parking-progress')");assert.equal(await evaluate('parkingTest.areas[0].draft.shapes.length'),8);assert.equal(await evaluate('parkingTest.areas[0].published.shapes.length'),11);
  await evaluate("document.querySelector('.parking-back').click()");await until("!!document.querySelector('.app-header')");await click('Chỉnh sửa sơ đồ');await until("document.querySelectorAll('.parking-canvas [data-id]').length===8");
  await shiftPick('wall',false);await shiftPick('wall_square');await until("document.querySelectorAll('.parking-canvas .is-selected').length===2");await click('Thuộc tính');await field('#parking-spacing-gap','0.3');await click('Áp dụng khe hở');await until("Number(document.querySelector('.parking-gap')?.dataset.gap)===30");await click('Lưu nháp');await until("!document.querySelector('.parking-progress')");assert.equal(await evaluate("parkingTest.areas[0].draft.shapes.find(s=>s.kind==='WALL_SQUARE').x"),650);assert.equal(await evaluate("parkingTest.areas[0].published.shapes.find(s=>s.kind==='WALL_SQUARE').x"),720);
  await evaluate("document.querySelector('[aria-label=\"Đóng thuộc tính\"]').click()");await evaluate("document.querySelector('.parking-back').click()");await until("!!document.querySelector('.app-header')");await click('Chỉnh sửa sơ đồ');await until("document.querySelectorAll('.parking-canvas [data-id]').length===8");assert.equal(await evaluate("Number(document.querySelector('.parking-canvas .kind-wall_square .parking-body').getAttribute('x'))"),650,'Saved spacing survives reopening the editor');
  await click('Bản vẽ trống');await until("!!document.querySelector('dialog[open]')");await click('Giữ bản hiện tại');assert.equal(await evaluate("document.querySelectorAll('.parking-canvas [data-id]').length"),8);await click('Bản vẽ trống');await until("!!document.querySelector('dialog[open]')");await click('Tạo bản vẽ trống');await until("document.querySelectorAll('.parking-canvas [data-id]').length===0");assert.equal(await evaluate('parkingTest.areas[0].published.shapes.length'),11);
  await evaluate("document.querySelector('.parking-back').click()");await until("!!document.querySelector('dialog[open]')");await click('Bỏ thay đổi và tiếp tục');await until("!!document.querySelector('.app-header')");assert.ok(await evaluate("location.pathname==='/operations/parking'&&new URLSearchParams(location.search).get('area')===parkingTest.areas[0].id"));
  await send('Emulation.setDeviceMetricsOverride',{width:1440,height:1000,deviceScaleFactor:1,mobile:false},session);await field('#parking-new','Tự do và tách chữ T');await click('+ Tạo bãi đỗ');await until("!!document.querySelector('.parking-canvas svg')");
  assert.equal(await evaluate("document.querySelectorAll('.parking-sheet-settings input[type=number]').length"),0,'No fixed page dimensions in the manager interface');
  for(let i=0;i<6;i++){await click('Phân cách chữ T');await gesture({x:100+i*15,y:100+i*2},{x:200+i*15,y:400+i*2});await until(`document.querySelectorAll('.kind-divider').length===${i+1}`);}
  await click('Chọn vùng');await gesture({x:50,y:50},{x:400,y:500});await until("document.querySelectorAll('.is-selected').length===6");await field('#parking-spacing-gap','0.25');await click('Cùng hàng');await until("document.querySelectorAll('.parking-gap').length===5&&[...document.querySelectorAll('.parking-gap')].every(g=>Math.abs(Number(g.dataset.gap)-25)<0.001)");
  await click('cm');assert.equal(await evaluate("document.querySelector('#parking-spacing-gap').value"),'25');assert.match(await evaluate("document.querySelector('.parking-spacing-summary').textContent"),/25.*cm/);
  await click('180°');await until("[...document.querySelectorAll('.kind-divider')].every(g=>g.getAttribute('transform').startsWith('rotate(180 '))");for(const dark of[false,true]){await evaluate(`document.documentElement.dataset.theme='${dark?'dark':'light'}';document.documentElement.classList.toggle('dark',${dark})`);await wait(250);const shot=await send('Page.captureScreenshot',{format:'png',captureBeyondViewport:true},session);fs.writeFileSync(path.join(os.tmpdir(),`propflow-parking-t-row-${dark?'dark':'light'}.png`),Buffer.from(shot.data,'base64'));}await click('↶ Hoàn tác');await until("document.querySelectorAll('.is-selected').length===0");await click('Chọn vùng');await gesture({x:50,y:50},{x:900,y:500});await until("document.querySelectorAll('.is-selected').length===6");
  await field('#parking-spacing-gap','5000');await click('Cùng hàng');await click('Lưu nháp');await until("!document.querySelector('.parking-progress')");assert.ok(await evaluate("parkingTest.areas[1].draft.infiniteCanvas&&parkingTest.areas[1].draft.shapes.some(s=>s.x>10000)"),'Large row persists outside the old page');
  await click('Chọn vùng');await gesture({x:50,y:50},{x:25800,y:500});await until("document.querySelectorAll('.is-selected').length===6");await click('Chọn');for(let i=0;i<6;i++)await click('−');await gesture({x:150,y:100},{x:-30000,y:-20000});await click('Lưu nháp');await until("!document.querySelector('.parking-progress')");assert.ok(await evaluate("parkingTest.areas[1].draft.shapes.every(s=>s.x<0&&s.y<0)"),'Group moves and saves at negative world coordinates');
  const panBefore=await evaluate("document.querySelector('.parking-canvas svg').getAttribute('viewBox')");const center=await evaluate("(()=>{const r=document.querySelector('.parking-canvas').getBoundingClientRect();return {x:r.x+r.width/2,y:r.y+r.height/2}})()");await send('Input.dispatchMouseEvent',{type:'mouseWheel',deltaX:500,deltaY:0,...center},session);await wait(150);assert.notEqual(await evaluate("document.querySelector('.parking-canvas svg').getAttribute('viewBox')"),panBefore,'Wheel pans the free canvas');
  await evaluate("document.querySelector('.parking-back').click()");await until("!!document.querySelector('.app-header')");await click('Chỉnh sửa sơ đồ');await until("document.querySelectorAll('.kind-divider').length===6");assert.ok(await evaluate("[...document.querySelectorAll('.kind-divider .parking-body')].every(p=>p.getBBox().x<0)"),'Reopened diagram retains distant negative geometry');
  await evaluate("(()=>{const ids=[...document.querySelectorAll('.kind-divider')].map(g=>g.dataset.id);for(const id of ids)[...document.querySelectorAll('.kind-divider')].find(g=>g.dataset.id===id).dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',shiftKey:true,bubbles:true}));})()");await until("document.querySelectorAll('.is-selected').length===6");await click('180°');await click('Lưu nháp');await until("!document.querySelector('.parking-progress')");assert.ok(await evaluate("parkingTest.areas[1].draft.shapes.every(s=>s.rotation===180)"));await evaluate("document.querySelector('.parking-back').click()");await until("!!document.querySelector('.app-header')");await click('Chỉnh sửa sơ đồ');await until("document.querySelectorAll('.kind-divider').length===6");assert.ok(await evaluate("[...document.querySelectorAll('.kind-divider')].every(g=>g.getAttribute('transform').startsWith('rotate(180 '))"),'Saved group rotation survives reopening');
  console.log(JSON.stringify({passed:true,groupRotation180:true,customGroupAngle:true,groupHandleRotation:true,groupKeyboardRotation:true,groupRotationUndoRedo:true,groupRotationPersists:true,manualTools:tools.length,freeCanvas:true,negativeCoordinatesPersist:true,largeRowPersists:true,tDividersSeparated:true,physicalUnits:true,wheelPan:true,shiftMultiSelect:true,shiftToggle:true,shiftGroupDrag:true,edgeMeasurements:true,exactGap:true,alignRow:true,distributeEqual:true,spacingUndo:true,copyPasteGroup:true,clipboardShortcuts:true,moveGroupUndo:true,regionSelection:true,bulkDeleteButtonAndKey:true,bulkUndoRedo:true,regionKeepsPartialObjects:true,selectionIsNotDirty:true,regionDeletePersists:true,curveControl:true,extendTail:true,rotate360:true,savePublish:true,blankDraftGuard:true,standaloneEditor:true,unsavedBackGuard:true,checks}));return;
 }
 await click('Ô đỗ');await evaluate("document.querySelector('.parking-canvas').scrollIntoView({block:'center',behavior:'instant'})");await wait(100);
 const coords=await evaluate("(()=>{const s=document.querySelector('.parking-canvas svg'),m=s.getScreenCTM(),a=new DOMPoint(100,100).matrixTransform(m),b=new DOMPoint(180,260).matrixTransform(m);return {a:{x:a.x,y:a.y},b:{x:b.x,y:b.y}}})()");
 await send('Input.dispatchMouseEvent',{type:'mousePressed',button:'left',buttons:1,clickCount:1,...coords.a},session);await send('Input.dispatchMouseEvent',{type:'mouseMoved',buttons:1,...coords.b},session);await send('Input.dispatchMouseEvent',{type:'mouseReleased',button:'left',buttons:0,clickCount:1,...coords.b},session);
 await until("document.querySelectorAll('.parking-canvas [data-id]').length===1");await click('Sao chép');await click('Dán');await until("document.querySelectorAll('.parking-canvas [data-id]').length===2");assert.deepEqual(await evaluate("[...document.querySelectorAll('.parking-canvas .kind-space text')].map(t=>t.textContent).sort()"),['P-001','P-002']);await click('↶ Hoàn tác');await until("document.querySelectorAll('.parking-canvas [data-id]').length===1");
 await evaluate("document.querySelector('.parking-canvas [data-id]').dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true}))");await click('Nhân bản');await until("document.querySelectorAll('.parking-canvas [data-id]').length===2");await click('↶ Hoàn tác');await until("document.querySelectorAll('.parking-canvas [data-id]').length===1");
 const fixture=path.join(profile,'parking.png');fs.writeFileSync(fixture,Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/l9sAAAAASUVORK5CYII=','base64'));
 await evaluate("document.querySelector('.parking-import').open=true");await wait(150);
 const doc=await send('DOM.getDocument',{},session),input=await send('DOM.querySelector',{nodeId:doc.root.nodeId,selector:'.parking-import input[type=file]'},session);await send('DOM.setFileInputFiles',{nodeId:input.nodeId,files:[fixture]},session);await until("[...document.querySelectorAll('button')].some(b=>b.innerText.trim()==='Tải tệp và nhận diện'&&!b.disabled)");await click('Tải tệp và nhận diện');
 await until("!!document.querySelector('dialog[open]')");await click('Bỏ thay đổi và tiếp tục');
 if(process.env.PARKING_FEEDBACK_ONLY==='1'){
  await until("!!document.querySelector('.parking-ai-loading')&&!!parkingTest.releaseRecognition");
  const checks=[];
  for(const width of[1440,820,390])for(const dark of[false,true]){
   await send('Emulation.setDeviceMetricsOverride',{width,height:1000,deviceScaleFactor:1,mobile:false},session);
   await evaluate(`document.documentElement.classList.toggle('dark',${dark});document.documentElement.dataset.theme='${dark?'dark':'light'}'`);await wait(100);
   const check=await evaluate("(()=>{const d=document.querySelector('.parking-recognition-feedback dialog[open]'),r=d.getBoundingClientRect();return {centered:Math.abs(r.x+r.width/2-innerWidth/2)<2&&Math.abs(r.y+r.height/2-innerHeight/2)<2,withinViewport:r.width<=innerWidth&&r.height<=innerHeight,closeDisabled:d.querySelector('[data-dialog-close]').disabled,inlineProgress:!!document.querySelector('.parking-progress'),surface:getComputedStyle(d).backgroundColor}})()");
   assert.ok(check.centered&&check.withinViewport&&check.closeDisabled&&!check.inlineProgress);checks.push({width,dark,...check});
  }
  await send('Input.dispatchKeyEvent',{type:'keyDown',key:'Escape',code:'Escape',windowsVirtualKeyCode:27},session);await send('Input.dispatchKeyEvent',{type:'keyUp',key:'Escape',code:'Escape',windowsVirtualKeyCode:27},session);
  assert.ok(await evaluate("!!document.querySelector('.parking-ai-loading')"),'Escape cannot dismiss an in-flight operation');
  assert.equal(await evaluate("parkingTest.requests.filter(r=>r.path.endsWith('/import')).length"),1);
  const output=path.join(root,'artifacts','parking-feedback-ui');fs.mkdirSync(output,{recursive:true});
  let screenshot=await send('Page.captureScreenshot',{format:'png'},session);fs.writeFileSync(path.join(output,'loading-dark-mobile.png'),Buffer.from(screenshot.data,'base64'));
  await evaluate('parkingTest.releaseRecognition()');
  await until("!!document.querySelector('.parking-recognition-feedback dialog[open]:not([aria-busy=true])')");
  assert.match(await evaluate("document.querySelector('.parking-recognition-feedback h2').textContent"),/Đã tạo bản nháp/);
  await click('Tiếp tục chỉnh sửa');await until("!document.querySelector('dialog[open]')");
  await send('Emulation.setDeviceMetricsOverride',{width:1440,height:1000,deviceScaleFactor:1,mobile:false},session);
  const before=await evaluate('structuredClone(parkingTest.areas[0].draft)');
  for(const failure of['unrecognized','http']){
   await evaluate(`parkingTest.recognitionFailure='${failure}';parkingTest.releaseRecognition=null;document.querySelector('.parking-reference').open=true`);
   await click('Dựng lại sơ đồ đối tượng');await until("!!document.querySelector('.parking-ai-loading')&&!!parkingTest.releaseRecognition");
   await evaluate('parkingTest.releaseRecognition()');await until("!!document.querySelector('.parking-recognition-feedback dialog[open]:not([aria-busy=true])')");
   assert.match(await evaluate("document.querySelector('.parking-recognition-feedback h2').textContent"),/Chưa hoàn tất/);
   assert.ok(await evaluate("document.querySelector('.parking-recognition-feedback .pf-dialog__message').textContent.length>20"));
   assert.equal(await evaluate("document.querySelectorAll('.parking-notice').length"),0,'Recognition errors only appear in the centered popup');
   assert.deepEqual(await evaluate('parkingTest.areas[0].draft'),before,'Failed recognition preserves the drawing');
   for(const dark of[false,true]){
    await evaluate(`document.documentElement.classList.toggle('dark',${dark});document.documentElement.dataset.theme='${dark?'dark':'light'}'`);await wait(100);
    const centered=await evaluate("(()=>{const r=document.querySelector('dialog[open]').getBoundingClientRect();return Math.abs(r.x+r.width/2-innerWidth/2)<2&&Math.abs(r.y+r.height/2-innerHeight/2)<2})()");assert.ok(centered);
    screenshot=await send('Page.captureScreenshot',{format:'png'},session);fs.writeFileSync(path.join(output,`${failure}-${dark?'dark':'light'}.png`),Buffer.from(screenshot.data,'base64'));
   }
   await click('Tiếp tục chỉnh sửa');await until("!document.querySelector('dialog[open]')");
   assert.ok(await evaluate("!document.querySelector('.parking-back').disabled"));
  }
  console.log(JSON.stringify({passed:true,loadingCentered:true,resultPopup:true,apiErrorPopup:true,repeatClickBlocked:true,draftPreserved:true,checks}));return;
 }
 await until("!!document.querySelector('.parking-source-summary')");assert.equal(await evaluate('parkingTest.areas[0].published'),null);
 await until("!!document.querySelector('.parking-recognition-feedback dialog[open]:not([aria-busy=true])')");await click('Tiếp tục chỉnh sửa');await until("!document.querySelector('dialog[open]')");
 if(process.env.PARKING_QUALITY_ONLY==='1'){
  await until("!!document.querySelector('.parking-quality-review')");
  assert.equal(await evaluate("document.querySelectorAll('.parking-canvas .has-source-issue').length"),2);
  const checks=[];const output=path.join(root,'artifacts','parking-quality-ui');fs.mkdirSync(output,{recursive:true});
  for(const width of[1440,820,390]){
   await send('Emulation.setDeviceMetricsOverride',{width,height:1000,deviceScaleFactor:1,mobile:false},session);
   if(width===820)await click('Thuộc tính');
   for(const dark of[false,true]){
    await evaluate(`document.documentElement.classList.toggle('dark',${dark});document.documentElement.dataset.theme='${dark?'dark':'light'}'`);await wait(120);
    const check=await evaluate("(()=>{const r=document.querySelector('.parking-quality-review').getBoundingClientRect();return {overflow:document.documentElement.scrollWidth>innerWidth+2,reportVisible:r.width>0&&r.top>=0&&r.top<innerHeight&&r.bottom>0,noAccuracyPercent:!document.querySelector('.parking-quality-review').textContent.includes('%')}})()");assert.ok(!check.overflow&&check.reportVisible&&check.noAccuracyPercent);checks.push({width,dark,...check});
    if(width===1440||width===390){const screenshot=await send('Page.captureScreenshot',{format:'png'},session);fs.writeFileSync(path.join(output,`quality-${width}-${dark?'dark':'light'}.png`),Buffer.from(screenshot.data,'base64'));}
   }
  }
  await send('Emulation.setDeviceMetricsOverride',{width:1440,height:1000,deviceScaleFactor:1,mobile:false},session);
  await click('Chọn đối tượng cần kiểm tra');await until("document.querySelectorAll('.parking-canvas .is-selected').length===2");
  const point=await evaluate("(()=>{const g=document.querySelector('.parking-canvas .kind-space'),b=g.querySelector('.parking-body').getBBox(),p=new DOMPoint(b.x+b.width/2,b.y+b.height/2).matrixTransform(g.getScreenCTM());return {x:p.x,y:p.y}})()");
  await send('Input.dispatchMouseEvent',{type:'mousePressed',button:'left',buttons:1,clickCount:1,...point},session);await send('Input.dispatchMouseEvent',{type:'mouseMoved',buttons:1,x:point.x+20,y:point.y+10},session);await send('Input.dispatchMouseEvent',{type:'mouseReleased',button:'left',buttons:0,clickCount:1,x:point.x+20,y:point.y+10},session);
  await until("!!document.querySelector('.parking-quality-stale')");assert.equal(await evaluate("document.querySelectorAll('.has-source-issue').length"),0);
  await click('↶ Hoàn tác');await until("!document.querySelector('.parking-quality-stale')");assert.equal(await evaluate("document.querySelectorAll('.has-source-issue').length"),2);
  await click('↷ Làm lại');await click('Lưu nháp');await until("!document.querySelector('.parking-progress')");assert.equal(await evaluate('parkingTest.areas[0].draft.recognitionReview.stale'),true);
  console.log(JSON.stringify({passed:true,qualityReport:true,selectIssueGroup:true,staleAfterEdit:true,undoRestoresReview:true,savePreservesReview:true,checks}));return;
 }
 assert.equal(await evaluate("document.querySelectorAll('.parking-canvas .kind-trace').length"),0);
 assert.equal(await evaluate("document.querySelectorAll('.parking-canvas image').length"),0);
 await until(`document.querySelectorAll('.parking-canvas .kind-space').length===${expectedSpaces}`);
 if(process.env.PARKING_VISION_ONLY==='1'){
  assert.ok(sourceFixture,'A captured vision drawing is required');
  for(const kind of new Set(sourceFixture.shapes.map(s=>s.kind))){
   const expected=sourceFixture.shapes.filter(s=>s.kind===kind).length;
   assert.equal(await evaluate(`document.querySelectorAll('.parking-canvas .kind-${kind.toLowerCase()}').length`),expected,`The editor retains ${kind} tools`);
  }
  if(sourceFixture.shapes.some(s=>s.kind==='WALL'))assert.ok(await evaluate("[...document.querySelectorAll('.kind-wall .parking-body')].every(b=>getComputedStyle(b).fill.includes('url('))"),'Walls retain the hatched obstacle tool');
  const expectedLabels=sourceFixture.shapes.filter(s=>s.kind!=='TRACE').map(s=>({id:s.id,label:s.label})).sort((a,b)=>a.id.localeCompare(b.id));
  const labels="[...document.querySelectorAll('.parking-canvas .parking-shape')].map(g=>({id:g.dataset.id,label:g.querySelector('text').textContent})).sort((a,b)=>a.id.localeCompare(b.id))";
  assert.deepEqual(await evaluate(labels),expectedLabels,'Labels belong to their editable shapes');
  if(process.env.PARKING_SCREENSHOT_DIR){fs.mkdirSync(process.env.PARKING_SCREENSHOT_DIR,{recursive:true});const screenshot=await send('Page.captureScreenshot',{format:'png',captureBeyondViewport:true},session);fs.writeFileSync(path.join(process.env.PARKING_SCREENSHOT_DIR,'parking-vision-baseline-light.png'),Buffer.from(screenshot.data,'base64'));}
  assert.ok(await evaluate("[...document.querySelectorAll('.parking-canvas .parking-shape')].every(g=>{const angle=((parseFloat(g.getAttribute('transform').slice(7))%360)+360)%360;return g.querySelector('text').getAttribute('transform').startsWith('rotate(180')===(angle>90&&angle<=270)})"),'Labels remain upright for either direction of a rotated bay');
  const bodies="[...document.querySelectorAll('.parking-canvas .kind-space')].map(g=>({id:g.dataset.id,body:g.querySelector('.parking-body').outerHTML}))";
  const before=await evaluate(bodies);assert.equal(before.length,expectedSpaces);
  assert.ok(sourceFixture.shapes.filter(s=>s.kind==='SPACE').every(s=>s.rotation!==0||s.outline?.length===4));
  const target=await evaluate("(()=>{const g=document.querySelector('.parking-canvas .kind-space'),r=g.querySelector('.parking-body').getBBox(),m=g.getScreenCTM(),a=new DOMPoint(r.x+r.width/2,r.y+r.height/2).matrixTransform(m);return {x:a.x,y:a.y}})()");
  await send('Input.dispatchMouseEvent',{type:'mousePressed',button:'left',buttons:1,clickCount:1,...target},session);
  await send('Input.dispatchMouseEvent',{type:'mouseMoved',buttons:1,x:target.x+24,y:target.y-12},session);
  await send('Input.dispatchMouseEvent',{type:'mouseReleased',button:'left',buttons:0,clickCount:1,x:target.x+24,y:target.y-12},session);await wait(200);
  assert.equal((await evaluate(bodies)).filter((g,i)=>g.body!==before[i].body).length,1,'An AI bay can move independently');
  await click('↶ Hoàn tác');assert.deepEqual(await evaluate(bodies),before);
  await click('↷ Làm lại');await click('Lưu nháp');await until("!document.querySelector('.parking-progress')");
  const saved=await evaluate('structuredClone(parkingTest.areas[0].draft)');
  assert.equal(saved.shapes.filter(s=>s.kind==='SPACE').length,expectedSpaces);assert.equal(saved.shapes.length,sourceFixture.shapes.length);
  await evaluate("document.querySelector('.parking-back').click()");await until("!!document.querySelector('.app-header')");await click('Chỉnh sửa sơ đồ');await until(`document.querySelectorAll('.parking-canvas .kind-space').length===${expectedSpaces}`);
  assert.deepEqual(await evaluate('parkingTest.areas[0].draft'),saved);
  assert.deepEqual(await evaluate(labels),expectedLabels,'Saving and reopening retains descriptive block labels');
  const checks=[];for(const width of[1440,820,390]){await send('Emulation.setDeviceMetricsOverride',{width,height:1000,deviceScaleFactor:1,mobile:false},session);for(const dark of[false,true]){
   await evaluate(`document.documentElement.classList.toggle('dark',${dark});document.documentElement.dataset.theme='${dark?'dark':'light'}'`);await wait(120);
   const check=await evaluate("({overflow:document.documentElement.scrollWidth>innerWidth+2,spaces:document.querySelectorAll('.parking-canvas .kind-space').length,labelsReadable:[...document.querySelectorAll('.parking-editing .kind-space text')].every(t=>getComputedStyle(t).fill===getComputedStyle(document.querySelector('.parking-editing .kind-space')).color)})");assert.ok(!check.overflow&&check.spaces===expectedSpaces&&check.labelsReadable);checks.push({width,dark,...check});
   assert.deepEqual(await evaluate(labels),expectedLabels);
   if(process.env.PARKING_SCREENSHOT_DIR&&width===1440){fs.mkdirSync(process.env.PARKING_SCREENSHOT_DIR,{recursive:true});const screenshot=await send('Page.captureScreenshot',{format:'png',captureBeyondViewport:true},session);fs.writeFileSync(path.join(process.env.PARKING_SCREENSHOT_DIR,`parking-vision-${dark?'dark':'light'}.png`),Buffer.from(screenshot.data,'base64'));}
  }}
  console.log(JSON.stringify({passed:true,capturedVisionDrawing:true,independentBayMove:true,undoRedo:true,saveReopen:true,checks}));return;
 }
 assert.ok(await evaluate("!!document.querySelector('.parking-scale-needed')"),'Old imported drawing needs a physical scale');await evaluate("document.querySelector('.kind-space').dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true}))");await field('#parking-known-width','2.5');await click('Đặt tỷ lệ từ hình chọn');await until("!document.querySelector('.parking-scale-needed')");assert.ok(await evaluate("[...document.querySelectorAll('.parking-selection-properties label')].some(l=>l.textContent.includes('Rộng (m)'))"),'Old diagram can set a known physical width');
 if(sourceFixture){const screenshot=await send('Page.captureScreenshot',{format:'png',captureBeyondViewport:true},session);fs.writeFileSync(path.join(os.tmpdir(),'propflow-parking-objects.png'),Buffer.from(screenshot.data,'base64'));}
 await evaluate("document.querySelector('.parking-canvas').scrollIntoView({block:'center',behavior:'instant'})");
 const snapshot=await evaluate("(()=>{const groups=[...document.querySelectorAll('.parking-canvas .kind-space')];return groups.map(g=>({id:g.dataset.id,points:g.querySelector('.parking-body').outerHTML}))})()");
 const single=await evaluate("(()=>{const g=document.querySelector('.parking-canvas .kind-space'),p=g.querySelector('.parking-body').getBBox(),m=document.querySelector('.parking-canvas svg').getScreenCTM(),a=new DOMPoint(p.x+p.width/2,p.y+p.height/2).matrixTransform(m),b=new DOMPoint(p.x+p.width/2+30,p.y+p.height/2-30).matrixTransform(m);return {id:g.dataset.id,a:{x:a.x,y:a.y},b:{x:b.x,y:b.y}}})()");
 await send('Input.dispatchMouseEvent',{type:'mousePressed',button:'left',buttons:1,clickCount:1,...single.a},session);await send('Input.dispatchMouseEvent',{type:'mouseMoved',buttons:1,...single.b},session);await send('Input.dispatchMouseEvent',{type:'mouseReleased',button:'left',buttons:0,clickCount:1,...single.b},session);
 const moved=await evaluate("[...document.querySelectorAll('.parking-canvas .kind-space')].map(g=>({id:g.dataset.id,points:g.querySelector('.parking-body').outerHTML}))");
 assert.equal(moved.filter((g,i)=>g.points!==snapshot[i].points).length,1,'Dragging a stall changes exactly one object');
 await click('↶ Hoàn tác');assert.deepEqual(await evaluate("[...document.querySelectorAll('.parking-canvas .kind-space')].map(g=>({id:g.dataset.id,points:g.querySelector('.parking-body').outerHTML}))"),snapshot);
 await click('↷ Làm lại');await click('Lưu nháp');await until("!document.querySelector('.parking-progress')");
 assert.equal(await evaluate("parkingTest.areas[0].draft.shapes.filter(x=>x.kind==='SPACE').length"),expectedSpaces);
 assert.ok(await evaluate("document.querySelectorAll('.parking-canvas .kind-space polygon').length>0"));
 await click('Chồng bản gốc');await until("!!document.querySelector('.parking-canvas svg image')");
 await click('Ẩn nền gốc');await until("!document.querySelector('.parking-canvas svg image')");
 await evaluate("document.querySelector('.parking-canvas .kind-space').dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true}))");
 await until("document.querySelectorAll('.parking-canvas [data-vertex]').length===4");
 await evaluate("document.querySelector('.parking-canvas').scrollIntoView({block:'center',behavior:'instant'})");
 await evaluate("(()=>{const svg=document.querySelector('.parking-canvas svg');for(let i=0;i<25;i++){const body=document.querySelector('.parking-canvas .kind-space .parking-body'),b=body.getBBox(),m=svg.getScreenCTM();if(Math.min(b.width*m.a,b.height*m.d)>=24)break;const p=new DOMPoint(b.x+b.width/2,b.y+b.height/2).matrixTransform(m);svg.dispatchEvent(new WheelEvent('wheel',{clientX:p.x,clientY:p.y,deltaY:-120,ctrlKey:true,bubbles:true,cancelable:true}));}})()");
 const vertex=await evaluate("(()=>{const p=document.querySelector('.parking-canvas [data-vertex=\"2\"]'),s=document.querySelector('.parking-canvas svg'),m=s.getScreenCTM(),a=new DOMPoint(+p.getAttribute('cx'),+p.getAttribute('cy')).matrixTransform(m),b=new DOMPoint(+p.getAttribute('cx')-5,+p.getAttribute('cy')-5).matrixTransform(m);return {a:{x:a.x,y:a.y},b:{x:b.x,y:b.y},before:document.querySelector('.parking-canvas polygon').getAttribute('points')}})()");
 await send('Input.dispatchMouseEvent',{type:'mousePressed',button:'left',buttons:1,clickCount:1,...vertex.a},session);await send('Input.dispatchMouseEvent',{type:'mouseMoved',buttons:1,...vertex.b},session);await send('Input.dispatchMouseEvent',{type:'mouseReleased',button:'left',buttons:0,clickCount:1,...vertex.b},session);
 assert.notEqual(await evaluate("document.querySelector('.parking-canvas polygon').getAttribute('points')"),vertex.before);
 await evaluate("document.querySelector('.parking-ai-review').open=true");await wait(120);await click('Xác nhận các ô đã đối chiếu');await until("!!document.querySelector('dialog[open]')");await click('Tôi đã kiểm tra');await until("document.querySelectorAll('.parking-canvas .needs-review').length===0");
 await click('Xem toàn bộ');await evaluate("document.querySelector('.parking-calibration').open=true");await wait(120);await click('Hiệu chuẩn kích thước');await evaluate("document.querySelector('.parking-canvas').scrollIntoView({block:'center',behavior:'instant'})");
 const scalePoints=await evaluate("(()=>{const m=document.querySelector('.parking-canvas svg').getScreenCTM(),a=new DOMPoint(100,100).matrixTransform(m),b=new DOMPoint(200,100).matrixTransform(m);return {a:{x:a.x,y:a.y},b:{x:b.x,y:b.y}}})()");
 for(const p of [scalePoints.a,scalePoints.b]){await send('Input.dispatchMouseEvent',{type:'mousePressed',button:'left',buttons:1,clickCount:1,...p},session);await send('Input.dispatchMouseEvent',{type:'mouseReleased',button:'left',buttons:0,clickCount:1,...p},session);}
 await until("!!document.querySelector('#parking-scale-length')");await field('#parking-scale-length','10');await evaluate("document.querySelector('#parking-scale-unit').click()");await until("!!document.querySelector('[role=option]')");await evaluate("[...document.querySelectorAll('[role=option]')].find(x=>x.innerText.includes('Mét (m)')).click()");await click('Xác nhận tỷ lệ');
 await click('Lưu nháp');await until("!document.querySelector('.parking-progress')");await click('Xuất bản sơ đồ');await until("!!document.querySelector('dialog[open]')");await click('Xuất bản');await until("!!document.querySelector('.parking-stats')");
 await evaluate("document.querySelector('.parking-canvas .kind-space').dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true}))");await until("!!document.querySelector('#parking-space-state')");await evaluate("document.querySelector('#parking-space-state').click()");await until("!!document.querySelector('[role=option]')");await evaluate("[...document.querySelectorAll('[role=option]')].find(x=>x.innerText.includes('Đang sử dụng')).click()");await wait(150);await click('Cập nhật trạng thái');await until("!!document.querySelector('.parking-canvas .state-in_use')");
 const checks=[];for(const width of[1440,820,390]){await send('Emulation.setDeviceMetricsOverride',{width,height:1000,deviceScaleFactor:1,mobile:false},session);for(const dark of[false,true]){await evaluate(`document.documentElement.classList.toggle('dark',${dark});document.documentElement.dataset.theme='${dark?'dark':'light'}';document.querySelector('.app-shell')?.classList.toggle('app-shell-dark',${dark})`);await wait(200);const check=await evaluate("({overflow:document.documentElement.scrollWidth>innerWidth+2,spaces:document.querySelectorAll('.parking-canvas .kind-space').length,inUse:document.querySelectorAll('.parking-canvas .state-in_use').length,textColor:getComputedStyle(document.querySelector('.parking-workspace')).color})");checks.push({width,dark,...check});assert.ok(!check.overflow&&check.spaces===expectedSpaces&&check.inUse===1);if(width===1440||width===390){const screenshot=await send('Page.captureScreenshot',{format:'png',captureBeyondViewport:true},session);fs.writeFileSync(path.join(os.tmpdir(),`propflow-parking-${width}-${dark?'dark':'light'}.png`),Buffer.from(screenshot.data,'base64'));}}}
 await click('Chỉnh sửa sơ đồ');await until("!!document.querySelector('.parking-toolbar')");assert.equal(await evaluate("document.querySelectorAll('.parking-canvas .state-in_use').length"),1);
 assert.equal(await evaluate("parkingTest.areas[0].published.shapes.find(x=>x.kind==='SPACE').outline.length"),4);
 assert.equal(await evaluate("parkingTest.areas[0].published.scale.confirmed"),true);
 console.log(JSON.stringify({passed:true,drawDuplicateUndo:true,importDraftPublish:true,manualState:true,preservedOnEdit:true,editableSkewedOutline:true,singleStallMove:true,calibration:true,sourceReview:true,referenceOverlay:true,checks}));
}catch(e){console.error(e.message);process.exitCode=1;}finally{
 if(socket?.readyState===WebSocket.OPEN){try{await send('Browser.close');}catch{}socket.close();}await stop(browser);await stop(host);for(const c of pending.values())c.reject(Error('Browser closed'));pending.clear();
 const resolved=path.resolve(profile);if(resolved.startsWith(path.resolve(os.tmpdir())+path.sep)&&path.basename(resolved).startsWith('propflow-parking-ui-'))fs.rmSync(resolved,{recursive:true,force:true,maxRetries:5,retryDelay:100});
 console.log(JSON.stringify({cleanupComplete:true,hostPid:host?.pid,browserPid:browser?.pid,port,debugPort}));
}})();
