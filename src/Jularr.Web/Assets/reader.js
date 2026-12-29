// The reader's own menu (the right click) opens at the pointer with the kit's way of doing it.
import { openMenuAt } from "./c/menu-at.js";
document.addEventListener("reader-menu", (event) => openMenuAt(event.target, event.detail.x, event.detail.y));

// The reader's program comes from the old host's build (docs/DECISIONS.md, 14 Dec 2026); the page says where it lies.
const main = document.querySelector(".reader-main[data-program]");
if (main) import(main.dataset.program);
