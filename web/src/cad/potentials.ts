import type {
  Entity,
  Issue,
  Net,
  PinRef,
  PotentialResult,
  SymbolDef,
  SymbolEntity,
  WireEntity
} from './types';
import { distToSegment } from './geometry';
import { allPins, getPins } from './symbols';

/** Result used when the plan does not include the electrical engine. */
export const NO_POTENTIALS: PotentialResult = { nets: [], wireNet: {}, pinNet: {}, unconnected: [] };

const TOL = 0.8;
const TOL2 = TOL * TOL;

/**
 * Potentials are computed, never stored. Wires and pins are graph nodes; two nodes are merged
 * when a pin touches a wire, two wires cross at a point, two pins touch, or a symbol declares
 * an internal link. Numeric union-find keeps the computation allocation-light.
 *
 * A net keeps the number its wires already carry; the others get the next free one, skipping
 * `reserved` (numbers used on the other folios). A net on a link between folios takes the number
 * its tag has elsewhere (`linked`): it is the same conductor.
 */
export function computePotentials(
  entities: Entity[],
  symbolMap: Map<string, SymbolDef>,
  reserved: Iterable<string> = [],
  linked: Map<string, string> = new Map()
): PotentialResult {
  const wires: WireEntity[] = [];
  const symbols: SymbolEntity[] = [];
  for (const e of entities) {
    if (e.kind === 'wire' && e.points.length >= 2) wires.push(e);
    else if (e.kind === 'symbol') symbols.push(e);
  }
  const pins = allPins(entities, symbolMap);

  const wireCount = wires.length;
  const pinCount = pins.length;
  const total = wireCount + pinCount;
  const parent = new Int32Array(total);
  for (let i = 0; i < total; i++) parent[i] = i;

  const find = (x: number): number => {
    let root = x;
    while (parent[root] !== root) root = parent[root];
    while (parent[x] !== root) {
      const next = parent[x];
      parent[x] = root;
      x = next;
    }
    return root;
  };
  const union = (a: number, b: number) => {
    const ra = find(a);
    const rb = find(b);
    if (ra !== rb) parent[ra] = rb;
  };

  // Bounding boxes of wires prune most pin/wire and wire/wire pairs.
  const bounds = new Float64Array(wireCount * 4);
  for (let i = 0; i < wireCount; i++) {
    let minX = Infinity;
    let minY = Infinity;
    let maxX = -Infinity;
    let maxY = -Infinity;
    for (const p of wires[i].points) {
      if (p.x < minX) minX = p.x;
      if (p.y < minY) minY = p.y;
      if (p.x > maxX) maxX = p.x;
      if (p.y > maxY) maxY = p.y;
    }
    bounds[i * 4] = minX - TOL;
    bounds[i * 4 + 1] = minY - TOL;
    bounds[i * 4 + 2] = maxX + TOL;
    bounds[i * 4 + 3] = maxY + TOL;
  }

  // Pin on wire: wire endpoint, wire point, or interior of a segment.
  for (let pi = 0; pi < pinCount; pi++) {
    const pin = pins[pi];
    for (let wi = 0; wi < wireCount; wi++) {
      if (
        pin.x < bounds[wi * 4] ||
        pin.x > bounds[wi * 4 + 2] ||
        pin.y < bounds[wi * 4 + 1] ||
        pin.y > bounds[wi * 4 + 3]
      ) {
        continue;
      }
      const pts = wires[wi].points;
      let hit = false;
      for (let i = 0; i < pts.length; i++) {
        const dx = pin.x - pts[i].x;
        const dy = pin.y - pts[i].y;
        if (dx * dx + dy * dy <= TOL2) {
          hit = true;
          break;
        }
      }
      if (!hit) {
        for (let i = 1; i < pts.length; i++) {
          if (distToSegment(pin, pts[i - 1], pts[i]) <= TOL) {
            hit = true;
            break;
          }
        }
      }
      if (hit) union(wi, wireCount + pi);
    }
  }

  // Wire to wire: any point of one wire on a segment of the other is a junction.
  for (let a = 0; a < wireCount; a++) {
    const wa = wires[a].points;
    const aMinX = bounds[a * 4];
    const aMinY = bounds[a * 4 + 1];
    const aMaxX = bounds[a * 4 + 2];
    const aMaxY = bounds[a * 4 + 3];
    for (let b = a + 1; b < wireCount; b++) {
      if (
        aMaxX < bounds[b * 4] ||
        aMinX > bounds[b * 4 + 2] ||
        aMaxY < bounds[b * 4 + 1] ||
        aMinY > bounds[b * 4 + 3]
      ) {
        continue;
      }
      const wb = wires[b].points;
      let joined = false;
      for (let i = 0; i < wa.length && !joined; i++) {
        const p = wa[i];
        for (let j = 1; j < wb.length; j++) {
          if (distToSegment(p, wb[j - 1], wb[j]) <= TOL) {
            joined = true;
            break;
          }
        }
      }
      for (let i = 0; i < wb.length && !joined; i++) {
        const p = wb[i];
        for (let j = 1; j < wa.length; j++) {
          if (distToSegment(p, wa[j - 1], wa[j]) <= TOL) {
            joined = true;
            break;
          }
        }
      }
      if (joined) union(a, b);
    }
  }

  // Direct pin-to-pin contact.
  for (let i = 0; i < pinCount; i++) {
    for (let j = i + 1; j < pinCount; j++) {
      const dx = pins[i].x - pins[j].x;
      const dy = pins[i].y - pins[j].y;
      if (dx * dx + dy * dy <= TOL2) union(wireCount + i, wireCount + j);
    }
  }

  // Internal links (feed-through terminals, bridges, etc.).
  const pinIndexByKey = new Map<string, number>();
  for (let i = 0; i < pinCount; i++) pinIndexByKey.set(pins[i].key, i);
  for (const sym of symbols) {
    const def = symbolMap.get(sym.symbolKey);
    if (!def?.internalLinks?.length) continue;
    const symPins = getPins(sym, def);
    for (const link of def.internalLinks) {
      let first = -1;
      for (const p of symPins) {
        if (!link.pins.includes(p.pinId)) continue;
        const idx = pinIndexByKey.get(p.key);
        if (idx === undefined) continue;
        if (first < 0) first = idx;
        else union(wireCount + first, wireCount + idx);
      }
    }
  }

  // Links with the same tag are one potential, on this folio too.
  const linkTag = new Map<string, string>();
  const firstOfTag = new Map<string, number>();
  for (const sym of symbols) {
    const role = symbolMap.get(sym.symbolKey)?.role;
    const tag = sym.tag.trim();
    if ((role !== 'offPageOut' && role !== 'offPageIn') || !tag || tag.endsWith('?')) continue;
    linkTag.set(sym.id, tag);
    for (const p of getPins(sym, symbolMap.get(sym.symbolKey))) {
      const idx = pinIndexByKey.get(p.key);
      if (idx === undefined) continue;
      const first = firstOfTag.get(tag);
      if (first === undefined) firstOfTag.set(tag, idx);
      else union(wireCount + first, wireCount + idx);
    }
  }

  // Group merged nodes into nets.
  type Group = { wires: string[]; pins: PinRef[]; minX: number; minY: number };
  const groups = new Map<number, Group>();
  const groupOf = (root: number): Group => {
    let g = groups.get(root);
    if (!g) {
      g = { wires: [], pins: [], minX: Infinity, minY: Infinity };
      groups.set(root, g);
    }
    return g;
  };
  for (let wi = 0; wi < wireCount; wi++) {
    const g = groupOf(find(wi));
    const w = wires[wi];
    g.wires.push(w.id);
    for (const p of w.points) {
      if (p.x < g.minX) g.minX = p.x;
      if (p.y < g.minY) g.minY = p.y;
    }
  }
  for (let pi = 0; pi < pinCount; pi++) {
    const g = groupOf(find(wireCount + pi));
    const pin = pins[pi];
    g.pins.push(pin);
    if (pin.x < g.minX) g.minX = pin.x;
    if (pin.y < g.minY) g.minY = pin.y;
  }

  const sorted = [...groups.values()].sort((a, b) => a.minY - b.minY || a.minX - b.minX);
  const nets: Net[] = [];
  const wireNet: Record<string, number> = {};
  const pinNet: Record<string, number> = {};
  const unconnected: PinRef[] = [];

  // Existing numbers, first wire drawn first.
  const wireNumber = new Map(wires.map((w) => [w.id, w.number?.trim() ?? '']));
  const used = new Set([...reserved, ...wireNumber.values()]);
  let counter = 0;
  const nextFree = () => {
    do counter++;
    while (used.has(String(counter)));
    return String(counter);
  };
  const linkedNumber = (g: Group) => {
    for (const pin of g.pins) {
      const number = linked.get(linkTag.get(pin.entityId) ?? '');
      if (number) return number;
    }
    return '';
  };
  const numbers = sorted.map((g) => g.wires.map((id) => wireNumber.get(id)).find(Boolean) || linkedNumber(g));
  // Wired nets first, so that loose pins do not leave gaps in the wire numbers.
  sorted.forEach((g, i) => {
    if (!numbers[i] && g.wires.length > 0) numbers[i] = nextFree();
  });
  sorted.forEach((_, i) => {
    if (!numbers[i]) numbers[i] = nextFree();
  });

  sorted.forEach((g, index) => {
    const number = numbers[index];
    const net: Net = {
      index,
      wires: g.wires,
      pins: g.pins,
      number,
      label: /^\d/.test(number) ? `N${number}` : number
    };
    nets.push(net);
    for (const w of net.wires) wireNet[w] = index;
    for (const p of net.pins) pinNet[p.key] = index;
    if (net.wires.length === 0 && net.pins.length <= 1) unconnected.push(...net.pins);
  });

  return { nets, wireNet, pinNet, unconnected };
}

/** Numbers the wires that have no number yet; numbers already there, typed or computed, never change. */
export function autoNumber(
  entities: Entity[],
  symbolMap: Map<string, SymbolDef>,
  reserved: Iterable<string> = [],
  linked: Map<string, string> = new Map()
): Entity[] {
  const result = computePotentials(entities, symbolMap, reserved, linked);
  return entities.map((e) => {
    if (e.kind !== 'wire' || e.number?.trim()) return e;
    const netIndex = result.wireNet[e.id];
    return netIndex === undefined ? e : { ...e, number: result.nets[netIndex].number };
  });
}

const MULTI_PART_ROLES = new Set(['coil', 'contactNo', 'contactNc', 'contactCo', 'powerContact']);

export function verify(
  entities: Entity[],
  symbolMap: Map<string, SymbolDef>,
  potentials: PotentialResult
): Issue[] {
  const issues: Issue[] = [];

  for (const pin of potentials.unconnected) {
    issues.push({
      id: `pin:${pin.key}`,
      kind: 'pin',
      message: `Broche ${pin.label || pin.pinId} non connectée`,
      entityId: pin.entityId,
      pinKey: pin.key
    });
  }

  const byTag = new Map<string, SymbolEntity[]>();
  for (const e of entities) {
    if (e.kind !== 'symbol' || !e.tag.trim()) continue;
    const list = byTag.get(e.tag);
    if (list) list.push(e);
    else byTag.set(e.tag, [e]);
  }
  for (const [tag, list] of byTag) {
    if (list.length < 2) continue;
    const multiPart = list.every((e) => MULTI_PART_ROLES.has(symbolMap.get(e.symbolKey)?.role ?? 'generic'));
    if (!multiPart) {
      issues.push({
        id: `tag:${tag}`,
        kind: 'tag',
        message: `Repère en double : ${tag}`,
        entityId: list[1].id
      });
    }
  }

  // Numbers are kept as they are, so joining, splitting or copying wires can leave them inconsistent.
  const netOfNumber = new Map<string, number>();
  const reported = new Set<string>();
  for (const e of entities) {
    const number = e.kind === 'wire' ? e.number?.trim() : '';
    const index = potentials.wireNet[e.id];
    if (!number || index === undefined) continue;
    const net = potentials.nets[index];
    const report = (key: string, message: string) => {
      if (reported.has(key)) return;
      reported.add(key);
      issues.push({ id: `number:${key}`, kind: 'wire', message, entityId: e.id });
    };
    if (net && net.number !== number) {
      report(`net:${index}`, `Deux numéros sur le même potentiel : ${net.number} et ${number}`);
    }
    const other = netOfNumber.get(number);
    if (other === undefined) netOfNumber.set(number, index);
    else if (other !== index) report(`dup:${number}`, `Numéro ${number} porté par deux potentiels`);
  }

  for (const e of entities) {
    if (e.kind === 'wire' && e.points.length < 2) {
      issues.push({ id: `wire:${e.id}`, kind: 'wire', message: 'Fil sans segment', entityId: e.id });
    } else if (e.kind === 'text' && !e.text.trim()) {
      issues.push({ id: `text:${e.id}`, kind: 'text', message: 'Texte vide', entityId: e.id });
    }
  }

  return issues;
}
