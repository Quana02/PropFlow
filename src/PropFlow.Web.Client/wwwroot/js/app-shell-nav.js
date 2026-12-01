const storageKey = "propflow-app-nav-position";
const EDGE_PADDING = 24;

function isBottomDock(element) {
  return element.classList?.contains("app-mobile-dock") && window.matchMedia("(max-width: 52rem)").matches;
}

export function initialize(element) {
  const scrolling = initializeScrolling(element);
  let transitionTimer;
  const handle = element.querySelector(".app-nav-drag");
  if (!handle) return scrolling;
  const tooltips = initializeTooltips(element);
  const staysAtEdge = element.classList?.contains("app-mobile-dock");
  const reducedMotion = staysAtEdge ? window.matchMedia("(prefers-reduced-motion: reduce)") : null;
  let snapAnimation;

  const clamp = (value, low, high) => Math.max(low, Math.min(value, high));
  const keepTopInViewport = top => `${clamp(top, 0, Math.max(0, innerHeight - element.offsetHeight))}px`;
  const sideAt = x => x < window.innerWidth / 2 ? "left" : "right";
  const nearestSide = left => sideAt(left + element.offsetWidth / 2);

  const place = (left, top) => {
    element.style.right = "auto";
    element.style.bottom = "auto";
    element.style.transform = "none";
    element.style.left = `${clamp(left, 0, Math.max(0, innerWidth - element.offsetWidth))}px`;
    element.style.top = keepTopInViewport(top);
  };

  const dockAt = (side, top) => {
    element.dataset.dockSide = side;
    if (staysAtEdge) {
      const inset = "var(--app-nav-side-inset, 1rem)";
      element.style.left = side === "left" ? inset : "auto";
      element.style.right = side === "right" ? inset : "auto";
      element.style.top = keepTopInViewport(top);
      element.style.transform = "none";
    } else {
      place(side === "left" ? EDGE_PADDING : window.innerWidth - element.offsetWidth - EDGE_PADDING, top);
    }
  };

  const restoreDock = ({ left, top, side }) =>
    dockAt(staysAtEdge && (side === "left" || side === "right") ? side : nearestSide(left), top);

  const stopSnap = () => {
    if (!snapAnimation) return;
    snapAnimation.cancel();
    snapAnimation = null;
    element.classList.remove("is-snapping");
  };

  let desktopPosition;
  try {
    const saved = JSON.parse(sessionStorage.getItem(storageKey) ?? "null");
    if (Number.isFinite(saved?.left) && Number.isFinite(saved?.top)) {
      desktopPosition = saved;
      if (!isBottomDock(element)) restoreDock(saved);
    }
  } catch { /* A blocked storage setting should not disable navigation. */ }

  let dragPointerId = null;
  let offsetX = 0;
  let offsetY = 0;

  const persist = () => {
    desktopPosition = staysAtEdge
      ? { side: element.dataset.dockSide, left: element.getBoundingClientRect().left, top: parseFloat(element.style.top) }
      : { left: parseFloat(element.style.left), top: parseFloat(element.style.top) };
    try {
      sessionStorage.setItem(storageKey, JSON.stringify(desktopPosition));
    } catch { /* Position persistence is optional. */ }
  };

  const pointerDown = event => {
    if (event.button !== 0 || dragPointerId !== null || isBottomDock(element)) return;
    tooltips.hide();
    const bounds = element.getBoundingClientRect();
    stopSnap();
    offsetX = event.clientX - bounds.left;
    offsetY = event.clientY - bounds.top;
    dragPointerId = event.pointerId;
    element.classList.add("is-dragging");
    element.style.transition = "none";
    place(bounds.left, bounds.top);
    handle.setPointerCapture(event.pointerId);
    event.preventDefault();
  };

  const pointerMove = event => {
    if (dragPointerId !== event.pointerId) return;
    if (!event.buttons) {
      pointerUp(event);
      return;
    }
    place(event.clientX - offsetX, event.clientY - offsetY);
  };

  const pointerUp = event => {
    if (dragPointerId !== event.pointerId) return;
    dragPointerId = null;
    element.classList.remove("is-dragging");
    if (handle.hasPointerCapture(event.pointerId)) handle.releasePointerCapture(event.pointerId);

    const bounds = element.getBoundingClientRect();
    const side = nearestSide(bounds.left);
    if (staysAtEdge) {
      dockAt(side, bounds.top);
      persist();
      const offset = bounds.left - element.getBoundingClientRect().left;
      if (!reducedMotion.matches && Math.abs(offset) > 1) {
        element.classList.add("is-snapping");
        const animation = element.animate([{ transform: `translateX(${offset}px)` }, { transform: "none" }], {
          duration: 400,
          easing: "cubic-bezier(0.16, 1, 0.3, 1)",
        });
        snapAnimation = animation;
        animation.onfinish = () => { if (snapAnimation === animation) stopSnap(); };
      }
      return;
    }

    element.style.transition =
      "left 0.28s cubic-bezier(0.16, 1, 0.3, 1), top 0.2s ease";

    dockAt(side, bounds.top);

    // Xóa transition sau khi animation chạy xong để không ảnh hưởng lần kéo tiếp theo.
    window.clearTimeout(transitionTimer);
    transitionTimer = window.setTimeout(() => { element.style.transition = "none"; }, 300);

    persist();
  };

  const keyDown = event => {
    if (dragPointerId !== null || isBottomDock(element)) return;
    const delta = { ArrowLeft: [-16, 0], ArrowRight: [16, 0], ArrowUp: [0, -16], ArrowDown: [0, 16] }[event.key];
    if (!delta) return;
    event.preventDefault();
    stopSnap();
    const bounds = element.getBoundingClientRect();
    if (staysAtEdge) {
      const side = delta[0] < 0 ? "left" : delta[0] > 0 ? "right" : element.dataset.dockSide ?? "right";
      dockAt(side, bounds.top + delta[1]);
    } else {
      place(bounds.left + delta[0], bounds.top + delta[1]);
    }
    persist();
  };

  const keepVisible = () => {
    if (isBottomDock(element)) {
      stopSnap();
      if (dragPointerId !== null) {
        if (handle.hasPointerCapture(dragPointerId)) handle.releasePointerCapture(dragPointerId);
        dragPointerId = null;
        element.classList.remove("is-dragging");
      }
      window.clearTimeout(transitionTimer);
      if (element.style.left || element.style.top)
        for (const property of ["left", "right", "top", "bottom", "transform", "transition"])
          element.style.removeProperty(property);
      return;
    }
    if (dragPointerId !== null) return;
    stopSnap();
    if (staysAtEdge && element.style.top) dockAt(element.dataset.dockSide, parseFloat(element.style.top));
    else if (element.style.left) restoreDock({ left: parseFloat(element.style.left), top: parseFloat(element.style.top) });
    else if (desktopPosition) restoreDock(desktopPosition);
  };

  handle.addEventListener("pointerdown", pointerDown);
  handle.addEventListener("keydown", keyDown);
  // Keep following the active pointer when it leaves the handle or capture is lost.
  window.addEventListener("pointermove", pointerMove, true);
  window.addEventListener("pointerup", pointerUp, true);
  window.addEventListener("pointercancel", pointerUp, true);
  window.addEventListener("resize", keepVisible);
  const observer = new ResizeObserver(keepVisible);
  observer.observe(element);

  return {
    dispose() {
      tooltips.dispose();
      scrolling.dispose();
      stopSnap();
      window.clearTimeout(transitionTimer);
      handle.removeEventListener("pointerdown", pointerDown);
      handle.removeEventListener("keydown", keyDown);
      window.removeEventListener("pointermove", pointerMove, true);
      window.removeEventListener("pointerup", pointerUp, true);
      window.removeEventListener("pointercancel", pointerUp, true);
      window.removeEventListener("resize", keepVisible);
      observer.disconnect();
    }
  };
}

function initializeTooltips(element) {
  const viewport = element.querySelector(".app-nav-scroll");
  const tooltip = element.querySelector(".app-nav-tooltip");
  if (!viewport || !tooltip) return { hide() {}, dispose() {} };
  const findLink = target => target.closest("a:is(.operations-link, .admin-nav-link)[aria-label]");
  let active = null;

  const hide = () => {
    tooltip.hidden = true;
    active = null;
  };
  const position = () => {
    if (!active) return;
    const rail = element.getBoundingClientRect();
    const item = active.getBoundingClientRect();
    const visible = viewport.getBoundingClientRect();
    const horizontal = isBottomDock(element);
    if (horizontal ? item.right <= visible.left || item.left >= visible.right : item.bottom <= visible.top || item.top >= visible.bottom) {
      hide();
      return;
    }
    tooltip.hidden = false;
    if (horizontal) {
      delete element.dataset.tooltipSide;
      tooltip.style.top = "";
      const halfWidth = tooltip.offsetWidth / 2;
      const center = Math.max(halfWidth + 4, Math.min(window.innerWidth - halfWidth - 4, item.left + item.width / 2));
      tooltip.style.left = `${center - rail.left - element.clientLeft}px`;
      return;
    }
    tooltip.style.left = "";
    element.dataset.tooltipSide = rail.left + rail.width / 2 < window.innerWidth / 2 ? "right" : "left";
    const halfHeight = tooltip.offsetHeight / 2;
    const center = Math.max(halfHeight + 4, Math.min(window.innerHeight - halfHeight - 4, item.top + item.height / 2));
    tooltip.style.top = `${center - rail.top - element.clientTop}px`;
  };
  const show = link => {
    if (!link || link === active || element.classList.contains("is-dragging")) return;
    active = link;
    tooltip.textContent = link.getAttribute("aria-label");
    position();
  };
  const enter = event => { if (event.pointerType !== "touch") show(findLink(event.target)); };
  const leave = event => { if (active && !active.contains(event.relatedTarget)) hide(); };
  const focus = event => { if (event.target.matches(":focus-visible")) show(findLink(event.target)); };
  const key = event => { if (event.key === "Escape") hide(); };
  const listeners = [
    ["pointerover", enter], ["pointerout", leave], ["focusin", focus], ["focusout", leave],
    ["scroll", position], ["click", hide]
  ];
  for (const [name, handler] of listeners) viewport.addEventListener(name, handler);
  document.addEventListener("keydown", key);
  window.addEventListener("resize", hide);
  return {
    hide,
    dispose() {
      for (const [name, handler] of listeners) viewport.removeEventListener(name, handler);
      document.removeEventListener("keydown", key);
      window.removeEventListener("resize", hide);
    }
  };
}

// Only change this scroll viewport, never scrollIntoView (which can move the page).
export function initializeScrolling(element) {
  const viewport = element.querySelector(".app-nav-scroll");
  if (!viewport) return { dispose() {} };
  const content = viewport.querySelector(".app-nav-scroll-content");
  const up = element.querySelector(".app-nav-scroll-up");
  const down = element.querySelector(".app-nav-scroll-down");
  const reducedMotion = window.matchMedia("(prefers-reduced-motion: reduce)");
  let disposed = false;
  let queued = false;
  let forceNext = false;
  let lastActive = null;
  const scrollRange = horizontal => horizontal ? viewport.scrollWidth - viewport.clientWidth : viewport.scrollHeight - viewport.clientHeight;
  const updateEdge = (button, overflow, available) => {
    if (!available && button === button.ownerDocument.activeElement) {
      viewport.focus({ preventScroll: true });
    }
    button.disabled = !available;
    button.hidden = !overflow;
  };
  const updateEdges = () => {
    const horizontal = isBottomDock(element);
    const range = scrollRange(horizontal);
    const position = horizontal ? viewport.scrollLeft : viewport.scrollTop;
    const overflow = (horizontal ? viewport.clientWidth : viewport.clientHeight) > 0 && range > 1;
    updateEdge(up, overflow, overflow && position > 0.5);
    updateEdge(down, overflow, overflow && position < range - 0.5);
  };
  const scrollByItems = direction => {
    const item = content.querySelector("a[aria-label]");
    if (!item) return;
    const horizontal = isBottomDock(element);
    viewport.scrollBy({
      [horizontal ? "left" : "top"]: direction * (horizontal ? item.offsetWidth : item.offsetHeight) * 2.75,
      behavior: reducedMotion.matches ? "instant" : "smooth"
    });
  };
  const scrollUp = () => scrollByItems(-1);
  const scrollDown = () => scrollByItems(1);
  const wheelOnRail = event => {
    if (event.ctrlKey || !event.deltaY) return;
    // The viewport handles wheel input natively when it has room to scroll.
    const horizontal = isBottomDock(element);
    const canScroll = scrollRange(horizontal) > 1;
    if (horizontal) {
      if (!canScroll || Math.abs(event.deltaX) > Math.abs(event.deltaY)) return;
      event.preventDefault();
      const unit = event.deltaMode === 1 ? 16 : event.deltaMode === 2 ? viewport.clientWidth : 1;
      viewport.scrollLeft += event.deltaY * unit;
      return;
    }
    if (canScroll && viewport.contains(event.target)) return;
    event.preventDefault();
    if (!canScroll) return;
    const unit = event.deltaMode === 1 ? 16 : event.deltaMode === 2 ? viewport.clientHeight : 1;
    viewport.scrollTop += event.deltaY * unit;
  };
  const reveal = item => {
    if (!item || viewport.clientHeight === 0) return;
    const bounds = viewport.getBoundingClientRect();
    const target = item.getBoundingClientRect();
    const padding = window.getComputedStyle(viewport);
    if (isBottomDock(element)) {
      const left = bounds.left + (parseFloat(padding.scrollPaddingLeft) || 0);
      const right = bounds.right - (parseFloat(padding.scrollPaddingRight) || 0);
      if (target.left < left) viewport.scrollLeft -= left - target.left;
      else if (target.right > right) viewport.scrollLeft += target.right - right;
      return;
    }
    const top = bounds.top + (parseFloat(padding.scrollPaddingTop) || 0);
    const bottom = bounds.bottom - (parseFloat(padding.scrollPaddingBottom) || 0);
    if (target.top < top) viewport.scrollTop -= top - target.top;
    else if (target.bottom > bottom) viewport.scrollTop += target.bottom - bottom;
  };
  const schedule = (force = false) => {
    forceNext ||= force;
    if (queued || disposed) return;
    queued = true;
    queueMicrotask(() => {
      queued = false;
      if (disposed) return;
      const active = content.querySelector('a[aria-current="page"]') ?? content.querySelector("a.active, a.is-selected");
      if (forceNext || active !== lastActive) reveal(active);
      forceNext = false;
      lastActive = active;
      updateEdges();
    });
  };
  const focused = event => reveal(event.target.closest("a"));
  viewport.addEventListener("focusin", focused);
  viewport.addEventListener("scroll", updateEdges, { passive: true });
  up.addEventListener("click", scrollUp);
  down.addEventListener("click", scrollDown);
  element.addEventListener("wheel", wheelOnRail, { passive: false });
  // Handles delayed authorization rendering, normal NavLink changes and admin query tabs.
  const changes = new MutationObserver(records => schedule(records.some(record => record.type === "childList")));
  changes.observe(content, { subtree: true, childList: true, attributes: true, attributeFilter: ["class", "aria-current"] });
  const size = new ResizeObserver(() => schedule(true));
  size.observe(viewport);
  size.observe(content);
  schedule(true);
  return {
    dispose() {
      disposed = true;
      changes.disconnect();
      size.disconnect();
      viewport.removeEventListener("focusin", focused);
      viewport.removeEventListener("scroll", updateEdges);
      up.removeEventListener("click", scrollUp);
      down.removeEventListener("click", scrollDown);
      element.removeEventListener("wheel", wheelOnRail);
    }
  };
}
