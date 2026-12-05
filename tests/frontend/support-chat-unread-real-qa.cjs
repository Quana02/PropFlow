const assert=require('node:assert/strict');
exports.verify=async({p,newPage,login,navigate,until,evaluate,apiRequest,send,shot,checks,scenarios,wait,rpc})=>{
 const dot='.support-chat-unread-dot';
 async function unread(expected){let state;for(let n=0;n<100;n++){state=await apiRequest(p,'GET','/api/v1/support-chat/availability');if(state.status===200&&state.body.unreadMessageCount===expected)return;await wait(100);}assert.equal(state.body.unreadMessageCount,expected,'Persisted server unread count');}
 await send('Emulation.setDeviceMetricsOverride',{width:1440,height:900,deviceScaleFactor:1,mobile:false},p.session);
 await rpc({action:'progress',phase:'wait-manager-chat-ready'});
 await until(p,"!!document.querySelector('.support-presence button:not(:disabled)')",400);
 let ready;for(let n=0;n<50;n++){ready=await apiRequest(p,'PUT','/api/v1/support-chat/availability',{available:true});if(ready.status===200)break;await wait(200);}assert.equal(ready.status,200);
 await rpc({action:'progress',phase:'manager-chat-ready'});
 await until(p,"document.querySelector('.support-presence button')?.textContent.includes('Tạm dừng')");
 assert.equal(await evaluate(p,`!!document.querySelector('${dot}')`),false);
 const resident=await newPage('resident-unread');await login(resident,'RESIDENT');
 await navigate(resident,'/resident/contact-management');await until(resident,"!!document.querySelector('#support-message')");
 await evaluate(resident,"(()=>{const e=document.querySelector('#support-message');e.value='Tin nhắn đầu cho manager';e.dispatchEvent(new Event('input',{bubbles:true}))})()");
 await until(resident,"!!document.querySelector('.support-send:not(:disabled)')");await evaluate(resident,"document.querySelector('.support-send').click()");
 await until(p,`document.querySelector('${dot}')?.getAttribute('aria-label').startsWith('1 ')`);
 const list=await apiRequest(p,'GET','/api/v1/support-chat/conversations?page=1');assert.equal(list.status,200);const first=list.body.items[0];assert.ok(first);
 for(const width of [390,768,1440])for(const theme of ['light','dark']){
  await send('Emulation.setDeviceMetricsOverride',{width,height:900,deviceScaleFactor:1,mobile:false},p.session);
  await evaluate(p,`document.documentElement.dataset.theme=${JSON.stringify(theme)};document.documentElement.classList.toggle('dark',${theme==='dark'})`);
  await evaluate(p,"document.querySelector('a[href=\"/manager/support-chat\"]').scrollIntoView({block:'center',inline:'center',behavior:'instant'})");await wait(150);
  assert.ok(await evaluate(p,`(()=>{const d=document.querySelector('${dot}'),r=d.getBoundingClientRect();return r.width>=9&&r.height>=9&&r.left>=0&&r.right<=innerWidth&&r.top>=0&&r.bottom<=innerHeight&&getComputedStyle(d).backgroundColor==='rgb(239, 68, 68)'})()`),'Unread red dot must be visible within viewport');
  await shot(p,'chat-unread-dot-'+width+'-'+theme);checks.push({page:'chat-unread-dot',width,theme});
 }
 await send('Emulation.setDeviceMetricsOverride',{width:1440,height:900,deviceScaleFactor:1,mobile:false},p.session);
 assert.equal((await apiRequest(resident,'POST','/api/v1/support-chat/conversations/'+first.id+'/close')).status,200);
 const opened=await apiRequest(resident,'POST','/api/v1/support-chat/conversations',{clientMessageId:crypto.randomUUID(),text:'Tin nhắn phiên thứ hai'});assert.equal(opened.status,200);const second=opened.body;assert.notEqual(first.id,second.id);
 await until(p,`document.querySelector('${dot}')?.getAttribute('aria-label').startsWith('2 ')`);
 await send('Page.reload',{},p.session);await until(p,`document.querySelector('${dot}')?.getAttribute('aria-label').startsWith('2 ')`);
 await navigate(p,'/manager/support-chat?conversation='+first.id);await send('Page.bringToFront',{},p.session);
 await until(p,`document.querySelector('${dot}')?.getAttribute('aria-label').startsWith('1 ')`,300);
 await navigate(p,'/manager/support-chat?conversation='+second.id);await send('Page.bringToFront',{},p.session);
 await unread(0);await until(p,`!document.querySelector('${dot}')`,300);
 const state=await apiRequest(p,'GET','/api/v1/support-chat/availability');assert.equal(state.body.unreadMessageCount,0);
 await navigate(p,'/buildings');await until(p,"!!document.querySelector('.support-presence')");
 const msg=await apiRequest(resident,'POST','/api/v1/support-chat/conversations/'+second.id+'/messages',{clientMessageId:crypto.randomUUID(),text:'Tin mới sau khi đã đọc'});assert.equal(msg.status,200);
 await until(p,`!!document.querySelector('${dot}')`);
 const other=await newPage('manager-other-unread-tab');await login(other,'MANAGER');await navigate(other,'/buildings');await until(other,`!!document.querySelector('${dot}')`);
 await navigate(p,'/manager/support-chat?conversation='+second.id);await send('Page.bringToFront',{},p.session);
 await unread(0);await until(p,`!document.querySelector('${dot}')`,300);await until(other,`!document.querySelector('${dot}')`,300);
 await rpc({action:'chat-unread-verified',conversationIds:[first.id,second.id]});
 scenarios.push('resident-UI-send-to-manager-red-dot-realtime','unread-survives-reload','closed-session-unread-preserved','reading-one-session-keeps-other-unread','seen-receipt-clears-dot-across-manager-tabs','new-message-restores-dot','red-dot-mobile-tablet-desktop-light-dark');
};
