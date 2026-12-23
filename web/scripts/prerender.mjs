// Après `vite build` : liste hors ligne du service worker, contenu de l'accueil lisible sans JavaScript, robots.txt et sitemap.xml.
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { build, loadEnv } from 'vite';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const dist = path.join(root, 'dist');
const ssrDir = path.join(root, 'node_modules', '.prerender');
const site = loadEnv('production', root).VITE_SITE_URL;
if (!site) throw new Error('VITE_SITE_URL manquant dans web/.env');

await build({
  root,
  logLevel: 'error',
  build: { ssr: 'src/prerender.tsx', outDir: ssrDir, emptyOutDir: true, copyPublicDir: false }
});
const { renderHome } = await import(pathToFileURL(path.join(ssrDir, 'prerender.js')).href);

const file = path.join(dist, 'index.html');
const html = fs.readFileSync(file, 'utf8');
const anchor = '<div id="root"></div>';
if (!html.includes(anchor)) throw new Error('Point d’insertion introuvable dans dist/index.html');
fs.writeFileSync(file, html.replace(anchor, () => `${anchor}\n    <noscript>${renderHome()}</noscript>`));

const swFile = path.join(dist, 'sw.js');
const sw = fs.readFileSync(swFile, 'utf8');
if (!sw.includes('const LAZY = [];')) throw new Error('Liste LAZY introuvable dans dist/sw.js');
const modules = fs.readdirSync(path.join(dist, 'assets')).filter((f) => /\.(js|css)$/.test(f)).map((f) => `/assets/${f}`);
fs.writeFileSync(swFile, sw.replace('const LAZY = [];', () => `const LAZY = ${JSON.stringify(modules)};`));

fs.writeFileSync(path.join(dist, 'robots.txt'), `User-agent: *\nAllow: /\n\nSitemap: ${site}/sitemap.xml\n`);
fs.writeFileSync(
  path.join(dist, 'sitemap.xml'),
  `<?xml version="1.0" encoding="UTF-8"?>\n<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">\n  <url><loc>${site}/</loc></url>\n</urlset>\n`
);
