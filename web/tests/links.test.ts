import { describe, expect, it } from 'vitest';
import { linkAddresses, ProjectLinks } from '../src/cad/links';
import { LISTS } from '../src/cad/lists';
import { autoNumber } from '../src/cad/potentials';
import type { ProjectState, SymbolEntity } from '../src/cad/types';
import { sym, symbolMap, wire } from './helpers';

const OUT = 'iec.flag.offpage_out';
const IN = 'iec.term.flag_in';

/** World position of a pin of a symbol placed without rotation. */
const pin = (s: SymbolEntity, index: number): [number, number] => {
  const [x, y] = symbolMap.get(s.symbolKey)!.connectionPoints![index].position;
  return [s.x + x, s.y + y];
};
const key = (pattern: RegExp, role: string) => [...symbolMap.values()].find((d) => d.role === role && pattern.test(d.key))!.key;

function project() {
  const contact = sym(key(/^iec\./, 'contactNo'), 100, 100, 'S1');
  const out = sym(OUT, 100, 150, 'CMD');
  const from = wire([pin(contact, 1), pin(out, 0)], { number: '7' });
  const into = sym(IN, 200, 60, 'CMD');
  const coil = sym(key(/^iec\./, 'coil'), 200, 120, 'K1');
  const to = wire([pin(into, 0), pin(coil, 0)]);
  // A second coil on a T-junction of the same wire.
  const other = sym(key(/^iec\./, 'coil'), 240, 120, 'K2');
  const branch = wire([[200, 80], [240, 80], pin(other, 0)]);
  const state: ProjectState = {
    name: 'P',
    entities: [contact, out, from],
    extraFolios: [{ name: 'Folio 2', entities: [into, coil, to, other, branch] }]
  };
  return { state, out, into, from, to, branch };
}

describe('links between folios', () => {
  it('prints on each link where the conductor goes', () => {
    const { state, out, into } = project();
    const refs = linkAddresses(state, symbolMap);
    expect(refs.get(out.id)).toEqual(['/2.10']);
    expect(refs.get(into.id)).toEqual(['/1.5']);
  });

  it('gives the devices at both ends of a wire, across folios and T-junctions', () => {
    const { state, from, to, branch } = project();
    const ends = new Map(new ProjectLinks(state, symbolMap).wireEnds().map((r) => [r.wire.id, r]));
    expect(ends.get(from.id)!.from).toMatch(/^S1:/);
    expect(ends.get(from.id)!.to).toMatch(/^K1:\S+ \(2\.10\), K2:\S+ \(2\.12\)$/);
    expect(ends.get(to.id)!.from).toMatch(/^S1:\S+ \(1\.5\)$/);
    expect(ends.get(to.id)!.to).toMatch(/^K1:\S+$/);
    expect(ends.get(branch.id)!.from).toMatch(/S1:.*K1:|K1:.*S1:/);
  });

  it('lists the links and names what is missing', () => {
    const { state } = project();
    state.entities.push(sym(OUT, 50, 50, 'SEUL'), sym(OUT, 60, 50, 'A?'));
    const { rows } = LISTS.links.build(state, symbolMap);
    expect(rows.map((r) => [r[0], r[1], r[3], r[5]])).toEqual([
      ['CMD', '1.5', '2.10', 'Relié'],
      ['SEUL', '1.2', '', 'Arrivée manquante']
    ]);
  });

  it('keeps the number of the conductor on the next folio', () => {
    const { state, to, branch } = project();
    const numbers = new ProjectLinks(state, symbolMap).linkNumbers();
    const numbered = autoNumber(state.extraFolios![0].entities, symbolMap, ['7'], numbers);
    for (const id of [to.id, branch.id]) expect(numbered.find((e) => e.id === id)).toMatchObject({ number: '7' });
  });

  it('survives links that point at each other', () => {
    const a = sym(OUT, 50, 50, 'A');
    const b = sym(IN, 50, 90, 'A');
    const state: ProjectState = { name: 'P', entities: [a, b, wire([pin(a, 0), pin(b, 0)])] };
    expect(new ProjectLinks(state, symbolMap).wireEnds()[0]).toMatchObject({ from: 'A', to: 'A' });
  });
});
