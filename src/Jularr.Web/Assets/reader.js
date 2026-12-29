// The reader's program comes from the old host's build (docs/DECISIONS.md, 14 Dec 2026); the page says where it lies.
const main = document.querySelector(".reader-main[data-program]");
if (main) import(main.dataset.program);
