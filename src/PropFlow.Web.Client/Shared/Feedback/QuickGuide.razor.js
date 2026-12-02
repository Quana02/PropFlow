import { openDialog } from './PropFlowConfirmationDialog.razor.js?v=20261120-sepay1';

function findTarget(scope, selector) {
    const target = scope?.querySelector(selector);
    return target?.getClientRects().length && getComputedStyle(target).visibility === 'visible' ? target : null;
}

export function visibleTargets(trigger, selectors) {
    const scope = trigger?.closest('[data-quick-guide-scope]');
    return selectors.filter(selector => findTarget(scope, selector));
}

export function open(dialog, trigger, firstSelector) {
    if (!dialog?.isConnected || !trigger?.isConnected) return { show() {}, close() {} };
    const scope = trigger.closest('[data-quick-guide-scope]');
    const card = dialog.querySelector('.guide-card');
    const spotlight = dialog.querySelector('.guide-spotlight');
    const pointer = dialog.querySelector('.guide-pointer');
    const viewport = window.visualViewport;
    const controller = new AbortController();
    const options = { signal: controller.signal, passive: true };
    const observer = new ResizeObserver(schedule);
    let selector, target, frame = 0;

    function position() {
        frame = 0;
        const inset = 12;
        const gap = 14;
        const halo = 5;
        const left = viewport?.offsetLeft ?? 0;
        const top = viewport?.offsetTop ?? 0;
        const right = left + (viewport?.width ?? window.innerWidth);
        const bottom = top + (viewport?.height ?? window.innerHeight);
        const area = { left: left + inset, top: top + inset, right: right - inset, bottom: bottom - inset };
        card.style.maxWidth = (area.right - area.left) + 'px';
        const width = card.getBoundingClientRect().width;
        const maxHeight = area.bottom - area.top;
        const height = Math.min(card.scrollHeight + 2, maxHeight);

        const rect = findTarget(scope, selector)?.getBoundingClientRect();
        const anchor = rect && {
            left: Math.max(left, rect.left - halo),
            top: Math.max(top, rect.top - halo),
            right: Math.min(right, rect.right + halo),
            bottom: Math.min(bottom, rect.bottom + halo)
        };

        if (!anchor || anchor.right <= anchor.left || anchor.bottom <= anchor.top) {
            spotlight.hidden = true;
            pointer.hidden = true;
            dialog.setAttribute('data-unanchored', '');
            setBox(card, (left + right - width) / 2, (top + bottom - height) / 2, maxHeight);
            return;
        }
        spotlight.hidden = false;
        dialog.removeAttribute('data-unanchored');
        spotlight.style.left = anchor.left + 'px';
        spotlight.style.top = anchor.top + 'px';
        spotlight.style.width = (anchor.right - anchor.left) + 'px';
        spotlight.style.height = (anchor.bottom - anchor.top) + 'px';

        const centerX = clamp((anchor.left + anchor.right - width) / 2, area.left, area.right - width);
        const centerY = clamp((anchor.top + anchor.bottom - height) / 2, area.top, area.bottom - height);
        const below = area.bottom - anchor.bottom - gap;
        const above = anchor.top - area.top - gap;

        if (anchor.left - gap - width >= area.left) {
            setBox(card, anchor.left - gap - width, centerY, maxHeight);
            pointAt(pointer, card, anchor, 'right');
        } else if (anchor.right + gap + width <= area.right) {
            setBox(card, anchor.right + gap, centerY, maxHeight);
            pointAt(pointer, card, anchor, 'left');
        } else if (below >= height || (below >= above && below >= height / 2)) {
            setBox(card, centerX, anchor.bottom + gap, below);
            pointAt(pointer, card, anchor, 'up');
        } else if (above >= height / 2) {
            setBox(card, centerX, Math.max(area.top, anchor.top - gap - height), above);
            pointAt(pointer, card, anchor, 'down');
        } else {
            pointer.hidden = true;
            setBox(card, centerX, centerY, maxHeight);
        }
    }

    function schedule() {
        if (!frame) frame = requestAnimationFrame(position);
    }

    function show(nextSelector) {
        selector = nextSelector;
        if (target) observer.unobserve(target);
        target = findTarget(scope, selector);
        if (target) {
            revealTarget(target);
            observer.observe(target);
        }
        position();
    }

    const modal = openDialog(dialog);
    window.addEventListener('resize', schedule, options);
    window.addEventListener('scroll', schedule, { ...options, capture: true });
    viewport?.addEventListener('resize', schedule, options);
    viewport?.addEventListener('scroll', schedule, options);
    observer.observe(card);
    show(firstSelector);

    return {
        show,
        close() {
            controller.abort();
            observer.disconnect();
            cancelAnimationFrame(frame);
            modal.close();
        }
    };
}

function revealTarget(target) {
    const rail = target.closest('[data-quick-guide-scroll]');
    if (!rail) {
        target.scrollIntoView({ block: 'center', inline: 'nearest', behavior: 'instant' });
        return;
    }

    const area = rail.getBoundingClientRect();
    const rect = target.getBoundingClientRect();
    rail.scrollBy({
        left: (rect.left + rect.right - area.left - area.right) / 2,
        top: (rect.top + rect.bottom - area.top - area.bottom) / 2,
        behavior: 'instant'
    });
}

function clamp(value, min, max) {
    return Math.max(min, Math.min(value, max));
}

function setBox(card, left, top, maxHeight) {
    card.style.left = left + 'px';
    card.style.top = top + 'px';
    card.style.maxHeight = maxHeight + 'px';
}

function pointAt(pointer, card, anchor, direction) {
    const box = card.getBoundingClientRect();
    const cornerInset = 18;
    const horizontal = direction === 'left' || direction === 'right';
    const centerX = (anchor.left + anchor.right) / 2;
    const centerY = (anchor.top + anchor.bottom) / 2;
    const x = horizontal
        ? (direction === 'left' ? box.left : box.right)
        : clamp(centerX, box.left + cornerInset, box.right - cornerInset);
    const y = horizontal
        ? clamp(centerY, box.top + cornerInset, box.bottom - cornerInset)
        : (direction === 'up' ? box.top : box.bottom);

    pointer.dataset.direction = direction;
    pointer.style.left = x + 'px';
    pointer.style.top = y + 'px';
    pointer.hidden = false;
}
