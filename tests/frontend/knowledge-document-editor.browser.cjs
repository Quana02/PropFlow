const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { pathToFileURL } = require('node:url');
const { execFile } = require('node:child_process');
const { promisify } = require('node:util');

const browser = [process.env.RESIDENT_TEST_BROWSER, 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', '/usr/bin/chromium']
    .find(candidate => candidate && fs.existsSync(candidate));
if (!browser) throw new Error('Set RESIDENT_TEST_BROWSER to a Chromium executable.');

const editor = fs.readFileSync(path.resolve(__dirname, '../../src/PropFlow.Web.Client/wwwroot/js/knowledge-document-editor.js'), 'utf8');
const fixture = `<!doctype html><html lang="vi"><meta charset="utf-8"><body>
    <article id="paper"><div id="draft" contenteditable="true"></div></article>
    <article id="preview-paper"><div id="preview"></div></article>
    <div id="invalid"></div>
    <script type="module">${editor}
    const check = (condition, label) => { if (!condition) throw new Error(label); };
    try {
        const draft = document.querySelector('#draft');
        const state = mount(document.querySelector('#paper'), draft, null, '# Tiêu đề\\n\\nNội dung cần in', null, true);
        const range = document.createRange();
        range.selectNodeContents(draft.lastElementChild);
        draft.focus();
        document.getSelection().removeAllRanges();
        document.getSelection().addRange(range);
        document.dispatchEvent(new Event('selectionchange'));
        state.apply('bold');
        state.apply('fontName', 'Georgia');
        state.apply('fontSize', '5');
        state.apply('justifyCenter');
        const end = document.createRange();
        end.selectNodeContents(draft.lastElementChild);
        end.collapse(false);
        document.getSelection().removeAllRanges();
        document.getSelection().addRange(end);
        document.dispatchEvent(new Event('selectionchange'));
        state.apply('table');
        state.setLayout({ paper: 'letter', orientation: 'landscape', margins: 'narrow', spacing: '1.5' });
        const saved = state.read();
        check(saved.changed, 'dirty flag');
        check(saved.content.includes('Nội dung cần in'), 'plain text');

        const preview = document.querySelector('#preview');
        const read = mount(document.querySelector('#preview-paper'), preview, null, saved.content, saved.editorState, false);
        check(!preview.isContentEditable, 'preview read only');
        check([...preview.querySelectorAll('p, div')].some(block => block.style.textAlign === 'center'), 'alignment round trip');
        check(!!preview.querySelector('b, strong'), 'bold round trip');
        check([...preview.querySelectorAll('span')].some(span => span.style.fontFamily === 'Georgia'), 'font round trip');
        check([...preview.querySelectorAll('span')].some(span => span.style.fontSize === '18pt'), 'font size round trip');
        check(preview.querySelectorAll('td').length === 9, 'table round trip');
        check(read.getLayout().margins === 'narrow' && read.getLayout().orientation === 'landscape', 'layout round trip');

        const invalid = document.querySelector('#invalid');
        mount(invalid, invalid, null, 'Văn bản dự phòng', '{"version":1,"nodes":[{"tag":"iframe","children":[]}]}', false).dispose();
        check(!invalid.querySelector('iframe') && invalid.textContent === 'Văn bản dự phòng', 'invalid nodes remain inert');
        read.dispose(); state.dispose();
        document.body.dataset.passed = 'true';
    } catch (error) { document.body.dataset.error = error.message; }
    </script></body></html>`;

(async () => {
    const tempRoot = path.resolve(os.tmpdir());
    const directory = fs.mkdtempSync(path.join(tempRoot, 'propflow-knowledge-editor-'));
    try {
        const file = path.join(directory, 'editor.html');
        fs.writeFileSync(file, fixture);
        const sandboxArgs = process.env.PROPFLOW_BROWSER_NO_SANDBOX === '1' ? ['--no-sandbox'] : [];
        const execution = promisify(execFile)(browser, ['--headless=new', '--disable-gpu', '--no-first-run', ...sandboxArgs,
            '--disable-background-networking', '--disable-extensions', `--user-data-dir=${path.join(directory, 'profile')}`, '--dump-dom', pathToFileURL(file).href],
            { timeout: 30000, windowsHide: true });
        console.log(`Headless browser PID ${execution.child.pid}`);
        const { stdout } = await execution;
        const body = stdout.match(/<body[^>]*>/)?.[0];
        assert.match(body ?? '', /data-passed="true"/, body ?? 'Browser produced no document');
        console.log('Knowledge document editor browser checks passed.');
    } finally {
        if (path.dirname(path.resolve(directory)) === tempRoot && path.basename(directory).startsWith('propflow-knowledge-editor-'))
            fs.rmSync(directory, { recursive: true, force: true, maxRetries: 5, retryDelay: 100 });
    }
})().catch(error => { console.error(error); process.exitCode = 1; });
