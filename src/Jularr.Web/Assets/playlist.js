// The rows of a playlist: "..." opens a row's menu (as the right click does, context.js), and a song dragged to another place is saved at once.
document.addEventListener('click', event => {
    const more = event.target.closest?.('#playlist-songs [data-act="more"]');
    if (!more) return;
    const box = more.getBoundingClientRect();
    more.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: box.left, clientY: box.bottom }));
});

// moves reach the server in their order
let saving = Promise.resolve();

document.addEventListener('sorted', event => {
    const list = event.target.querySelector?.('#playlist-songs');
    const form = document.getElementById('playlist-play');
    if (!list || !form) return;
    const rows = [...list.querySelectorAll('.sort-row')];
    const at = rows.findIndex(row => row.dataset.key === event.detail.key);
    const body = new URLSearchParams(new FormData(form));
    body.set('act', 'move');
    body.set('item', event.detail.key);
    // the last row in view is not the last of a long playlist: the row before says where it goes then
    body.set('before', event.detail.before ?? '');
    body.set('after', rows[at - 1]?.dataset.key ?? '');
    saving = saving.then(async () => {
        const answer = await fetch(form.getAttribute('action'), { method: 'POST', body, redirect: 'manual', credentials: 'same-origin' }).catch(() => null);
        if (answer?.type !== 'opaqueredirect') location.reload();
    });
});
