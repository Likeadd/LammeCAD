import { readFileSync } from 'node:fs';
import type { Entity, SymbolDef, SymbolEntity, WireEntity } from '../src/cad/types';

const read = (file: string) => JSON.parse(readFileSync(new URL(`../public/${file}`, import.meta.url), 'utf8'));

export const symbols: SymbolDef[] = read('symbols.json').symbols;
export const symbolMap = new Map(symbols.map((s) => [s.key, s]));
export const blocks = read('blocks.json').blocks;

let n = 0;
export const sym = (symbolKey: string, x: number, y: number, tag = '', rest: Partial<SymbolEntity> = {}): SymbolEntity => ({
  id: `s${++n}`,
  kind: 'symbol',
  symbolKey,
  x,
  y,
  rotation: 0,
  mirror: false,
  tag,
  z: n,
  ...rest
});
export const wire = (points: [number, number][], rest: Partial<WireEntity> = {}): WireEntity => ({
  id: `w${++n}`,
  kind: 'wire',
  points: points.map(([x, y]) => ({ x, y })),
  wireClass: 'control',
  z: n,
  ...rest
});
export const path = (entities: Entity[], id: string) => {
  const e = entities.find((x) => x.id === id);
  return e?.kind === 'wire' ? e.points.map((p) => [p.x, p.y]) : null;
};
