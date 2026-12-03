const tags = new Set([
    'p', 'div', 'span', 'br', 'hr', 'h1', 'h2', 'h3', 'b', 'strong', 'i', 'em', 'u', 's', 'strike',
    'ol', 'ul', 'li', 'blockquote', 'pre', 'code', 'table', 'thead', 'tbody', 'tfoot', 'tr', 'th', 'td', 'font'
]);
const fonts = ['Arial', 'Calibri', 'Cambria', 'Georgia', 'Times New Roman', 'Verdana', 'Courier New'];
const fontSizes = ['8pt', '10pt', '12pt', '14pt', '18pt', '24pt', '36pt'];
const defaults = { paper: 'a4', orientation: 'portrait', margins: 'normal', spacing: '1.15' };
const pageSizes = { a4: [210, 297], letter: [215.9, 279.4] };
const pageMargins = { normal: 25.4, narrow: 12.7, wide: 32 };
const commands = new Set([
    'undo', 'redo', 'bold', 'italic', 'underline', 'strikeThrough', 'removeFormat',
    'justifyLeft', 'justifyCenter', 'justifyRight', 'justifyFull', 'insertOrderedList',
    'insertUnorderedList', 'indent', 'outdent', 'insertHorizontalRule'
]);

function pageLayout(layout) {
    return {
        paper: layout?.paper === 'letter' ? 'letter' : defaults.paper,
        orientation: layout?.orientation === 'landscape' ? 'landscape' : defaults.orientation,
        margins: ['normal', 'narrow', 'wide'].includes(layout?.margins) ? layout.margins : defaults.margins,
        spacing: ['1', '1.15', '1.5', '2'].includes(layout?.spacing) ? layout.spacing : defaults.spacing
    };
}

function color(value) {
    return typeof value === 'string' && (/^#[0-9a-f]{6}$/i.test(value) || /^rgb\(\d{1,3},\s*\d{1,3},\s*\d{1,3}\)$/.test(value));
}

const styleValidators = {
    fontFamily: value => fonts.includes(value.replace(/["']/g, '')),
    fontSize: value => fontSizes.includes(value),
    fontWeight: value => ['bold', '700', 'normal', '400'].includes(value),
    fontStyle: value => ['italic', 'normal'].includes(value),
    textDecoration: value => ['underline', 'line-through', 'underline line-through', 'none'].includes(value),
    textAlign: value => ['left', 'center', 'right', 'justify', 'start', 'end'].includes(value),
    color,
    backgroundColor: color,
    marginLeft: value => /^\d{1,3}px$/.test(value) && parseInt(value, 10) <= 240
};

function safeStyles(source) {
    const styles = {};
    for (const [name, validate] of Object.entries(styleValidators)) {
        const value = source?.[name];
        if (typeof value === 'string' && validate(value)) styles[name] = value;
    }
    return styles;
}

function snapshot(node) {
    if (node.nodeType === Node.TEXT_NODE) return [node.data];
    if (node.nodeType !== Node.ELEMENT_NODE) return [];
    const name = node.localName;
    if (['script', 'style', 'iframe', 'object', 'template'].includes(name)) return [];
    const children = Array.from(node.childNodes).flatMap(snapshot);
    if (!tags.has(name)) return children;

    const style = safeStyles(node.style);
    if (name === 'font') {
        const face = node.getAttribute('face');
        const size = fontSizes[Number(node.getAttribute('size')) - 1];
        const ink = node.getAttribute('color');
        if (fonts.includes(face)) style.fontFamily = face;
        if (size) style.fontSize = size;
        if (color(ink)) style.color = ink;
    }
    const align = node.getAttribute('align');
    if (['left', 'center', 'right', 'justify'].includes(align)) style.textAlign = align;
    const result = { tag: name === 'font' ? 'span' : name, children };
    if (Object.keys(style).length) result.style = style;
    return [result];
}

function renderNode(doc, node) {
    if (typeof node === 'string') return doc.createTextNode(node);
    if (!node || !tags.has(node.tag) || !Array.isArray(node.children)) throw new TypeError('Invalid document node');
    // Stored nodes never become HTML strings. Only known tags and safe style values are used.
    const element = doc.createElement(node.tag === 'font' ? 'span' : node.tag);
    Object.assign(element.style, safeStyles(node.style));
    element.append(...node.children.map(child => renderNode(doc, child)));
    return element;
}

function inlineText(doc, target, text) {
    const marks = /\*\*([^*]+)\*\*|`([^`]+)`|\*([^*]+)\*/g;
    let last = 0;
    for (const match of text.matchAll(marks)) {
        target.append(text.slice(last, match.index));
        const mark = doc.createElement(match[1] ? 'strong' : match[2] ? 'code' : 'em');
        mark.textContent = match[1] ?? match[2] ?? match[3];
        target.append(mark);
        last = match.index + match[0].length;
    }
    target.append(text.slice(last));
}

function legacyDocument(doc, text) {
    const fragment = doc.createDocumentFragment();
    let list;
    for (const line of text.split(/\r\n|\r|\n/)) {
        const heading = /^(#{1,3})\s+(.+)$/.exec(line);
        const bullet = /^\s*([-+*]|\d+[.)])\s+(.+)$/.exec(line);
        if (bullet) {
            const tag = /^\d/.test(bullet[1]) ? 'ol' : 'ul';
            if (list?.localName !== tag) { list = doc.createElement(tag); fragment.append(list); }
            const item = doc.createElement('li');
            inlineText(doc, item, bullet[2]);
            list.append(item);
            continue;
        }
        list = null;
        const block = doc.createElement(heading ? `h${heading[1].length}` : 'p');
        if (line.trim()) inlineText(doc, block, heading?.[2] ?? line);
        else block.append(doc.createElement('br'));
        fragment.append(block);
    }
    return fragment;
}

function loadDocument(body, state, text) {
    if (state) {
        try {
            const data = JSON.parse(state);
            if (data.version === 1 && Array.isArray(data.nodes)) {
                body.replaceChildren(...data.nodes.map(node => renderNode(body.ownerDocument, node)));
                return pageLayout(data.layout);
            }
        } catch (error) {
            if (!(error instanceof SyntaxError || error instanceof TypeError || error instanceof RangeError)) throw error;
        }
    }
    if (text) body.replaceChildren(legacyDocument(body.ownerDocument, text));
    return { ...defaults };
}

export function mount(paper, body, callback, content, savedState, editable) {
    const doc = body.ownerDocument;
    let layout = loadDocument(body, savedState, content);
    let changed = false;
    let selectionRange = null;

    const markChanged = () => {
        if (changed) return;
        changed = true;
        callback?.invokeMethodAsync('OnChanged').catch(() => {});
    };
    const rememberSelection = () => {
        const selection = doc.getSelection();
        if (selection?.rangeCount && body.contains(selection.anchorNode) && body.contains(selection.focusNode))
            selectionRange = selection.getRangeAt(0).cloneRange();
    };
    const restoreSelection = () => {
        body.focus({ preventScroll: true });
        const selection = doc.getSelection();
        const range = selectionRange && body.contains(selectionRange.commonAncestorContainer) ? selectionRange : doc.createRange();
        if (range !== selectionRange) { range.selectNodeContents(body); range.collapse(false); }
        selection.removeAllRanges();
        selection.addRange(range);
    };
    const readNodes = () => Array.from(body.childNodes).flatMap(snapshot);
    const applyLayout = () => {
        const [shortSide, longSide] = pageSizes[layout.paper];
        const landscape = layout.orientation === 'landscape';
        paper.style.setProperty('--paper-width', `${landscape ? longSide : shortSide}mm`);
        paper.style.setProperty('--paper-height', `${landscape ? shortSide : longSide}mm`);
        paper.style.setProperty('--paper-margin', `${pageMargins[layout.margins]}mm`);
        paper.style.setProperty('--paper-spacing', layout.spacing);
    };
    const paste = event => {
        event.preventDefault();
        const text = event.clipboardData?.getData('text/plain');
        if (text && doc.execCommand('insertText', false, text)) markChanged();
    };
    const preventDrop = event => event.preventDefault();
    const controller = new AbortController();
    const listeners = { signal: controller.signal };
    if (editable) {
        doc.addEventListener('selectionchange', rememberSelection, listeners);
        body.addEventListener('input', markChanged, listeners);
        body.addEventListener('paste', paste, listeners);
        body.addEventListener('drop', preventDrop, listeners);
        body.addEventListener('dragover', preventDrop, listeners);
    }
    applyLayout();

    return {
        apply(command, value) {
            if (!editable || !body.isContentEditable) return;
            if (command === 'fontName' && !fonts.includes(value)) return;
            if (command === 'fontSize' && !/^[1-7]$/.test(value)) return;
            if (command === 'formatBlock' && !['p', 'h1', 'h2', 'h3', 'blockquote'].includes(value)) return;
            if (['foreColor', 'hiliteColor'].includes(command) && !color(value)) return;
            restoreSelection();
            let applied;
            if (command === 'table') {
                const row = '<tr><td><br></td><td><br></td><td><br></td></tr>';
                applied = doc.execCommand('insertHTML', false, `<table><tbody>${row.repeat(3)}</tbody></table><p><br></p>`);
            } else if (commands.has(command) || ['fontName', 'fontSize', 'formatBlock', 'foreColor', 'hiliteColor'].includes(command)) {
                doc.execCommand('styleWithCSS', false, command === 'hiliteColor');
                applied = doc.execCommand(command, false, value ?? null);
            }
            if (applied) markChanged();
            rememberSelection();
        },
        getLayout: () => layout,
        setLayout(settings) { layout = pageLayout(settings); applyLayout(); markChanged(); },
        replaceText(text) {
            if (!editable) return;
            body.replaceChildren(legacyDocument(doc, text));
            selectionRange = null;
            markChanged();
        },
        read: () => ({ content: body.innerText, editorState: JSON.stringify({ version: 1, layout, nodes: readNodes() }), changed }),
        print: title => printDocument(doc, title, layout, readNodes()),
        dispose: () => controller.abort()
    };
}

function printDocument(doc, title, layout, nodes) {
    const frame = doc.createElement('iframe');
    frame.setAttribute('title', 'Bản in tài liệu');
    frame.style.cssText = 'position:fixed;width:0;height:0;border:0';
    doc.body.append(frame);
    const output = frame.contentDocument;
    if (!output || !frame.contentWindow) { frame.remove(); return false; }

    output.title = title;
    const styles = output.createElement('style');
    const size = layout.paper === 'letter' ? 'letter' : 'A4';
    styles.textContent = `@page { size: ${size} ${layout.orientation}; margin: ${pageMargins[layout.margins]}mm; }
        body { margin:0; font:12pt/${layout.spacing} Arial,sans-serif; overflow-wrap:anywhere; white-space:pre-wrap; }
        p { margin:0 0 .5em; } h1,h2,h3 { break-after:avoid; } table { border-collapse:collapse; width:100%; }
        th,td { border:1px solid #8291a0; padding:.4em; min-width:2em; } tr { break-inside:avoid; }
        blockquote { border-left:2px solid #8291a0; padding-left:1em; } pre { white-space:pre-wrap; }
        * { print-color-adjust:exact; }`;
    output.head.append(styles);
    output.body.append(...nodes.map(node => renderNode(output, node)));
    const printer = frame.contentWindow;
    const cleanup = () => setTimeout(() => frame.remove(), 0);
    printer.addEventListener('afterprint', cleanup, { once: true });
    try { printer.focus(); printer.print(); return true; }
    catch { frame.remove(); return false; }
}
