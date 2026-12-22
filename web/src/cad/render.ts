import type {
  Bounds,
  Camera,
  Entity,
  PinRef,
  Point,
  ProjectInfo,
  ProjectState,
  ShapeEntity,
  SymbolDef,
  SymbolPrimitive,
  TextEntity,
  WireEntity
} from './types';
import { FOLIO, WIRE_CLASSES } from './types';
import { boundsIntersect, worldToScreen } from './geometry';
import { entityBounds, getPins } from './symbols';

const FONT = '"Manrope Variable", Manrope, "Segoe UI", Arial, sans-serif';

export type RenderInput = {
  project: ProjectState;
  symbolMap: Map<string, SymbolDef>;
  camera: Camera;
  width: number;
  height: number;
  selectedIds: Set<string>;
  hoverId: string | null;
  highlightWireIds: Set<string>;
  highlightPinKeys: Set<string>;
  showGrid: boolean;
  showPins: boolean;
  ghost?: { def: SymbolDef; x: number; y: number; rotation: number; mirror: boolean } | null;
  wireDraft?: Point[];
  wirePreview?: Point[] | null;
  /** Other conductors of a set, drawn beside the wire being traced. */
  wireCompanions?: Point[][];
  rectDraft?: { x1: number; y1: number; x2: number; y2: number } | null;
  shapeDraft?: ShapeEntity | null;
  marquee?: { x1: number; y1: number; x2: number; y2: number } | null;
  snapPoint?: Point | null;
  /** Junction dots where a wire branches off another (T) or three wire ends meet. */
  junctions?: Point[];
  /** Coil / contact cross-reference lines printed under symbols, by entity id. */
  crossRefs?: Map<string, string[]>;
  /** Folio shown in the title block. */
  folio?: { name: string; number: number; count: number };
  exportMode?: boolean;
};

const INK = '#111111';
const WIRE = '#1f2fbf';
const ACCENT = '#2563eb';
const PIN = '#e11d48';
const MUTED = '#6b7280';
const GREEN = '#0f766e';

function font(size: number, weight = 500) {
  return `${weight} ${size}px ${FONT}`;
}

function drawPrimitive(
  ctx: CanvasRenderingContext2D,
  pr: SymbolPrimitive,
  ink: string,
  px: number,
  alpha: number
) {
  const pts = pr.pts ?? [];
  const stroke = Math.max(pr.w || 0.35, 1.25 * px);
  ctx.lineWidth = stroke;
  ctx.strokeStyle = ink;
  ctx.fillStyle = ink;
  ctx.lineJoin = 'round';
  ctx.lineCap = 'round';
  ctx.globalAlpha = alpha;

  if (pr.kind === 'line' && pts.length >= 2) {
    ctx.beginPath();
    ctx.moveTo(pts[0][0], pts[0][1]);
    ctx.lineTo(pts[1][0], pts[1][1]);
    ctx.stroke();
  } else if (pr.kind === 'polyline' && pts.length >= 2) {
    ctx.beginPath();
    ctx.moveTo(pts[0][0], pts[0][1]);
    for (let i = 1; i < pts.length; i++) ctx.lineTo(pts[i][0], pts[i][1]);
    if (pr.filled) ctx.fill();
    ctx.stroke();
  } else if (pr.kind === 'rect' && pts.length >= 2) {
    const x = Math.min(pts[0][0], pts[1][0]);
    const y = Math.min(pts[0][1], pts[1][1]);
    const w = Math.abs(pts[1][0] - pts[0][0]);
    const h = Math.abs(pts[1][1] - pts[0][1]);
    if (pr.filled) ctx.fillRect(x, y, w, h);
    ctx.strokeRect(x, y, w, h);
  } else if (pr.kind === 'circle' && pts.length >= 1) {
    ctx.beginPath();
    ctx.arc(pts[0][0], pts[0][1], pr.r ?? 0, 0, Math.PI * 2);
    if (pr.filled) ctx.fill();
    ctx.stroke();
  } else if (pr.kind === 'arc' && pts.length >= 1) {
    ctx.beginPath();
    ctx.arc(
      pts[0][0],
      pts[0][1],
      pr.r ?? 0,
      ((pr.start ?? 0) * Math.PI) / 180,
      (((pr.start ?? 0) + (pr.sweep ?? 90)) * Math.PI) / 180,
      false
    );
    ctx.stroke();
  } else if (pr.kind === 'text' && pts.length >= 1) {
    ctx.font = font(pr.h ?? 2.5, 500);
    ctx.textAlign = 'left';
    ctx.textBaseline = 'alphabetic';
    ctx.fillText(pr.text ?? '', pts[0][0], pts[0][1]);
  }
  ctx.globalAlpha = 1;
}

function drawSymbolBody(
  ctx: CanvasRenderingContext2D,
  def: SymbolDef,
  x: number,
  y: number,
  rotation: number,
  mirror: boolean,
  ink: string,
  px: number,
  alpha = 1
) {
  ctx.save();
  ctx.translate(x, y);
  ctx.rotate((rotation * Math.PI) / 180);
  ctx.scale(mirror ? -1 : 1, 1);
  for (const pr of def.primitives ?? []) drawPrimitive(ctx, pr, ink, px, alpha);
  ctx.restore();
}

function drawPin(
  ctx: CanvasRenderingContext2D,
  pin: PinRef,
  px: number,
  showLabel: boolean,
  highlighted: boolean
) {
  const r = Math.max(0.62, 1.35 * px);
  ctx.save();
  if (highlighted) {
    ctx.beginPath();
    ctx.arc(pin.x, pin.y, r + 1.5, 0, Math.PI * 2);
    ctx.strokeStyle = '#f59e0b';
    ctx.lineWidth = Math.max(0.45, 1.5 * px);
    ctx.stroke();
  }
  ctx.beginPath();
  ctx.arc(pin.x, pin.y, r, 0, Math.PI * 2);
  ctx.fillStyle = PIN;
  ctx.fill();
  if (showLabel && pin.label) {
    ctx.font = font(2.0, 600);
    ctx.fillStyle = '#b91c1c';
    ctx.textAlign = 'left';
    const below = pin.y > 0;
    ctx.textBaseline = below ? 'top' : 'bottom';
    ctx.fillText(pin.label, pin.x + 1.15, pin.y + (below ? 1.0 : -1.0));
  }
  ctx.restore();
}

function drawWirePath(ctx: CanvasRenderingContext2D, w: WireEntity) {
  if (w.points.length === 0) return;
  ctx.beginPath();
  ctx.moveTo(w.points[0].x, w.points[0].y);
  for (let i = 1; i < w.points.length; i++) ctx.lineTo(w.points[i].x, w.points[i].y);
}

function wireClass(w: WireEntity) {
  return WIRE_CLASSES[w.wireClass ?? 'control'] ?? WIRE_CLASSES.control;
}

function drawWire(
  ctx: CanvasRenderingContext2D,
  w: WireEntity,
  px: number,
  zoom: number,
  selected: boolean,
  hovered: boolean,
  highlighted: boolean
) {
  const wc = wireClass(w);
  ctx.save();
  ctx.lineJoin = 'round';
  ctx.lineCap = 'round';

  if (highlighted) {
    drawWirePath(ctx, w);
    ctx.strokeStyle = 'rgba(245, 158, 11, 0.42)';
    ctx.lineWidth = Math.max(3.4, 10 * px);
    ctx.setLineDash([]);
    ctx.stroke();
  }
  if (hovered && !selected) {
    drawWirePath(ctx, w);
    ctx.strokeStyle = 'rgba(37, 99, 235, 0.28)';
    ctx.lineWidth = Math.max(2.6, 8 * px);
    ctx.setLineDash([]);
    ctx.stroke();
  }
  if (selected) {
    drawWirePath(ctx, w);
    ctx.strokeStyle = 'rgba(37, 99, 235, 0.32)';
    ctx.lineWidth = Math.max(2.6, 8 * px);
    ctx.setLineDash([]);
    ctx.stroke();
  }

  drawWirePath(ctx, w);
  ctx.strokeStyle = wc.color || WIRE;
  ctx.lineWidth = Math.max(wc.width || 0.5, 1.25 * px);
  ctx.setLineDash((wc.dash ?? []).map((d) => d * Math.max(1, 0.9 / Math.min(1, px * 2))));
  ctx.stroke();
  ctx.setLineDash([]);

  if (w.number && zoom >= 1.15) {
    let best = 0;
    let bestLen = -1;
    for (let i = 1; i < w.points.length; i++) {
      const len = Math.hypot(w.points[i].x - w.points[i - 1].x, w.points[i].y - w.points[i - 1].y);
      if (len > bestLen) {
        bestLen = len;
        best = i;
      }
    }
    const a = w.points[best - 1];
    const b = w.points[best];
    const mx = (a.x + b.x) / 2;
    const my = (a.y + b.y) / 2;
    const horizontal = Math.abs(b.x - a.x) >= Math.abs(b.y - a.y);
    ctx.font = font(2.5, 700);
    ctx.textAlign = horizontal ? 'center' : 'left';
    ctx.textBaseline = horizontal ? 'bottom' : 'middle';
    const tx = horizontal ? mx : mx + 1.4;
    const ty = horizontal ? my - 1.3 : my;
    ctx.lineWidth = 0.9;
    ctx.strokeStyle = 'rgba(255,255,255,0.9)';
    ctx.strokeText(w.number, tx, ty);
    ctx.fillStyle = wc.color || WIRE;
    ctx.fillText(w.number, tx, ty);
  }
  ctx.restore();
}

function drawTextEntity(ctx: CanvasRenderingContext2D, t: TextEntity) {
  ctx.save();
  ctx.font = font(t.height, 500);
  ctx.fillStyle = INK;
  ctx.textAlign = 'left';
  ctx.textBaseline = 'alphabetic';
  const lines = t.text.split('\n');
  lines.forEach((line, i) => {
    ctx.fillText(line, t.x, t.y + i * t.height * 1.35);
  });
  ctx.restore();
}

function drawShapeEntity(ctx: CanvasRenderingContext2D, s: ShapeEntity, px: number) {
  ctx.save();
  ctx.strokeStyle = INK;
  ctx.lineWidth = Math.max(0.4, 1.25 * px);
  ctx.setLineDash([]);
  if (s.shape === 'rect' && s.points.length >= 2) {
    const x = Math.min(s.points[0].x, s.points[1].x);
    const y = Math.min(s.points[0].y, s.points[1].y);
    const w = Math.abs(s.points[1].x - s.points[0].x);
    const h = Math.abs(s.points[1].y - s.points[0].y);
    ctx.strokeRect(x, y, w, h);
  } else if (s.shape === 'line' && s.points.length >= 2) {
    ctx.beginPath();
    ctx.moveTo(s.points[0].x, s.points[0].y);
    ctx.lineTo(s.points[1].x, s.points[1].y);
    ctx.stroke();
  } else if (s.shape === 'circle' && s.points.length >= 1) {
    ctx.beginPath();
    ctx.arc(s.points[0].x, s.points[0].y, s.radius ?? 5, 0, Math.PI * 2);
    ctx.stroke();
  }
  ctx.restore();
}

/** Title block area on the folio, in mm. */
export const TITLE_BLOCK = { x: 230, y: 247, w: 178, h: 38 } as const;

function drawTitleBlock(
  ctx: CanvasRenderingContext2D,
  projectName: string,
  folio: { name: string; number: number; count: number },
  info: ProjectInfo | undefined
) {
  const { x, y, w, h } = TITLE_BLOCK;
  ctx.save();
  ctx.fillStyle = '#ffffff';
  ctx.fillRect(x, y, w, h);
  ctx.strokeStyle = INK;
  ctx.lineWidth = 0.5;
  ctx.setLineDash([]);
  ctx.strokeRect(x, y, w, h);
  ctx.strokeStyle = GREEN;
  ctx.lineWidth = 1.0;
  ctx.beginPath();
  ctx.moveTo(x, y);
  ctx.lineTo(x + w, y);
  ctx.stroke();
  ctx.strokeStyle = INK;
  ctx.lineWidth = 0.35;
  ctx.beginPath();
  ctx.moveTo(x, y + 11);
  ctx.lineTo(x + w, y + 11);
  ctx.moveTo(x, y + 23);
  ctx.lineTo(x + w, y + 23);
  ctx.moveTo(x + 156, y + 11);
  ctx.lineTo(x + 156, y + h);
  ctx.stroke();

  ctx.fillStyle = INK;
  ctx.textAlign = 'left';
  ctx.textBaseline = 'alphabetic';
  ctx.font = font(4.2, 700);
  const folioTitle = folio.name.length > 48 ? `${folio.name.slice(0, 45)}…` : folio.name;
  ctx.fillText(folioTitle, x + 4, y + 8.2);
  ctx.font = font(2.15, 500);
  const fit = (text: string, max: number) => {
    if (ctx.measureText(text).width <= max) return text;
    let cut = text;
    while (cut && ctx.measureText(`${cut}…`).width > max) cut = cut.slice(0, -1);
    return `${cut}…`;
  };
  ctx.fillText(fit(projectName, info?.client ? 88 : 148), x + 4, y + 18.5);
  if (info) {
    const cell = (label: string, value: string | undefined, cx: number, top: number, width: number) => {
      ctx.fillStyle = MUTED;
      ctx.font = font(1.6, 600);
      ctx.fillText(label, cx + 2, top + 3);
      ctx.fillStyle = INK;
      ctx.font = font(2.3, 600);
      ctx.fillText(fit(value ?? '', width - 4), cx + 2, top + 7.6);
    };
    if (info.client) cell('CLIENT', info.client, x + 96, y + 12.2, 60);
    ctx.beginPath();
    for (const cx of [44, 92, 128]) {
      ctx.moveTo(x + cx, y + 23);
      ctx.lineTo(x + cx, y + 33);
    }
    ctx.moveTo(x, y + 33);
    ctx.lineTo(x + 156, y + 33);
    ctx.stroke();
    cell('N° D’AFFAIRE', info.affair, x + 2, y + 23.6, 42);
    cell('DESSINÉ PAR', info.author, x + 44, y + 23.6, 48);
    cell('DATE', info.date, x + 92, y + 23.6, 36);
    cell('RÉVISION', info.revision, x + 128, y + 23.6, 28);
    ctx.fillStyle = MUTED;
    ctx.font = font(1.6, 500);
    ctx.fillText('LammeCAD · A3 · 420 × 297 mm · Échelle 1:1', x + 4, y + 36.2);
  } else {
    ctx.fillStyle = MUTED;
    ctx.font = font(1.85, 500);
    ctx.fillText('LammeCAD · Application en ligne', x + 4, y + 28.3);
    ctx.fillText('A3 · 420 × 297 mm · Échelle 1:1', x + 4, y + 33.7);
  }

  ctx.textAlign = 'center';
  ctx.fillStyle = GREEN;
  ctx.font = font(9, 700);
  ctx.font = font(folio.number > 9 ? 7 : 9, 700);
  ctx.fillText(String(folio.number), x + 167, y + 33.5);
  ctx.fillStyle = MUTED;
  ctx.font = font(1.6, 600);
  ctx.fillText(`FEUILLE / ${folio.count}`, x + 167, y + 16.2);
  ctx.restore();
}

function drawFrame(ctx: CanvasRenderingContext2D) {
  const m = FOLIO.margin;
  const inn = FOLIO.inner;
  const W = FOLIO.width;
  const H = FOLIO.height;
  ctx.save();
  ctx.strokeStyle = INK;
  ctx.lineWidth = 0.55;
  ctx.setLineDash([]);
  ctx.strokeRect(m, m, W - 2 * m, H - 2 * m);
  ctx.lineWidth = 0.35;
  ctx.strokeRect(inn, inn, W - 2 * inn, H - 2 * inn);

  const colW = (W - 2 * inn) / FOLIO.columns;
  ctx.font = font(1.9, 600);
  ctx.fillStyle = INK;
  ctx.textAlign = 'center';
  ctx.textBaseline = 'middle';
  for (let i = 0; i <= FOLIO.columns; i++) {
    const x = inn + i * colW;
    ctx.beginPath();
    ctx.moveTo(x, m);
    ctx.lineTo(x, inn);
    ctx.moveTo(x, H - inn);
    ctx.lineTo(x, H - m);
    ctx.stroke();
    if (i < FOLIO.columns) {
      const cx = inn + (i + 0.5) * colW;
      ctx.fillText(String(i + 1), cx, m + 1.15);
      ctx.fillText(String(i + 1), cx, H - m - 1.15);
    }
  }

  const rowH = (H - 2 * inn) / FOLIO.rows;
  for (let j = 0; j <= FOLIO.rows; j++) {
    const y = inn + j * rowH;
    ctx.beginPath();
    ctx.moveTo(m, y);
    ctx.lineTo(inn, y);
    ctx.moveTo(W - inn, y);
    ctx.lineTo(W - m, y);
    ctx.stroke();
    if (j < FOLIO.rows) {
      const cy = inn + (j + 0.5) * rowH;
      const label = String.fromCharCode(65 + j);
      ctx.fillText(label, m + 1.1, cy);
      ctx.fillText(label, W - m - 1.1, cy);
    }
  }
  ctx.restore();
}

function drawGrid(ctx: CanvasRenderingContext2D, zoom: number) {
  ctx.save();
  ctx.beginPath();
  ctx.rect(FOLIO.inner, FOLIO.inner, FOLIO.width - 2 * FOLIO.inner, FOLIO.height - 2 * FOLIO.inner);
  ctx.clip();
  ctx.lineWidth = 0.16;
  const showMinor = FOLIO.grid * zoom >= 5.5;
  const right = FOLIO.width - FOLIO.inner;
  const bottom = FOLIO.height - FOLIO.inner;

  // Minor lines: one path, one stroke.
  if (showMinor) {
    ctx.beginPath();
    for (let x = 15; x < right; x += FOLIO.grid) {
      if (x % 25 === 0) continue;
      ctx.moveTo(x, FOLIO.inner);
      ctx.lineTo(x, bottom);
    }
    for (let y = 15; y < bottom; y += FOLIO.grid) {
      if (y % 25 === 0) continue;
      ctx.moveTo(FOLIO.inner, y);
      ctx.lineTo(right, y);
    }
    ctx.strokeStyle = 'rgba(148,163,184,0.18)';
    ctx.stroke();
  }

  // Major lines every 25 mm: one path, one stroke.
  ctx.beginPath();
  const firstMajor = Math.ceil(15 / 25) * 25;
  for (let x = firstMajor; x < right; x += 25) {
    ctx.moveTo(x, FOLIO.inner);
    ctx.lineTo(x, bottom);
  }
  for (let y = firstMajor; y < bottom; y += 25) {
    ctx.moveTo(FOLIO.inner, y);
    ctx.lineTo(right, y);
  }
  ctx.strokeStyle = 'rgba(100,116,139,0.28)';
  ctx.stroke();
  ctx.restore();
}

function drawSelectionBox(ctx: CanvasRenderingContext2D, b: { minX: number; minY: number; maxX: number; maxY: number }, px: number) {
  const pad = 1.5;
  const x = b.minX - pad;
  const y = b.minY - pad;
  const w = b.maxX - b.minX + pad * 2;
  const h = b.maxY - b.minY + pad * 2;
  ctx.save();
  ctx.strokeStyle = ACCENT;
  ctx.lineWidth = Math.max(0.32, 1.15 * px);
  ctx.setLineDash([2.4, 1.6]);
  ctx.strokeRect(x, y, w, h);
  ctx.setLineDash([]);
  const hs = Math.max(1.2, 5.5 * px);
  ctx.fillStyle = '#ffffff';
  ctx.strokeStyle = ACCENT;
  ctx.lineWidth = Math.max(0.28, 1 * px);
  for (const [hx, hy] of [
    [x, y],
    [x + w, y],
    [x, y + h],
    [x + w, y + h],
    [x + w / 2, y],
    [x + w / 2, y + h],
    [x, y + h / 2],
    [x + w, y + h / 2]
  ]) {
    ctx.fillRect(hx - hs / 2, hy - hs / 2, hs, hs);
    ctx.strokeRect(hx - hs / 2, hy - hs / 2, hs, hs);
  }
  ctx.restore();
}

function drawHover(ctx: CanvasRenderingContext2D, e: Entity, symbolMap: Map<string, SymbolDef>, px: number) {
  const b = entityBounds(e, symbolMap);
  ctx.save();
  ctx.strokeStyle = 'rgba(37,99,235,0.55)';
  ctx.lineWidth = Math.max(0.32, 1.3 * px);
  ctx.setLineDash([2, 1.8]);
  if (e.kind === 'wire') {
    drawWirePath(ctx, e);
    ctx.stroke();
  } else {
    ctx.strokeRect(b.minX - 1.5, b.minY - 1.5, b.maxX - b.minX + 3, b.maxY - b.minY + 3);
  }
  ctx.restore();
}

function drawSelection(
  ctx: CanvasRenderingContext2D,
  e: Entity,
  symbolMap: Map<string, SymbolDef>,
  px: number
) {
  if (e.kind === 'wire') {
    const b = entityBounds(e, symbolMap);
    ctx.save();
    ctx.strokeStyle = ACCENT;
    ctx.lineWidth = Math.max(0.32, 1.1 * px);
    ctx.setLineDash([2.4, 1.6]);
    if (e.points.length >= 2) {
      ctx.strokeRect(b.minX - 1.5, b.minY - 1.5, b.maxX - b.minX + 3, b.maxY - b.minY + 3);
    }
    ctx.setLineDash([]);
    const hs = Math.max(1.1, 5 * px);
    ctx.fillStyle = '#ffffff';
    ctx.lineWidth = Math.max(0.28, 1 * px);
    for (const p of e.points) {
      ctx.fillRect(p.x - hs / 2, p.y - hs / 2, hs, hs);
      ctx.strokeRect(p.x - hs / 2, p.y - hs / 2, hs, hs);
    }
    ctx.restore();
  } else {
    drawSelectionBox(ctx, entityBounds(e, symbolMap), px);
  }
}

export function renderScene(ctx: CanvasRenderingContext2D, input: RenderInput) {
  const {
    project,
    symbolMap,
    camera,
    width,
    height,
    selectedIds,
    hoverId,
    highlightWireIds,
    highlightPinKeys,
    showGrid,
    showPins,
    ghost,
    wireDraft,
    wirePreview,
    wireCompanions,
    rectDraft,
    shapeDraft,
    marquee,
    snapPoint,
    junctions,
    crossRefs,
    folio,
    exportMode
  } = input;
  const zoom = camera.zoom;
  const px = 1 / zoom;
  const entities = project.entities;

  ctx.save();
  ctx.clearRect(0, 0, width, height);
  ctx.fillStyle = '#e9e6df';
  ctx.fillRect(0, 0, width, height);

  if (!exportMode) {
    const tl = worldToScreen({ x: 0, y: 0 }, camera);
    const br = worldToScreen({ x: FOLIO.width, y: FOLIO.height }, camera);
    ctx.save();
    ctx.shadowColor = 'rgba(40,32,24,0.22)';
    ctx.shadowBlur = 26;
    ctx.shadowOffsetY = 10;
    ctx.fillStyle = '#ffffff';
    ctx.fillRect(tl.x, tl.y, br.x - tl.x, br.y - tl.y);
    ctx.restore();
  }

  ctx.translate(-camera.x * zoom, -camera.y * zoom);
  ctx.scale(zoom, zoom);

  // Paper
  ctx.fillStyle = '#ffffff';
  ctx.fillRect(0, 0, FOLIO.width, FOLIO.height);
  if (showGrid) drawGrid(ctx, zoom);
  drawFrame(ctx);
  drawTitleBlock(ctx, project.name, folio ?? { name: 'Folio 1', number: 1, count: 1 }, project.info);

  // Net highlight under the entities
  if (highlightWireIds.size > 0) {
    for (const e of entities) {
      if (e.kind === 'wire' && highlightWireIds.has(e.id)) {
        drawWirePath(ctx, e);
        ctx.save();
        ctx.strokeStyle = 'rgba(245,158,11,0.42)';
        ctx.lineWidth = Math.max(3.6, 10 * px);
        ctx.lineJoin = 'round';
        ctx.lineCap = 'round';
        ctx.stroke();
        ctx.restore();
      }
    }
  }

  // Only draw what the window shows (the PNG export draws the whole folio).
  const view: Bounds | null = exportMode
    ? null
    : {
        minX: camera.x - 8,
        minY: camera.y - 8,
        maxX: camera.x + width / zoom + 8,
        maxY: camera.y + height / zoom + 8
      };
  const sorted = [...entities].sort((a, b) => a.z - b.z);
  let hoverEntity: Entity | null = null;
  for (const e of sorted) {
    if (view && !boundsIntersect(entityBounds(e, symbolMap), view)) continue;
    const selected = selectedIds.has(e.id);
    const hovered = hoverId === e.id;
    if (hovered) hoverEntity = e;
    if (e.kind === 'symbol') {
      const def = symbolMap.get(e.symbolKey);
      if (!def) {
        ctx.save();
        ctx.strokeStyle = PIN;
        ctx.lineWidth = Math.max(0.4, 1.2 * px);
        ctx.setLineDash([1.5, 1.2]);
        ctx.strokeRect(e.x - 5, e.y - 5, 10, 10);
        ctx.restore();
        continue;
      }
      drawSymbolBody(ctx, def, e.x, e.y, e.rotation, e.mirror, INK, px);
      const pins = getPins(e, def);
      const labelAll = zoom >= 2.0;
      for (const pin of pins) {
        drawPin(ctx, pin, px, showPins && labelAll, highlightPinKeys.has(pin.key));
      }
      if (e.tag) {
        const b = entityBounds(e, symbolMap);
        ctx.save();
        ctx.font = font(3.2, 700);
        ctx.fillStyle = INK;
        ctx.textAlign = 'right';
        ctx.textBaseline = 'bottom';
        ctx.fillText(e.tag, b.minX - 1.6, b.minY - 1.2);
        ctx.restore();
      }
      const refs = crossRefs?.get(e.id);
      if (refs && refs.length > 0) {
        const b = entityBounds(e, symbolMap);
        ctx.save();
        ctx.font = font(2.1, 600);
        ctx.fillStyle = GREEN;
        // Beside the bottom pin: under the symbol, the wire would run through the text.
        ctx.textAlign = 'left';
        ctx.textBaseline = 'top';
        refs.forEach((line, i) => ctx.fillText(line, b.maxX + 1.6, b.maxY - 4.6 + i * 2.6));
        ctx.restore();
      }
    } else if (e.kind === 'wire') {
      drawWire(ctx, e, px, zoom, selected, hovered, highlightWireIds.has(e.id));
    } else if (e.kind === 'text') {
      drawTextEntity(ctx, e);
    } else if (e.kind === 'shape') {
      drawShapeEntity(ctx, e, px);
    }
  }

  if (junctions && junctions.length > 0) {
    ctx.save();
    ctx.fillStyle = INK;
    const r = Math.max(0.75, 2.2 * px);
    for (const j of junctions) {
      ctx.beginPath();
      ctx.arc(j.x, j.y, r, 0, Math.PI * 2);
      ctx.fill();
    }
    ctx.restore();
  }

  if (hoverEntity && hoverId && !selectedIds.has(hoverId)) {
    drawHover(ctx, hoverEntity, symbolMap, px);
  }

  for (const e of entities) {
    if (selectedIds.has(e.id)) drawSelection(ctx, e, symbolMap, px);
  }

  // Ghost symbol
  if (ghost) {
    const body = {
      id: '',
      kind: 'symbol' as const,
      symbolKey: ghost.def.key,
      x: ghost.x,
      y: ghost.y,
      rotation: ghost.rotation,
      mirror: ghost.mirror,
      tag: '',
      z: 0
    };
    const b = entityBounds(body, symbolMap);
    ctx.save();
    ctx.globalAlpha = 0.6;
    drawSymbolBody(
      ctx,
      ghost.def,
      ghost.x,
      ghost.y,
      ghost.rotation,
      ghost.mirror,
      ACCENT,
      px,
      0.62
    );
    ctx.globalAlpha = 0.8;
    ctx.strokeStyle = ACCENT;
    ctx.lineWidth = Math.max(0.3, 1.1 * px);
    ctx.setLineDash([2, 1.6]);
    ctx.strokeRect(
      b.minX - 1.5,
      b.minY - 1.5,
      b.maxX - b.minX + 3,
      b.maxY - b.minY + 3
    );
    ctx.restore();
  }

  // Wire draft and preview
  if (wireDraft && wireDraft.length > 0) {
    ctx.save();
    ctx.strokeStyle = WIRE;
    ctx.fillStyle = WIRE;
    ctx.lineCap = 'round';
    ctx.lineJoin = 'round';
    ctx.lineWidth = Math.max(0.5, 1.35 * px);
    ctx.setLineDash([]);
    if (wireDraft.length >= 2) {
      ctx.beginPath();
      ctx.moveTo(wireDraft[0].x, wireDraft[0].y);
      for (let i = 1; i < wireDraft.length; i++) ctx.lineTo(wireDraft[i].x, wireDraft[i].y);
      ctx.stroke();
    }
    for (const p of wireDraft) {
      ctx.beginPath();
      ctx.arc(p.x, p.y, Math.max(0.8, 2 * px), 0, Math.PI * 2);
      ctx.fill();
    }
    if (wirePreview && wirePreview.length >= 2) {
      ctx.beginPath();
      ctx.moveTo(wirePreview[0].x, wirePreview[0].y);
      for (let i = 1; i < wirePreview.length; i++) ctx.lineTo(wirePreview[i].x, wirePreview[i].y);
      ctx.strokeStyle = 'rgba(31,47,191,0.65)';
      ctx.lineWidth = Math.max(0.5, 1.3 * px);
      ctx.setLineDash([2.6, 1.8]);
      ctx.stroke();
    }
    ctx.restore();
  }

  if (wireCompanions && wireCompanions.length > 0) {
    ctx.save();
    ctx.strokeStyle = 'rgba(31,47,191,0.45)';
    ctx.lineWidth = Math.max(0.5, 1.3 * px);
    ctx.setLineDash([2.6, 1.8]);
    for (const path of wireCompanions) {
      ctx.beginPath();
      path.forEach((p, i) => (i === 0 ? ctx.moveTo(p.x, p.y) : ctx.lineTo(p.x, p.y)));
      ctx.stroke();
    }
    ctx.restore();
  }

  // Snap indicator
  if (snapPoint) {
    ctx.save();
    ctx.strokeStyle = '#e11d48';
    ctx.lineWidth = Math.max(0.35, 1.2 * px);
    ctx.beginPath();
    ctx.arc(snapPoint.x, snapPoint.y, Math.max(1.2, 4 * px), 0, Math.PI * 2);
    ctx.stroke();
    ctx.beginPath();
    ctx.moveTo(snapPoint.x - 2, snapPoint.y);
    ctx.lineTo(snapPoint.x + 2, snapPoint.y);
    ctx.moveTo(snapPoint.x, snapPoint.y - 2);
    ctx.lineTo(snapPoint.x, snapPoint.y + 2);
    ctx.stroke();
    ctx.restore();
  }

  // Line / circle draft
  if (shapeDraft) {
    ctx.save();
    ctx.strokeStyle = ACCENT;
    ctx.lineWidth = Math.max(0.32, 1.15 * px);
    ctx.lineCap = 'round';
    ctx.setLineDash([2.4, 1.6]);
    if (shapeDraft.shape === 'line' && shapeDraft.points.length >= 2) {
      ctx.beginPath();
      ctx.moveTo(shapeDraft.points[0].x, shapeDraft.points[0].y);
      ctx.lineTo(shapeDraft.points[1].x, shapeDraft.points[1].y);
      ctx.stroke();
    } else if (shapeDraft.shape === 'circle' && shapeDraft.points.length >= 1) {
      ctx.beginPath();
      ctx.arc(shapeDraft.points[0].x, shapeDraft.points[0].y, shapeDraft.radius ?? 0, 0, Math.PI * 2);
      ctx.stroke();
    }
    ctx.restore();
  }

  // Rect draft / marquee
  for (const r of [rectDraft, marquee]) {
    if (!r) continue;
    const x = Math.min(r.x1, r.x2);
    const y = Math.min(r.y1, r.y2);
    const w = Math.abs(r.x2 - r.x1);
    const h = Math.abs(r.y2 - r.y1);
    ctx.save();
    ctx.fillStyle = 'rgba(37,99,235,0.08)';
    ctx.strokeStyle = ACCENT;
    ctx.lineWidth = Math.max(0.3, 1.1 * px);
    ctx.setLineDash([2.4, 1.6]);
    ctx.fillRect(x, y, w, h);
    ctx.strokeRect(x, y, w, h);
    ctx.restore();
  }

  ctx.restore();
}
