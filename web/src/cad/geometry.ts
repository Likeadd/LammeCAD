import type { Bounds, Camera, Entity, Point, SymbolDef } from './types';
import { FOLIO } from './types';
import { entityBounds, inverseTransform, symbolBounds } from './symbols';

export const clamp = (v: number, min: number, max: number) => Math.min(max, Math.max(min, v));

export const uid = () =>
  typeof crypto !== 'undefined' && 'randomUUID' in crypto
    ? crypto.randomUUID()
    : `id-${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 9)}`;

export const dist = (a: Point, b: Point) => Math.hypot(a.x - b.x, a.y - b.y);

export function distToSegment(p: Point, a: Point, b: Point): number {
  const dx = b.x - a.x;
  const dy = b.y - a.y;
  const len2 = dx * dx + dy * dy;
  if (len2 === 0) return dist(p, a);
  let t = ((p.x - a.x) * dx + (p.y - a.y) * dy) / len2;
  t = clamp(t, 0, 1);
  return Math.hypot(p.x - (a.x + t * dx), p.y - (a.y + t * dy));
}

export function pointOnSegment(p: Point, a: Point, b: Point, tolerance: number): boolean {
  return distToSegment(p, a, b) <= tolerance;
}

export function snapToGrid(p: Point, step = FOLIO.grid): Point {
  return { x: Math.round(p.x / step) * step, y: Math.round(p.y / step) * step };
}

export function screenToWorld(sx: number, sy: number, cam: Camera): Point {
  return { x: cam.x + sx / cam.zoom, y: cam.y + sy / cam.zoom };
}

export function worldToScreen(p: Point, cam: Camera): Point {
  return { x: (p.x - cam.x) * cam.zoom, y: (p.y - cam.y) * cam.zoom };
}

export function zoomAt(cam: Camera, sx: number, sy: number, factor: number): Camera {
  const before = screenToWorld(sx, sy, cam);
  const zoom = clamp(cam.zoom * factor, 0.25, 24);
  return { x: before.x - sx / zoom, y: before.y - sy / zoom, zoom };
}

export function fitCamera(width: number, height: number, margin = 46): Camera {
  const zoom = Math.min(
    Math.max(width - margin * 2, 80) / FOLIO.width,
    Math.max(height - margin * 2, 80) / FOLIO.height
  );
  return {
    zoom,
    x: FOLIO.width / 2 - width / (2 * zoom),
    y: FOLIO.height / 2 - height / (2 * zoom)
  };
}

export function orthogonalPath(a: Point, b: Point, verticalFirst = false): Point[] {
  if (Math.abs(a.x - b.x) < 0.01 || Math.abs(a.y - b.y) < 0.01) return [a, b];
  const corner = verticalFirst ? { x: a.x, y: b.y } : { x: b.x, y: a.y };
  return [a, corner, b];
}

export function boundsIntersect(a: Bounds, b: Bounds): boolean {
  return a.minX <= b.maxX && a.maxX >= b.minX && a.minY <= b.maxY && a.maxY >= b.minY;
}

export function sortByZDesc(entities: Entity[]): Entity[] {
  return [...entities].sort((a, b) => b.z - a.z);
}

/**
 * Topmost entity under a world point. `sorted` must be sorted by descending z.
 * `tolerancePx` is the pick radius in screen pixels (larger for a finger than a mouse).
 */
export function hitTest(
  sorted: Entity[],
  symbolMap: Map<string, SymbolDef>,
  p: Point,
  zoom: number,
  tolerancePx = 5
): Entity | null {
  const tol = tolerancePx / zoom;
  for (const e of sorted) {
    if (e.kind === 'symbol') {
      const def = symbolMap.get(e.symbolKey);
      if (!def) continue;
      const local = inverseTransform(e, p);
      const b = symbolBounds(def);
      if (
        local.x >= b.minX - tol &&
        local.x <= b.maxX + tol &&
        local.y >= b.minY - tol &&
        local.y <= b.maxY + tol
      ) {
        return e;
      }
    } else if (e.kind === 'wire') {
      for (let i = 1; i < e.points.length; i++) {
        if (distToSegment(p, e.points[i - 1], e.points[i]) <= tol) return e;
      }
    } else {
      const b = entityBounds(e, symbolMap);
      if (p.x >= b.minX - tol && p.x <= b.maxX + tol && p.y >= b.minY - tol && p.y <= b.maxY + tol) {
        return e;
      }
    }
  }
  return null;
}

export function moveEntity(e: Entity, dx: number, dy: number, snap: boolean): Entity {
  const movePoint = (p: Point): Point => {
    const moved = { x: p.x + dx, y: p.y + dy };
    return snap ? snapToGrid(moved) : moved;
  };
  if (e.kind === 'symbol') {
    const p = movePoint({ x: e.x, y: e.y });
    return { ...e, x: p.x, y: p.y };
  }
  if (e.kind === 'text') {
    const p = movePoint({ x: e.x, y: e.y });
    return { ...e, x: p.x, y: p.y };
  }
  return { ...e, points: e.points.map(movePoint) };
}

export function nextZ(entities: Entity[]): number {
  let max = 0;
  for (const e of entities) if (e.z > max) max = e.z;
  return max + 1;
}

export function transformLocal(p: Point, rotation: number, mirror: boolean): Point {
  const rad = (rotation * Math.PI) / 180;
  const cs = Math.round(Math.cos(rad));
  const sn = Math.round(Math.sin(rad));
  const mx = mirror ? -1 : 1;
  return { x: cs * mx * p.x - sn * p.y, y: sn * mx * p.x + cs * p.y };
}
