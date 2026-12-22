// A book without a picture (none in the file and no poster) answers 404: the image is taken away, its empty plate stays.
import { onPage } from '../c/dom.js';

onPage(() => {
    for (const img of document.querySelectorAll('.cover-head img, .avatar.av-image > img')) {
        const drop = () => img.remove();
        if (img.complete && !img.naturalWidth) drop();
        else img.addEventListener('error', drop, { once: true });
    }
});
