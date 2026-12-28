import "./player.scss";
import { inserted, keepAddress, pushAddress, releaseAddress, shownPath, visit } from "../Navigation/PageSwap";
import { run } from "./Player";

// The player on the old pages.
run({ ownPage: () => document.getElementById("app-content")?.dataset.shell === "player", inserted, keepAddress, pushAddress, releaseAddress, shownPath: () => shownPath() ?? "", visit });
