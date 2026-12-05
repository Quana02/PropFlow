const assert=require('node:assert/strict');
exports.verify=async function({p,newPage,login,navigate,until,evaluate,wait,send,shot,network,scenarios,apiRequest}){
 for(const [page,route] of [[p,'/operations/utility-insights']]){
  await navigate(page,route);await until(page,"!!document.querySelector('button[aria-label=\"Tháng sử dụng\"]:not(:disabled)')");
  const requests=()=>network.filter(x=>x.page===page.name&&x.path==='/api/v1/utility-insights'&&x.method==='GET').length;
  const before=requests();
  await evaluate(page,"document.querySelector('button[aria-label=\"Tháng sử dụng\"]').click()");
  await until(page,"!!document.querySelector('[role=listbox]:popover-open')");
  await evaluate(page,"[...document.querySelectorAll('[role=listbox]:popover-open [role=option]')].find(x=>x.textContent.trim()==='Tháng 1').click()");
  await wait(150);assert.equal(requests(),before,'Month picker must not apply until submitted');
  await evaluate(page,"document.querySelector('.utility-filters button[type=submit]').click()");
  await until(page,"!document.querySelector('.utility-empty[role=status]')&&!document.querySelector('.utility-filters fieldset:disabled')");
  assert.ok(network.some(x=>x.page===page.name&&x.path==='/api/v1/utility-insights'&&x.status===200&&x.query.includes('-01-01')),'Actual API query must include selected month');
  for(const width of [1440,768,390])for(const theme of ['light','dark']){
   await send('Emulation.setDeviceMetricsOverride',{width,height:900,deviceScaleFactor:1,mobile:width<600},page.session);
   await evaluate(page,`document.documentElement.dataset.theme=${JSON.stringify(theme)};document.documentElement.classList.toggle('dark',${theme==='dark'})`);await wait(150);
   await shot(page,`utility-real-${page===p?'manager':'accountant'}-${width}-${theme}`);
   assert.ok(await evaluate(page,"document.documentElement.scrollWidth<=innerWidth+1"),'Utility page overflow');
  }
 }
 const accountant=await newPage('utility-accountant');await login(accountant,'ACCOUNTANT');
 await navigate(accountant,'/finance/dashboard');await until(accountant,"!!document.querySelector('.app-rail')");
 assert.equal(await evaluate(accountant,"!!document.querySelector('a[href=\"/finance/utility-insights\"],a[href=\"/operations/utility-insights\"]')"),false,'Accountant navigation must not expose utility analysis');
 for(const route of ['/finance/utility-insights','/operations/utility-insights']){
  await navigate(accountant,route);await until(accountant,"[...document.querySelectorAll('[role=alert]')].some(x=>x.textContent.includes('không có quyền truy cập'))");
  assert.equal(await evaluate(accountant,"!!document.querySelector('.utility-workspace')"),false,'Direct URLs must not render analysis for accountant');
 }
 assert.equal((await apiRequest(accountant,'GET','/api/v1/utility-insights?month=2026-10-01')).status,403);
 scenarios.push('utility-real-manager-month-select-explicit-apply-api-query-responsive-accountant-menu-route-api-denied');
};
