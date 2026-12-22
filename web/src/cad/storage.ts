import type { Entity, FolioState, Point, ProjectInfo, ProjectState, SymbolDef } from './types';
import { renderScene } from './render';
import { wireJunctions } from './editing';
import { linkAddresses } from './links';
import { crossReferences, folioCount, folioName, folioView } from './folios';
import { cleanArticleRef } from './references';
import { buildImagePdf, type PdfPage } from './pdf';
import { FOLIO } from './types';

const STORAGE_KEY = 'lammecad-atelier-v1';

function isPoint(v: unknown): v is Point {
  return !!v && typeof v === 'object' && Number.isFinite((v as Point).x) && Number.isFinite((v as Point).y);
}

function cleanPoints(v: unknown): Point[] {
  if (!Array.isArray(v)) return [];
  return v.filter(isPoint).slice(0, 2000).map((p) => ({ x: p.x, y: p.y }));
}

function cleanEntity(raw: unknown): Entity | null {
  if (!raw || typeof raw !== 'object') return null;
  const e = raw as Record<string, unknown>;
  if (typeof e.id !== 'string' || typeof e.kind !== 'string') return null;
  const z = Number.isFinite(e.z) ? Number(e.z) : 0;

  if (e.kind === 'symbol') {
    if (typeof e.symbolKey !== 'string') return null;
    const article = cleanArticleRef(e.article);
    return {
      id: e.id,
      kind: 'symbol',
      symbolKey: e.symbolKey,
      x: Number.isFinite(e.x) ? Number(e.x) : 210,
      y: Number.isFinite(e.y) ? Number(e.y) : 148,
      rotation: Number.isFinite(e.rotation) ? Number(e.rotation) : 0,
      mirror: Boolean(e.mirror),
      tag: typeof e.tag === 'string' ? e.tag.slice(0, 40) : '',
      ...(article ? { article } : {}),
      z
    };
  }
  if (e.kind === 'wire') {
    return {
      id: e.id,
      kind: 'wire',
      points: cleanPoints(e.points),
      number: typeof e.number === 'string' ? e.number.slice(0, 40) : undefined,
      wireClass: typeof e.wireClass === 'string' ? e.wireClass : 'control',
      ...(typeof e.cable === 'string' && e.cable.trim() ? { cable: e.cable.trim().slice(0, 40) } : {}),
      ...(typeof e.section === 'string' && e.section.trim() ? { section: e.section.trim().slice(0, 20) } : {}),
      z
    };
  }
  if (e.kind === 'text') {
    return {
      id: e.id,
      kind: 'text',
      x: Number.isFinite(e.x) ? Number(e.x) : 20,
      y: Number.isFinite(e.y) ? Number(e.y) : 20,
      text: typeof e.text === 'string' ? e.text.slice(0, 1000) : '',
      height: Number.isFinite(e.height) && Number(e.height) > 0 ? Number(e.height) : 3.5,
      z
    };
  }
  if (e.kind === 'shape') {
    const shape = e.shape === 'line' || e.shape === 'circle' || e.shape === 'rect' ? e.shape : 'rect';
    return {
      id: e.id,
      kind: 'shape',
      shape,
      points: cleanPoints(e.points),
      radius: Number.isFinite(e.radius) ? Number(e.radius) : undefined,
      z
    };
  }
  return null;
}

function cleanEntities(raw: unknown): Entity[] | null {
  if (!Array.isArray(raw)) return null;
  return raw
    .slice(0, 10000)
    .map(cleanEntity)
    .filter((e): e is Entity => e !== null);
}

function cleanFolios(raw: unknown): FolioState[] {
  if (!Array.isArray(raw)) return [];
  const list: FolioState[] = [];
  raw.slice(0, 50).forEach((item, index) => {
    if (!item || typeof item !== 'object') return;
    const f = item as Record<string, unknown>;
    const entities = cleanEntities(f.entities);
    if (!entities) return;
    const name = typeof f.name === 'string' && f.name.trim() ? f.name.slice(0, 120) : `Folio ${index + 2}`;
    list.push({ name, entities });
  });
  return list;
}

export const INFO_FIELDS = ['client', 'affair', 'author', 'date', 'revision'] as const;

/** Title block fields: known ones only, trimmed; nothing when all are empty. */
export function cleanInfo(raw: unknown): ProjectInfo | undefined {
  if (!raw || typeof raw !== 'object') return undefined;
  const info: ProjectInfo = {};
  for (const field of INFO_FIELDS) {
    const value = (raw as Record<string, unknown>)[field];
    if (typeof value === 'string' && value.trim()) info[field] = value.trim().slice(0, 60);
  }
  return Object.keys(info).length > 0 ? info : undefined;
}

export function sanitizeProject(raw: unknown): ProjectState {
  if (!raw || typeof raw !== 'object') throw new Error('Fichier projet illisible.');
  const obj = raw as Record<string, unknown>;
  let entities = cleanEntities(obj.entities);
  let extraFolios: FolioState[] = [];
  let firstFolioName: string | undefined;
  if (Array.isArray(obj.folios)) {
    const folios = cleanFolios(obj.folios);
    if (folios.length === 0 && !entities) throw new Error('Le fichier ne contient pas de liste d’entités.');
    if (!entities) {
      entities = folios[0].entities;
      firstFolioName = folios[0].name;
      extraFolios = folios.slice(1);
    } else {
      extraFolios = folios;
    }
  }
  if (Array.isArray(obj.extraFolios)) extraFolios = [...cleanFolios(obj.extraFolios), ...extraFolios].slice(0, 50);
  if (!entities) throw new Error('Le fichier ne contient pas de liste d’entités.');
  // Total borné à 10 000 objets (folio édité compris).
  let room = 10000 - entities.length;
  for (const f of extraFolios) {
    f.entities = f.entities.slice(0, Math.max(0, room));
    room -= f.entities.length;
  }
  const result: ProjectState = {
    name: typeof obj.name === 'string' && obj.name.trim() ? obj.name.slice(0, 120) : 'Projet importé',
    entities
  };
  if (extraFolios.length > 0) result.extraFolios = extraFolios;
  if (typeof obj.firstFolioName === 'string' && obj.firstFolioName.trim()) {
    firstFolioName = obj.firstFolioName;
  }
  if (firstFolioName && firstFolioName !== 'Folio 1') {
    result.firstFolioName = firstFolioName.slice(0, 120);
  }
  const info = cleanInfo(obj.info);
  if (info) result.info = info;
  return result;
}

/** `conflict`: another tab saved since this one last read or wrote; nothing was written. */
export type SaveResult = 'saved' | 'failed' | 'conflict';

/** Stored text this tab last read or wrote; anything else in storage comes from another tab. */
let knownRaw: string | null = null;

/** True when another tab has replaced the project this tab knows. */
export function storedElsewhere(): boolean {
  try {
    const raw = localStorage.getItem(STORAGE_KEY);
    return raw !== null && raw !== knownRaw;
  } catch {
    return false;
  }
}

export function saveProject(project: ProjectState, overwrite = false): SaveResult {
  try {
    if (!overwrite && storedElsewhere()) return 'conflict';
    const raw = JSON.stringify(project);
    localStorage.setItem(STORAGE_KEY, raw);
    knownRaw = raw;
    return 'saved';
  } catch {
    // Local storage can be unavailable or full. The atelier still works in memory.
    return 'failed';
  }
}

export function loadProject(): ProjectState | null {
  try {
    const raw = localStorage.getItem(STORAGE_KEY);
    knownRaw = raw;
    if (!raw) return null;
    return sanitizeProject(JSON.parse(raw));
  } catch {
    return null;
  }
}

export function exportProjectJson(project: ProjectState): void {
  downloadBlob(
    `${safeFileName(project.name)}.lammecad.json`,
    new Blob([JSON.stringify(project, null, 2)], { type: 'application/json' })
  );
}

export async function importProjectFile(file: File): Promise<ProjectState> {
  if (file.size > 3_000_000) throw new Error('Fichier trop volumineux (3 Mo maximum).');
  const text = await file.text();
  let parsed: unknown;
  try {
    parsed = JSON.parse(text);
  } catch {
    throw new Error('Ce fichier n’est pas un projet JSON valide.');
  }
  return sanitizeProject(parsed);
}

/** Draws one folio of the project, without grid nor selection, at `pxPerMm`. */
function renderFolioCanvas(
  project: ProjectState,
  folioIndex: number,
  symbolMap: Map<string, SymbolDef>,
  pxPerMm: number
): HTMLCanvasElement {
  const width = Math.round(FOLIO.width * pxPerMm);
  const height = Math.round(FOLIO.height * pxPerMm);
  const canvas = document.createElement('canvas');
  canvas.width = width;
  canvas.height = height;
  const ctx = canvas.getContext('2d');
  if (!ctx) throw new Error('Export indisponible dans ce navigateur.');
  const view = folioView(project, folioIndex);
  renderScene(ctx, {
    project: view,
    symbolMap,
    camera: { x: 0, y: 0, zoom: pxPerMm },
    width,
    height,
    selectedIds: new Set(),
    hoverId: null,
    highlightWireIds: new Set(),
    highlightPinKeys: new Set(),
    showGrid: false,
    showPins: false,
    junctions: wireJunctions(view.entities),
    crossRefs: new Map([...crossReferences(project, symbolMap), ...linkAddresses(project, symbolMap)]),
    folio: { name: folioName(project, folioIndex), number: folioIndex + 1, count: folioCount(project) },
    exportMode: true
  });
  return canvas;
}

export async function exportProjectPng(
  project: ProjectState,
  folioIndex: number,
  symbolMap: Map<string, SymbolDef>
): Promise<void> {
  const canvas = renderFolioCanvas(project, folioIndex, symbolMap, 4);
  const blob = await new Promise<Blob | null>((resolve) => canvas.toBlob(resolve, 'image/png'));
  if (!blob) throw new Error('Impossible de générer l’image PNG.');
  const suffix = folioCount(project) > 1 ? `-folio-${folioIndex + 1}` : '';
  downloadBlob(`${safeFileName(project.name)}${suffix}.png`, blob);
}

/** All folios in one A3 landscape PDF, ready to print at 1:1 (about 150 dpi). */
export async function exportProjectPdf(
  project: ProjectState,
  symbolMap: Map<string, SymbolDef>,
  onProgress?: (done: number, total: number) => void
): Promise<void> {
  const pages: PdfPage[] = [];
  const total = folioCount(project);
  for (let i = 0; i < total; i++) {
    const canvas = renderFolioCanvas(project, i, symbolMap, 6);
    const blob = await new Promise<Blob | null>((resolve) => canvas.toBlob(resolve, 'image/jpeg', 0.92));
    if (!blob) throw new Error('Impossible de générer le PDF.');
    pages.push({ jpeg: new Uint8Array(await blob.arrayBuffer()), widthPx: canvas.width, heightPx: canvas.height });
    onProgress?.(i + 1, total);
  }
  const mmToPt = 72 / 25.4;
  const pdf = buildImagePdf(pages, FOLIO.width * mmToPt, FOLIO.height * mmToPt, project.name);
  downloadBlob(`${safeFileName(project.name)}.pdf`, new Blob([pdf], { type: 'application/pdf' }));
}

export function safeFileName(name: string): string {
  const base = name
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .replace(/[^a-zA-Z0-9-_]+/g, '-')
    .replace(/^-+|-+$/g, '')
    .toLowerCase();
  return base || 'lammecad-folio';
}

export function downloadBlob(filename: string, blob: Blob) {
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = filename;
  document.body.appendChild(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 2000);
}
