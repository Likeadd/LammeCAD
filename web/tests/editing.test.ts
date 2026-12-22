import { describe, expect, it } from 'vitest';
import type { Entity, WireEntity } from '../src/cad/types';
import { cutWires, followPins, parallelPath, pasteEntities, placeSymbol, slideWireSegment } from '../src/cad/editing';
import { allPins, getPins } from '../src/cad/symbols';
import { path, sym, symbolMap, wire } from './helpers';

const COIL = 'iec.relay.coil_aux'; // A1 (0,-10), A2 (0,10)
const NO = 'iec.relay.contact_no'; // 13 (0,-10), 14 (0,10)
const POWER = 'iec.relay.contact_power_3p'; // poles at x -10, 0, 10

const orthogonal = (points: number[][]) =>
  points.every((p, i) => i === 0 || p[0] === points[i - 1][0] || p[1] === points[i - 1][1]);

describe('rotation et miroir', () => {
  for (const rotation of [90, 180, 270]) {
    it(`garde les fils sur les broches à ${rotation}°`, () => {
      const coil = sym(COIL, 100, 100, 'K1');
      const up = wire([[100, 60], [100, 90]]);
      const down = wire([[100, 110], [100, 140]]);
      const before: Entity[] = [coil, up, down];
      const after = followPins(before, [{ ...coil, rotation }, up, down], new Set([coil.id]), symbolMap);
      const pins = getPins({ ...coil, rotation }, symbolMap.get(COIL));
      const a = path(after, up.id)!;
      const b = path(after, down.id)!;
      expect(a.at(-1)).toEqual([pins[0].x, pins[0].y]);
      expect(b[0]).toEqual([pins[1].x, pins[1].y]);
      expect(a[0]).toEqual([100, 60]);
      expect(b.at(-1)).toEqual([100, 140]);
      expect(orthogonal(a) && orthogonal(b)).toBe(true);
      // Never through the symbol: no segment passes by its centre.
      for (const p of [a, b]) {
        for (let i = 1; i < p.length; i++) {
          const hit =
            Math.min(p[i][0], p[i - 1][0]) <= 100 && Math.max(p[i][0], p[i - 1][0]) >= 100 &&
            Math.min(p[i][1], p[i - 1][1]) <= 100 && Math.max(p[i][1], p[i - 1][1]) >= 100;
          expect(hit).toBe(false);
        }
      }
    });
  }

  it('reste à angle droit quand le fil a un point au milieu d’une ligne droite', () => {
    const coil = sym(COIL, 100, 100, 'K1');
    const up = wire([[100, 20], [100, 70], [100, 90]]);
    const after = followPins([coil, up], [{ ...coil, rotation: 90 }, up], new Set([coil.id]), symbolMap);
    expect(orthogonal(path(after, up.id)!)).toBe(true);
  });

  it('laisse en place les fils quand le miroir ne déplace aucune broche', () => {
    const coil = sym(COIL, 100, 100, 'K1');
    const up = wire([[100, 60], [100, 90]]);
    const after = followPins([coil, up], [{ ...coil, mirror: true }, up], new Set([coil.id]), symbolMap);
    expect(after[1]).toBe(up);
  });
});

describe('pose sur un fil', () => {
  const place = (key: string, x: number, y: number, entities: Entity[]) => {
    const def = symbolMap.get(key)!;
    const at = placeSymbol(def, { x, y }, 0, false, entities, allPins(entities, symbolMap), true, 2);
    const s = sym(key, at.x, at.y, '', { rotation: at.rotation });
    return { at, s, out: cutWires(entities, s, def) };
  };

  it('coupe un fil vertical et garde le numéro sur la première moitié', () => {
    const w = wire([[50, 20], [50, 120]], { number: '7', cable: 'W1' });
    const { at, out } = place(NO, 51, 71, [w]);
    expect(at).toMatchObject({ x: 50, y: 70, rotation: 0, onWire: true });
    const [a, b] = out as WireEntity[];
    expect(a).toMatchObject({ id: w.id, number: '7', points: [{ x: 50, y: 20 }, { x: 50, y: 60 }] });
    expect(b).toMatchObject({ cable: 'W1', points: [{ x: 50, y: 80 }, { x: 50, y: 120 }] });
    expect(b.number).toBeUndefined();
  });

  it('tourne le symbole pour suivre un fil horizontal', () => {
    const w = wire([[20, 50], [120, 50]]);
    const { at, out } = place(NO, 70, 51, [w]);
    expect(at).toMatchObject({ x: 70, y: 50, rotation: 270 });
    expect(path(out, w.id)).toEqual([[20, 50], [60, 50]]);
    expect(out).toHaveLength(2);
  });

  it('coupe trois phases à la fois', () => {
    const phases = [40, 50, 60].map((x) => wire([[x, 20], [x, 120]]));
    const { out } = place(POWER, 50, 70, phases);
    expect(out).toHaveLength(6);
  });

  it('ne coupe rien quand une dérivation part entre les deux broches, ni sur un fil trop court', () => {
    const w = wire([[50, 20], [50, 120]]);
    const branch = wire([[50, 70], [90, 70]]);
    const entities = [w, branch];
    const s = sym(NO, 50, 70);
    expect(cutWires(entities, s, symbolMap.get(NO)!)).toBe(entities);
    expect(place(NO, 50, 30, [wire([[50, 20], [50, 35]])]).at.onWire).toBe(false);
  });
});

describe('segments de fil', () => {
  const setup = () => {
    const a = sym(NO, 50, 50);
    const b = sym(COIL, 100, 120);
    const w = wire([[50, 60], [50, 85], [100, 85], [100, 110]]);
    const branch = wire([[75, 85], [75, 140]]);
    const entities: Entity[] = [a, b, w, branch];
    return { w, branch, entities, pins: allPins(entities, symbolMap) };
  };

  it('déplace le segment du milieu, extrémités fixes, dérivation comprise', () => {
    const { w, branch, entities, pins } = setup();
    const out = slideWireSegment(entities, w.id, 1, { x: 30, y: 10 }, pins)!;
    expect(path(out, w.id)).toEqual([[50, 60], [50, 95], [100, 95], [100, 110]]);
    expect(path(out, branch.id)).toEqual([[75, 95], [75, 140]]);
  });

  it('ajoute un coude quand le segment touche une broche', () => {
    const { w, entities, pins } = setup();
    const out = slideWireSegment(entities, w.id, 0, { x: -10, y: 5 }, pins)!;
    expect(path(out, w.id)).toEqual([[50, 60], [40, 60], [40, 85], [100, 85], [100, 110]]);
  });

  it('laisse un fil libre se déplacer en entier', () => {
    const w = wire([[10, 10], [50, 10]]);
    expect(slideWireSegment([w], w.id, 0, { x: 0, y: 5 }, [])).toBeNull();
  });
});

describe('fils multiples et collage', () => {
  it('garde l’écart de 10 mm, coudes compris', () => {
    const p = (pts: [number, number][]) => pts.map(([x, y]) => ({ x, y }));
    expect(parallelPath(p([[0, 0], [0, 50], [80, 50], [80, 90]]), 10)).toEqual(p([[10, 0], [10, 40], [90, 40], [90, 90]]));
    expect(parallelPath(p([[0, 90], [0, 50]]), 10)).toEqual(p([[10, 90], [10, 50]]));
    expect(parallelPath(p([[90, 0], [10, 0]]), 20)).toEqual(p([[90, 20], [10, 20]]));
  });

  it('garde un repère commun à une bobine et à ses contacts copiés', () => {
    let n = 1;
    const copies = pasteEntities([sym(COIL, 0, 0, 'K1'), sym(NO, 20, 0, 'K1')], [], { x: 5, y: 5 }, 1, () => `K${++n}`);
    expect(copies.map((c) => c.kind === 'symbol' && c.tag)).toEqual(['K2', 'K2']);
  });
});
