import type { PinRef, Point, ProjectState, SymbolDef, WireEntity } from './types';
import { WIRE_CLASSES } from './types';
import { allFolios, folioAddress } from './folios';
import { allPins, nearestPin } from './symbols';

/** Lists read from the drawing itself: nothing to keep up to date by hand. */
export type ListId = 'parts' | 'terminals' | 'cables' | 'wires';
export type ListTable = { columns: string[]; rows: string[][] };

const compare = new Intl.Collator('fr', { numeric: true }).compare;
const byColumns = (rows: string[][]) =>
  rows.sort((a, b) => {
    for (let i = 0; i < a.length; i++) {
      const c = compare(a[i], b[i]);
      if (c !== 0) return c;
    }
    return 0;
  });

/** Roles that carry no equipment: potential flags, earth marks. */
const NOT_A_PART = new Set(['offPageIn', 'offPageOut', 'earth', 'cable', 'jumper']);

type WireRow = { wire: WireEntity; folio: number; from: string; to: string };

/** Every wire of the project with what its two ends sit on. */
function wiresWithEnds(project: ProjectState, symbolMap: Map<string, SymbolDef>): WireRow[] {
  return allFolios(project).flatMap((folio, index) => {
    const tags = new Map(folio.entities.flatMap((e) => (e.kind === 'symbol' ? [[e.id, e.tag] as const] : [])));
    const pins = allPins(folio.entities, symbolMap);
    const name = (pin: PinRef | null) => {
      if (!pin) return '';
      const tag = tags.get(pin.entityId) || '?';
      return pin.label ? `${tag}:${pin.label}` : tag;
    };
    const at = (p: Point) => name(nearestPin(pins, p, 0.8));
    return folio.entities.flatMap((e) =>
      e.kind === 'wire' && e.points.length >= 2
        ? [{ wire: e, folio: index, from: at(e.points[0]), to: at(e.points[e.points.length - 1]) }]
        : []
    );
  });
}

function parts(project: ProjectState, symbolMap: Map<string, SymbolDef>): ListTable {
  // A coil and its contacts share a tag: one device, one line. Untagged symbols count one each.
  const devices = new Map<string, { tag: string; name: string; reference: string; maker: string }>();
  for (const folio of allFolios(project)) {
    for (const e of folio.entities) {
      if (e.kind !== 'symbol') continue;
      const def = symbolMap.get(e.symbolKey);
      if (!def?.functionLetter || NOT_A_PART.has(def.role ?? '')) continue;
      const tag = e.tag.trim();
      const key = tag && !tag.includes('?') ? tag : e.id;
      const known = devices.get(key);
      // The coil, or the part that carries the reference, names the device.
      if (known && (known.reference || (!e.article && def.role !== 'coil'))) continue;
      devices.set(key, {
        tag: tag || '?',
        name: e.article?.designation || def.name,
        reference: e.article?.reference ?? '',
        maker: e.article?.manufacturer ?? ''
      });
    }
  }
  const lines = new Map<string, { tags: string[]; row: string[] }>();
  for (const d of devices.values()) {
    const key = d.reference ? `${d.maker}|${d.reference}` : `|${d.name}`;
    const line = lines.get(key);
    if (line) line.tags.push(d.tag);
    else lines.set(key, { tags: [d.tag], row: [d.name, d.reference, d.maker] });
  }
  return {
    columns: ['Repères', 'Désignation', 'Référence', 'Fabricant', 'Quantité'],
    rows: byColumns([...lines.values()].map((l) => [l.tags.sort(compare).join(', '), ...l.row, String(l.tags.length)]))
  };
}

function terminals(project: ProjectState, symbolMap: Map<string, SymbolDef>): ListTable {
  const rows: string[][] = [];
  allFolios(project).forEach((folio, index) => {
    const wires = folio.entities.filter((e): e is WireEntity => e.kind === 'wire' && e.points.length >= 2);
    for (const e of folio.entities) {
      if (e.kind !== 'symbol' || symbolMap.get(e.symbolKey)?.role !== 'terminal') continue;
      const [strip, number = ''] = e.tag.split(':');
      const pins = allPins([e], symbolMap);
      const linked = wires.filter((w) =>
        [w.points[0], w.points[w.points.length - 1]].some((p) => nearestPin(pins, p, 0.8))
      );
      const list = (values: (string | undefined)[]) => [...new Set(values.filter(Boolean))].join(', ');
      rows.push([
        strip || '?',
        number,
        list(linked.map((w) => w.number)),
        list(linked.map((w) => w.cable)),
        folioAddress(index, e.x)
      ]);
    }
  });
  return { columns: ['Bornier', 'Borne', 'Fils', 'Câble', 'Folio'], rows: byColumns(rows) };
}

function cables(project: ProjectState, symbolMap: Map<string, SymbolDef>): ListTable {
  const byCable = new Map<string, WireRow[]>();
  for (const row of wiresWithEnds(project, symbolMap)) {
    if (!row.wire.cable) continue;
    const list = byCable.get(row.wire.cable);
    if (list) list.push(row);
    else byCable.set(row.wire.cable, [row]);
  }
  const join = (values: string[]) => [...new Set(values.filter(Boolean))].sort(compare).join(', ');
  return {
    columns: ['Câble', 'Conducteurs', 'Section', 'De', 'Vers'],
    rows: byColumns(
      [...byCable].map(([tag, rows]) => [
        tag,
        String(rows.length),
        join(rows.map((r) => (r.wire.section ? `${r.wire.section} mm²` : ''))),
        join(rows.map((r) => r.from)),
        join(rows.map((r) => r.to))
      ])
    )
  };
}

function wires(project: ProjectState, symbolMap: Map<string, SymbolDef>): ListTable {
  return {
    columns: ['Numéro', 'De', 'Vers', 'Classe', 'Section', 'Câble', 'Folio'],
    rows: byColumns(
      wiresWithEnds(project, symbolMap).map(({ wire, folio, from, to }) => [
        wire.number ?? '',
        from,
        to,
        (WIRE_CLASSES[wire.wireClass ?? 'control'] ?? WIRE_CLASSES.control).label,
        wire.section ? `${wire.section} mm²` : '',
        wire.cable ?? '',
        folioAddress(folio, wire.points[0].x)
      ])
    )
  };
}

export const LISTS: Record<
  ListId,
  { label: string; empty: string; build: (project: ProjectState, symbolMap: Map<string, SymbolDef>) => ListTable }
> = {
  parts: { label: 'Nomenclature', empty: 'Posez un symbole : il apparaît ici avec sa référence.', build: parts },
  terminals: {
    label: 'Borniers',
    empty: 'Posez des bornes et nommez-les « X1:1 », « X1:2 » : elles se rangent ici par bornier.',
    build: terminals
  },
  cables: {
    label: 'Câbles',
    empty: 'Sélectionnez un fil et indiquez son câble, par exemple « W1 ».',
    build: cables
  },
  wires: { label: 'Fils', empty: 'Tracez un fil : il apparaît ici avec ses deux extrémités.', build: wires }
};

/**
 * Semicolon-separated text for a French spreadsheet. A cell never starts a formula; plain tags
 * such as « -K1 » or « +24V » stay as they are.
 */
export function toCsv(table: ListTable): string {
  const cell = (v: string) => {
    const safe = /^[=@\t\r]|^[+-].*[(=!|]/.test(v) ? `'${v}` : v;
    return /[";\n\r]/.test(safe) ? `"${safe.replace(/"/g, '""')}"` : safe;
  };
  return '\ufeff' + [table.columns, ...table.rows].map((r) => r.map(cell).join(';')).join('\r\n') + '\r\n';
}
