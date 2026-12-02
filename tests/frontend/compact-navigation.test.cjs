const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const root = path.resolve(__dirname, '../..');
const source = fs.readFileSync(path.join(root, 'src/PropFlow.Web.Client/wwwroot/js/app-shell-nav.js'), 'utf8');
const modulePromise = import('data:text/javascript;base64,' + Buffer.from(source).toString('base64'));

async function fixture(activePosition = 600, reducedMotion = false, bottomDock = false) {
    const { initializeScrolling } = await modulePromise;
    const observers = [];
    class Observer {
        constructor(callback) { this.callback = callback; this.disconnected = false; observers.push(this); }
        observe() {}
        disconnect() { this.disconnected = true; }
        fire(records = []) { this.callback(records); }
    }
    global.MutationObserver = Observer;
    global.ResizeObserver = Observer;
    global.window = {
        matchMedia: query => ({ matches: query.includes('max-width') ? bottomDock : reducedMotion }),
        getComputedStyle: () => ({ scrollPaddingTop: '0px', scrollPaddingBottom: '0px' })
    };
    const eventSource = () => {
        const listeners = new Map();
        return {
            listeners,
            addEventListener: (name, handler) => listeners.set(name, handler),
            removeEventListener: name => listeners.delete(name)
        };
    };
    const ownerDocument = { activeElement: null };
    const up = { ...eventSource(), ownerDocument };
    const down = { ...eventSource(), ownerDocument };
    const scrolls = [];
    let bottom = 400;
    const content = { querySelector: selector => selector === "a[aria-label]" ? { offsetHeight: 44, offsetWidth: 44 } : active };
    const viewport = {
        ...eventSource(),
        scrollTop: 0, clientHeight: 300, scrollHeight: 800, scrollLeft: 0, clientWidth: 300, scrollWidth: 800,
        getBoundingClientRect: () => ({ top: 100, bottom, left: 100, right: 400 }),
        querySelector: () => content,
        scrollBy: options => scrolls.push(options),
        focus: options => { assert.deepEqual(options, { preventScroll: true }); ownerDocument.activeElement = viewport; },
        contains: target => target === viewport
    };
    const item = position => ({
        getBoundingClientRect: () => ({
            top: 100 + position - viewport.scrollTop, bottom: 144 + position - viewport.scrollTop,
            left: 100 + position - viewport.scrollLeft, right: 144 + position - viewport.scrollLeft
        })
    });
    let active = activePosition === null ? null : item(activePosition);
    const rail = {
        ...eventSource(),
        classList: { contains: name => bottomDock && name === 'app-mobile-dock' },
        querySelector: selector => ({ ".app-nav-scroll": viewport, ".app-nav-scroll-up": up, ".app-nav-scroll-down": down })[selector]
    };
    const handle = initializeScrolling(rail);
    return { viewport, listeners: viewport.listeners, observers, handle, item, rail, up, down, scrolls, ownerDocument,
        setActive(position) { active = position === null ? null : item(position); observers[0].fire(); },
        setScroll(top) { viewport.scrollTop = top; viewport.listeners.get("scroll")(); },
        resize(value) { bottom = value; viewport.clientHeight = value - 100; observers[1].fire(); } };
}
const flush = () => new Promise(resolve => queueMicrotask(resolve));

test('bottom dock reveals and scrolls across links without moving the page vertically', async () => {
    const f = await fixture(600, true, true);
    await flush();
    assert.equal(f.viewport.scrollLeft, 344);
    assert.equal(f.viewport.scrollTop, 0);
    assert.deepEqual([f.up.disabled, f.down.disabled], [false, false]);

    f.down.listeners.get("click")();
    assert.deepEqual(f.scrolls, [{ left: 121, behavior: "instant" }]);
    f.listeners.get("focusin")({ target: { closest: () => f.item(0) } });
    assert.equal(f.viewport.scrollLeft, 0);
    f.listeners.get("scroll")();
    assert.equal(f.up.disabled, true);
    f.handle.dispose();
});

test('initial active item outside six rows is revealed by moving only the nav viewport', async () => {
    const f = await fixture();
    await flush();
    assert.equal(f.viewport.scrollTop, 344);
    assert.doesNotMatch(source, /\.scrollIntoView\s*\(/);
    f.handle.dispose();
});
test('normal rerenders keep the user scroll; changed active links reveal with minimal movement', async () => {
    const f = await fixture(); await flush();
    f.viewport.scrollTop = 80;
    f.observers[0].fire(); await flush();
    assert.equal(f.viewport.scrollTop, 80);
    f.setActive(0); await flush();
    assert.equal(f.viewport.scrollTop, 0);
    f.setActive(50); await flush();
    assert.equal(f.viewport.scrollTop, 0);
    f.handle.dispose();
});
test('late authorization content, keyboard focus and a short resized viewport stay accessible', async () => {
    const f = await fixture(null); await flush();
    f.setActive(600); await flush();
    assert.equal(f.viewport.scrollTop, 344);
    f.listeners.get('focusin')({ target: { closest: () => f.item(0) } });
    assert.equal(f.viewport.scrollTop, 0);
    f.resize(250); await flush();
    assert.equal(f.viewport.scrollTop, 494);
    f.handle.dispose();
});
test('dispose disconnects observers/listeners and prevents queued work', async () => {
    const f = await fixture();
    // Queue a new route change, then dispose in the same turn.
    f.viewport.scrollTop = 0;
    f.setActive(800);
    f.handle.dispose(); await flush();
    assert.equal(f.viewport.scrollTop, 0);
    assert.equal(f.listeners.size, 0);
    assert.equal(f.rail.listeners.size + f.up.listeners.size + f.down.listeners.size, 0);
    assert.ok(f.observers.every(observer => observer.disconnected));
    f.observers[0].fire(); await flush();
    assert.equal(f.viewport.scrollTop, 0);
});

test('chevrons follow scroll position, menu changes and viewport resize', async () => {
    const f = await fixture(null); await flush();
    assert.deepEqual([f.up.hidden, f.down.hidden, f.up.disabled, f.down.disabled], [false, false, true, false]);
    f.setScroll(120);
    assert.deepEqual([f.up.disabled, f.down.disabled], [false, false]);
    f.ownerDocument.activeElement = f.down;
    f.setScroll(499.5);
    assert.deepEqual([f.up.disabled, f.down.disabled], [false, true]);
    assert.equal(f.ownerDocument.activeElement, f.viewport);

    f.viewport.scrollHeight = 300;
    f.viewport.scrollTop = 0;
    f.observers[0].fire([{ type: 'childList' }]); await flush();
    assert.deepEqual([f.up.hidden, f.down.hidden], [true, true]);
    f.resize(280); await flush();
    assert.deepEqual([f.up.hidden, f.down.hidden, f.up.disabled, f.down.disabled], [false, false, true, false]);
    f.handle.dispose();
});

test('chevrons scroll a few rows and respect reduced motion', async () => {
    const f = await fixture(null); await flush();
    f.down.listeners.get("click")();
    f.setScroll(121);
    f.up.listeners.get("click")();
    assert.deepEqual(f.scrolls, [{ top: 121, behavior: 'smooth' }, { top: -121, behavior: 'smooth' }]);
    f.handle.dispose();

    const reduced = await fixture(null, true); await flush();
    reduced.down.listeners.get("click")();
    assert.deepEqual(reduced.scrolls, [{ top: 121, behavior: 'instant' }]);
    reduced.handle.dispose();
});

test('wheel stays native in the viewport and stays on the rail over its controls', async () => {
    const f = await fixture(null); await flush();
    const wheel = f.rail.listeners.get("wheel");
    let prevented = 0;
    const event = { target: f.viewport, deltaY: 3, deltaMode: 1, preventDefault: () => prevented++ };
    wheel(event);
    assert.equal(prevented, 0);
    wheel({ ...event, target: f.down });
    assert.equal(prevented, 1);
    assert.equal(f.viewport.scrollTop, 48);
    f.viewport.scrollHeight = f.viewport.clientHeight;
    wheel(event);
    assert.equal(prevented, 2);
    assert.equal(f.viewport.scrollTop, 48);
    f.handle.dispose();
});

test('scroll constraints are local, hide both scrollbar implementations, and cap six uniform rows', () => {
    const css = fs.readFileSync(path.join(root, 'src/PropFlow.Web.Client/Layout/Navigation/Shared/AppNavMenu.razor.css'), 'utf8');
    const rules = css.match(/\.app-nav-scroll \{([^}]+)\}/)[1];
    assert.match(rules, /6 \* var\(--app-nav-item-size\)/);
    assert.match(rules, /100dvh - 5rem/);
    assert.match(rules, /overflow-y: auto/);
    assert.match(rules, /overflow-x: hidden/);
    assert.match(rules, /overscroll-behavior-y: contain/);
    assert.match(rules, /scrollbar-width: none/);
    assert.match(css, /\.app-nav-scroll::\-webkit-scrollbar \{ display: none/);
});

test('a restored legacy dock reports its nearest edge', async () => {
    const { initialize } = await modulePromise;
    const listeners = new Map();
    const previous = Object.fromEntries(['window', 'innerWidth', 'innerHeight', 'sessionStorage', 'ResizeObserver']
        .map(key => [key, Object.getOwnPropertyDescriptor(globalThis, key)]));
    try {
        globalThis.innerWidth = 1366;
        globalThis.innerHeight = 768;
        globalThis.window = {
            innerWidth,
            addEventListener: (type, callback) => listeners.set(type, callback),
            removeEventListener: type => listeners.delete(type),
            clearTimeout,
        };
        globalThis.sessionStorage = { getItem: () => JSON.stringify({ left: 24, top: 200 }) };
        globalThis.ResizeObserver = class { observe() {} disconnect() {} };
        const dragHandle = { addEventListener() {}, removeEventListener() {} };
        const rail = {
            querySelector: selector => selector === '.app-nav-drag' ? dragHandle : null,
            offsetWidth: 64,
            offsetHeight: 350,
            style: {},
            dataset: {},
        };

        const handle = initialize(rail);
        assert.equal(rail.dataset.dockSide, 'left');
        assert.equal(rail.style.left, '24px');
        rail.style.left = '1280px';
        listeners.get('resize')();
        assert.equal(rail.dataset.dockSide, 'right');
        assert.equal(rail.style.left, '1278px');
        handle.dispose();
        assert.equal(listeners.size, 0);
    } finally {
        for (const [key, descriptor] of Object.entries(previous)) {
            if (descriptor) Object.defineProperty(globalThis, key, descriptor);
            else delete globalThis[key];
        }
    }
});

test('internal dock follows the pointer continuously and settles at the nearest side on release', async () => {
    const { initialize } = await modulePromise;
    const globals = ['window', 'innerWidth', 'innerHeight', 'sessionStorage', 'ResizeObserver'];
    const previous = Object.fromEntries(globals.map(key => [key, Object.getOwnPropertyDescriptor(globalThis, key)]));
    const events = new Map();
    const pointerEvents = new Map();
    const classes = new Set(['app-mobile-dock']);
    const animations = [];
    let saved = { side: 'right', left: 900, top: 120 };
    let bottom = false;

    try {
        globalThis.innerWidth = 2200;
        globalThis.innerHeight = 768;
        globalThis.window = {
            innerWidth, clearTimeout, setTimeout, matchMedia: query => ({ matches: query.includes('max-width') && bottom }),
            addEventListener: (type, callback) => events.set(type, callback),
            removeEventListener: type => events.delete(type),
        };
        globalThis.sessionStorage = { getItem: () => JSON.stringify(saved), setItem: (_, value) => { saved = JSON.parse(value); } };
        globalThis.ResizeObserver = class { observe() {} disconnect() {} };
        const drag = {
            addEventListener: (type, callback) => pointerEvents.set(type, callback),
            removeEventListener: type => pointerEvents.delete(type),
            setPointerCapture() {}, hasPointerCapture: () => true, releasePointerCapture() {},
        };
        const rail = {
            querySelector: selector => selector === '.app-nav-drag' ? drag : null,
            classList: { contains: name => classes.has(name), add: name => classes.add(name), remove: name => classes.delete(name) },
            offsetWidth: 60, offsetHeight: 350, dataset: {},
            style: { removeProperty(name) { delete this[name]; } },
            getBoundingClientRect() {
                const left = this.style.left?.endsWith('px') ? parseFloat(this.style.left) : this.dataset.dockSide === 'left' ? 16 : innerWidth - 76;
                return { left, top: parseFloat(this.style.top) };
            },
            animate(frames, options) {
                const animation = { frames, options, cancel() {} };
                animations.push(animation);
                return animation;
            },
        };

        const handle = initialize(rail);
        assert.equal(rail.dataset.dockSide, 'right');
        assert.equal(rail.style.left, 'auto');
        const event = { button: 0, buttons: 1, pointerId: 1, clientX: 2130, clientY: 145, preventDefault() {} };
        pointerEvents.get('pointerdown')(event);
        events.get('pointermove')({ ...event, clientX: 2091, clientY: 145 });
        assert.deepEqual(rail.getBoundingClientRect(), { left: 2085, top: 120 });
        events.get('pointermove')({ ...event, pointerId: 2, clientX: 1099, clientY: 210 });
        assert.equal(rail.getBoundingClientRect().left, 2085);
        events.get('pointermove')({ ...event, clientX: 1080, clientY: 210 });
        assert.deepEqual(rail.getBoundingClientRect(), { left: 1074, top: 185 });
        events.get('pointermove')({ ...event, clientX: 1101, clientY: 210 });
        assert.equal(rail.getBoundingClientRect().left, 1095);
        events.get('pointermove')({ ...event, clientX: 1000, clientY: 210 });
        assert.equal(rail.dataset.dockSide, 'right', 'the side is committed only on release');
        assert.equal(saved.side, 'right');
        assert.equal(animations.length, 0);
        events.get('pointerup')(event);
        assert.equal(saved.side, 'left');
        assert.equal(rail.getBoundingClientRect().left, 16);
        assert.equal(animations[0].frames[0].transform, 'translateX(978px)');
        assert.equal(classes.has('is-snapping'), true);
        animations[0].onfinish();
        assert.equal(classes.has('is-snapping'), false);
        events.get('pointermove')({ ...event, clientX: 1101, clientY: 210 });
        assert.equal(saved.side, 'left');

        bottom = true;
        events.get('resize')();
        assert.equal(rail.style.top, undefined);
        bottom = false;
        events.get('resize')();
        assert.deepEqual(rail.getBoundingClientRect(), { left: 16, top: 185 });

        pointerEvents.get('keydown')({ key: 'ArrowRight', preventDefault() {} });
        assert.equal(rail.dataset.dockSide, 'right');
        assert.equal(rail.style.left, 'auto');
        assert.equal(saved.side, 'right');

        pointerEvents.get('pointerdown')(event);
        events.get('pointermove')({ ...event, buttons: 0, clientX: 1099 });
        assert.equal(rail.dataset.dockSide, 'right');
        assert.equal(classes.has('is-dragging'), false);
        handle.dispose();
    } finally {
        for (const [key, descriptor] of Object.entries(previous)) {
            if (descriptor) Object.defineProperty(globalThis, key, descriptor);
            else delete globalThis[key];
        }
    }
});
