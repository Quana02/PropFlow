const assert=require('node:assert/strict');

exports.verify=async function({p,newPage,login,navigate,until,evaluate,send,key,shot,wait,checks,scenarios}){
 for(const [role,route] of [['MANAGER','/buildings'],['STAFF','/staff/service-requests'],['ADMIN','/admin/dashboard'],['RESIDENT','/resident']]){
  const page=role==='MANAGER'?p:await newPage('guide-'+role.toLowerCase());
  if(page!==p)await login(page,role);
  await navigate(page,route);await until(page,"!!document.querySelector('.guide-trigger')");
  await until(page,"!!document.querySelector('img.app-brand-mark,img.resident-brand-mark')?.naturalWidth");
  for(const width of [1440,768,390])for(const theme of ['light','dark']){
   await send('Emulation.setDeviceMetricsOverride',{width,height:900,deviceScaleFactor:1,mobile:width<600},page.session);
   await evaluate(page,`document.documentElement.dataset.theme=${JSON.stringify(theme)};document.documentElement.classList.toggle('dark',${theme==='dark'})`);
   await evaluate(page,"document.querySelector('.guide-trigger').focus();document.querySelector('.guide-trigger').click()");
   await until(page,"!!document.querySelector('dialog.quick-guide[open]')");
   const total=await evaluate(page,"Number(document.querySelector('.guide-progress').getAttribute('aria-valuemax'))");
   assert.ok(total>=5,'Expected role-specific guide steps');
   for(let step=1;step<=total;step++){
    await until(page,`document.querySelector('.guide-step')?.textContent.trim()===${JSON.stringify(step+'/'+total)}`);
    assert.ok(await evaluate(page,"(()=>{const d=document.querySelector('dialog.quick-guide[open]'),c=d.querySelector('.guide-card').getBoundingClientRect(),b=d.querySelector('.guide-next').getBoundingClientRect();return c.left>=0&&c.right<=innerWidth+1&&c.top>=0&&c.bottom<=innerHeight+1&&b.bottom<=innerHeight+1&&document.documentElement.scrollWidth<=innerWidth+1})()"),'Tour card/footer must stay inside viewport');
    if(step===2){
     await evaluate(page,"document.querySelector('.guide-back').click()");
     await until(page,"document.querySelector('.guide-step')?.textContent.trim().startsWith('1/')");
     assert.ok(await evaluate(page,"document.querySelector('.guide-back').disabled"));
     await evaluate(page,"document.querySelector('.guide-next').click()");
     await until(page,"document.querySelector('.guide-step')?.textContent.trim().startsWith('2/')");
    }
    if(step===3)await shot(page,`guide-${role.toLowerCase()}-${width}-${theme}`);
    await evaluate(page,"document.querySelector('.guide-next').click()");
   }
   await until(page,"!document.querySelector('dialog.quick-guide[open]')");
   assert.ok(await evaluate(page,"document.activeElement?.matches('.guide-trigger')"),'Completion must restore trigger focus');
   checks.push({feature:'quick-guide',role,width,theme,steps:total});
  }
  await evaluate(page,"document.querySelector('.guide-trigger').click()");await until(page,"!!document.querySelector('dialog.quick-guide[open]')");
  await evaluate(page,"document.querySelector('.guide-next').focus()");await key(page,'Tab',9);
  assert.ok(await evaluate(page,"!!document.activeElement?.closest('dialog.quick-guide[open]')"),'Tab must stay inside tour');
  await key(page,'Escape',27);await until(page,"!document.querySelector('dialog.quick-guide[open]')");
  assert.ok(await evaluate(page,"document.activeElement?.matches('.guide-trigger')"),'Escape must restore trigger focus');
  await evaluate(page,"document.querySelector('.guide-trigger').click()");await until(page,"!!document.querySelector('dialog.quick-guide[open]')");
  await evaluate(page,"document.querySelector('.guide-skip').click()");await until(page,"!document.querySelector('dialog.quick-guide[open]')");
  await evaluate(page,"document.querySelector('.guide-trigger').click()");await until(page,"!!document.querySelector('dialog.quick-guide[open]')");
  assert.ok(await evaluate(page,"(()=>{const a=[...document.querySelectorAll('[data-quick-guide-scope] a[href]')].find(a=>{const u=new URL(a.href,location.href);return u.origin===location.origin&&u.pathname!==location.pathname&&!a.href.includes('#')});if(!a)return false;a.click();return true})()"),'Expected an existing internal navigation link');
  await wait(300);
  await until(page,"!document.querySelector('dialog.quick-guide[open]')");
 }
 const accountant=await newPage('guide-accountant');await login(accountant,'ACCOUNTANT');await navigate(accountant,'/finance/dashboard');
 await until(accountant,"!!document.querySelector('.app-shell')");assert.equal(await evaluate(accountant,"document.querySelectorAll('.guide-trigger').length"),0);
 await until(accountant,"!!document.querySelector('img.app-brand-mark')?.naturalWidth");
 await until(accountant,"!!document.querySelector('.app-shell-internal .app-mobile-dock')&&!!document.querySelector('[data-purpose=weather-widget]')");
 for(const width of [1440,768,390])for(const theme of ['light','dark']){
  await send('Emulation.setDeviceMetricsOverride',{width,height:900,deviceScaleFactor:1,mobile:width<600},accountant.session);
  await evaluate(accountant,`document.documentElement.dataset.theme=${JSON.stringify(theme)};document.documentElement.classList.toggle('dark',${theme==='dark'})`);await wait(150);
  assert.ok(await evaluate(accountant,"document.documentElement.scrollWidth<=innerWidth+1"),'Accountant shell must fit the viewport');
  if(width===390)assert.equal(await evaluate(accountant,"getComputedStyle(document.querySelector('.app-mobile-dock .rail-links')).flexDirection"),'row');
  await shot(accountant,`accountant-shell-${width}-${theme}`);
 }
 const money=await evaluate(accountant,`(async()=>{
  const {attach,detach}=await import('/Shared/Forms/PropFlowMoneyBehavior.razor.js?v=20261211-1');
  const input=document.createElement('input');input.type='text';input.value='1.000.000';document.body.append(input);attach(input);
  try{
   input.dispatchEvent(new InputEvent('beforeinput',{inputType:'insertFromPaste',bubbles:true}));input.value='1.5';input.setSelectionRange(3,3);
   input.dispatchEvent(new InputEvent('input',{inputType:'insertFromPaste',bubbles:true}));const pasted=input.value;
   input.value='1.000.000';input.dispatchEvent(new InputEvent('beforeinput',{inputType:'insertText',bubbles:true}));input.value+='0';input.setSelectionRange(input.value.length,input.value.length);
   input.dispatchEvent(new InputEvent('input',{inputType:'insertText',bubbles:true}));return {pasted,typed:input.value};
  }finally{detach(input);input.remove()}
 })()`);
 assert.deepEqual(money,{pasted:'1.5',typed:'10.000.000'});
 scenarios.push('accountant-shell-weather-horizontal-mobile-dock-six-viewports-and-money-native-input-events');
 scenarios.push('quick-guide-real-five-role-logins-four-tours-all-steps-back-complete-escape-tab-reopen-skip-navigation-390-768-1440-light-dark');
};
