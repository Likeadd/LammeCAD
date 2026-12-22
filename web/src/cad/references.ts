import type { ArticleRef } from './types';

/**
 * Personal article references. The file is chosen by the user and kept in this browser only
 * (IndexedDB): nothing is shipped with the site and nothing is sent to a server.
 * Format `lammecad-articles/1`, the one exported by the Windows application.
 */

export type Article = ArticleRef & { family: string; datasheetUrl?: string };

const DB_NAME = 'lammecad-references';
const STORE = 'articles';
const KEY = 'all';
const MAX_FILE_BYTES = 40_000_000;
const MAX_ARTICLES = 100_000;

const text = (v: unknown, max: number) => (typeof v === 'string' ? v.trim().slice(0, max) : '');

export function cleanArticleRef(raw: unknown): ArticleRef | undefined {
  if (!raw || typeof raw !== 'object') return undefined;
  const a = raw as Record<string, unknown>;
  const reference = text(a.reference, 80);
  if (!reference) return undefined;
  return { reference, manufacturer: text(a.manufacturer, 80), designation: text(a.designation, 400) };
}

export function parseArticles(json: string): Article[] {
  let data: unknown;
  try {
    data = JSON.parse(json);
  } catch {
    throw new Error('Ce fichier n’est pas une base de références valide.');
  }
  const file = data as { format?: unknown; articles?: unknown } | null;
  if (file?.format !== 'lammecad-articles/1' || !Array.isArray(file.articles)) {
    throw new Error('Ce fichier n’est pas une base de références LammeCAD.');
  }
  const byKey = new Map<string, Article>();
  for (const raw of file.articles.slice(0, MAX_ARTICLES)) {
    const ref = cleanArticleRef(raw);
    if (!ref) continue;
    const url = text(raw.datasheetUrl, 500);
    byKey.set(`${ref.manufacturer}|${ref.reference}`.toLowerCase(), {
      ...ref,
      family: text(raw.family, 80),
      ...(url.startsWith('https://') ? { datasheetUrl: url } : {})
    });
  }
  if (byKey.size === 0) throw new Error('Cette base ne contient aucune référence.');
  return [...byKey.values()];
}

function request<T>(mode: IDBTransactionMode, run: (store: IDBObjectStore) => IDBRequest<T>): Promise<T> {
  return new Promise((resolve, reject) => {
    const open = indexedDB.open(DB_NAME, 1);
    open.onupgradeneeded = () => open.result.createObjectStore(STORE);
    open.onerror = () => reject(open.error);
    open.onsuccess = () => {
      const db = open.result;
      const tx = db.transaction(STORE, mode);
      const req = run(tx.objectStore(STORE));
      tx.oncomplete = () => {
        db.close();
        resolve(req.result);
      };
      tx.onabort = () => {
        db.close();
        reject(tx.error);
      };
    };
  });
}

let loaded: Promise<Article[]> | null = null;

export function loadArticles(): Promise<Article[]> {
  loaded ??= request<Article[] | undefined>('readonly', (s) => s.get(KEY)).then(
    (list) => list ?? [],
    () => []
  );
  return loaded;
}

/** Replaces the references kept in this browser by those of the file. */
export async function importArticles(file: File): Promise<Article[]> {
  if (file.size > MAX_FILE_BYTES) throw new Error('Fichier trop volumineux (40 Mo maximum).');
  const articles = parseArticles(await file.text());
  try {
    await request('readwrite', (s) => s.put(articles, KEY));
  } catch {
    throw new Error('Ce navigateur refuse d’enregistrer les références.');
  }
  loaded = Promise.resolve(articles);
  return articles;
}

const fold = (s: string) =>
  s
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .toLowerCase();
const haystacks = new WeakMap<Article, string>();

/** Articles that contain every word of the query, exact and leading reference matches first. */
export function searchArticles(articles: Article[], query: string, limit: number): Article[] {
  const words = fold(query).split(/\s+/).filter(Boolean);
  if (words.length === 0) return [];
  const starts: Article[] = [];
  const others: Article[] = [];
  for (const a of articles) {
    let hay = haystacks.get(a);
    if (hay === undefined) {
      hay = fold(`${a.reference} ${a.manufacturer} ${a.family} ${a.designation}`);
      haystacks.set(a, hay);
    }
    if (!words.every((w) => hay.includes(w))) continue;
    if (hay.startsWith(words[0])) starts.push(a);
    else if (others.length < limit) others.push(a);
  }
  starts.sort((a, b) => a.reference.length - b.reference.length);
  return [...starts, ...others].slice(0, limit);
}
