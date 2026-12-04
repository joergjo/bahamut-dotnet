// Ask with the model (increment 27): the panel opens under the selected activity entry, which may sit at the bottom of the
// column; bring the panel and its answer into view so the presenter never has to scroll on stage.
//
// The scroll is smooth, and a smooth scroll stops short when the column changes under it: a new activity line while the clock
// runs on after the show, a card opening or closing. Chrome's scroll anchoring keeps the panel in place for a change after the
// scroll, not during it. So once the scroll has settled (scrollend, or a fallback when nothing needed to scroll), the panel
// is put fully in view without animation if it is not.
const settleFallbackMs = 1000;

export function reveal(element) {
    if (!element) {
        return;
    }

    element.revealSettle?.abort();
    const settle = new AbortController();
    element.revealSettle = settle;
    const done = () => {
        if (settle.signal.aborted) {
            return;
        }

        settle.abort();
        if (element.isConnected && !fullyVisible(element)) {
            element.scrollIntoView({ block: 'nearest', behavior: 'instant' });
        }
    };

    element.closest('section')?.addEventListener('scrollend', done, { signal: settle.signal });
    setTimeout(done, settleFallbackMs);
    element.scrollIntoView({ block: 'nearest', behavior: 'smooth' });
}

// Whether the element is inside its scrolling section and the window.
function fullyVisible(element) {
    const box = element.getBoundingClientRect();
    const area = element.closest('section')?.getBoundingClientRect() ?? { top: 0, bottom: innerHeight };
    return box.top >= Math.max(area.top, 0) && box.bottom <= Math.min(area.bottom, innerHeight);
}
