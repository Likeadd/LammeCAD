import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(here, '..');
const repoRoot = path.resolve(webRoot, '..');
const publicDir = path.join(webRoot, 'public');
const shotsDir = path.join(publicDir, 'screenshots');

fs.mkdirSync(shotsDir, { recursive: true });

function walk(dir) {
  const out = [];
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) out.push(...walk(full));
    else if (entry.name.endsWith('.json') && entry.name !== '_reference.json') out.push(full);
  }
  return out;
}

const symbols = [];
for (const file of walk(path.join(repoRoot, 'assets', 'symbols'))) {
  const data = JSON.parse(fs.readFileSync(file, 'utf8'));
  if (data.format !== 'lammecad-symbols/1' || !Array.isArray(data.symbols)) continue;
  symbols.push(...data.symbols);
}

const order = { iec: 0, ansi: 1, jic: 2, iso: 3 };
symbols.sort((a, b) =>
  (order[a.standard] ?? 9) - (order[b.standard] ?? 9) ||
  String(a.category ?? '').localeCompare(String(b.category ?? ''), 'fr') ||
  String(a.name ?? '').localeCompare(String(b.name ?? ''), 'fr')
);

fs.writeFileSync(
  path.join(publicDir, 'symbols.json'),
  JSON.stringify({ format: 'lammecad-symbols/1', symbols })
);

const copies = [
  ['docs/images/lammecad-clair.png', 'lammecad-clair.png'],
  ['docs/images/lammecad-sombre.png', 'lammecad-sombre.png'],
  ['docs/qc/ctl_a.png', 'planche-ctl.png'],
  ['docs/qc/ctrl_a.png', 'planche-ctrl.png'],
  ['docs/qc/jic_a.png', 'planche-jic.png'],
  ['docs/qc/relay_a.png', 'planche-relay.png'],
  ['docs/qc/sld_a.png', 'planche-sld.png'],
  ['docs/qc/term_a.png', 'planche-term.png']
];

for (const [from, to] of copies) {
  const src = path.join(repoRoot, from);
  if (fs.existsSync(src)) fs.copyFileSync(src, path.join(shotsDir, to));
}

console.log(`symbols: ${symbols.length}`);
console.log(`screenshots: ${copies.length}`);
