import type { Bounds, Entity, Point, SymbolDef, SymbolEntity } from './types';
import { FOLIO } from './types';
import { boundsIntersect, nextZ, uid } from './geometry';
import { entityBounds } from './symbols';

/**
 * Ready-made circuits. `public/blocks.json` is generated from the starter macros of the Windows
 * application (test `WebBlocksTests`), so both applications offer the same drawings.
 */
export type Block = { name: string; category: string; description: string; entities: Entity[] };

let loaded: Promise<Block[]> | null = null;

export function loadBlocks(): Promise<Block[]> {
  loaded ??= fetch('/blocks.json')
    .then((r) => {
      if (!r.ok) throw new Error('Les schémas types ne répondent pas.');
      return r.json() as Promise<{ blocks?: Block[] }>;
    })
    .then((data) => data.blocks ?? [])
    .catch((e: unknown) => {
      loaded = null;
      throw e;
    });
  return loaded;
}

const TAG = /^([A-Z]+)(\d+)(:.*)?$/;

/**
 * Next free tags for a group of entities. Parts of one device keep a common tag, and the
 * terminals of one strip (X1:1, X1:2) keep a common strip.
 */
export function retag(entities: Entity[], used: Iterable<string>): Entity[] {
  const taken = new Set([...used].map((t) => t.split(':')[0]));
  const renamed = new Map<string, string>();
  return entities.map((e) => {
    // Potential flags carry the name of a potential (L1, 24V), not the tag of a device.
    if (e.kind !== 'symbol' || e.symbolKey.includes('flag')) return e;
    const m = TAG.exec(e.tag);
    if (!m) return e;
    const [, letters, digits, suffix = ''] = m;
    const base = letters + digits;
    let next = renamed.get(base);
    if (!next) {
      let n = 1;
      while (taken.has(`${letters}${n}`)) n++;
      next = `${letters}${n}`;
      renamed.set(base, next);
      taken.add(next);
    }
    return { ...e, tag: next + suffix };
  });
}

export function boundsOf(entities: Entity[], symbolMap: Map<string, SymbolDef>): Bounds {
  const all = entities.map((e) => entityBounds(e, symbolMap));
  return {
    minX: Math.min(...all.map((b) => b.minX)),
    minY: Math.min(...all.map((b) => b.minY)),
    maxX: Math.max(...all.map((b) => b.maxX)),
    maxY: Math.max(...all.map((b) => b.maxY))
  };
}

/** First free place of the folio for a group, scanned from the top left; null when there is none. */
export function freeSpot(size: Bounds, existing: Bounds[]): Point | null {
  const gap = 10;
  const step = FOLIO.grid * 2;
  const titleBlock = { minX: 230, minY: 247, maxX: FOLIO.width, maxY: FOLIO.height };
  const obstacles = [...existing, titleBlock];
  const snapUp = (v: number) => Math.ceil(v / FOLIO.grid) * FOLIO.grid;
  const left = snapUp(FOLIO.inner + gap - size.minX);
  const top = snapUp(FOLIO.inner + gap - size.minY);
  for (let y = top; y + size.maxY <= FOLIO.height - FOLIO.inner; y += step) {
    for (let x = left; x + size.maxX <= FOLIO.width - FOLIO.inner; x += step) {
      const b = {
        minX: x + size.minX - gap,
        minY: y + size.minY - gap / 2,
        maxX: x + size.maxX + gap,
        maxY: y + size.maxY + gap / 2
      };
      if (!obstacles.some((o) => boundsIntersect(o, b))) return { x, y };
    }
  }
  return null;
}

/** Entities of a block ready to add to a folio, or null when the folio has no room for it. */
export function insertBlock(
  block: Block,
  folio: Entity[],
  projectTags: Iterable<string>,
  symbolMap: Map<string, SymbolDef>
): Entity[] | null {
  const spot = freeSpot(
    boundsOf(block.entities, symbolMap),
    folio.map((e) => entityBounds(e, symbolMap))
  );
  if (!spot) return null;
  // Cables follow the same numbering rule as devices: they are tagged through a stand-in symbol.
  const cables = [...new Set(block.entities.flatMap((e) => (e.kind === 'wire' && e.cable ? [e.cable] : [])))];
  const used = [...projectTags, ...folio.flatMap((e) => (e.kind === 'wire' && e.cable ? [e.cable] : []))];
  const standIns = cables.map((tag) => ({ kind: 'symbol', symbolKey: '', tag }) as SymbolEntity);
  const cableTags = new Map(retag(standIns, used).map((e, i) => [cables[i], (e as SymbolEntity).tag]));

  let z = nextZ(folio);
  return retag(block.entities, projectTags).map((e): Entity => {
    const base = { id: uid(), z: z++ };
    if (e.kind === 'symbol') return { ...e, ...base, x: e.x + spot.x, y: e.y + spot.y };
    if (e.kind === 'text') {
      // The label of a cable names it.
      let text = e.text;
      for (const [from, to] of cableTags) if (text.startsWith(`${from} `)) text = to + text.slice(from.length);
      return { ...e, ...base, text, x: e.x + spot.x, y: e.y + spot.y };
    }
    const points = e.points.map((p) => ({ x: p.x + spot.x, y: p.y + spot.y }));
    if (e.kind === 'wire' && e.cable) return { ...e, ...base, points, cable: cableTags.get(e.cable) };
    return { ...e, ...base, points };
  });
}
