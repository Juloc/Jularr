// The invite of a TV's QR code. The public page the code opens (companion-pair.html) keeps it for this tab, so it stands in no address the server sees,
// also across the sign-in. Here it goes into the form and is sent; a fragment #invite= is read the same way.
import { onPage } from './c/dom.js';

const KEPT = 'jularr.companion.pendingInvite.v1';

onPage(() => {
  const field = document.querySelector('input[name="token"]');
  const invite = new URLSearchParams(location.hash.slice(1)).get('invite') || sessionStorage.getItem(KEPT);
  if (!field || !invite) return;
  sessionStorage.removeItem(KEPT);
  history.replaceState(history.state, '', location.pathname + location.search);
  field.value = invite;
  field.form.requestSubmit();
});
