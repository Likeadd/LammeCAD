import type {
  Bounds,
  Entity,
  PinRef,
  Point,
  SymbolDef,
  SymbolEntity
} from './types';

const EMTPY_BOUNDS: Bounds = { minX: -5, minY: -5, maxX: 5, maxY: 5 };
const boundsCache = new WeakMap<SymbolDef, Bounds>();
const searchTextCache = new WeakMap<SymbolDef, string>();

/** Local-space bounds of a symbol. Cached because symbol definitions never change. */
export function symbolBounds(def: SymbolDef): Bounds {
  const cached = boundsCache.get(def);
  if (cached) return cached;
  let minX = Infinity;
  let minY = Infinity;
  let maxX = -Infinity;
  let maxY = -Infinity;
  const add = (x: number, y: number) => {
    if (x < minX) minX = x;
    if (y < minY) minY = y;
    if (x > maxX) maxX = x;
    if (y > maxY) maxY = y;
  };
  for (const pr of def.primitives ?? []) {
    const pts = pr.pts ?? [];
    if (pr.kind === 'circle' || pr.kind === 'arc') {
      if (pts.length > 0) {
        const r = pr.r ?? 0;
        add(pts[0][0] - r, pts[0][1] - r);
        add(pts[0][0] + r, pts[0][1] + r);
      }
    } else if (pr.kind === 'text') {
      if (pts.length > 0) {
        const h = pr.h ?? 2.5;
        const w = (pr.text?.length ?? 0) * h * 0.6;
        add(pts[0][0], pts[0][1] - h);
        add(pts[0][0] + w, pts[0][1] + h * 0.25);
      }
    } else {
      for (const p of pts) add(p[0], p[1]);
    }
  }
  for (const pin of def.connectionPoints ?? []) add(pin.position[0], pin.position[1]);
  const bounds = Number.isFinite(minX) ? { minX, minY, maxX, maxY } : EMTPY_BOUNDS;
  boundsCache.set(def, bounds);
  return bounds;
}

export function transformPoint(e: SymbolEntity, local: Point): Point {
  const rad = (e.rotation * Math.PI) / 180;
  const cs = Math.round(Math.cos(rad));
  const sn = Math.round(Math.sin(rad));
  const mx = e.mirror ? -1 : 1;
  return {
    x: e.x + cs * mx * local.x - sn * local.y,
    y: e.y + sn * mx * local.x + cs * local.y
  };
}

export function inverseTransform(e: SymbolEntity, world: Point): Point {
  const dx = world.x - e.x;
  const dy = world.y - e.y;
  const rad = (e.rotation * Math.PI) / 180;
  const cs = Math.round(Math.cos(rad));
  const sn = Math.round(Math.sin(rad));
  const xr = cs * dx + sn * dy;
  const yr = -sn * dx + cs * dy;
  return { x: e.mirror ? -xr : xr, y: yr };
}

export function getPins(e: SymbolEntity, def: SymbolDef | undefined): PinRef[] {
  if (!def?.connectionPoints?.length) return [];
  const out: PinRef[] = [];
  for (const pin of def.connectionPoints) {
    const p = transformPoint(e, { x: pin.position[0], y: pin.position[1] });
    out.push({
      entityId: e.id,
      pinId: pin.id,
      label: pin.label ?? pin.id,
      x: p.x,
      y: p.y,
      key: `${e.id}:${pin.id}`
    });
  }
  return out;
}

/** World-space pins of every symbol in the project, in entity order. */
export function allPins(entities: Entity[], symbolMap: Map<string, SymbolDef>): PinRef[] {
  const out: PinRef[] = [];
  for (const e of entities) {
    if (e.kind !== 'symbol') continue;
    const def = symbolMap.get(e.symbolKey);
    if (def?.connectionPoints?.length) out.push(...getPins(e, def));
  }
  return out;
}

/** Nearest pin to a world point, within maxDistance. Uses squared distances to avoid square roots. */
export function nearestPin(pins: PinRef[], p: Point, maxDistance: number): PinRef | null {
  let best: PinRef | null = null;
  let bestD2 = maxDistance * maxDistance;
  for (const pin of pins) {
    const dx = pin.x - p.x;
    const dy = pin.y - p.y;
    const d2 = dx * dx + dy * dy;
    if (d2 <= bestD2) {
      bestD2 = d2;
      best = pin;
    }
  }
  return best;
}

export function entityBounds(e: Entity, symbolMap: Map<string, SymbolDef>): Bounds {
  if (e.kind === 'symbol') {
    const def = symbolMap.get(e.symbolKey);
    if (!def) return { minX: e.x - 5, minY: e.y - 5, maxX: e.x + 5, maxY: e.y + 5 };
    const b = symbolBounds(def);
    let minX = Infinity;
    let minY = Infinity;
    let maxX = -Infinity;
    let maxY = -Infinity;
    const corners: [number, number][] = [
      [b.minX, b.minY],
      [b.maxX, b.minY],
      [b.maxX, b.maxY],
      [b.minX, b.maxY]
    ];
    for (const [cx, cy] of corners) {
      const p = transformPoint(e, { x: cx, y: cy });
      if (p.x < minX) minX = p.x;
      if (p.y < minY) minY = p.y;
      if (p.x > maxX) maxX = p.x;
      if (p.y > maxY) maxY = p.y;
    }
    return { minX, minY, maxX, maxY };
  }
  if (e.kind === 'wire') {
    return boundsOfPoints(e.points);
  }
  if (e.kind === 'text') {
    const lines = e.text.split('\n');
    let longest = 1;
    for (const l of lines) if (l.length > longest) longest = l.length;
    return {
      minX: e.x,
      minY: e.y - e.height,
      maxX: e.x + longest * e.height * 0.6,
      maxY: e.y + (lines.length - 1) * e.height * 1.35 + e.height * 0.25
    };
  }
  if (e.shape === 'circle' && e.points.length > 0) {
    const r = e.radius ?? 0;
    const c = e.points[0];
    return { minX: c.x - r, minY: c.y - r, maxX: c.x + r, maxY: c.y + r };
  }
  return boundsOfPoints(e.points);
}

function boundsOfPoints(points: Point[]): Bounds {
  if (points.length === 0) return { minX: 0, minY: 0, maxX: 0, maxY: 0 };
  let minX = Infinity;
  let minY = Infinity;
  let maxX = -Infinity;
  let maxY = -Infinity;
  for (const p of points) {
    if (p.x < minX) minX = p.x;
    if (p.y < minY) minY = p.y;
    if (p.x > maxX) maxX = p.x;
    if (p.y > maxY) maxY = p.y;
  }
  return { minX, minY, maxX, maxY };
}

export function nextTag(def: SymbolDef, entities: Entity[]): string {
  const letter = (def.functionLetter || 'A').toUpperCase();
  const used = new Set<string>();
  for (const e of entities) if (e.kind === 'symbol') used.add(e.tag);
  let n = 1;
  while (used.has(`${letter}${n}`)) n++;
  return `${letter}${n}`;
}

/** Lower-case search text of a symbol. Cached per definition. */
export function symbolSearchText(def: SymbolDef): string {
  const cached = searchTextCache.get(def);
  if (cached !== undefined) return cached;
  const text = `${def.name} ${def.key} ${def.category} ${(def.keywords ?? []).join(' ')}`.toLowerCase();
  searchTextCache.set(def, text);
  return text;
}
