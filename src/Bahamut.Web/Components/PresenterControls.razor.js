// Presenter keyboard shortcuts in the control room (increment 18b): Space continues at a pause, R resets (asks first),
// Escape cancels the question, F shows or hides the summary at the end (increment 18f). Keys typed into a form field are left alone.
export function listen(dotnet) {
    const handler = e => {
        if (e.ctrlKey || e.metaKey || e.altKey || e.repeat) return;
        const target = e.target;
        if (target && (target.isContentEditable || ['INPUT', 'SELECT', 'TEXTAREA'].includes(target.tagName))) return;
        const key = e.key === ' ' ? 'Space' : e.key.length === 1 ? e.key.toLowerCase() : e.key;
        if (!['Space', 'r', 'Escape', 'f'].includes(key)) return;
        e.preventDefault(); // Space would otherwise also press a focused button
        dotnet.invokeMethodAsync('OnShortcut', key);
    };
    document.addEventListener('keydown', handler);
    return { dispose: () => document.removeEventListener('keydown', handler) };
}
