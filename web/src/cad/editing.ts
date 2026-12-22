import type { Bounds, Entity, PinRef, Point, SymbolDef, SymbolEntity, WireEntity } from './types';
import { distToSegment, orthogonalPath, snapToGrid, transformLocal, uid } from './geometry';
import { entityBounds, getPins, nearestPin } from './symbols';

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
  // Clicked points in the middle of a straight run are not corners: they must not slide.
  const clean = dropDuplicatePoints(points);
  const pts = atStart ? clean.reverse() : clean;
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

/** True when a horizontal or vertical path runs through the body of a symbol. */
function crossesBody(points: Point[], body: Bounds): boolean {
  const inset = 1;
  for (let i = 1; i < points.length; i++) {
    const a = points[i - 1];
    const b = points[i];
    if (
      Math.max(a.x, b.x) > body.minX + inset &&
      Math.min(a.x, b.x) < body.maxX - inset &&
      Math.max(a.y, b.y) > body.minY + inset &&
      Math.min(a.y, b.y) < body.maxY - inset
    ) {
      return true;
    }
  }
  return false;
}

/** Brings one end of a wire to `target`, a pin of a symbol that turned, going around its body. */
function rerouteEnd(points: Point[], atStart: boolean, target: Point, body: Bounds): Point[] {
  const pts = atStart ? [...points].reverse() : points;
  const end = pts[pts.length - 1];
  const kept = pts.slice(0, -1);
  const prev = kept[kept.length - 1];
  // Way out of the pin, away from the centre of the symbol.
  const ox = target.x - (body.minX + body.maxX) / 2;
  const oy = target.y - (body.minY + body.maxY) / 2;
  const stub =
    Math.abs(ox) > Math.abs(oy)
      ? { x: target.x + Math.sign(ox) * 5, y: target.y }
      : { x: target.x, y: target.y + Math.sign(oy) * 5 };
  // Half turn: the pin is now behind the symbol. Its two wires go around on opposite sides.
  const sideways = Math.abs(ox) > Math.abs(oy);
  const side = sideways
    ? ox > 0 ? body.maxY + 5 : body.minY - 5
    : oy > 0 ? body.maxX + 5 : body.minX - 5;
  const detour = sideways
    ? [{ x: prev.x, y: side }, { x: stub.x, y: side }]
    : [{ x: side, y: prev.y }, { x: side, y: stub.y }];
  const candidates = [
    dragWireEnd(pts, false, target.x - end.x, target.y - end.y),
    ...[false, true].map((vertical) => [...kept.slice(0, -1), ...orthogonalPath(prev, target, vertical)]),
    ...[false, true].map((vertical) => [...kept.slice(0, -1), ...orthogonalPath(prev, stub, vertical), target]),
    [...kept, ...detour, stub, target]
  ].map(dropDuplicatePoints);
  const path = candidates.find((c) => !crossesBody(c.slice(-5), body)) ?? candidates[0];
  return atStart ? [...path].reverse() : path;
}

/**
 * Keeps wires on the pins of symbols that turned, flipped or moved in place: `after` holds the
 * edited symbols (`ids`), `before` tells which wire ends were on which pin.
 */
export function followPins(
  before: Entity[],
  after: Entity[],
  ids: Set<string>,
  symbolMap: Map<string, SymbolDef>
): Entity[] {
  const edited = new Map(after.filter((e) => ids.has(e.id)).map((e) => [e.id, e]));
  const moves: { from: Point; to: Point; body: Bounds }[] = [];
  for (const old of before) {
    const now = edited.get(old.id);
    if (old.kind !== 'symbol' || now?.kind !== 'symbol') continue;
    const def = symbolMap.get(old.symbolKey);
    const target = new Map(getPins(now, def).map((p) => [p.pinId, p]));
    const body = entityBounds(now, symbolMap);
    for (const pin of getPins(old, def)) {
      const to = target.get(pin.pinId);
      if (to) moves.push({ from: pin, to, body });
    }
  }
  if (moves.length === 0) return after;
  const same = (a: Point, b: Point) => Math.abs(a.x - b.x) < 0.01 && Math.abs(a.y - b.y) < 0.01;
  return after.map((e) => {
    if (e.kind !== 'wire' || e.points.length < 2) return e;
    const start = moves.find((m) => near(m.from, e.points[0]));
    const end = moves.find((m) => near(m.from, e.points[e.points.length - 1]));
    let points = e.points;
    if (start && !same(start.from, start.to)) points = rerouteEnd(points, true, start.to, start.body);
    if (end && !same(end.from, end.to)) points = rerouteEnd(points, false, end.to, end.body);
    return points === e.points ? e : { ...e, points };
  });
}

/** Segment of a wire under a point: index of its first point, or -1. */
export function wireSegmentAt(points: Point[], p: Point): number {
  let best = -1;
  let bestDist = Infinity;
  for (let i = 1; i < points.length; i++) {
    const d = distToSegment(p, points[i - 1], points[i]);
    if (d < bestDist) {
      bestDist = d;
      best = i - 1;
    }
  }
  return best;
}

/** True when a wire end is connected: on a pin, or on another wire. */
function isAnchored(end: Point, wireId: string, entities: Entity[], pins: PinRef[]): boolean {
  if (pins.some((p) => near(p, end))) return true;
  return entities.some(
    (e) =>
      e.kind === 'wire' &&
      e.id !== wireId &&
      e.points.some((p, i) => i > 0 && distToSegment(end, e.points[i - 1], p) <= TOL)
  );
}

/**
 * Slides one segment of a connected wire sideways. Its connected ends stay where they are and
 * branches that end on the segment follow. Returns null when the wire has to move as a whole
 * (nothing connected to its ends, or slanted segment).
 */
export function slideWireSegment(
  entities: Entity[],
  wireId: string,
  segment: number,
  delta: Point,
  pins: PinRef[]
): Entity[] | null {
  const wire = entities.find((e) => e.id === wireId);
  if (wire?.kind !== 'wire') return null;
  const pts = wire.points;
  const a = pts[segment];
  const b = pts[segment + 1];
  if (!a || !b) return null;
  const horizontal = Math.abs(a.y - b.y) < 0.01;
  if (!horizontal && Math.abs(a.x - b.x) >= 0.01) return null;
  const startFixed = isAnchored(pts[0], wireId, entities, pins);
  const endFixed = isAnchored(pts[pts.length - 1], wireId, entities, pins);
  if (!startFixed && !endFixed) return null;

  const d = horizontal ? { x: 0, y: delta.y } : { x: delta.x, y: 0 };
  if (d.x === 0 && d.y === 0) return entities;
  const shift = (p: Point) => ({ x: p.x + d.x, y: p.y + d.y });
  const points = dropDuplicatePoints([
    ...pts.slice(0, segment),
    ...(segment === 0 && startFixed ? [a] : []),
    shift(a),
    shift(b),
    ...(segment + 1 === pts.length - 1 && endFixed ? [b] : []),
    ...pts.slice(segment + 2)
  ]);
  return entities.map((e) => {
    if (e.id === wireId) return { ...wire, points };
    if (e.kind !== 'wire' || e.points.length < 2) return e;
    let next = e.points;
    for (const atStart of [true, false]) {
      const end = atStart ? e.points[0] : e.points[e.points.length - 1];
      // An end shared with a corner that stays put (a fixed end of the wire) does not move.
      const onFixedEnd = (startFixed && near(end, pts[0])) || (endFixed && near(end, pts[pts.length - 1]));
      if (!onFixedEnd && distToSegment(end, a, b) <= TOL) next = dragWireEnd(next, atStart, d.x, d.y);
    }
    return next === e.points ? e : { ...e, points: next };
  });
}

export type Placement = { x: number; y: number; rotation: number; mirror: boolean; onWire: boolean };

/** Pins of one pole: same local column, one above the other. A symbol inserts itself between them. */
function poles(def: SymbolDef): [string, string][] {
  const columns = new Map<number, { id: string; y: number }[]>();
  for (const pin of def.connectionPoints ?? []) {
    const list = columns.get(pin.position[0]);
    const item = { id: pin.id, y: pin.position[1] };
    if (list) list.push(item);
    else columns.set(pin.position[0], [item]);
  }
  const out: [string, string][] = [];
  for (const list of columns.values()) {
    list.sort((p, q) => p.y - q.y);
    // Three pins in a column (transformer taps, modules) are not a pole.
    if (list.length === 2 && list[0].y < 0 && list[1].y > 0) out.push([list[0].id, list[1].id]);
  }
  return out;
}

/**
 * Where a symbol lands for a given cursor. A pin close by wins; then a two-pin symbol dropped on
 * a wire turns to follow it, its pins on the wire; otherwise the grid decides.
 */
export function placeSymbol(
  def: SymbolDef,
  world: Point,
  rotation: number,
  mirror: boolean,
  entities: Entity[],
  pins: PinRef[],
  snap: boolean,
  radius: number
): Placement {
  const first = def.connectionPoints?.[0];
  const near = first ? nearestPin(pins, world, radius) : null;
  if (first && near) {
    const t = transformLocal({ x: first.position[0], y: first.position[1] }, rotation, mirror);
    return { x: near.x - t.x, y: near.y - t.y, rotation, mirror, onWire: false };
  }
  const p = snap ? snapToGrid(world) : world;
  const pole = poles(def);
  if (pole.length === 1 && def.connectionPoints?.length === 2) {
    const [x, top] = def.connectionPoints.find((c) => c.id === pole[0][0])!.position;
    const bottom = def.connectionPoints.find((c) => c.id === pole[0][1])!.position[1];
    const reach = Math.max(radius, 2.5);
    let best: { a: Point; b: Point; dist: number } | null = null;
    for (const e of entities) {
      if (e.kind !== 'wire') continue;
      for (let i = 1; i < e.points.length; i++) {
        const d = distToSegment(world, e.points[i - 1], e.points[i]);
        if (d <= reach && (!best || d < best.dist)) best = { a: e.points[i - 1], b: e.points[i], dist: d };
      }
    }
    if (best) {
      const { a, b } = best;
      const horizontal = Math.abs(a.y - b.y) < 0.01;
      const vertical = Math.abs(a.x - b.x) < 0.01;
      const upright = rotation % 180 === 0;
      if (horizontal || vertical) {
        const turned = upright === vertical ? rotation : (rotation + 270) % 360;
        const t1 = transformLocal({ x, y: top }, turned, mirror);
        const t2 = transformLocal({ x, y: bottom }, turned, mirror);
        const axis = horizontal ? 'x' : 'y';
        const cross = horizontal ? 'y' : 'x';
        const min = Math.min(a[axis], b[axis]) - Math.min(t1[axis], t2[axis]);
        const max = Math.max(a[axis], b[axis]) - Math.max(t1[axis], t2[axis]);
        if (min <= max) {
          const at = { x: 0, y: 0 };
          at[axis] = Math.min(max, Math.max(min, p[axis]));
          at[cross] = a[cross] - t1[cross];
          return { ...at, rotation: turned, mirror, onWire: true };
        }
      }
    }
  }
  return { x: p.x, y: p.y, rotation, mirror, onWire: false };
}

/**
 * Opens the wires a symbol was dropped on: where both pins of a pole sit on one segment, the
 * part between them goes away. The first half keeps the wire's identity and number.
 */
export function cutWires(entities: Entity[], symbol: SymbolEntity, def: SymbolDef): Entity[] {
  const pins = new Map(getPins(symbol, def).map((p) => [p.pinId, p]));
  let out = entities;
  for (const [topId, bottomId] of poles(def)) {
    const top = pins.get(topId);
    const bottom = pins.get(bottomId);
    if (!top || !bottom) continue;
    for (const wire of out) {
      if (wire.kind !== 'wire') continue;
      const i = wire.points.findIndex(
        (p, n) =>
          n > 0 && distToSegment(top, wire.points[n - 1], p) < 0.1 && distToSegment(bottom, wire.points[n - 1], p) < 0.1
      );
      if (i < 1) continue;
      // A branch taken between the two pins would be left hanging: the wire stays whole.
      const branch = out.some(
        (e) =>
          e.kind === 'wire' &&
          e.id !== wire.id &&
          [e.points[0], e.points[e.points.length - 1]].some(
            (p) => p && distToSegment(p, top, bottom) <= TOL && !near(p, top) && !near(p, bottom)
          )
      );
      if (branch) continue;
      const start = wire.points[i - 1];
      const toTop = Math.hypot(top.x - start.x, top.y - start.y);
      const toBottom = Math.hypot(bottom.x - start.x, bottom.y - start.y);
      const [entry, exit] = toTop <= toBottom ? [top, bottom] : [bottom, top];
      const at = (p: Point) => ({ x: p.x, y: p.y });
      const halves = [
        [...wire.points.slice(0, i), at(entry)],
        [at(exit), ...wire.points.slice(i)]
      ].filter((pts) => pts.some((p) => Math.hypot(p.x - pts[0].x, p.y - pts[0].y) > 0.01));
      const pieces = halves.map((points, n): WireEntity => {
        const clean = dropDuplicatePoints(points);
        return n === 0 ? { ...wire, points: clean } : { ...wire, id: uid(), points: clean, number: undefined };
      });
      out = out.flatMap((e) => (e.id === wire.id ? pieces : [e]));
      break;
    }
  }
  return out;
}

/** Conductor sets drawn in one go, 10 mm apart like the poles of the symbols. */
export const WIRE_SETS = [
  { id: 'single', label: '1 fil', classes: ['control'] },
  { id: '3p', label: 'L1 L2 L3', classes: ['power', 'power', 'power'] },
  { id: '3pn', label: 'L1 L2 L3 N', classes: ['power', 'power', 'power', 'neutral'] },
  { id: '3pnpe', label: 'L1 L2 L3 N PE', classes: ['power', 'power', 'power', 'neutral', 'pe'] },
  { id: '1pn', label: 'L N', classes: ['power', 'neutral'] },
  { id: '1pnpe', label: 'L N PE', classes: ['power', 'neutral', 'pe'] },
  { id: 'dc', label: '+ / −', classes: ['power', 'neutral'] }
] as const;

/**
 * Path running `distance` mm beside an orthogonal one, always on the same side: to the right of
 * a wire that starts vertically, below one that starts horizontally.
 */
export function parallelPath(points: Point[], distance: number): Point[] {
  const path = dropDuplicatePoints(points);
  if (distance === 0 || path.length < 2) return path;
  const dirs = path.slice(1).map((p, i) => {
    const len = Math.hypot(p.x - path[i].x, p.y - path[i].y) || 1;
    return { x: (p.x - path[i].x) / len, y: (p.y - path[i].y) / len };
  });
  const vertical = Math.abs(dirs[0].x) < 0.01;
  const side = vertical ? Math.sign(dirs[0].y) : -Math.sign(dirs[0].x);
  const normals = dirs.map((d) => ({ x: d.y * side * distance, y: -d.x * side * distance }));
  return path.map((p, i) => {
    const before = normals[Math.max(0, i - 1)];
    const after = normals[Math.min(normals.length - 1, i)];
    // At a corner both offsets apply, one per axis; on a straight run they are the same one.
    const straight = Math.abs(before.x - after.x) < 0.01 && Math.abs(before.y - after.y) < 0.01;
    return straight
      ? { x: p.x + before.x, y: p.y + before.y }
      : { x: p.x + before.x + after.x, y: p.y + before.y + after.y };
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
 * above `baseZ`. Symbol tags come from `tagFor`, called with the entities placed so far;
 * symbols that shared a tag (a coil and its contacts) share the new one.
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
  const renamed = new Map<string, string>();
  let z = baseZ;
  for (const e of [...clipboard].sort((a, b) => a.z - b.z)) {
    let copy: Entity;
    if (e.kind === 'symbol') {
      copy = { ...e, id: uid(), x: e.x + offset.x, y: e.y + offset.y, z: z++ };
      const tag = renamed.get(e.tag) ?? tagFor(copy, placed);
      if (e.tag && !e.tag.endsWith('?')) renamed.set(e.tag, tag);
      copy = { ...copy, tag };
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
