// A book without a picture (none in the file and no poster) answers 404: the headphones take the image's place in the tile.
import { onPage } from '../c/dom.js';

onPage(() => {
    for (const img of document.querySelectorAll('.cover-head-picture > img, .avatar.av-image > img, .cover-head > .cover-backdrop > img')) {
        const mark = document.querySelector('#listen-mark');
        // the blurred ground behind the head just goes; only the tiles get the headphones
        const drop = () => mark && !img.parentElement.matches('.cover-backdrop') ? img.replaceWith(mark.content.firstElementChild.cloneNode(true)) : img.remove();
        if (img.complete && !img.naturalWidth) drop();
        else img.addEventListener('error', drop, { once: true });
    }
});
