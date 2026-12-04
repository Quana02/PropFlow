const assert=require('node:assert/strict'),test=require('node:test'),vm=require('node:vm');
const {verify}=require('./remote-sign-real-qa.cjs');
test('contract list polling tolerates the document replacement during navigation',async()=>{
 let gets=0,updates=0,checkedNavigation=false;const scenarios=[];
 await verify({p:{session:'fixture'},navigate:async()=>{},wait:async()=>{},send:async()=>{},shot:async()=>{},scenarios,
  evaluate:async(_p,expression)=>expression.includes('Chờ chủ đầu tư ký')?false:true,
  until:async(_p,expression)=>{
   if(!expression.startsWith('document.body'))return;
   // Execute the real journey's polling expression while navigation has
   // detached the old body, then again after the new page has rendered.
   assert.equal(vm.runInNewContext(expression,{document:{body:null}}),undefined);
   assert.equal(vm.runInNewContext(expression,{document:{body:{textContent:'Fixture đã cập nhật'}}}),true);
   checkedNavigation=true;
  },
  apiRequest:async(_p,method,route)=>{
   if(route.endsWith('/resident-candidates'))return {status:200,body:[{}]};
   if(method==='POST')return {status:201,body:{id:'owned-contract'}};
   if(method==='PUT')return {status:++updates===1?200:409};
   if(method==='DELETE')return {status:204};
   return ++gets===1?{status:200,body:{contractName:'Fixture hợp đồng thực tế',contractCode:'HD-FIXTURE',version:1}}:{status:404};
  }
 });
 assert.ok(checkedNavigation);assert.equal(scenarios.length,1);
});
