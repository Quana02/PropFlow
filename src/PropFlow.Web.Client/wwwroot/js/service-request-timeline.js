// Synchronize presentation only; the existing realtime refresh owns activity data.
export function attach(root) {
    let frame = 0, disposed = false, overview = null, card = null, list = null;
    let signature = null;
    const resize = new ResizeObserver(schedule);
    function schedule() {
        if (!disposed && !frame) frame = requestAnimationFrame(layout);
    }
    function layout() {
        frame = 0;
        if (disposed || !root.isConnected) return;
        const nextOverview = root.querySelector('.request-overview');
        const nextCard = root.querySelector('.timeline-card');
        const nextList = nextCard?.querySelector('.timeline');
        const replaced = nextOverview !== overview || nextCard !== card || nextList !== list;
        if (replaced) {
            resize.disconnect();
            overview = nextOverview; card = nextCard; list = nextList;
            if (overview) resize.observe(overview);
            if (card) resize.observe(card);
            signature = null;
        }
        if (!overview || !card || !list) return;
        const wasAtBottom = list.scrollHeight - list.clientHeight - list.scrollTop <= 2;
        const nextSignature = `${root.dataset.requestId}|${[...list.children].map(x => x.dataset.activityId).join('|')}`;
        const changed = signature !== nextSignature;
        signature = nextSignature;
        const height = Math.ceil(overview.getBoundingClientRect().height);
        if (height > 0) card.style.setProperty('--request-overview-height', `${height}px`);
        // New activity always brings the latest step into view, even after scrolling up.
        // Ordinary rerenders preserve the position while the user reads older history.
        if (changed || wasAtBottom) list.scrollTop = list.scrollHeight;
    }
    const mutation = new MutationObserver(schedule);
    mutation.observe(root, { subtree: true, childList: true, characterData: true,
        attributes: true, attributeFilter: ['data-request-id', 'data-activity-id'] });
    window.addEventListener('resize', schedule);
    schedule();
    return { dispose() {
        disposed = true; cancelAnimationFrame(frame); resize.disconnect(); mutation.disconnect();
        window.removeEventListener('resize', schedule);
        if (card) card.style.removeProperty('--request-overview-height');
    } };
}
