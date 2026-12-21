import type { Entity, Point, SymbolDef, SymbolEntity, WireEntity } from './types';
import { distToSegment, orthogonalPath, uid } from './geometry';
import { getPins } from './symbols';

/** Same tolerance as the potential engine: a wire end on a pin is connected to it. */
const TOL = 0.8;
const TOL2 = TOL * TOL;

const near = (a: Point, b: Point) => {
  const dx = a.x - b.x;
  const dy = a.y - b.y;
  return dx * dx + dy * dy <= TOL2;
};

/** A wire end that sits on a pin of a symbol about to be moved. */
export type WireAttachment = {
  wireId: string;
  /** Symbol under the first point, if any. */
  startSymbol: string | null;
  /** Symbol under the last point, if any. */
  endSymbol: string | null;
};

/**
 * Wire ends attached to the pins of the moving symbols. Wires that move themselves
 * (selected) are left out: they already follow the selection.
 */
export function findWireAttachments(
  entities: Entity[],
  movingIds: Set<string>,
  symbolMap: Map<string, SymbolDef>
): WireAttachment[] {
  const pins: { symbolId: string; p: Point }[] = [];
  for (const e of entities) {
    if (e.kind !== 'symbol' || !movingIds.has(e.id)) continue;
    for (const pin of getPins(e, symbolMap.get(e.symbolKey))) pins.push({ symbolId: e.id, p: pin });
  }
  if (pins.length === 0) return [];
  const out: WireAttachment[] = [];
  for (const e of entities) {
    if (e.kind !== 'wire' || movingIds.has(e.id) || e.points.length < 2) continue;
    const first = e.points[0];
    const last = e.points[e.points.length - 1];
    const startSymbol = pins.find((pin) => near(pin.p, first))?.symbolId ?? null;
    const endSymbol = pins.find((pin) => near(pin.p, last))?.symbolId ?? null;
    if (startSymbol || endSymbol) out.push({ wireId: e.id, startSymbol, endSymbol });
  }
  return out;
}

/**
 * Moves the first (atStart) or last point of a wire by (dx, dy), keeping its first
 * segment horizontal or vertical: the neighbouring corner slides along with it.
 */
export function dragWireEnd(points: Point[], atStart: boolean, dx: number, dy: number): Point[] {
  if (dx === 0 && dy === 0) return points;
  const pts = atStart ? [...points].reverse() : [...points];
  const n = pts.length;
  const end = pts[n - 1];
  const prev = pts[n - 2];
  const movedEnd = { x: end.x + dx, y: end.y + dy };
  const horizontal = Math.abs(end.y - prev.y) < 0.01;
  const vertical = Math.abs(end.x - prev.x) < 0.01;

  let result: Point[];
  if (n >= 3 && (horizontal || vertical)) {
    // Slide the corner so the last segment keeps its direction; the segment before it
    // keeps its own direction because only one coordinate of the corner changes.
    const corner = horizontal ? { x: prev.x, y: prev.y + dy } : { x: prev.x + dx, y: prev.y };
    result = [...pts.slice(0, n - 2), corner, movedEnd];
  } else {
    // Two-point wire (or diagonal end): route it again with one corner if needed.
    const path = orthogonalPath(prev, movedEnd, vertical);
    result = [...pts.slice(0, n - 2), ...path];
  }
  result = dropDuplicatePoints(result);
  return atStart ? result.reverse() : result;
}

function dropDuplicatePoints(points: Point[]): Point[] {
  const out: Point[] = [];
  for (const p of points) {
    const last = out[out.length - 1];
    if (!last || Math.abs(last.x - p.x) > 0.01 || Math.abs(last.y - p.y) > 0.01) out.push(p);
  }
  // A corner that became collinear with its neighbours is useless.
  for (let i = out.length - 2; i >= 1; i--) {
    const a = out[i - 1];
    const b = out[i];
    const c = out[i + 1];
    const sameX = Math.abs(a.x - b.x) < 0.01 && Math.abs(b.x - c.x) < 0.01;
    const sameY = Math.abs(a.y - b.y) < 0.01 && Math.abs(b.y - c.y) < 0.01;
    if (sameX || sameY) out.splice(i, 1);
  }
  return out.length >= 2 ? out : points.slice(0, 2);
}

/**
 * Applies the symbol moves to the attached wires. `deltas` gives, per moved symbol,
 * how far it actually moved (after snapping).
 */
export function followAttachedWires(
  entities: Entity[],
  original: Map<string, WireEntity>,
  attachments: WireAttachment[],
  deltas: Map<string, Point>
): Entity[] {
  if (attachments.length === 0) return entities;
  const byWire = new Map(attachments.map((a) => [a.wireId, a]));
  return entities.map((e) => {
    if (e.kind !== 'wire') return e;
    const att = byWire.get(e.id);
    const base = original.get(e.id);
    if (!att || !base) return e;
    const ds = att.startSymbol ? deltas.get(att.startSymbol) : undefined;
    const de = att.endSymbol ? deltas.get(att.endSymbol) : undefined;
    // Both ends on the same moving block: the wire travels with it unchanged.
    if (ds && de && ds.x === de.x && ds.y === de.y) {
      return { ...base, points: base.points.map((p) => ({ x: p.x + ds.x, y: p.y + ds.y })) };
    }
    let points = base.points;
    if (ds) points = dragWireEnd(points, true, ds.x, ds.y);
    if (de) points = dragWireEnd(points, false, de.x, de.y);
    return points === base.points ? base : { ...base, points };
  });
}

/**
 * Junction dots: a wire end lying on the interior of another wire (T branch), or three
 * or more wire ends meeting at one point.
 */
export function wireJunctions(entities: Entity[]): Point[] {
  const wires = entities.filter((e): e is WireEntity => e.kind === 'wire' && e.points.length >= 2);
  const out: Point[] = [];
  const seen = (p: Point) => out.some((q) => near(p, q));

  const ends: Point[] = [];
  for (const w of wires) ends.push(w.points[0], w.points[w.points.length - 1]);

  for (const w of wires) {
    for (const end of [w.points[0], w.points[w.points.length - 1]]) {
      if (seen(end)) continue;
      let tee = false;
      for (const other of wires) {
        if (other === w) continue;
        const pts = other.points;
        for (let i = 1; i < pts.length && !tee; i++) {
          if (distToSegment(end, pts[i - 1], pts[i]) > TOL) continue;
          // On the segment but not on one of the other wire's ends: a T branch.
          if (!near(end, pts[0]) && !near(end, pts[pts.length - 1])) tee = true;
        }
        if (tee) break;
      }
      if (tee || ends.filter((p) => near(p, end)).length >= 3) out.push(end);
    }
  }
  return out;
}

/**
 * Copies of clipboard entities for pasting, shifted by `offset`, with new ids and z
 * above `baseZ`. Symbol tags come from `tagFor`, called with the entities placed so far.
 */
export function pasteEntities(
  clipboard: Entity[],
  existing: Entity[],
  offset: Point,
  baseZ: number,
  tagFor: (symbol: SymbolEntity, placed: Entity[]) => string
): Entity[] {
  const placed = [...existing];
  const copies: Entity[] = [];
  let z = baseZ;
  for (const e of [...clipboard].sort((a, b) => a.z - b.z)) {
    let copy: Entity;
    if (e.kind === 'symbol') {
      copy = { ...e, id: uid(), x: e.x + offset.x, y: e.y + offset.y, z: z++ };
      copy = { ...copy, tag: tagFor(copy, placed) };
    } else if (e.kind === 'text') {
      copy = { ...e, id: uid(), x: e.x + offset.x, y: e.y + offset.y, z: z++ };
    } else {
      copy = {
        ...e,
        id: uid(),
        points: e.points.map((p) => ({ x: p.x + offset.x, y: p.y + offset.y })),
        z: z++
      };
    }
    placed.push(copy);
    copies.push(copy);
  }
  return copies;
}
