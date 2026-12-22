export type Point = { x: number; y: number };

export type SymbolPrimitive = {
  kind: 'line' | 'rect' | 'circle' | 'arc' | 'polyline' | 'text' | string;
  pts?: [number, number][];
  r?: number;
  start?: number;
  sweep?: number;
  filled?: boolean;
  text?: string;
  h?: number;
  w?: number;
};

export type ConnectionPoint = {
  id: string;
  position: [number, number];
  type?: string;
  label?: string;
};

export type InternalLink = { pins: string[] };

export type SymbolDef = {
  key: string;
  name: string;
  standard: string;
  category: string;
  functionLetter?: string;
  role?: string;
  keywords?: string[];
  primitives: SymbolPrimitive[];
  connectionPoints?: ConnectionPoint[];
  internalLinks?: InternalLink[];
};

/** Article assigned to a symbol; copied into the project so it reads without the user's base. */
export type ArticleRef = { reference: string; manufacturer: string; designation: string };

export type SymbolEntity = {
  id: string;
  kind: 'symbol';
  symbolKey: string;
  x: number;
  y: number;
  rotation: number;
  mirror: boolean;
  tag: string;
  article?: ArticleRef;
  z: number;
};

export type WireEntity = {
  id: string;
  kind: 'wire';
  points: Point[];
  number?: string;
  wireClass?: string;
  /** Cable the conductor belongs to, e.g. W1. */
  cable?: string;
  /** Cross-section in mm², as typed. */
  section?: string;
  z: number;
};

export type TextEntity = {
  id: string;
  kind: 'text';
  x: number;
  y: number;
  text: string;
  height: number;
  z: number;
};

export type ShapeEntity = {
  id: string;
  kind: 'shape';
  shape: 'rect' | 'line' | 'circle';
  points: Point[];
  radius?: number;
  z: number;
};

export type Entity = SymbolEntity | WireEntity | TextEntity | ShapeEntity;

export type FolioState = { name: string; entities: Entity[] };

/** Title block fields shared by every folio. */
export type ProjectInfo = {
  client?: string;
  affair?: string;
  author?: string;
  date?: string;
  revision?: string;
};

export type ProjectState = {
  name: string;
  entities: Entity[];
  /** Folios du projet autres que le folio édité (envoyés par l'application Windows, conservés tels quels). */
  extraFolios?: FolioState[];
  /** Name of folio 1 when it is not « Folio 1 ». */
  firstFolioName?: string;
  info?: ProjectInfo;
};

export type Tool = 'select' | 'symbol' | 'wire' | 'text' | 'rect' | 'line' | 'circle' | 'pan';

export type Camera = { x: number; y: number; zoom: number };

export type PinRef = {
  entityId: string;
  pinId: string;
  label: string;
  x: number;
  y: number;
  key: string;
};

export type Net = {
  index: number;
  wires: string[];
  pins: PinRef[];
  number: string;
  label: string;
};

export type PotentialResult = {
  nets: Net[];
  wireNet: Record<string, number>;
  pinNet: Record<string, number>;
  unconnected: PinRef[];
};

export type Issue = {
  id: string;
  kind: 'pin' | 'tag' | 'wire' | 'text';
  message: string;
  entityId?: string;
  pinKey?: string;
};

export type Bounds = { minX: number; minY: number; maxX: number; maxY: number };

export const FOLIO = {
  width: 420,
  height: 297,
  grid: 5,
  margin: 10,
  inner: 12,
  columns: 20,
  rows: 8
} as const;

export const WIRE_CLASSES: Record<
  string,
  { label: string; color: string; width: number; dash: number[] }
> = {
  power: { label: 'Puissance', color: '#c2410c', width: 0.55, dash: [] },
  control: { label: 'Commande', color: '#1f2fbf', width: 0.5, dash: [] },
  neutral: { label: 'Neutre / 0 V', color: '#0e7490', width: 0.5, dash: [] },
  pe: { label: 'Terre PE', color: '#15803d', width: 0.55, dash: [3, 2] },
  signal: { label: 'Signal', color: '#7c3aed', width: 0.45, dash: [1.2, 1.6] }
};
