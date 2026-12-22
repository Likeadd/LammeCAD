import type { PinRef, Point, ProjectState, SymbolDef, SymbolEntity, WireEntity } from './types';
import { allFolios, folioAddress } from './folios';
import { distToSegment } from './geometry';
import { allPins } from './symbols';

/**
 * Links between folios. A « renvoi » (role offPageOut or offPageIn) carries on, on another folio,
 * the wire that arrives on it: a departure and an arrival with the same tag are the same conductor.
 */
const TOL = 0.8;

type End = { folio: number; entity: SymbolEntity; pin: PinRef | null; out: boolean };
type Node = { wire: WireEntity; folio: number; wires: Node[]; pins: PinRef[] };
type Device = { name: string; folio: number; x: number };

export type WireEnds = { wire: WireEntity; folio: number; from: string; to: string };
export type FolioLink = { label: string; out: string; from: string; in: string; to: string };

const touches = (points: Point[], p: Point) => {
  for (let i = 1; i < points.length; i++) if (distToSegment(p, points[i - 1], points[i]) <= TOL) return true;
  return false;
};

const linkRole = (def: SymbolDef | undefined) => def?.role === 'offPageOut' || def?.role === 'offPageIn';
/** « 24V » typed with a stray space is still « 24V »; a tag to complete (« ? ») links nothing. */
const labelOf = (e: SymbolEntity) => (e.tag.trim().endsWith('?') ? '' : e.tag.trim());

/** Links of the project by tag, in folio order. */
export function linkEnds(project: ProjectState, symbolMap: Map<string, SymbolDef>): Map<string, End[]> {
  const byLabel = new Map<string, End[]>();
  allFolios(project).forEach((folio, index) => {
    for (const e of folio.entities) {
      if (e.kind !== 'symbol' || !labelOf(e)) continue;
      const def = symbolMap.get(e.symbolKey);
      if (!linkRole(def)) continue;
      const end = { folio: index, entity: e, pin: allPins([e], symbolMap)[0] ?? null, out: def?.role === 'offPageOut' };
      const list = byLabel.get(labelOf(e));
      if (list) list.push(end);
      else byLabel.set(labelOf(e), [end]);
    }
  });
  return byLabel;
}

/** What each link prints on the folio: where the conductor goes on, or where it comes from. */
export function linkAddresses(project: ProjectState, symbolMap: Map<string, SymbolDef>): Map<string, string[]> {
  const out = new Map<string, string[]>();
  for (const ends of linkEnds(project, symbolMap).values()) {
    for (const end of ends) {
      const others = ends.filter((o) => o.out !== end.out).map((o) => `/${folioAddress(o.folio, o.entity.x)}`);
      // Three addresses a line: a rail that feeds ten folios must not run down the drawing.
      const lines = [];
      for (let i = 0; i < others.length; i += 3) lines.push(others.slice(i, i + 3).join(' '));
      if (lines.length > 0) out.set(end.entity.id, lines);
    }
  }
  return out;
}

/** Connections of the whole project, followed from wire to wire and from folio to folio. */
export class ProjectLinks {
  private readonly nodes: Node[] = [];
  private readonly byWire = new Map<string, Node>();
  private readonly symbols = new Map<string, SymbolEntity>();
  private readonly ends: Map<string, End[]>;

  constructor(
    project: ProjectState,
    private readonly symbolMap: Map<string, SymbolDef>
  ) {
    this.ends = linkEnds(project, symbolMap);
    allFolios(project).forEach((folio, index) => {
      const pins = allPins(folio.entities, symbolMap);
      const nodes: (Node & { box: number[] })[] = [];
      for (const e of folio.entities) {
        if (e.kind === 'symbol') this.symbols.set(e.id, e);
        if (e.kind !== 'wire' || e.points.length < 2) continue;
        const xs = e.points.map((p) => p.x);
        const ys = e.points.map((p) => p.y);
        const box = [Math.min(...xs) - TOL, Math.min(...ys) - TOL, Math.max(...xs) + TOL, Math.max(...ys) + TOL];
        const inBox = (p: Point) => p.x >= box[0] && p.x <= box[2] && p.y >= box[1] && p.y <= box[3];
        const node = { wire: e, folio: index, wires: [] as Node[], box, pins: pins.filter((p) => inBox(p) && touches(e.points, p)) };
        for (const other of nodes) {
          if (box[2] < other.box[0] || box[0] > other.box[2] || box[3] < other.box[1] || box[1] > other.box[3]) continue;
          if (e.points.some((p) => touches(other.wire.points, p)) || other.wire.points.some((p) => touches(e.points, p))) {
            node.wires.push(other);
            other.wires.push(node);
          }
        }
        nodes.push(node);
        this.byWire.set(e.id, node);
      }
      this.nodes.push(...nodes);
    });
  }

  private isLink(pin: PinRef): boolean {
    const e = this.symbols.get(pin.entityId);
    return !!e && linkRole(this.symbolMap.get(e.symbolKey));
  }

  /** Links on the other side of this one; none for an untagged or lonely link. */
  private opposite(pin: PinRef): End[] {
    const e = this.symbols.get(pin.entityId)!;
    const ends = this.ends.get(labelOf(e)) ?? [];
    const self = ends.find((x) => x.entity.id === e.id);
    return self ? ends.filter((x) => x.out !== self.out) : [];
  }

  private wiresAt(folio: number, p: Point): Node[] {
    return this.nodes.filter((n) => n.folio === folio && touches(n.wire.points, p));
  }

  /** Devices and wires met from `start`, going through links; `without` is the wire one comes from. */
  private follow(start: Node[], without?: Node): { devices: Device[]; wires: Node[] } {
    const seen = new Set<Node>(without ? [without] : []);
    const pinsSeen = new Set<string>();
    const devices: Device[] = [];
    const wires: Node[] = [];
    const queue = [...start];
    for (let node = queue.shift(); node; node = queue.shift()) {
      if (seen.has(node)) continue;
      seen.add(node);
      wires.push(node);
      queue.push(...node.wires);
      for (const pin of node.pins) {
        if (pinsSeen.has(pin.key)) continue;
        pinsSeen.add(pin.key);
        if (!this.isLink(pin)) devices.push(this.device(pin, node.folio));
        else for (const end of this.opposite(pin)) if (end.pin) queue.push(...this.wiresAt(end.folio, end.pin));
      }
    }
    return { devices, wires };
  }

  private device(pin: PinRef, folio: number): Device {
    const tag = this.symbols.get(pin.entityId)?.tag.trim() || '?';
    return { name: pin.label ? `${tag}:${pin.label}` : tag, folio, x: pin.x };
  }

  /** Names as printed in a wiring list; a device on another folio carries its address. */
  private names(devices: Device[], folio: number): string {
    const all = [...new Set(devices.map((d) => (d.folio === folio ? d.name : `${d.name} (${folioAddress(d.folio, d.x)})`)))];
    return all.length > 4 ? `${all.slice(0, 4).join(', ')} + ${all.length - 4}` : all.join(', ');
  }

  private end(node: Node, p: Point): string {
    const pin = node.pins.find((x) => Math.hypot(x.x - p.x, x.y - p.y) <= TOL);
    if (pin && !this.isLink(pin)) return this.names([this.device(pin, node.folio)], node.folio);
    if (pin) {
      const start = this.opposite(pin).flatMap((o) => (o.pin ? this.wiresAt(o.folio, o.pin) : []));
      // Nothing drawn on the other side yet: the link itself is named.
      return this.names(this.follow(start, node).devices, node.folio) || this.device(pin, node.folio).name.replace(/:.*$/, '');
    }
    return this.names(this.follow(this.wiresAt(node.folio, p), node).devices, node.folio);
  }

  /** « Tenant » and « aboutissant » of every wire, across folios and T-junctions. */
  wireEnds(): WireEnds[] {
    return this.nodes.map((n) => ({
      wire: n.wire,
      folio: n.folio,
      from: this.end(n, n.wire.points[0]),
      to: this.end(n, n.wire.points[n.wire.points.length - 1])
    }));
  }

  /** One line for each departure and arrival that share a tag; a lonely link keeps its other side empty. */
  links(): FolioLink[] {
    const side = (e: End | undefined) => {
      if (!e) return { at: '', devices: '' };
      const near = e.pin ? this.near(this.wiresAt(e.folio, e.pin)) : [];
      return { at: folioAddress(e.folio, e.entity.x), devices: this.names(near, e.folio) };
    };
    return [...this.ends].flatMap(([label, ends]) => {
      const outs = ends.filter((e) => e.out);
      const ins = ends.filter((e) => !e.out);
      const pairs = (outs.length ? outs : [undefined]).flatMap((o) => (ins.length ? ins : [undefined]).map((i) => [o, i] as const));
      return pairs.map(([o, i]) => {
        const from = side(o);
        const to = side(i);
        return { label, out: from.at, from: from.devices, in: to.at, to: to.devices };
      });
    });
  }

  /** Devices on this folio only: links are not crossed. */
  private near(start: Node[]): Device[] {
    const seen = new Set<Node>();
    const devices: Device[] = [];
    const queue = [...start];
    for (let node = queue.shift(); node; node = queue.shift()) {
      if (seen.has(node)) continue;
      seen.add(node);
      queue.push(...node.wires);
      for (const pin of node.pins) if (!this.isLink(pin)) devices.push(this.device(pin, node.folio));
    }
    return devices;
  }

  /** Number already carried by the conductor of each link tag, wherever it is written in the project. */
  linkNumbers(): Map<string, string> {
    const out = new Map<string, string>();
    for (const [label, ends] of this.ends) {
      const start = ends.flatMap((e) => (e.pin ? this.wiresAt(e.folio, e.pin) : []));
      const number = this.follow(start).wires.find((n) => n.wire.number?.trim())?.wire.number?.trim();
      if (number) out.set(label, number);
    }
    return out;
  }
}
