const test=require('node:test'),assert=require('node:assert/strict'),vm=require('node:vm'),fs=require('node:fs'),path=require('node:path');
const source=fs.readFileSync(path.join(__dirname,'../../src/PropFlow.Web.Client/wwwroot/js/landing.js'),'utf8');
test('missing Three CDN leaves authentication navigation and theme usable without throwing',()=>{
 const events={},container={children:[]};
 const panels=new Map(['view-right-login','view-right-forgot'].map(id=>[id,{classList:{add(){},remove(){}}}]));
 const document={documentElement:{dataset:{theme:'dark'}},getElementById(id){return id==='threejs-bg'?container:panels.get(id)||null;}};
 const window={addEventListener(name,callback){events[name]=callback;}};
 vm.runInNewContext(source,{window,document});
 assert.doesNotThrow(()=>window.initLandingPage());
 assert.doesNotThrow(()=>events['propflow:themechange']());
 assert.doesNotThrow(()=>window.switchToForgotPassword());
 assert.equal(window.currentScreen,'forgot');
 assert.equal(container.children.length,0);
});
