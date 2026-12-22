// A book without a picture (none in the file and no poster) answers 404: the headphones take the image's place in the tile.
import { onPage } from '../c/dom.js';

onPage(() => {
    for (const img of document.querySelectorAll('.cover-head img, .avatar.av-image > img')) {
        const mark = document.querySelector('#listen-mark');
        const drop = () => mark ? img.replaceWith(mark.content.firstElementChild.cloneNode(true)) : img.remove();
        if (img.complete && !img.naturalWidth) drop();
        else img.addEventListener('error', drop, { once: true });
    }
});
