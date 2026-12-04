// Real component CSS + Blazor's generated isolation selectors, exercised against both OS themes.
const fs = require('node:fs'), path = require('node:path'), os = require('node:os'), http = require('node:http');
const { spawn, execFile } = require('node:child_process');
const { once } = require('node:events');
const assert = require('node:assert/strict');
const root = path.resolve(__dirname, '../..');
const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
const read = file => fs.readFileSync(path.join(root, file), 'utf8');
const scopedRoot = process.env.PROPFLOW_SCOPED_CSS_ROOT || 'src/PropFlow.Web.Client/obj/Debug/net8.0/scopedcss';
const componentRoot = 'src/PropFlow.Web.Client/Features/RemoteOnlineSign/';
const css = read('src/PropFlow.Web/wwwroot/app.css');
// Resolve the actual generated scope, rather than stripping isolation from selectors.
function component(file, markup, folder = 'Features/RemoteOnlineSign/') {
    const generated = read(scopedRoot + '/' + folder + file + '.rz.scp.css');
    const scope = generated.match(/\[(b-[a-z0-9]+)\]/)[1];
    return `<style>${generated}</style>` + markup.replace(/<([a-z][\w-]*)(?=[\s>])/g, `<$1 ${scope}`);
}
const otp = component('Components/RemoteSignatureOtpModal.razor', `<div class="rsotp-backdrop"><section class="rsotp-modal" role="dialog"><header><div><h2>Xác thực ký hợp đồng</h2><p>Hoàn tất xác nhận chữ ký của bạn.</p></div><button class="rsotp-icon">×</button></header><div class="rsotp-body"><span class="rsotp-shield">OTP</span><h3>Nhập mã xác thực OTP</h3><p>Mã xác thực gửi đến email tài khoản.</p><dl><dt>Hợp đồng</dt><dd>Mua ô đỗ A20</dd><dt>Mã hợp đồng</dt><dd>HD-BDX-04122026-000015</dd></dl><div class="rsotp-input-wrap"><input class="rsotp-input"><div class="rsotp-digits"><span>1</span><span>2</span><span>3</span><span>4</span><span>5</span><span>6</span></div></div><p class="rsotp-expiry">Mã OTP hết hạn sau 4:22</p><p class="rsotp-error">Mã không hợp lệ.</p></div><footer><button class="rsotp-secondary">Hủy</button><button class="rsotp-primary">Xác nhận và ký</button></footer></section></div>`);
const detail = component('Pages/RemoteContractDetail.razor', `<section class="remote-workspace"><header class="workspace-header"><div class="workspace-title"><h1>Chi tiết hợp đồng</h1></div></header><div class="workspace-toolbar"><button>100%</button></div><div class="workspace-body"><aside class="workspace-pages"><h2>Trang</h2><button class="page-thumb current">Trang 1</button></aside><div class="workspace-document"></div><aside class="workspace-side"><p>Không gian hợp đồng</p></aside></div></section>`);
const finance = component('FinanceNumberField.razor', '<label class="finance-number">Số tiền<input value="100.000"><small class="field-error">Vui lòng kiểm tra số tiền</small></label>', 'Features/Finance/Components/')
    + component('RentalPricingEditor.razor', '<section class="rental-pricing"><p class="selected-price-version">Đơn giá hiện hành</p><table><tbody><tr class="selected-price-row"><td>100.000 đồng</td></tr></tbody></table><button>Lưu đơn giá</button></section>', 'Features/Finance/Components/')
    + component('FeeCatalog.razor', '<section class="billing-workspace"><h1>Loại phí</h1><p>Đơn giá dùng để tạo hóa đơn.</p><div class="fields"><label>Tên phí<input value="Phí quản lý"></label></div><div class="actions"><button>Thêm phí</button></div><table><thead><tr><th>Đơn giá</th></tr></thead><tbody><tr><td>100.000 đồng</td></tr></tbody></table><p class="error">Vui lòng kiểm tra</p><p class="notice">Đã cập nhật</p></section>', 'Features/Finance/Components/');
const oauth = component('SePayOAuthConnect.razor', '<section class="oauth-connect"><div class="oauth-heading"><h3>Kết nối ngân hàng</h3><p>Thiết lập tài khoản nhận tiền.</p></div><ol class="oauth-steps"><li>Xác nhận tài khoản</li></ol><div class="connection-actions"><button class="primary-action">Kết nối</button><button class="secondary-action">Xem hướng dẫn</button></div><p class="connection-help">Kiểm tra kết nối</p><p class="form-error">Không thể kết nối</p></section>', 'Features/Administration/Components/');
const signature = component('Components/RemoteSignatureModal.razor', '<section class="rsm-modal"><nav><button class="active">Vẽ chữ ký</button><button>Tải ảnh</button></nav><div class="rsm-body"><div class="rsm-type-preview">Nguyễn Văn A</div><div class="rsm-upload">Tải chữ ký lên</div><small class="rsm-count">0/50</small></div><footer><button class="rsm-secondary">Hủy</button><button class="rsm-primary">Yêu cầu OTP</button></footer></section>');
const host = component('RemoteContractLayout.razor', '<div class="remote-contract-host">') + detail + finance + oauth + signature + otp + '</div>';
const editorMode = process.argv.includes('--resident-editor');
const editorCss = editorMode ? read(scopedRoot + '/Features/Resident/Management/Pages/ResidentDetail.razor.rz.scp.css') : '';
const markup = editorMode ? read('artifacts/resident-email-editor.html') : host;
const html = `<!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><style>*{box-sizing:border-box}body{margin:0}${css}${editorCss}*{transition:none!important}</style></head><body id="app-body">${markup}</body></html>`;
const browserPath = [process.env.RESIDENT_TEST_BROWSER, '/usr/bin/google-chrome', 'C:/Program Files/Google/Chrome/Application/chrome.exe', 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'].find(file => file && fs.existsSync(file));
assert.ok(browserPath, 'A browser is required');
const profileRoot=path.join(root,'artifacts','browser-profiles');fs.mkdirSync(profileRoot,{recursive:true});
const profile = fs.mkdtempSync(path.join(profileRoot, 'propflow-remote-theme-'));
const server = http.createServer((req, res) => { res.setHeader('Content-Type', 'text/html; charset=utf-8'); res.end(html); });
let browser, socket, port, debugPort, sequence = 0;
const pending = new Map();
function send(method, params = {}, sessionId) {
    return new Promise((resolve, reject) => {
        const id = ++sequence;
        const timer = setTimeout(() => { pending.delete(id); reject(Error(method + ' timeout')); }, 15000);
        pending.set(id, { resolve: value => { clearTimeout(timer); resolve(value); }, reject: error => { clearTimeout(timer); reject(error); } });
        socket.send(JSON.stringify({ id, method, params, ...(sessionId ? { sessionId } : {}) }));
    });
}
(async () => {
    try {
        server.listen(0, '127.0.0.1'); await once(server, 'listening'); port = server.address().port;
        browser = spawn(browserPath, ['--headless=new', '--remote-debugging-port=0', '--remote-debugging-address=127.0.0.1', '--user-data-dir=' + profile, '--no-first-run', '--disable-background-networking', 'about:blank'], { windowsHide: true, stdio: 'ignore' });
        console.log(JSON.stringify({ browserPid: browser.pid, serverPort: port }));
        const active = path.join(profile, 'DevToolsActivePort');
        for (let i = 0; i < 300 && !fs.existsSync(active); i++) await wait(50);
        const [portText, endpoint] = fs.readFileSync(active, 'utf8').trim().split(/\r?\n/); debugPort = Number(portText);
        socket = new WebSocket('ws://127.0.0.1:' + debugPort + endpoint); await once(socket, 'open');
        socket.addEventListener('message', event => { const m = JSON.parse(event.data), callback = pending.get(m.id); if (callback) { pending.delete(m.id); m.error ? callback.reject(Error(m.error.message)) : callback.resolve(m.result); } });
        const target = await send('Target.createTarget', { url: 'http://127.0.0.1:' + port });
        const session = (await send('Target.attachToTarget', { targetId: target.targetId, flatten: true })).sessionId;
        async function evaluate(expression) { const r = await send('Runtime.evaluate', { expression, returnByValue: true, awaitPromise: true }, session); if (r.exceptionDetails) throw Error(r.exceptionDetails.text); return r.result.value; }
        for (let i = 0; i < 100 && !await evaluate(`!!document.querySelector('${editorMode ? '.resident-profile-editor' : '.rsotp-modal'}')`); i++) await wait(50);
        const checks = [];
        for (const width of [1440, 390, 320]) for (const system of ['light', 'dark']) for (const theme of ['light', 'dark']) {
            await send('Emulation.setDeviceMetricsOverride', { width, height: 1000, deviceScaleFactor: 1, mobile: false }, session);
            await send('Emulation.setEmulatedMedia', { features: [{ name: 'prefers-color-scheme', value: system }] }, session);
            await evaluate(`document.documentElement.className='${theme}';document.documentElement.dataset.theme='${theme}'`);
            const result = await evaluate(`(() => {
                const rgb = value => value.match(/[\\d.]+/g).map((v,i)=>Number(v)*(value.startsWith('color(srgb ')&&i<3?255:1));
                function bg(el) { if (!el) return [255,255,255]; const c=rgb(getComputedStyle(el).backgroundColor), b=bg(el.parentElement), a=c[3]??1; return c.slice(0,3).map((v,i)=>v*a+b[i]*(1-a)); }
                const lum=c=>c.slice(0,3).map(v=>{v/=255;return v<=.04045?v/12.92:((v+.055)/1.055)**2.4}).reduce((s,v,i)=>s+v*[.2126,.7152,.0722][i],0);
                const editor=!!document.querySelector('.resident-profile-editor');
                const text=editor ? ['.resident-profile-editor h2','.resident-profile-editor label','.resident-profile-editor input[type=email]','.email-change-confirmation p','.email-change-confirmation strong','.email-change-confirmation label','.resident-profile-editor .resident-primary','.resident-profile-editor .resident-cancel'] : ['.rsotp-modal h2','.rsotp-modal header p','.rsotp-body h3','.rsotp-body>p','.rsotp-body dt','.rsotp-body dd','.rsotp-digits span','.rsotp-error','.rsotp-primary','.workspace-title h1','.workspace-pages h2','.page-thumb','.finance-number input','.finance-number .field-error','.selected-price-version','.selected-price-row td','.rental-pricing button','.billing-workspace h1','.billing-workspace>p','.billing-workspace input','.billing-workspace button','.billing-workspace th','.billing-workspace td','.billing-workspace .error','.billing-workspace .notice','.oauth-heading h3','.oauth-heading p','.oauth-steps li','.connection-actions .primary-action','.connection-actions .secondary-action','.connection-help','.form-error','.rsm-modal nav button','.rsm-modal nav .active','.rsm-type-preview','.rsm-upload','.rsm-count','.rsm-secondary','.rsm-primary'];
                const failures=text.flatMap(selector=>{const el=document.querySelector(selector),f=lum(rgb(getComputedStyle(el).color)),b=lum(bg(el)),ratio=(Math.max(f,b)+.05)/(Math.min(f,b)+.05);return ratio<4.5?[{selector,ratio}]:[]});
                const surfaceSelectors=editor ? ['.resident-profile-editor','.resident-profile-editor input[type=email]','.email-change-confirmation','.resident-profile-editor footer'] : ['.rsotp-modal','.rsotp-body dl','.rsotp-digits span','.workspace-header','.workspace-toolbar','.workspace-pages','.workspace-side','.finance-number input','.billing-workspace input','.billing-workspace table','.oauth-connect','.rsm-modal','.rsm-upload'];
                const surfaces=surfaceSelectors.map(selector=>({selector,background:bg(document.querySelector(selector))}));
                if(editor){
                    const footer=document.querySelector('.resident-profile-editor footer').getBoundingClientRect();
                    if(footer.bottom>innerHeight||footer.top<0)failures.push({selector:'footer',reason:'Save action outside viewport'});
                    if(document.querySelector('.email-change-confirmation input[type=checkbox]').getBoundingClientRect().height>24)
                        failures.push({selector:'checkbox',reason:'Checkbox stretched by text field styles'});
                    return {failures,surfaces,overflow:document.documentElement.scrollWidth>innerWidth+1};
                }
                const errorStyle=getComputedStyle(document.querySelector('.rsotp-error'));
                const expectedError=getComputedStyle(document.documentElement).getPropertyValue('--pf-danger').trim();
                const probe=document.createElement('span');probe.style.color=expectedError;document.body.append(probe);
                if(errorStyle.color!==getComputedStyle(probe).color)failures.push({selector:'.rsotp-error',reason:'Error must use the danger color'});
                probe.remove();
                return {failures,surfaces,overflow:document.documentElement.scrollWidth>innerWidth+1};
            })()`);
            const wrongSurfaces = result.surfaces.filter(s => theme === 'dark' ? Math.max(...s.background)>115 : Math.min(...s.background)<180);
            checks.push({ width, system, theme, failures: result.failures, wrongSurfaces, overflow: result.overflow });
            if (width === 1440 && system !== theme) { const shot=await send('Page.captureScreenshot',{format:'png'},session);fs.mkdirSync(path.join(root,'artifacts/theme'),{recursive:true});fs.writeFileSync(path.join(root,`artifacts/theme/${editorMode ? 'resident-email' : 'remote'}-${theme}.png`),Buffer.from(shot.data,'base64')); }
        }
        console.log(JSON.stringify({ checks }, null, 2));
        assert.ok(checks.every(c => !c.failures.length && !c.wrongSurfaces.length && !c.overflow), 'Theme/contrast/overflow regression');
        if (process.argv.includes('--export-logo')) {
            const svg = read('src/PropFlow.Web/wwwroot/favicon.svg');
            await evaluate(`document.head.innerHTML='';document.documentElement.className='';document.body.style.cssText='margin:0;background:transparent';document.body.innerHTML=${JSON.stringify(svg)};document.querySelector('svg').style.cssText='display:block;width:100vw;height:100vh'`);
            await send('Emulation.setDefaultBackgroundColorOverride', { color: {r:0,g:0,b:0,a:0} }, session);
            for (const [size, file] of [[48,'src/PropFlow.Web/wwwroot/favicon.png'], [180,'src/PropFlow.Web/wwwroot/apple-touch-icon.png'], [512,'artifacts/theme/logo-transparent.png']]) {
                await send('Emulation.setDeviceMetricsOverride', {width:size,height:size,deviceScaleFactor:1,mobile:false},session);
                const shot=await send('Page.captureScreenshot',{format:'png'},session);
                fs.writeFileSync(path.join(root,file),Buffer.from(shot.data,'base64'));
                const alpha = await evaluate(`(async()=>{
                    const img=new Image();img.src='data:image/png;base64,${shot.data}';await img.decode();
                    const canvas=document.createElement('canvas');canvas.width=img.width;canvas.height=img.height;
                    const ctx=canvas.getContext('2d');ctx.drawImage(img,0,0);const pixels=ctx.getImageData(0,0,canvas.width,canvas.height).data;
                    const corners=[0,canvas.width-1,(canvas.height-1)*canvas.width,canvas.width*canvas.height-1];
                    return {transparentCorners:corners.every(i=>pixels[i*4+3]===0),opaquePixels:Array.from(pixels).filter((v,i)=>i%4===3&&v===255).length};
                })()`);
                assert.ok(alpha.transparentCorners && alpha.opaquePixels > size, 'Logo must have genuine alpha and visible artwork');
                console.log(JSON.stringify({file,size,...alpha}));
            }
        }
    } catch (error) { console.error(error.message); process.exitCode = 1; }
    finally {
        if (socket?.readyState === WebSocket.OPEN) { try { await send('Browser.close'); } catch {} socket.close(); }
        if (browser && browser.exitCode === null) { await Promise.race([once(browser, 'exit'), wait(5000)]); if (browser.exitCode === null) { if(process.platform==='win32') await new Promise(resolve => execFile('taskkill', ['/PID', String(browser.pid), '/T', '/F'], { windowsHide: true }, resolve)); else browser.kill('SIGKILL'); } }
        server.closeAllConnections(); await new Promise(resolve => server.close(resolve));
        for (const callback of pending.values()) callback.reject(Error('Browser closed')); pending.clear();
        const resolved=path.resolve(profile); if(resolved.startsWith(path.resolve(profileRoot)+path.sep)&&path.basename(resolved).startsWith('propflow-remote-theme-')) fs.rmSync(resolved,{recursive:true,force:true,maxRetries:5,retryDelay:100});
        console.log(JSON.stringify({ cleanupComplete: true, browserPid: browser?.pid, serverPort: port, debugPort }));
    }
})();
