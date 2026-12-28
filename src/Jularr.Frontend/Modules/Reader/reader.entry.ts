import './reader.scss';
import '../Speech/settings.entry.scss';
import { oldFrame } from './OldFrame';
import { run } from './Reader';

// What the browser really shows, for browsers without dynamic viewport units (their 100vh includes the toolbars).
if (!CSS.supports('height', '100dvh')) {
    const viewport = () => document.documentElement.style.setProperty('--reader-viewport', `${window.innerHeight}px`);
    viewport();
    window.addEventListener('resize', viewport);
    window.visualViewport?.addEventListener('resize', viewport);
}

run(oldFrame);
