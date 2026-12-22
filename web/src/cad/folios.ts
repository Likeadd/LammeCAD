import type { Entity, FolioState, ProjectState, SymbolDef, SymbolEntity } from './types';
import { FOLIO } from './types';

/**
 * The stored project keeps the format shared with the Windows application:
 * `entities` is folio 1, `extraFolios` holds folios 2 to n. The workshop edits one folio
 * at a time through a view whose `entities` are those of the active folio.
 */

export const MAX_FOLIOS = 50;

export function folioCount(project: ProjectState): number {
  return 1 + (project.extraFolios?.length ?? 0);
}

export function folioName(project: ProjectState, index: number): string {
  if (index === 0) return project.firstFolioName ?? 'Folio 1';
  return project.extraFolios?.[index - 1]?.name ?? `Folio ${index + 1}`;
}

export function allFolios(project: ProjectState): FolioState[] {
  return [{ name: folioName(project, 0), entities: project.entities }, ...(project.extraFolios ?? [])];
}

function fromFolios(project: ProjectState, folios: FolioState[]): ProjectState {
  const [first, ...rest] = folios;
  const next: ProjectState = { name: project.name, entities: first.entities };
  if (first.name !== 'Folio 1') next.firstFolioName = first.name;
  if (rest.length > 0) next.extraFolios = rest;
  if (project.info) next.info = project.info;
  return next;
}

/** Entities of one folio. */
export function folioEntities(project: ProjectState, index: number): Entity[] {
  return index === 0 ? project.entities : project.extraFolios?.[index - 1]?.entities ?? [];
}

/** View of the stored project for editing folio `index`. */
export function folioView(project: ProjectState, index: number): ProjectState {
  if (index === 0) return project;
  return { ...project, entities: folioEntities(project, index) };
}

/** Writes an edited view (entities of folio `index`, project name) back into the stored project. */
export function mergeFolioView(stored: ProjectState, index: number, view: ProjectState): ProjectState {
  if (index === 0) return { ...view, extraFolios: stored.extraFolios, firstFolioName: stored.firstFolioName };
  const folios = allFolios(stored);
  if (!folios[index]) return { ...stored, name: view.name };
  folios[index] = { ...folios[index], entities: view.entities };
  return fromFolios({ ...stored, name: view.name }, folios);
}

export function addFolio(project: ProjectState, after: number): { project: ProjectState; index: number } {
  const folios = allFolios(project);
  if (folios.length >= MAX_FOLIOS) return { project, index: after };
  const used = new Set(folios.map((f) => f.name));
  let n = folios.length + 1;
  while (used.has(`Folio ${n}`)) n++;
  folios.splice(after + 1, 0, { name: `Folio ${n}`, entities: [] });
  return { project: fromFolios(project, folios), index: after + 1 };
}

export function removeFolio(project: ProjectState, index: number): ProjectState {
  const folios = allFolios(project);
  if (folios.length <= 1) return project;
  folios.splice(index, 1);
  return fromFolios(project, folios);
}

export function renameFolio(project: ProjectState, index: number, name: string): ProjectState {
  const folios = allFolios(project);
  if (!folios[index]) return project;
  folios[index] = { ...folios[index], name: name.slice(0, 120) };
  return fromFolios(project, folios);
}

export function moveFolio(project: ProjectState, from: number, to: number): ProjectState {
  const folios = allFolios(project);
  if (to < 0 || to >= folios.length || from === to) return project;
  const [f] = folios.splice(from, 1);
  folios.splice(to, 0, f);
  return fromFolios(project, folios);
}

/** Column number (1 to 20) of a point on the folio, as printed on the frame. */
export function folioColumn(x: number): number {
  const colW = (FOLIO.width - 2 * FOLIO.inner) / FOLIO.columns;
  return Math.min(FOLIO.columns, Math.max(1, Math.floor((x - FOLIO.inner) / colW) + 1));
}

/** Position on the project in the usual cross-reference form: folio.column, e.g. 2.14. */
export function folioAddress(folioIndex: number, x: number): string {
  return `${folioIndex + 1}.${folioColumn(x)}`;
}

const CONTACT_ROLES = new Set(['contactNo', 'contactNc', 'contactCo', 'powerContact']);
const CONTACT_LABEL: Record<string, string> = {
  contactNo: 'NO',
  contactNc: 'NF',
  contactCo: 'INV',
  powerContact: 'PUI'
};

type Placed = { e: SymbolEntity; folio: number; role: string };

/**
 * Coil / contact cross-references, as on an electrical schematic:
 * - under a contact, the address of its coil (same tag, role coil);
 * - under a coil, the mirror list of its contacts with their kind and address.
 * Returns the lines to print under each symbol, keyed by entity id.
 */
export function crossReferences(project: ProjectState, symbolMap: Map<string, SymbolDef>): Map<string, string[]> {
  const byTag = new Map<string, Placed[]>();
  allFolios(project).forEach((folio, index) => {
    for (const e of folio.entities) {
      if (e.kind !== 'symbol' || !e.tag.trim() || e.tag.endsWith('?')) continue;
      const role = symbolMap.get(e.symbolKey)?.role ?? 'generic';
      if (role !== 'coil' && !CONTACT_ROLES.has(role)) continue;
      const list = byTag.get(e.tag);
      const item = { e, folio: index, role };
      if (list) list.push(item);
      else byTag.set(e.tag, [item]);
    }
  });

  const out = new Map<string, string[]>();
  for (const list of byTag.values()) {
    const coils = list.filter((p) => p.role === 'coil');
    const contacts = list
      .filter((p) => p.role !== 'coil')
      .sort((a, b) => a.folio - b.folio || a.e.x - b.e.x || a.e.y - b.e.y);
    if (coils.length === 0 || contacts.length === 0) continue;
    const coilAddress = folioAddress(coils[0].folio, coils[0].e.x);
    for (const c of contacts) out.set(c.e.id, [`/${coilAddress}`]);
    const mirror = contacts.map((c) => `${CONTACT_LABEL[c.role]} /${folioAddress(c.folio, c.e.x)}`);
    for (const coil of coils) out.set(coil.e.id, mirror);
  }
  return out;
}

/** Where an entity lives: folio index, or -1. */
export function findEntityFolio(project: ProjectState, id: string): number {
  return allFolios(project).findIndex((f) => f.entities.some((e) => e.id === id));
}

/** Symbols of the whole project, for tagging so that tags stay unique across folios. */
export function projectEntities(project: ProjectState): Entity[] {
  return allFolios(project).flatMap((f) => f.entities);
}
