// The queue's remove dialog (Sonarr's): a row's bin opens it at once for its entry, the bar's for the chosen rows.
// "Ignore" is only for entries whose import waits; when one of them cannot be ignored the choice is off and removing from the client is chosen.

function allowIgnore(dialog: HTMLElement | null, allowed: boolean): void {
    const ignore = dialog?.querySelector<HTMLInputElement>('input[data-queue-ignore]');
    if (!ignore) return;
    ignore.disabled = !allowed;
    if (!allowed && ignore.checked) {
        const fromClient = dialog?.querySelector<HTMLInputElement>(`input[name="${ignore.name}"][value="RemoveFromClient"]`);
        if (fromClient) fromClient.checked = true;
    }
}

document.addEventListener('click', event => {
    if (!(event.target instanceof Element) || (event instanceof MouseEvent && (event.ctrlKey || event.metaKey || event.shiftKey || event.button !== 0))) return;

    const bin = event.target.closest<HTMLElement>('[data-queue-remove]');
    const dialog = document.getElementById('queue-remove') as HTMLDialogElement | null;
    if (bin && dialog) {
        event.preventDefault();
        event.stopPropagation();
        const id = dialog.querySelector<HTMLInputElement>('input[name="operationId"]');
        if (id) id.value = bin.dataset.queueRemove ?? '';
        const intro = dialog.querySelector<HTMLElement>('[data-queue-remove-question]');
        if (intro) intro.textContent = (intro.dataset.queueRemoveQuestion ?? '').replace('{0}', bin.dataset.queueTitle ?? '');
        allowIgnore(dialog, bin.hasAttribute('data-queue-ignorable'));
        bin.closest('dialog')?.close();
        dialog.showModal();
        return;
    }

    const opener = event.target.closest<HTMLElement>('[data-dialog-open="queue-remove-selected"]');
    if (opener) {
        const chosen = Array.from(document.querySelectorAll<HTMLInputElement>('input[data-dock-select]:checked'));
        allowIgnore(document.getElementById('queue-remove-selected'), chosen.length > 0 && chosen.every(box => box.hasAttribute('data-queue-ignorable')));
    }
}, true);
