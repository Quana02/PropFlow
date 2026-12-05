const assert=require('node:assert/strict');
exports.verify=async function({p,newPage,login,navigate,until,evaluate,apiRequest,send,shot,checks,scenarios,rpc}){
 const text=x=>JSON.stringify(x);
 async function tap(page,selector){await evaluate(page,`(()=>{const e=document.querySelector(${text(selector)});if(!e||e.disabled)throw Error('Control unavailable: '+${text(selector)});e.click()})()`);}
 async function button(page,label,scope='document'){await evaluate(page,`(()=>{const e=[...${scope}.querySelectorAll('button')].find(e=>e.textContent.includes(${text(label)}));if(!e||e.disabled)throw Error('Button unavailable: '+${text(label)});e.click()})()`);}
 async function fill(page,selector,value){await evaluate(page,`(()=>{const e=document.querySelector(${text(selector)});e.value=${text(value)};e.dispatchEvent(new Event('input',{bubbles:true}));e.dispatchEvent(new Event('change',{bubbles:true}))})()`);}
 async function select(page,label,option){await tap(page,`button[aria-label="${label}"]`);await until(page,"!!document.querySelector('[role=option]')");await evaluate(page,`(()=>{const e=[...document.querySelectorAll('[role=option]')].find(e=>e.textContent.includes(${text(option)}));if(!e||e.disabled)throw Error('Option unavailable');e.click()})()`);}
 const apartments=await apiRequest(p,'GET','/api/v1/apartments?pageIndex=1&pageSize=100');assert.equal(apartments.status,200);
 const template=apartments.body.items[0];assert.ok(template);
 const created=await apiRequest(p,'POST','/api/v1/apartments',{unitNumber:'QA-OWNERS-EMPTY',floorNumber:1,apartmentUnitTypeId:template.apartmentUnitTypeId,usableAreaM2:80,status:'ACTIVE'});assert.equal(created.status,201);const unit=created.body;
 const residents=await apiRequest(p,'GET','/api/v1/residents?pageIndex=1&pageSize=100');assert.equal(residents.status,200);
 const person=residents.body.items.find(x=>x.fullName.startsWith('Excel Nguyễn'));assert.ok(person);
 const ad=await newPage('apartment-owner-detail'),rd=await newPage('resident-owner-detail'),rl=await newPage('resident-owner-list');
 for(const tab of [ad,rd,rl])await login(tab,'MANAGER');
 await navigate(p,'/apartments');await navigate(ad,'/apartments/'+unit.id);await navigate(rd,'/residents/'+person.id);await navigate(rl,'/residents');
 await until(ad,"!!document.querySelector('.owner-card')");await until(rd,"!!document.querySelector('.ownership-card')");await until(rl,"!!document.querySelector('.resident-table-wrap tbody tr')");
 // New forms: clicking backdrop/Escape must retain, X keeps all bound data, Cancel discards.
 for(const [tab,route,open,modal,field] of [[p,'/apartments','Thêm căn hộ mới','.apartment-dialog','.apartment-dialog input'],[rl,'/residents','Thêm cư dân','.resident-modal','#resident-full-name']]){
  await navigate(tab,route);await until(tab,"!!document.querySelector('main')");
  await evaluate(tab,`(()=>{const b=[...document.querySelectorAll('button')].find(e=>e.textContent.includes(${text(open)}));if(!b)throw Error('Missing create button');b.click()})()`);
  await until(tab,`!!document.querySelector(${text(modal)})`);await fill(tab,field,'Bản nháp không được mất');
  await tap(tab,tab===p?'.apartment-dialog-backdrop':'.resident-modal-backdrop');
  await send('Input.dispatchKeyEvent',{type:'keyDown',key:'Escape',code:'Escape',windowsVirtualKeyCode:27},tab.session);
  await until(tab,`document.querySelector(${text(field)})?.value==='Bản nháp không được mất'`);
  await tap(tab,modal+' header button');await until(tab,`!document.querySelector(${text(modal)})`);
  await evaluate(tab,`[...document.querySelectorAll('button')].find(e=>e.textContent.includes(${text(open)})).click()`);
  await until(tab,`document.querySelector(${text(field)})?.value==='Bản nháp không được mất'`);
  for(const width of [390,768,1440]){await send('Emulation.setDeviceMetricsOverride',{width,height:850,deviceScaleFactor:1,mobile:false},tab.session);await shot(tab,'directory-draft-'+(tab===p?'apartment':'resident')+'-'+width);checks.push({page:'draft',width});}
  await button(tab,'Hủy bỏ',`document.querySelector(${text(modal)})`);
  await evaluate(tab,`[...document.querySelectorAll('button')].find(e=>e.textContent.includes(${text(open)})).click()`);
  await until(tab,`document.querySelector(${text(field)})?.value===''`);await button(tab,'Hủy bỏ',`document.querySelector(${text(modal)})`);
 }
 // Keep an unrelated resident edit draft open while realtime updates the profile underneath.
 await button(rd,'Chỉnh sửa');await until(rd,"!!document.querySelector('.resident-profile-editor')");
 await fill(rd,'.resident-profile-editor input','Nháp cư dân còn nguyên');
 await button(ad,'Thêm chủ sở hữu');await until(ad,"!!document.querySelector('.owner-dialog .pf-select__trigger')");
 await select(ad,'Chủ sở hữu mới',person.residentCode);await tap(ad,'.owner-dialog header button');
 await button(ad,'Thêm chủ sở hữu');await until(ad,`document.querySelector('.owner-dialog .pf-select__value')?.textContent.includes(${text(person.residentCode)})`);
 await button(ad,'Thêm chủ sở hữu',"document.querySelector('.owner-dialog footer')");
 await until(ad,`document.querySelector('.owner-card')?.textContent.includes(${text(person.fullName)})`);
 await until(rd,`document.querySelector('.ownership-card')?.textContent.includes(${text(unit.unitNumber)})`);
 await until(p,`[...document.querySelectorAll('tbody tr')].some(r=>r.textContent.includes(${text(unit.unitNumber)})&&r.textContent.includes(${text(person.fullName)}))`);
 await until(rl,`[...document.querySelectorAll('tbody tr')].some(r=>r.textContent.includes(${text(person.residentCode)})&&r.textContent.includes(${text(unit.unitNumber)}))`);
 assert.equal(await evaluate(rd,"document.querySelector('.resident-profile-editor input').value"),'Nháp cư dân còn nguyên');
 await button(ad,'Thêm chủ sở hữu',"document.querySelector('.owner-card')");
 await until(ad,"[...document.querySelectorAll('.pf-toast')].some(t=>t.textContent.includes('Căn hộ đã có chủ sở hữu hiện tại.'))");
 assert.equal(await evaluate(ad,"!!document.querySelector('.owner-dialog')"),false);
 const blocked=await apiRequest(p,'POST','/api/v1/apartments/'+unit.id+'/owners',{ownerResidentId:residents.body.items.find(x=>x.id!==person.id).id});assert.equal(blocked.status,409);
 await tap(rd,'.resident-profile-editor header button');await button(rd,'Chỉnh sửa');await until(rd,"document.querySelector('.resident-profile-editor input')?.value==='Nháp cư dân còn nguyên'");await button(rd,'Hủy bỏ',"document.querySelector('.resident-profile-editor')");
 await tap(ad,'.end-owner');await until(ad,"!!document.querySelector('dialog[open] .pf-dialog__primary:not(:disabled)')");
 await tap(ad,'dialog[open] .pf-dialog__primary');
 await until(ad,"document.querySelector('.owner-card')?.textContent.includes('Chưa xác định chủ sở hữu')");
 await until(rd,`!document.querySelector('.ownership-card > .compact-list')?.textContent.includes(${text(unit.unitNumber)})`);
 await until(p,`[...document.querySelectorAll('tbody tr')].some(r=>r.textContent.includes(${text(unit.unitNumber)})&&!r.textContent.includes(${text(person.fullName)}))`);
 await until(rl,`[...document.querySelectorAll('tbody tr')].some(r=>r.textContent.includes(${text(person.residentCode)})&&!r.textContent.includes(${text(unit.unitNumber)}))`);
 // Re-add and end from the resident screen; all other tabs must follow without reload.
 await button(rd,'Thêm quyền sở hữu');await until(rd,"!!document.querySelector('.ownership-dialog .pf-select__trigger:not(:disabled)')");
 await select(rd,'Căn hộ thêm quyền sở hữu',unit.unitNumber);
 await button(rd,'Thêm quyền sở hữu',"document.querySelector('.ownership-dialog footer')");
 await until(rd,"!!document.querySelector('dialog[open] .pf-dialog__primary:not(:disabled)')");await tap(rd,'dialog[open] .pf-dialog__primary');
 await until(ad,`document.querySelector('.owner-card')?.textContent.includes(${text(person.fullName)})`);
 await until(p,`[...document.querySelectorAll('tbody tr')].some(r=>r.textContent.includes(${text(unit.unitNumber)})&&r.textContent.includes(${text(person.fullName)}))`);
 await tap(rd,'.ownership-card > .compact-list .compact-end');await until(rd,"!!document.querySelector('dialog[open] .pf-dialog__primary:not(:disabled)')");await tap(rd,'dialog[open] .pf-dialog__primary');
 await until(ad,"document.querySelector('.owner-card')?.textContent.includes('Chưa xác định chủ sở hữu')");
 await until(rl,`[...document.querySelectorAll('tbody tr')].some(r=>r.textContent.includes(${text(person.residentCode)})&&!r.textContent.includes(${text(unit.unitNumber)}))`);
 await until(rd,"document.querySelectorAll('.ownership-history .compact-item').length===2");
 await rpc({action:'directory-verified',apartmentId:unit.id,residentId:person.id});
 scenarios.push('single-owner-api-conflict','four-tabs-add-end-realtime','resident-draft-preserved-during-realtime','create-draft-backdrop-escape-X-cancel','owner-choice-draft-preserved');
};
