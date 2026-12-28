import './Paper.scss';
import './Figures.scss';
import { pageFrame, readToken } from './PageFrame';
import { run } from './Reader';

// The reader on its new page: the markup and the bars come from there, the book and everything that happens in it from here.
await readToken();
run(pageFrame);
