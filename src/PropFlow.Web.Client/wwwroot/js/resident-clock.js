const defaultZone = 'Asia/Ho_Chi_Minh';

export function attachHeader(compact) {
    const header = compact.closest('.resident-header');
    const portal = header.closest('.resident-portal');
    let previousZone, timeFormat, fullDateFormat, shortDateFormat;

    function updateTime() {
        const zone = header.querySelector('[data-building-time-zone]')?.dataset.buildingTimeZone || defaultZone;
        if (zone !== previousZone) {
            previousZone = zone;
            const options = { hour: '2-digit', minute: '2-digit', hour12: true };
            try { timeFormat = new Intl.DateTimeFormat('en-US', { ...options, timeZone: zone }); }
            catch (error) {
                if (!(error instanceof RangeError)) throw error;
                timeFormat = new Intl.DateTimeFormat('en-US', { ...options, timeZone: defaultZone });
            }
            const timeZone = timeFormat.resolvedOptions().timeZone;
            fullDateFormat = new Intl.DateTimeFormat('vi-VN', { timeZone, weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' });
            shortDateFormat = new Intl.DateTimeFormat('vi-VN', { timeZone, day: '2-digit', month: '2-digit' });
        }
        const now = new Date(), parts = timeFormat.formatToParts(now);
        const part = type => parts.find(x => x.type === type)?.value ?? '';
        const time = `${part('hour')}:${part('minute')}`, period = part('dayPeriod');
        compact.querySelector('[data-clock-time]').textContent = time;
        compact.querySelector('[data-clock-period]').textContent = period;
        compact.querySelector('[data-clock-date]').textContent = shortDateFormat.format(now);

        const stage = portal.querySelector('.resident-clock-stage');
        if (stage) {
            const date = fullDateFormat.format(now);
            stage.querySelector('#clockTime').textContent = time;
            stage.querySelector('#clockPeriod').textContent = period;
            stage.querySelector('#clockDate').textContent = date[0].toUpperCase() + date.slice(1);
        }
    }
    updateTime();
    const timer = setInterval(updateTime, 1000);
    return { dispose() { clearInterval(timer); } };
}

export function attach(stage) {
    const portal = stage.closest('.resident-portal');
    const content = portal.querySelector('.resident-page-content');
    const secondaryTabs = [...portal.querySelectorAll('#tabProcessingContent, #tabNotificationsContent')];
    let frame = 0;
    function updateScroll() {
        frame = 0;
        const docked = Math.max(content.scrollTop, window.scrollY) > 32 || secondaryTabs.some(tab => !tab.hidden);
        portal.classList.toggle('resident-clock-docked', docked);
        stage.setAttribute('aria-hidden', String(docked));
    }
    const schedule = () => { if (!frame) frame = requestAnimationFrame(updateScroll); };
    const tabObserver = new MutationObserver(schedule);
    for (const tab of secondaryTabs) tabObserver.observe(tab, { attributes: true, attributeFilter: ['hidden'] });
    content.addEventListener('scroll', schedule, { passive: true });
    window.addEventListener('scroll', schedule, { passive: true });
    window.addEventListener('resize', schedule);
    updateScroll();
    return { dispose() {
        cancelAnimationFrame(frame);
        tabObserver.disconnect();
        content.removeEventListener('scroll', schedule);
        window.removeEventListener('scroll', schedule); window.removeEventListener('resize', schedule);
        portal.classList.remove('resident-clock-docked');
        stage.removeAttribute('aria-hidden');
    } };
}
