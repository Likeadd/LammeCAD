import { renderToStaticMarkup } from 'react-dom/server';
import App from './App';

/** Home page as plain HTML, for visitors and crawlers without JavaScript (scripts/prerender.mjs). */
export const renderHome = () => renderToStaticMarkup(<App />);
