// Ask with the model (increment 27): the panel opens under the selected activity entry, which may sit at the bottom of the
// column; bring the panel and its answer into view so the presenter never has to scroll on stage.
export function reveal(element) {
    element?.scrollIntoView({ block: 'nearest', behavior: 'smooth' });
}
