const assert=require('node:assert/strict');
exports.verify=async function(h){
 const {p,newPage,login,navigate,until,evaluate,wait,send,apiRequest,shot,scenarios,fs,out,network,rpc}=h;
 await send('Emulation.setDeviceMetricsOverride',{width:1440,height:900,deviceScaleFactor:1,mobile:false},p.session);
 const click=async text=>{await until(p,`[...document.querySelectorAll('button')].some(x=>x.textContent.trim()===${JSON.stringify(text)}&&!x.disabled)`);await evaluate(p,`[...document.querySelectorAll('button')].find(x=>x.textContent.trim()===${JSON.stringify(text)}&&!x.disabled).click()`);await wait(100)};
 await navigate(p,'/operations/parking');await until(p,"!!document.querySelector('#parking-new')");
 await evaluate(p,"(()=>{const e=document.querySelector('#parking-new');e.value='QA Parking real E2E';e.dispatchEvent(new Event('change',{bubbles:true}))})()");await click('+ Tạo bãi đỗ');
 await until(p,"location.pathname.endsWith('/editor')&&!!document.querySelector('.parking-canvas svg')");
 const id=await evaluate(p,"location.pathname.split('/')[3]");assert.match(id,/^[a-f0-9-]{36}$/);
 await evaluate(p,"document.querySelector('button[aria-label=\"Ô đỗ\"]').click()");await wait(120);
 const r=await evaluate(p,"(()=>{const r=document.querySelector('.parking-canvas').getBoundingClientRect();return {x:r.left+r.width*.35,y:r.top+r.height*.35}})()");
 await send('Input.dispatchMouseEvent',{type:'mousePressed',button:'left',buttons:1,clickCount:1,...r},p.session);
 await send('Input.dispatchMouseEvent',{type:'mouseMoved',buttons:1,x:r.x+75,y:r.y+100},p.session);
 await send('Input.dispatchMouseEvent',{type:'mouseReleased',button:'left',buttons:0,clickCount:1,x:r.x+75,y:r.y+100},p.session);
 await until(p,"document.querySelectorAll('.parking-canvas .kind-space').length===1");
 await click('Lưu nháp');await until(p,"!document.querySelector('.parking-progress')&&!document.querySelector('.parking-save-dot.is-dirty')");
 let area=(await apiRequest(p,'GET','/api/v1/parking-areas/'+id)).body;assert.equal(area.draft.shapes.filter(x=>x.kind==='SPACE').length,1);assert.equal(area.published,null);
 const initialVersion=area.version;
 await click('Xuất bản sơ đồ');await until(p,"!!document.querySelector('.pf-dialog__primary')");await evaluate(p,"document.querySelector('.pf-dialog__primary').click()");
 await until(p,"location.pathname==='/operations/parking'&&!!document.querySelector('.parking-stats')&&!document.querySelector('.parking-progress')");
 area=(await apiRequest(p,'GET','/api/v1/parking-areas/'+id)).body;assert.equal(area.spaces.length,1);assert.equal(area.spaces[0].status,'AVAILABLE');
 await evaluate(p,"document.querySelector('.parking-canvas .kind-space').scrollIntoView({block:'center'})");await wait(150);
 const spacePoint=await evaluate(p,"(()=>{const r=document.querySelector('.parking-canvas .kind-space').getBoundingClientRect();return {x:r.left+r.width/2,y:r.top+r.height/2}})()");
 await send('Input.dispatchMouseEvent',{type:'mousePressed',button:'left',buttons:1,clickCount:1,...spacePoint},p.session);
 await send('Input.dispatchMouseEvent',{type:'mouseReleased',button:'left',buttons:0,clickCount:1,...spacePoint},p.session);
 await until(p,"!!document.querySelector('button[aria-label=\"Trạng thái vận hành\"]')");
 assert.equal(await evaluate(p,'location.pathname'),`/operations/parking/${id}/spaces/${area.spaces[0].id}`);
 await evaluate(p,"document.querySelector('button[aria-label=\"Trạng thái vận hành\"]').click()");
 await until(p,"!!document.querySelector('[role=listbox]:popover-open')");await evaluate(p,"[...document.querySelectorAll('[role=listbox]:popover-open [role=option]')].find(x=>x.textContent.includes('Đang sử dụng')).click()");await click('Cập nhật trạng thái');
 await until(p,"document.querySelector('.space-detail[aria-busy=false]')&&document.querySelector('.space-notice[role=status]')?.textContent.includes('Đã cập nhật trạng thái vận hành')");
 area=(await apiRequest(p,'GET','/api/v1/parking-areas/'+id)).body;assert.equal(area.spaces[0].status,'IN_USE');
 // Listings are edited on the space detail page, through the current offer form.
 await until(p,"[...document.querySelectorAll('button')].some(x=>x.textContent.includes('Chỉnh niêm yết')&&!x.disabled)");
 await evaluate(p,"[...document.querySelectorAll('button')].find(x=>x.textContent.includes('Chỉnh niêm yết')).click()");
 await until(p,"!!document.querySelector('.space-mode[data-mode=sale] input')");
 await evaluate(p,"document.querySelector('.space-mode[data-mode=sale] input').click()");
 await until(p,"!!document.querySelector('#parking-offer-price')");
 await evaluate(p,"const input=document.querySelector('#parking-offer-price');input.value='12500000';input.dispatchEvent(new Event('input',{bubbles:true}));input.dispatchEvent(new Event('change',{bubbles:true}))");
 await click('Lưu niêm yết');
 await until(p,"document.querySelector('.space-detail[aria-busy=false]')&&!document.querySelector('#parking-offer-price')&&document.querySelector('.space-notice[role=status]')?.textContent.includes('Đã lưu niêm yết')");
 area=(await apiRequest(p,'GET','/api/v1/parking-areas/'+id)).body;
 assert.equal(area.spaces[0].priceVnd,12500000);assert.equal(area.spaces[0].listingStatus,'AVAILABLE');assert.equal(area.spaces[0].status,'IN_USE');
 const conflict=await apiRequest(p,'PUT','/api/v1/parking-areas/'+id+'/spaces/'+area.spaces[0].id,{expectedVersion:initialVersion,status:'AVAILABLE',note:''});assert.equal(conflict.status,409);
 await navigate(p,'/operations/parking?area='+id);await until(p,"!!document.querySelector('.parking-stats')&&!document.querySelector('.parking-progress')");assert.equal((await apiRequest(p,'GET','/api/v1/parking-areas/'+id)).body.spaces[0].status,'IN_USE');
 const history=await apiRequest(p,'GET','/api/v1/parking-areas/'+id+'/history');assert.equal(history.status,200);assert.ok(history.body.some(x=>x.action==='PUBLISHED'));assert.ok(history.body.some(x=>x.action==='SPACE_IN_USE'));
 for(const width of [1440,768,390])for(const theme of ['light','dark']){await send('Emulation.setDeviceMetricsOverride',{width,height:900,deviceScaleFactor:1,mobile:width<600},p.session);await evaluate(p,`document.documentElement.dataset.theme=${JSON.stringify(theme)};document.documentElement.classList.toggle('dark',${theme==='dark'})`);await wait(200);await shot(p,`parking-real-management-${width}-${theme}`);assert.ok(await evaluate(p,"document.documentElement.scrollWidth<=innerWidth+1"),'Parking management horizontal overflow');}
 await send('Emulation.setDeviceMetricsOverride',{width:1440,height:900,deviceScaleFactor:1,mobile:false},p.session);
 const resident=await newPage('resident-parking');await login(resident,'RESIDENT');
 const published=await apiRequest(resident,'GET','/api/v1/resident/parking-areas/'+id);assert.equal(published.status,200);assert.equal(published.body.spaces[0].priceVnd,12500000);assert.ok(!('draft' in published.body));
 assert.equal((await apiRequest(resident,'PUT','/api/v1/parking-areas/'+id+'/spaces/'+area.spaces[0].id+'/listing',{expectedVersion:area.version,priceVnd:1,listingStatus:'SOLD'})).status,403);
 await navigate(resident,'/resident/parking');await until(resident,"!!document.querySelector('.resident-parking .parking-canvas .kind-space')");
 await evaluate(resident,"document.querySelector('.resident-parking .parking-canvas .kind-space').dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true}))");
 await until(resident,"document.querySelector('.resident-parking-info')?.textContent.includes('12.500.000')");
 for(const width of [1440,768,390])for(const theme of ['light','dark']){await send('Emulation.setDeviceMetricsOverride',{width,height:900,deviceScaleFactor:1,mobile:width<600},resident.session);await evaluate(resident,`document.documentElement.dataset.theme=${JSON.stringify(theme)};document.documentElement.classList.toggle('dark',${theme==='dark'})`);await wait(150);await shot(resident,`resident-parking-real-${width}-${theme}`);assert.ok(await evaluate(resident,"document.documentElement.scrollWidth<=innerWidth+1"),'Resident parking overflow');}
 scenarios.push('parking-real-ui-login-create-draw-save-publish-space-status-refresh-history-409-responsive-no-api-double');
 // Exercise the Admin purchase contract using actual HTTPS endpoints and an
 // owned resident/account/residency fixture; no payment or external mail.
 await send('Emulation.setDeviceMetricsOverride',{width:1440,height:900,deviceScaleFactor:1,mobile:false},resident.session);
 area=(await apiRequest(p,'GET','/api/v1/parking-areas/'+id)).body;
 const slot=area.spaces[0].id;
 const available=await apiRequest(p,'PUT',`/api/v1/parking-areas/${id}/spaces/${slot}`,{expectedVersion:area.version,status:'AVAILABLE',note:'Owned purchase fixture'});assert.equal(available.status,200);
 area=available.body;
 assert.equal((await apiRequest(p,'PUT',`/api/v1/parking-areas/${id}/spaces/${slot}/sale`,{expectedVersion:area.version,open:true})).status,204);
 async function requestPurchase(){
  await navigate(resident,'/resident/parking');await until(resident,"!!document.querySelector('.resident-parking .listing-on-sale')");
  await evaluate(resident,"document.querySelector('.resident-parking .listing-on-sale').dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true}))");
  await until(resident,"!!document.querySelector('.parking-buy')");await evaluate(resident,"document.querySelector('.parking-buy').click()");
  await until(resident,"!!document.querySelector('.pf-dialog__primary')");await evaluate(resident,"document.querySelector('.pf-dialog__primary').click()");
  await until(resident,"!!document.querySelector('.listing-reserved')");
  const list=await apiRequest(resident,'GET','/api/v1/resident/parking-purchases');assert.equal(list.status,200);
  return list.body.find(row=>row.spaceId===slot&&row.canCancel);
 }
 const admin=await newPage('admin-parking-purchases');await login(admin,'ADMIN');
 let requested=await requestPurchase();assert.ok(requested);
 assert.equal((await apiRequest(p,'POST',`/api/v1/admin/parking-purchases/${requested.id}/reject`,{reason:'Forbidden fixture'})).status,403);
 await navigate(admin,'/admin/parking/purchases');await until(admin,"!!document.querySelector('.purchase-work details.purchase-reject input')");
 await evaluate(admin,"document.querySelector('.purchase-work .purchase-reject').open=true;const e=document.querySelector('.purchase-work .purchase-reject input');e.value='Fixture từ chối';e.dispatchEvent(new Event('input',{bubbles:true}))");
 await until(admin,"!document.querySelector('.purchase-work .purchase-reject button').disabled");await evaluate(admin,"document.querySelector('.purchase-work .purchase-reject button').click()");
 await until(admin,"!document.querySelector('.purchase-row')&&!document.querySelector('[aria-busy=true]')");
 assert.ok((await apiRequest(resident,'GET','/api/v1/resident/parking-purchases')).body.some(x=>x.id===requested.id&&x.status==='REJECTED'));
 assert.equal((await apiRequest(p,'GET','/api/v1/parking-areas/'+id)).body.spaces[0].listingStatus,'AVAILABLE');
 requested=await requestPurchase();assert.ok(requested);
 await navigate(admin,'/admin/parking/purchases');await until(admin,"!!document.querySelector('.purchase-file-input')");
 // Minimal one-page PDF with byte-accurate xref, generated without dependencies.
 const objects=['<< /Type /Catalog /Pages 2 0 R >>','<< /Type /Pages /Kids [3 0 R] /Count 1 >>','<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << >> /Contents 4 0 R >>','<< /Length 0 >>\nstream\n\nendstream'];
 let pdf='%PDF-1.4\n',offsets=[0];for(let i=0;i<objects.length;i++){offsets.push(Buffer.byteLength(pdf));pdf+=`${i+1} 0 obj\n${objects[i]}\nendobj\n`;}
 const xref=Buffer.byteLength(pdf);pdf+='xref\n0 5\n0000000000 65535 f \n'+offsets.slice(1).map(x=>String(x).padStart(10,'0')+' 00000 n \n').join('')+`trailer\n<< /Size 5 /Root 1 0 R >>\nstartxref\n${xref}\n%%EOF\n`;
 const file=require('node:path').join(out,'owned-parking-contract.pdf');fs.writeFileSync(file,pdf);
 const doc=await send('DOM.getDocument',{},admin.session);const node=await send('DOM.querySelector',{nodeId:doc.root.nodeId,selector:'.purchase-file-input'},admin.session);
 await send('DOM.setFileInputFiles',{nodeId:node.nodeId,files:[file]},admin.session);
 await until(admin,"[...document.querySelectorAll('.purchase-work button')].some(x=>x.textContent.includes('Tạo hợp đồng')&&!x.disabled)");
 await evaluate(admin,"[...document.querySelectorAll('.purchase-work button')].find(x=>x.textContent.includes('Tạo hợp đồng')).click()");
 // This harness deliberately has no connected Cloudinary account. Verify the
 // real storage failure remains visible and the committed draft is retryable;
 // successful provider upload/signing is outside this offline fixture's claim.
 await until(admin,"document.querySelector('.purchase-feedback.is-error')?.textContent.toLocaleLowerCase('vi').includes('kho lưu trữ')",900);
 assert.ok(network.some(x=>x.page===admin.name&&x.method==='PUT'&&x.path===`/api/v1/admin/parking-purchases/${requested.id}/contract`&&x.status===503));
 const contract=await apiRequest(admin,'GET','/api/v1/remote-online-sign/'+requested.id);assert.equal(contract.status,200);
 assert.equal(contract.body.signingMode,'UNSELECTED');
 for(const viewer of [p,resident])assert.equal((await apiRequest(viewer,'POST',`/api/v1/remote-online-sign/${requested.id}/cancel-expired-parking`,{reason:'Owned fixture',version:contract.body.version})).status,403);
 assert.equal((await apiRequest(admin,'POST',`/api/v1/remote-online-sign/${requested.id}/cancel-expired-parking`,{reason:'Owned fixture',version:contract.body.version})).status,409);
 assert.equal((await apiRequest(resident,'POST',`/api/v1/resident/parking-purchases/${requested.id}/cancel`)).status,409);
 await navigate(admin,'/admin/parking/purchases');await until(admin,"!!document.querySelector('.purchase-row')");
 assert.ok((await apiRequest(admin,'GET','/api/v1/admin/parking-purchases')).body.some(x=>x.id===requested.id&&x.status==='SIGNING'&&x.hasContractDraft));
 await until(admin,"[...document.querySelectorAll('.purchase-work button')].some(x=>x.textContent.trim()==='Mở hợp đồng để ký'&&!x.disabled)");
 await evaluate(admin,"[...document.querySelectorAll('.purchase-work button')].find(x=>x.textContent.trim()==='Mở hợp đồng để ký').click()");
 await until(admin,"document.querySelector('.purchase-feedback.is-error')?.textContent.toLocaleLowerCase('vi').includes('kho lưu trữ')",900);
 assert.ok(network.some(x=>x.page===admin.name&&x.method==='POST'&&x.path===`/api/v1/admin/parking-purchases/${requested.id}/contract`&&x.status===503));
 assert.equal((await apiRequest(admin,'GET','/api/v1/remote-online-sign/'+requested.id)).body.id,requested.id);
 await shot(admin,'parking-admin-real-storage-failure-retry');
 await rpc({action:'expire-owned-parking',id:requested.id});
 let expired;
 for(let i=0;i<40;i++){
  expired=(await apiRequest(admin,'GET','/api/v1/remote-online-sign/'+requested.id)).body;
  if(expired.status==='EXPIRED')break;
  await wait(1000);
 }
 assert.equal(expired.status,'EXPIRED','Actual parking worker must expire the owned draft');
 await navigate(admin,'/remote-contracts');
 await until(admin,"!!document.querySelector('[aria-label=\"Hủy hợp đồng mua ô đỗ hết hạn\"]')");
 await evaluate(admin,"document.querySelector('[aria-label=\"Hủy hợp đồng mua ô đỗ hết hạn\"]').click()");
 await until(admin,"!!document.querySelector('#remote-cancel-parking-title')");
 assert.equal(await evaluate(admin,"document.querySelector('.remote-metadata-modal textarea').maxLength"),400);
 await evaluate(admin,"const input=document.querySelector('.remote-metadata-modal textarea');input.value='Owned cancellation fixture';input.dispatchEvent(new Event('input',{bubbles:true}))");
 await until(admin,"[...document.querySelectorAll('.remote-metadata-modal button')].some(x=>x.textContent.trim()==='Xác nhận hủy'&&!x.disabled)");
 await evaluate(admin,"[...document.querySelectorAll('.remote-metadata-modal button')].find(x=>x.textContent.trim()==='Xác nhận hủy').click()");
 await until(admin,"!document.querySelector('#remote-cancel-parking-title')");
 assert.equal((await apiRequest(admin,'GET','/api/v1/remote-online-sign/'+requested.id)).body.status,'REJECTED');
 assert.ok(network.some(x=>x.page===admin.name&&x.method==='POST'&&x.path===`/api/v1/remote-online-sign/${requested.id}/cancel-expired-parking`&&x.status===204));
 assert.equal((await apiRequest(p,'GET','/api/v1/parking-areas/'+id)).body.spaces[0].listingStatus,'AVAILABLE');
 await shot(admin,'parking-admin-real-expired-cancellation');
 // A fresh two-party draft must release its hold in the same delete request,
 // without waiting for the 20-second background reconciliation interval.
 requested=await requestPurchase();assert.ok(requested);
 await navigate(admin,'/admin/parking/purchases');await until(admin,"!!document.querySelector('.purchase-file-input')");
 const deleteDoc=await send('DOM.getDocument',{},admin.session);
 const deleteInput=await send('DOM.querySelector',{nodeId:deleteDoc.root.nodeId,selector:'.purchase-file-input'},admin.session);
 await send('DOM.setFileInputFiles',{nodeId:deleteInput.nodeId,files:[file]},admin.session);
 await until(admin,"[...document.querySelectorAll('.purchase-work button')].some(x=>x.textContent.includes('Tạo hợp đồng')&&!x.disabled)");
 await evaluate(admin,"[...document.querySelectorAll('.purchase-work button')].find(x=>x.textContent.includes('Tạo hợp đồng')).click()");
 await until(admin,"document.querySelector('.purchase-feedback.is-error')?.textContent.toLocaleLowerCase('vi').includes('kho lưu trữ')",900);
 const deletionDraft=(await apiRequest(admin,'GET','/api/v1/remote-online-sign/'+requested.id)).body;
 const selectedMode=await apiRequest(admin,'PUT',`/api/v1/remote-online-sign/${requested.id}/signing-mode`,{signingMode:'INVESTOR_AND_RESIDENT',confirmFieldReset:false,version:deletionDraft.version});
 assert.equal(selectedMode.status,200);assert.equal(selectedMode.body.status,'DRAFT');
 await navigate(admin,'/remote-contracts');
 await until(admin,"!!document.querySelector('[aria-label=\"Xóa hợp đồng bản nháp\"]')");
 await evaluate(admin,"document.querySelector('[aria-label=\"Xóa hợp đồng bản nháp\"]').click()");
 await until(admin,"!!document.querySelector('#remote-delete-title')");
 await evaluate(admin,"document.querySelector('.remote-metadata-modal .remote-delete-danger').click()");
 await until(admin,"!document.querySelector('#remote-delete-title')");
 const cancelled=(await apiRequest(admin,'GET','/api/v1/admin/parking-purchases')).body.find(x=>x.id===requested.id);
 assert.equal(cancelled.status,'CANCELLED');assert.equal(cancelled.hasContractDraft,false);
 assert.equal((await apiRequest(p,'GET','/api/v1/parking-areas/'+id)).body.spaces[0].listingStatus,'AVAILABLE');
 await navigate(admin,'/admin/parking/purchases');
 await until(admin,"!!document.querySelector('.purchase-page .purchase-status[data-status=cancelled i]')");
 assert.equal(await evaluate(admin,"[...document.querySelectorAll('.purchase-status')].some(x=>x.textContent.trim()==='Đã hủy')"),true);
 assert.equal(await evaluate(admin,"[...document.querySelectorAll('button')].some(x=>x.textContent.trim()==='Mở hợp đồng để ký')"),false);
 await shot(admin,'parking-deleted-draft-no-stale-signing-action');
 scenarios.push('parking-two-party-draft-delete-immediate-cancel-release-and-no-stale-admin-signing-action');
 scenarios.push('parking-real-worker-expiry-admin-cancel-dialog-limit400-resident-manager403-draft409-release-no-api-double');
 scenarios.push('parking-real-resident-request-admin-reject-release-request-pdf-storage503-draft-preserved-refresh-retry-manager403-cancel409-no-api-double');
};
