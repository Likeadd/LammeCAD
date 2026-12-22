import { describe, expect, it } from 'vitest';
import type { Entity, ProjectState } from '../src/cad/types';
import { insertBlock, type Block } from '../src/cad/blocks';
import { addFolio, crossReferences, folioView, mergeFolioView, moveFolio, renameFolio } from '../src/cad/folios';
import { LISTS, toCsv } from '../src/cad/lists';
import { computePotentials } from '../src/cad/potentials';
import { cleanInfo, sanitizeProject } from '../src/cad/storage';
import { entityBounds } from '../src/cad/symbols';
import { FOLIO } from '../src/cad/types';
import { blocks, sym, symbolMap, symbols, wire } from './helpers';

describe('bibliothèque', () => {
  it('contient les symboles de base du logiciel Windows', () => {
    expect(symbols).toHaveLength(646);
    for (const key of ['iec.coil.contactor', 'iec.contact.no', 'iec.motor.3ph', 'iec.terminal.single']) {
      expect(symbolMap.has(key), key).toBe(true);
    }
  });
});

describe('cartouche et champs de fil', () => {
  const info = { client: 'Client', affair: 'A-1', author: 'MD', date: '01/02/2027', revision: 'B' };

  it('survit aux changements de folio et à un enregistrement', () => {
    const p: ProjectState = { name: 'P', entities: [], info };
    const two = addFolio(p, 0).project;
    const edited = mergeFolioView(two, 1, { ...folioView(two, 1), entities: [wire([[0, 0], [10, 0]], { cable: 'W1', section: '1,5' })] });
    const next = renameFolio(moveFolio(edited, 1, 0), 0, 'Puissance');
    expect(next.info).toEqual(info);
    const read = sanitizeProject(JSON.parse(JSON.stringify(next)));
    expect(read.info).toEqual(info);
    expect(read.entities[0]).toMatchObject({ cable: 'W1', section: '1,5' });
  });

  it('écarte les champs inconnus, vides ou d’un autre type', () => {
    expect(cleanInfo({ client: '  ', date: 3, autre: 'x' })).toBeUndefined();
    expect(cleanInfo({ client: 'x'.repeat(100) })!.client).toHaveLength(60);
  });
});

describe('schémas types', () => {
  it.each((blocks as Block[]).map((b) => [b.name, b] as const))('« %s » est complet et tient sur un folio', (_, block) => {
    const added = insertBlock(block, [], [], symbolMap)!;
    expect(added).not.toBeNull();
    for (const e of added) {
      if (e.kind === 'symbol') expect(symbolMap.has(e.symbolKey), e.symbolKey).toBe(true);
      if (e.kind === 'text') expect(e.text).not.toContain('{{');
      const b = entityBounds(e, symbolMap);
      expect(b.minX).toBeGreaterThanOrEqual(FOLIO.inner);
      expect(b.maxX).toBeLessThanOrEqual(FOLIO.width - FOLIO.inner);
      expect(b.maxY).toBeLessThanOrEqual(FOLIO.height - FOLIO.inner);
    }
    expect(computePotentials(added, symbolMap).unconnected).toEqual([]);
    // Contacts find their coil.
    const contacts = added.filter((e) => e.kind === 'symbol' && /^K/.test(e.tag) && /contact/i.test(symbolMap.get(e.symbolKey)!.role ?? ''));
    const refs = crossReferences({ name: '', entities: added }, symbolMap);
    for (const c of contacts) expect(refs.has(c.id), `${c.kind === 'symbol' && c.tag}`).toBe(true);
  });

  it('donne des repères libres et ne recouvre pas le schéma déjà posé', () => {
    const block = (blocks as Block[]).find((b) => b.name === 'Commande marche/arrêt auto-maintien')!;
    const first = insertBlock(block, [], [], symbolMap)!;
    const tags = (list: Entity[]) => new Set(list.flatMap((e) => (e.kind === 'symbol' && !e.symbolKey.includes('flag') ? [e.tag] : [])));
    const second = insertBlock(block, first, tags(first), symbolMap)!;
    expect([...tags(second)].filter((t) => tags(first).has(t))).toEqual([]);
    expect(tags(second).size).toBe(tags(first).size);
  });
});

describe('listes', () => {
  const project: ProjectState = {
    name: 'P',
    entities: [
      sym('iec.relay.coil_aux', 100, 100, 'K1', { article: { reference: 'R1', manufacturer: 'F', designation: 'Relais 24 V' } }),
      sym('iec.relay.contact_no', 150, 100, 'K1'),
      sym('iec.ctrl.led', 200, 100, 'H1'),
      sym('iec.ctrl.led', 220, 100, 'H2'),
      sym('iec.term.single', 100, 150, 'X1:10'),
      sym('iec.term.single', 120, 150, 'X1:2'),
      wire([[100, 110], [100, 140]], { number: '4', cable: 'W1', section: '1,5' })
    ]
  };

  it('compte une bobine et ses contacts pour un seul appareil', () => {
    const { rows } = LISTS.parts.build(project, symbolMap);
    expect(rows.find((r) => r[0] === 'K1')).toEqual(['K1', 'Relais 24 V', 'R1', 'F', '1']);
    expect(rows.find((r) => r[0] === 'H1, H2')?.[4]).toBe('2');
  });

  it('range les bornes par numéro et rattache fils et câbles', () => {
    expect(LISTS.terminals.build(project, symbolMap).rows.map((r) => r.slice(0, 4))).toEqual([
      ['X1', '2', '', ''],
      ['X1', '10', '4', 'W1']
    ]);
    const [cable] = LISTS.cables.build(project, symbolMap).rows;
    expect(cable.slice(0, 3)).toEqual(['W1', '1', '1,5 mm²']);
    expect(cable[3]).toBe('K1:A2');
  });

  it('écrit un CSV sans formule', () => {
    expect(toCsv({ columns: ['a'], rows: [['=1+1'], ['-K1'], ['x;"y"'], ['+cmd|x']] })).toBe(
      '\ufeffa\r\n\'=1+1\r\n-K1\r\n"x;""y"""\r\n\'+cmd|x\r\n'
    );
  });
});
