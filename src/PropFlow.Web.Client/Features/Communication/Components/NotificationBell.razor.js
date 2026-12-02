export function listen(bell, receiver) {
    const document = bell.ownerDocument;

    function dismiss(event) {
        if (!bell.isConnected || event.composedPath().includes(bell) || !bell.querySelector('.notification-panel')) return;
        void receiver.invokeMethodAsync('DismissFromOutsideAsync').catch(() => {
            if (!bell.isConnected) dispose();
        });
    }

    function dispose() {
        document.removeEventListener('click', dismiss, true);
    }

    document.addEventListener('click', dismiss, true);
    return { dispose };
}
