import { lazy, Suspense, useCallback, useDeferredValue, useEffect, useMemo, useRef, useState } from 'react';
import type { MouseEvent as ReactMouseEvent, PointerEvent as ReactPointerEvent } from 'react';
import type {
  Camera,
  Entity,
  Point,
  ProjectState,
  ShapeEntity,
  SymbolDef,
  SymbolEntity,
  TextEntity,
  Tool,
  WireEntity
} from './types';
import { FOLIO } from './types';
import {
  boundsIntersect,
  clamp,
  fitCamera,
  hitTest,
  moveEntity,
  nextZ,
  orthogonalPath,
  screenToWorld,
  snapToGrid,
  sortByZDesc,
  uid,
  zoomAt
} from './geometry';
import { allPins, entityBounds, nearestPin, nextTag } from './symbols';
import { linkAddresses, ProjectLinks } from './links';
import { autoNumber, computePotentials, NO_POTENTIALS, verify } from './potentials';
import { renderScene, TITLE_BLOCK } from './render';
import { createDemoProject, createEmptyProject, isDisposable } from './demo';
import {
  exportProjectJson,
  exportProjectPdf,
  exportProjectPng,
  importProjectFile,
  loadProject,
  saveProject,
  storedElsewhere,
  type SaveResult
} from './storage';
import { useHistory } from './useHistory';
import {
  addFolio,
  allFolios,
  crossReferences,
  findEntityFolio,
  folioAddress,
  folioCount,
  folioName,
  folioView,
  MAX_FOLIOS,
  mergeFolioView,
  moveFolio,
  removeFolio,
  renameFolio
} from './folios';
import {
  cutWires,
  findWireAttachments,
  followAttachedWires,
  followPins,
  parallelPath,
  pasteEntities,
  placeSymbol,
  slideWireSegment,
  WIRE_SETS,
  wireJunctions,
  wireSegmentAt,
  type WireAttachment
} from './editing';
import { insertBlock, type Block } from './blocks';
import { BlocksDialog, ListsDialog, TitleBlockDialog } from './Dialogs';
import {
  LESSON_BUTTON,
  lessonStep,
  setSimpleDisplay,
  simpleDisplay,
  welcomeWanted
} from './firstSteps';
import { Onboarding, type OnboardingMode } from './Onboarding';
import { SymbolLibrary } from './SymbolLibrary';
import { Inspector, type InspectorTab } from './Inspector';
import { Icon } from '../components/Icons';
import { Modal } from '../components/Modal';
import { ACCOUNTS_ENABLED } from '../config';
import { fetchIsPro, loadAccount, type CloudAccount } from '../account/cloud';

type DragState =
  | { type: 'pan'; lastX: number; lastY: number }
  | {
      type: 'move';
      startWorld: Point;
      original: ProjectState;
      selectedIds: Set<string>;
      moved: boolean;
      /** Unselected wires whose ends sit on a moving symbol's pins: they follow it. */
      attachments: WireAttachment[];
      originalWires: Map<string, WireEntity>;
      /** A wire dragged alone: the segment under the pointer slides, the ends stay connected. */
      slide: { wireId: string; segment: number } | null;
    }
  | { type: 'pinch'; startDist: number; startZoom: number; anchor: Point }
  | { type: 'tap'; startX: number; startY: number; world: Point; shiftKey: boolean }
  | { type: 'marquee'; startWorld: Point; additive: boolean }
  | { type: 'rect'; startWorld: Point }
  | { type: 'line'; startWorld: Point }
  | { type: 'circle'; startWorld: Point };

const TOOL_LABELS: Record<Tool, string> = {
  select: 'Sélection',
  symbol: 'Symbole',
  wire: 'Fil',
  text: 'Texte',
  rect: 'Rectangle',
  line: 'Ligne',
  circle: 'Cercle',
  pan: 'Main'
};

const TOOL_ICONS: Record<
  Tool,
  'cursor' | 'symbol' | 'wire' | 'text' | 'rect' | 'line' | 'circle' | 'hand'
> = {
  select: 'cursor',
  symbol: 'symbol',
  wire: 'wire',
  text: 'text',
  rect: 'rect',
  line: 'line',
  circle: 'circle',
  pan: 'hand'
};

/** Pick and snap radius in screen pixels: a finger needs more room than a mouse. */
const PICK_PX = { mouse: 5, touch: 14 } as const;
const SNAP_PX = { mouse: 6, touch: 16 } as const;

const TOOLS: Tool[] = ['select', 'symbol', 'wire', 'text', 'rect', 'line', 'circle', 'pan'];

/** Tools of the simple display: enough for a whole control circuit. */
const SIMPLE_TOOLS: Tool[] = ['select', 'symbol', 'wire', 'text'];

/** Project name field: edits stay local until blur or Enter, so undo history stays clean. */
function ProjectNameInput({ name, onCommit }: { name: string; onCommit: (name: string) => void }) {
  const [draft, setDraft] = useState(name);
  useEffect(() => setDraft(name), [name]);
  return (
    <input
      value={draft}
      onChange={(e) => setDraft(e.target.value)}
      onBlur={() => {
        const next = draft.trim();
        if (next && next !== name) onCommit(next);
        else setDraft(name);
      }}
      onKeyDown={(e) => {
        if (e.key === 'Enter') e.currentTarget.blur();
      }}
      aria-label="Nom du projet"
      maxLength={100}
    />
  );
}

const AccountPanel = lazy(() => import('../account/AccountPanel').then((m) => ({ default: m.AccountPanel })));

export function CadStudio({ fullscreen = false }: { fullscreen?: boolean } = {}) {
  const [symbols, setSymbols] = useState<SymbolDef[]>([]);
  const [symbolMap, setSymbolMap] = useState<Map<string, SymbolDef>>(new Map());
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let alive = true;
    fetch('/symbols.json')
      .then((r) => {
        if (!r.ok) throw new Error('La bibliothèque de symboles ne répond pas.');
        return r.json();
      })
      .then((data: { symbols?: SymbolDef[] }) => {
        if (!alive) return;
        const list = Array.isArray(data.symbols) ? data.symbols : [];
        setSymbols(list);
        setSymbolMap(new Map(list.map((s) => [s.key, s])));
      })
      .catch((e: unknown) => {
        if (alive) setError(e instanceof Error ? e.message : 'Chargement impossible.');
      });
    return () => {
      alive = false;
    };
  }, []);

  if (error) {
    return (
      <div className="cad-loading cad-error">
        <strong>Atelier indisponible</strong>
        <span>{error}</span>
      </div>
    );
  }
  if (symbols.length === 0) {
    return (
      <div className={`cad-shell cad-skeleton ${fullscreen ? 'cad-shell--full' : ''}`} role="status">
        <span className="sr-only">Chargement de la bibliothèque de symboles…</span>
        <div className="cad-topbar">
          <i />
        </div>
        <div className="cad-body">
          <div className="cad-panel cad-library">
            {Array.from({ length: 9 }, (_, i) => (
              <i key={i} />
            ))}
          </div>
          <div className="cad-stage">
            <div className="cad-toolbar">
              <i />
            </div>
            <div className="cad-canvas-wrap">
              <i />
            </div>
          </div>
          <div className="cad-panel cad-inspector">
            {Array.from({ length: 4 }, (_, i) => (
              <i key={i} />
            ))}
          </div>
        </div>
      </div>
    );
  }
  return <CadWorkspace symbols={symbols} symbolMap={symbolMap} fullscreen={fullscreen} />;
}

function CadWorkspace({
  symbols,
  symbolMap,
  fullscreen
}: {
  symbols: SymbolDef[];
  symbolMap: Map<string, SymbolDef>;
  fullscreen: boolean;
}) {
  const initialProject = useMemo(() => loadProject() ?? createDemoProject(symbolMap), [symbolMap]);
  const {
    state: stored,
    setState: setStored,
    commit: commitStoredRaw,
    commitTransient: commitTransientStored,
    undo,
    redo,
    canUndo,
    canRedo
  } = useHistory<ProjectState>(initialProject);

  // The workshop edits one folio at a time: `project` is a view of the stored project whose
  // entities are those of the active folio, and every edit is written back into that folio.
  const [activeFolioRaw, setActiveFolio] = useState(0);
  // Read mode (site visit, review): navigation and cross-references only, every edit is refused.
  const [readOnly, setReadOnly] = useState(false);
  const readOnlyRef = useRef(false);
  readOnlyRef.current = readOnly;
  const commitStored = useCallback(
    (next: ProjectState) => {
      if (!readOnlyRef.current) commitStoredRaw(next);
    },
    [commitStoredRaw]
  );
  // Phone layout: library and inspector open as sheets over the folio, one at a time.
  const [mobilePanel, setMobilePanel] = useState<'library' | 'inspector' | null>(null);
  const folioTotal = folioCount(stored);
  const activeFolio = Math.min(activeFolioRaw, folioTotal - 1);
  const project = useMemo(() => folioView(stored, activeFolio), [stored, activeFolio]);
  const commit = useCallback(
    (view: ProjectState) => commitStored(mergeFolioView(stored, activeFolio, view)),
    [commitStored, stored, activeFolio]
  );
  const commitTransient = useCallback(
    (originalView: ProjectState) => commitTransientStored(mergeFolioView(stored, activeFolio, originalView)),
    [commitTransientStored, stored, activeFolio]
  );
  const setProject = useCallback(
    (updater: (prev: ProjectState) => ProjectState) =>
      setStored((prev) => mergeFolioView(prev, activeFolio, updater(folioView(prev, activeFolio)))),
    [setStored, activeFolio]
  );
  // Tags stay unique over the whole project, not only the folio on screen.
  const otherFolioEntities = useMemo(
    () => allFolios(stored).flatMap((f, i) => (i === activeFolio ? [] : f.entities)),
    [stored, activeFolio]
  );

  // Links aside, potentials of different folios are different: their wire numbers must not repeat.
  const otherFolioNumbers = useMemo(
    () => otherFolioEntities.flatMap((e) => (e.kind === 'wire' && e.number ? [e.number.trim()] : [])),
    [otherFolioEntities]
  );

  // Zero until measured: the first fit must use the real size, not a guess.
  const [size, setSize] = useState({ w: 0, h: 0 });
  const [camera, setCamera] = useState<Camera>({ x: 0, y: 0, zoom: 2 });
  const [selectedIds, setSelectedIds] = useState<Set<string>>(new Set());
  const [hoverId, setHoverId] = useState<string | null>(null);
  const [tool, setTool] = useState<Tool>('select');
  const [activeSymbolKey, setActiveSymbolKey] = useState<string | null>(null);
  // Tag imposed on the contacts placed from their coil; it lasts as long as the symbol tool.
  const [linkTag, setLinkTag] = useState<string | null>(null);
  useEffect(() => {
    if (tool !== 'symbol') setLinkTag(null);
  }, [tool]);
  const [chosenSet, setWireSet] = useState<(typeof WIRE_SETS)[number]>(WIRE_SETS[0]);
  const [dialog, setDialog] = useState<'title' | 'blocks' | 'lists' | null>(null);
  const [rotation, setRotation] = useState(0);
  const [mirror, setMirror] = useState(false);
  const [showGrid, setShowGrid] = useState(true);
  const [showPins, setShowPins] = useState(true);
  const [snap, setSnap] = useState(true);
  const [cursorWorld, setCursorWorld] = useState<Point | null>(null);
  const [shiftDown, setShiftDown] = useState(false);
  const [wireDraft, setWireDraft] = useState<Point[]>([]);
  const [rectDraft, setRectDraft] = useState<{ x1: number; y1: number; x2: number; y2: number } | null>(null);
  const [shapeDraft, setShapeDraft] = useState<ShapeEntity | null>(null);
  const [guideMode, setGuideMode] = useState<OnboardingMode>(() => (welcomeWanted() ? 'welcome' : null));
  const [exported, setExported] = useState(false);
  const [simple, setSimple] = useState(simpleDisplay);
  // The choice of conductors is hidden in the simple display: one wire at a time there.
  const wireSet = simple ? WIRE_SETS[0] : chosenSet;
  const [marquee, setMarquee] = useState<{ x1: number; y1: number; x2: number; y2: number } | null>(null);
  const [inspectorTab, setInspectorTab] = useState<InspectorTab>('props');
  const [highlightNet, setHighlightNet] = useState<number | null>(null);
  // `undoOf`: project produced by the action. « Annuler » is offered only while nothing else changed.
  const [toast, setToast] = useState<{ message: string; undoOf?: ProjectState } | null>(null);
  const [moreOpen, setMoreOpen] = useState(false);
  const [pdfProgress, setPdfProgress] = useState<{ done: number; total: number } | null>(null);
  const [helpOpen, setHelpOpen] = useState(false);
  const [accountOpen, setAccountOpen] = useState(false);
  const [saveState, setSaveState] = useState<SaveResult>('saved');
  // Replacement of the whole project waiting for the user's confirmation.
  const [pendingReplace, setPendingReplace] = useState<(() => void) | null>(null);
  const [spaceDown, setSpaceDown] = useState(false);
  const [isPro, setIsPro] = useState(false);
  // Last pointer was a finger: bigger pick and snap radius, taps instead of clicks.
  const [touchMode, setTouchMode] = useState(false);
  const [renamingFolio, setRenamingFolio] = useState<number | null>(null);
  // While symbols are dragged, the electrical analysis keeps the state from before the drag.
  const [movingSnapshot, setMovingSnapshot] = useState<Entity[] | null>(null);

  // The plan always comes from the server; without an answer the workshop stays on the free plan.
  const planRequest = useRef(0);
  const refreshPlan = useCallback((account: CloudAccount | null) => {
    const id = ++planRequest.current;
    const apply = (pro: boolean) => {
      if (id !== planRequest.current) return;
      setIsPro(pro);
      if (!pro) setHighlightNet(null);
    };
    if (!account || !ACCOUNTS_ENABLED) apply(false);
    else fetchIsPro(account.token).then(apply, () => apply(false));
  }, []);
  useEffect(() => refreshPlan(loadAccount()), [refreshPlan]);

  // Phone menu « Plus »: a tap elsewhere or Escape closes it.
  useEffect(() => {
    if (!moreOpen) return;
    const onDown = (e: PointerEvent) => {
      if (!(e.target as HTMLElement).closest('.cad-top-actions')) setMoreOpen(false);
    };
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') setMoreOpen(false);
    };
    window.addEventListener('pointerdown', onDown);
    window.addEventListener('keydown', onKey);
    return () => {
      window.removeEventListener('pointerdown', onDown);
      window.removeEventListener('keydown', onKey);
    };
  }, [moreOpen]);

  const shellRef = useRef<HTMLDivElement>(null);
  const wrapRef = useRef<HTMLDivElement>(null);
  const canvasRef = useRef<HTMLCanvasElement>(null);
  const fileInputRef = useRef<HTMLInputElement>(null);
  const librarySearchRef = useRef<HTMLInputElement>(null);
  const dragRef = useRef<DragState | null>(null);
  const spaceRef = useRef(false);
  const hoveringCanvasRef = useRef(false);
  const fittedRef = useRef(false);
  const touchPointsRef = useRef(new Map<number, { x: number; y: number }>());
  const clipboardRef = useRef<Entity[]>([]);
  const projectRef = useRef(project);
  projectRef.current = project;
  const storedRef = useRef(stored);
  storedRef.current = stored;

  const showToast = useCallback((message: string, undoOf?: ProjectState) => setToast({ message, undoOf }), []);
  useEffect(() => {
    if (!toast) return;
    const t = setTimeout(() => setToast(null), toast.undoOf ? 6000 : 2600);
    return () => clearTimeout(t);
  }, [toast]);

  // Debounced autosave: dragging and typing no longer write to localStorage on every frame.
  // An untouched project is not written, so a tab that is only open never replaces another's work.
  const lastSavedRef = useRef(initialProject);
  const persist = useCallback((next: ProjectState, overwrite = false) => {
    if (!overwrite && next === lastSavedRef.current) return;
    const result = saveProject(next, overwrite);
    if (result === 'saved') lastSavedRef.current = next;
    setSaveState(result);
  }, []);
  useEffect(() => {
    const id = window.setTimeout(() => persist(stored), 350);
    return () => window.clearTimeout(id);
  }, [stored, persist]);
  useEffect(() => {
    const flush = () => persist(storedRef.current);
    const onStorage = () => {
      if (storedElsewhere()) setSaveState('conflict');
    };
    window.addEventListener('pagehide', flush);
    window.addEventListener('storage', onStorage);
    return () => {
      window.removeEventListener('pagehide', flush);
      window.removeEventListener('storage', onStorage);
      flush();
    };
  }, [persist]);

  useEffect(() => {
    const el = wrapRef.current;
    if (!el) return;
    const update = () => {
      const r = el.getBoundingClientRect();
      setSize({ w: Math.max(1, Math.round(r.width)), h: Math.max(1, Math.round(r.height)) });
    };
    update();
    const ro = new ResizeObserver(update);
    ro.observe(el);
    return () => ro.disconnect();
  }, []);

  const fitView = useCallback(() => {
    if (size.w > 10 && size.h > 10) setCamera(fitCamera(size.w, size.h));
  }, [size]);

  useEffect(() => {
    if (size.w > 20 && size.h > 20 && !fittedRef.current) {
      fittedRef.current = true;
      setCamera(fitCamera(size.w, size.h));
    }
  }, [size]);

  // A conductor that goes on through a link keeps its number on every folio.
  const linkedNumbers = useMemo(
    () => (isPro ? new ProjectLinks(stored, symbolMap).linkNumbers() : new Map<string, string>()),
    [isPro, stored, symbolMap]
  );

  // Potentials, checks and junctions are recomputed off the urgent path: React renders the
  // drawing first and catches up with the analysis when it has time.
  const analysisEntities = useDeferredValue(movingSnapshot ?? project.entities);
  const potentials = useMemo(
    () => (isPro ? computePotentials(analysisEntities, symbolMap, otherFolioNumbers, linkedNumbers) : NO_POTENTIALS),
    [isPro, analysisEntities, symbolMap, otherFolioNumbers, linkedNumbers]
  );
  const issues = useMemo(
    () => (isPro ? verify(analysisEntities, symbolMap, potentials) : []),
    [isPro, analysisEntities, symbolMap, potentials]
  );
  const deferredEntities = useDeferredValue(project.entities);
  const junctions = useMemo(() => wireJunctions(deferredEntities), [deferredEntities]);
  const deferredStored = useDeferredValue(stored);
  const crossRefs = useMemo(
    () => new Map([...crossReferences(deferredStored, symbolMap), ...linkAddresses(deferredStored, symbolMap)]),
    [deferredStored, symbolMap]
  );
  const pickPx = touchMode ? PICK_PX.touch : PICK_PX.mouse;
  const snapPx = touchMode ? SNAP_PX.touch : SNAP_PX.mouse;

  // Pins and z-order are shared by snapping, hit-testing and the inspector.
  const pins = useMemo(() => allPins(project.entities, symbolMap), [project.entities, symbolMap]);
  const sortedDesc = useMemo(() => sortByZDesc(project.entities), [project.entities]);

  const selectedEntities = useMemo(
    () => project.entities.filter((e) => selectedIds.has(e.id)),
    [project.entities, selectedIds]
  );
  const selectedEntity = selectedEntities.length === 1 ? selectedEntities[0] : null;
  const activeDef = activeSymbolKey ? symbolMap.get(activeSymbolKey) ?? null : null;

  const highlightWireIds = useMemo(
    () => new Set(highlightNet !== null ? potentials.nets[highlightNet]?.wires ?? [] : []),
    [highlightNet, potentials]
  );
  const highlightPinKeys = useMemo(
    () => new Set(highlightNet !== null ? (potentials.nets[highlightNet]?.pins ?? []).map((p) => p.key) : []),
    [highlightNet, potentials]
  );

  const wireSnapPoint = useMemo(() => {
    if (tool !== 'wire' || !cursorWorld) return null;
    const near = nearestPin(pins, cursorWorld, snapPx / camera.zoom);
    if (near) return { x: near.x, y: near.y };
    return snap ? snapToGrid(cursorWorld) : cursorWorld;
  }, [tool, cursorWorld, pins, camera.zoom, snap, snapPx]);

  const symbolNearPin = useMemo(() => {
    if (tool !== 'symbol' || !cursorWorld) return null;
    return nearestPin(pins, cursorWorld, snapPx / camera.zoom);
  }, [tool, cursorWorld, pins, camera.zoom, snapPx]);

  const ghost = useMemo(() => {
    if (tool !== 'symbol' || !activeDef || !cursorWorld) return null;
    const place = placeSymbol(
      activeDef,
      cursorWorld,
      rotation,
      mirror,
      project.entities,
      pins,
      snap,
      snapPx / camera.zoom
    );
    return { def: activeDef, ...place };
  }, [tool, activeDef, cursorWorld, project.entities, pins, camera.zoom, snapPx, snap, rotation, mirror]);

  const wirePreview = useMemo(() => {
    if (tool !== 'wire' || wireDraft.length === 0 || !wireSnapPoint) return null;
    return orthogonalPath(wireDraft[wireDraft.length - 1], wireSnapPoint, shiftDown);
  }, [tool, wireDraft, wireSnapPoint, shiftDown]);

  const wireCompanions = useMemo(() => {
    if (tool !== 'wire' || wireSet.classes.length < 2 || wireDraft.length === 0) return [];
    const path = [...wireDraft, ...(wirePreview?.slice(1) ?? [])];
    if (path.length < 2) return [];
    return wireSet.classes.slice(1).map((_, i) => parallelPath(path, (i + 1) * 10));
  }, [tool, wireSet, wireDraft, wirePreview]);

  const snapIndicator = useMemo(() => {
    if (tool === 'wire') return wireSnapPoint;
    if (tool === 'symbol' && symbolNearPin) return { x: symbolNearPin.x, y: symbolNearPin.y };
    return null;
  }, [tool, wireSnapPoint, symbolNearPin]);

  // While the view is dragged, one picture larger than the window slides under it: nothing is
  // drawn again until its edge comes into sight.
  const panCacheRef = useRef<{ canvas: HTMLCanvasElement; key: unknown[]; camera: Camera } | null>(null);

  // Main canvas render, at most once per display frame however many updates arrive.
  useEffect(() => {
    const canvas = canvasRef.current;
    if (!canvas) return;
    const frame = requestAnimationFrame(() => {
      const dpr = Math.min(window.devicePixelRatio || 1, 2);
      const cw = Math.max(1, Math.round(size.w * dpr));
      const ch = Math.max(1, Math.round(size.h * dpr));
      // Resizing clears the canvas and reallocates its backing store, so only touch it on change.
      if (canvas.width !== cw) canvas.width = cw;
      if (canvas.height !== ch) canvas.height = ch;
      const ctx = canvas.getContext('2d');
      if (!ctx) return;
      const draw = (target: CanvasRenderingContext2D, view: Camera, width: number, height: number) => {
        target.setTransform(dpr, 0, 0, dpr, 0, 0);
        renderScene(target, {
          project,
          symbolMap,
          camera: view,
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
          snapPoint: snapIndicator,
          junctions,
          crossRefs,
          folio: { name: folioName(stored, activeFolio), number: activeFolio + 1, count: folioTotal }
        });
      };
      if (dragRef.current?.type !== 'pan') {
        panCacheRef.current = null;
        draw(ctx, camera, size.w, size.h);
        return;
      }
      const mx = Math.round(size.w / 3);
      const my = Math.round(size.h / 3);
      // Everything the picture depends on, except where the view is.
      const key = [project, camera.zoom, size, dpr, selectedIds, hoverId, highlightWireIds, highlightPinKeys, showGrid, showPins, ghost, wireDraft, wirePreview, junctions, crossRefs, stored, activeFolio];
      let cache = panCacheRef.current;
      const shift = (c: Camera) => ({ x: (camera.x - c.x) * camera.zoom, y: (camera.y - c.y) * camera.zoom });
      const usable =
        cache !== null &&
        cache.key.every((v, i) => v === key[i]) &&
        Math.abs(shift(cache.camera).x) <= mx &&
        Math.abs(shift(cache.camera).y) <= my;
      if (!cache || !usable) {
        const picture = cache?.canvas ?? document.createElement('canvas');
        const pw = Math.round((size.w + 2 * mx) * dpr);
        const ph = Math.round((size.h + 2 * my) * dpr);
        if (picture.width !== pw) picture.width = pw;
        if (picture.height !== ph) picture.height = ph;
        const pictureCtx = picture.getContext('2d');
        if (!pictureCtx) {
          draw(ctx, camera, size.w, size.h);
          return;
        }
        const view = { zoom: camera.zoom, x: camera.x - mx / camera.zoom, y: camera.y - my / camera.zoom };
        draw(pictureCtx, view, size.w + 2 * mx, size.h + 2 * my);
        cache = { canvas: picture, key, camera };
        panCacheRef.current = cache;
      }
      const s = shift(cache.camera);
      ctx.setTransform(1, 0, 0, 1, 0, 0);
      ctx.drawImage(cache.canvas, -Math.round((mx + s.x) * dpr), -Math.round((my + s.y) * dpr));
    });
    return () => cancelAnimationFrame(frame);
  }, [
    project,
    symbolMap,
    camera,
    size,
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
    snapIndicator,
    junctions,
    crossRefs,
    stored,
    activeFolio,
    folioTotal
  ]);

  // Wheel zoom needs a non-passive listener to prevent page scroll over the canvas.
  useEffect(() => {
    const canvas = canvasRef.current;
    if (!canvas) return;
    const onWheel = (e: WheelEvent) => {
      e.preventDefault();
      const rect = canvas.getBoundingClientRect();
      const sx = e.clientX - rect.left;
      const sy = e.clientY - rect.top;
      const factor = Math.exp(-e.deltaY * 0.0015);
      setCamera((prev) => zoomAt(prev, sx, sy, factor));
    };
    canvas.addEventListener('wheel', onWheel, { passive: false });
    return () => canvas.removeEventListener('wheel', onWheel);
  }, []);

  const getCanvasPoint = (e: ReactPointerEvent<HTMLCanvasElement>) => {
    const canvas = canvasRef.current;
    if (!canvas) return { sx: 0, sy: 0, world: { x: 0, y: 0 } };
    const rect = canvas.getBoundingClientRect();
    const sx = e.clientX - rect.left;
    const sy = e.clientY - rect.top;
    return { sx, sy, world: screenToWorld(sx, sy, camera) };
  };

  const snapForWire = useCallback(
    (world: Point) => {
      const near = nearestPin(pins, world, snapPx / camera.zoom);
      if (near) return { x: near.x, y: near.y };
      return snap ? snapToGrid(world) : world;
    },
    [pins, camera.zoom, snap, snapPx]
  );

  const finishWire = useCallback((path: Point[] = wireDraft) => {
    if (path.length < 2) {
      setWireDraft([]);
      return;
    }
    const points = path.filter(
      (p, i, arr) => i === 0 || Math.hypot(p.x - arr[i - 1].x, p.y - arr[i - 1].y) > 0.01
    );
    if (points.length < 2) {
      setWireDraft([]);
      return;
    }
    const z = nextZ(project.entities);
    const added = wireSet.classes.map(
      (wireClass, i): WireEntity => ({
        id: uid(),
        kind: 'wire',
        points: i === 0 ? points : parallelPath(points, i * 10),
        wireClass,
        z: z + i
      })
    );
    const withWire = [...project.entities, ...added];
    const nextEntities = isPro ? autoNumber(withWire, symbolMap, otherFolioNumbers, linkedNumbers) : withWire;
    commit({ ...project, entities: nextEntities });
    setWireDraft([]);
    const what = added.length > 1 ? `${added.length} fils ajoutés` : 'Fil ajouté';
    showToast(isPro ? `${what}, numérotation par potentiel` : what);
  }, [wireDraft, wireSet, project, symbolMap, otherFolioNumbers, linkedNumbers, isPro, commit, showToast]);

  // Automatic tagging is a Pro feature: the free plan only gets the letter, to complete by hand.
  const newTag = useCallback(
    (def: SymbolDef, entities: Entity[]) =>
      isPro ? nextTag(def, [...otherFolioEntities, ...entities]) : `${(def.functionLetter || 'A').toUpperCase()}?`,
    [isPro, otherFolioEntities]
  );

  const deleteSelected = useCallback(() => {
    if (selectedIds.size === 0) return;
    const view = { ...project, entities: project.entities.filter((e) => !selectedIds.has(e.id)) };
    const next = mergeFolioView(stored, activeFolio, view);
    commitStored(next);
    setSelectedIds(new Set());
    setHighlightNet(null);
    showToast('Sélection supprimée', next);
  }, [selectedIds, project, stored, activeFolio, commitStored, showToast]);

  const placeCopies = useCallback(
    (source: Entity[], offset: Point) => {
      const copies = pasteEntities(source, project.entities, offset, nextZ(project.entities), (sym, placed) => {
        const def = symbolMap.get(sym.symbolKey);
        return def ? newTag(def, placed) : sym.tag;
      });
      commit({ ...project, entities: [...project.entities, ...copies] });
      setSelectedIds(new Set(copies.map((c) => c.id)));
      return copies;
    },
    [project, symbolMap, newTag, commit]
  );

  const duplicateSelected = useCallback(() => {
    const selected = project.entities.filter((e) => selectedIds.has(e.id));
    if (selected.length === 0) return;
    placeCopies(selected, { x: 10, y: 10 });
    showToast('Sélection dupliquée');
  }, [selectedIds, project, placeCopies, showToast]);

  const copySelected = useCallback(() => {
    const selected = project.entities.filter((e) => selectedIds.has(e.id));
    if (selected.length === 0) return;
    clipboardRef.current = selected;
    showToast(`${selected.length} objet${selected.length > 1 ? 's' : ''} copié${selected.length > 1 ? 's' : ''}`);
  }, [selectedIds, project, showToast]);

  const pasteClipboard = useCallback(() => {
    if (clipboardRef.current.length === 0) return;
    // Each paste lands 10 mm further, so repeated pastes do not stack on top of each other.
    clipboardRef.current = placeCopies(clipboardRef.current, { x: 10, y: 10 });
    setTool('select');
    showToast('Collé');
  }, [placeCopies, showToast]);

  /** Moves the selection by (dx, dy) mm; wires attached to moved symbols follow. */
  const nudgeSelected = useCallback(
    (dx: number, dy: number) => {
      if (selectedIds.size === 0) return;
      const attachments = findWireAttachments(project.entities, selectedIds, symbolMap);
      const originalWires = new Map<string, WireEntity>();
      for (const e of project.entities) if (e.kind === 'wire') originalWires.set(e.id, e);
      const deltas = new Map<string, Point>();
      const moved = project.entities.map((e) => {
        if (!selectedIds.has(e.id)) return e;
        if (e.kind === 'symbol') deltas.set(e.id, { x: dx, y: dy });
        return moveEntity(e, dx, dy, false);
      });
      commit({ ...project, entities: followAttachedWires(moved, originalWires, attachments, deltas) });
    },
    [selectedIds, project, symbolMap, commit]
  );

  const rotateSelected = useCallback(() => {
    if (!project.entities.some((e) => selectedIds.has(e.id) && e.kind === 'symbol')) return;
    const next = project.entities.map((e) =>
      selectedIds.has(e.id) && e.kind === 'symbol'
        ? { ...e, rotation: (((e.rotation || 0) + 90) % 360 + 360) % 360 }
        : e
    );
    commit({ ...project, entities: followPins(project.entities, next, selectedIds, symbolMap) });
  }, [selectedIds, project, symbolMap, commit]);

  const mirrorSelected = useCallback(() => {
    if (!project.entities.some((e) => selectedIds.has(e.id) && e.kind === 'symbol')) return;
    const next = project.entities.map((e) =>
      selectedIds.has(e.id) && e.kind === 'symbol' ? { ...e, mirror: !e.mirror } : e
    );
    commit({ ...project, entities: followPins(project.entities, next, selectedIds, symbolMap) });
  }, [selectedIds, project, symbolMap, commit]);

  const updateSelected = useCallback(
    (patch: Record<string, unknown>) => {
      if (!selectedEntity) return;
      const updated = { ...selectedEntity, ...patch } as Entity;
      const next = project.entities.map((e) => (e.id === selectedEntity.id ? updated : e));
      // Position, rotation and mirror typed in the inspector: the wires stay on the pins.
      commit({
        ...project,
        entities: followPins(project.entities, next, new Set([selectedEntity.id]), symbolMap)
      });
    },
    [selectedEntity, project, symbolMap, commit]
  );

  const autoNumberAll = useCallback(() => {
    if (!isPro) {
      setInspectorTab('nets');
      return;
    }
    if (!project.entities.some((e) => e.kind === 'wire')) {
      showToast('Aucun fil à numéroter');
      return;
    }
    const numbered = autoNumber(project.entities, symbolMap, otherFolioNumbers, linkedNumbers);
    if (numbered.every((e, i) => e === project.entities[i])) {
      showToast('Tous les fils ont déjà un numéro');
      return;
    }
    commit({ ...project, entities: numbered });
    showToast('Fils sans numéro numérotés par potentiel');
  }, [isPro, project, symbolMap, otherFolioNumbers, linkedNumbers, commit, showToast]);

  // Folios: switching keeps the view, clears what belongs to the folio left behind.
  const clearTransient = useCallback(() => {
    setSelectedIds(new Set());
    setWireDraft([]);
    setRectDraft(null);
    setShapeDraft(null);
    setMarquee(null);
    setHighlightNet(null);
    setHoverId(null);
  }, []);

  const goToFolio = useCallback(
    (index: number) => {
      if (index < 0 || index >= folioTotal || index === activeFolio) return;
      clearTransient();
      setActiveFolio(index);
    },
    [folioTotal, activeFolio, clearTransient]
  );

  const handleAddFolio = useCallback(() => {
    if (folioTotal >= MAX_FOLIOS) {
      showToast(`${MAX_FOLIOS} folios au maximum dans l’atelier en ligne`);
      return;
    }
    const { project: next, index } = addFolio(stored, activeFolio);
    commitStored(next);
    clearTransient();
    setActiveFolio(index);
    showToast(`${folioName(next, index)} ajouté`);
  }, [folioTotal, stored, activeFolio, commitStored, clearTransient, showToast]);

  const handleRemoveFolio = useCallback(() => {
    if (folioTotal <= 1) return;
    const name = folioName(stored, activeFolio);
    const next = removeFolio(stored, activeFolio);
    commitStored(next);
    clearTransient();
    setActiveFolio(Math.max(0, activeFolio - 1));
    showToast(`${name} supprimé`, next);
  }, [folioTotal, stored, activeFolio, commitStored, clearTransient, showToast]);

  const handleMoveFolio = useCallback(
    (direction: -1 | 1) => {
      const to = activeFolio + direction;
      if (to < 0 || to >= folioTotal) return;
      commitStored(moveFolio(stored, activeFolio, to));
      setActiveFolio(to);
    },
    [activeFolio, folioTotal, stored, commitStored]
  );

  const handleRenameFolio = useCallback(
    (index: number, name: string) => {
      const next = name.trim();
      if (!next || next === folioName(stored, index)) return;
      commitStored(renameFolio(stored, index, next));
    },
    [stored, commitStored]
  );

  /** Opens the folio of an entity, selects it and centres the view on it (cross-references). */
  const goToEntity = useCallback(
    (id: string) => {
      const index = findEntityFolio(stored, id);
      if (index < 0) return;
      const entity = folioView(stored, index).entities.find((e) => e.id === id);
      if (!entity) return;
      clearTransient();
      setActiveFolio(index);
      setSelectedIds(new Set([id]));
      setTool('select');
      setInspectorTab('props');
      const b = entityBounds(entity, symbolMap);
      setCamera((prev) => ({
        ...prev,
        x: (b.minX + b.maxX) / 2 - size.w / (2 * prev.zoom),
        y: (b.minY + b.maxY) / 2 - size.h / (2 * prev.zoom)
      }));
    },
    [stored, symbolMap, size, clearTransient]
  );


  // Same tag elsewhere in the project, for the inspector's cross-reference list.
  const crossLinks = useMemo(() => {
    if (selectedEntities.length !== 1) return [];
    const sel = selectedEntities[0];
    if (sel.kind !== 'symbol' || !sel.tag.trim() || sel.tag.endsWith('?')) return [];
    const links: { id: string; label: string; address: string }[] = [];
    allFolios(stored).forEach((folio, index) => {
      for (const e of folio.entities) {
        if (e.kind !== 'symbol' || e.id === sel.id || e.tag !== sel.tag) continue;
        links.push({
          id: e.id,
          label: symbolMap.get(e.symbolKey)?.name ?? e.symbolKey,
          address: folioAddress(index, e.x)
        });
      }
    });
    return links;
  }, [selectedEntities, stored, symbolMap]);

  const resetWorkspace = useCallback(
    (next: ProjectState) => {
      // One undo step: Ctrl+Z brings the replaced project back.
      commitStored(next);
      setActiveFolio(0);
      setSelectedIds(new Set());
      setTool('select');
      setWireDraft([]);
      setRectDraft(null);
      setShapeDraft(null);
      setMarquee(null);
      setHighlightNet(null);
      setHoverId(null);
      setInspectorTab('props');
      requestAnimationFrame(() => requestAnimationFrame(fitView));
    },
    [commitStored, fitView]
  );

  /** Runs `action`, which replaces the whole project, after a confirmation when work would go. */
  const confirmReplace = (action: () => void) => {
    if (readOnly) {
      showToast('Mode lecture : quittez-le pour changer de projet');
      return;
    }
    if (isDisposable(stored, symbolMap)) action();
    else setPendingReplace(() => action);
  };

  const handleReloadStored = () => {
    const next = loadProject();
    if (!next) {
      persist(stored, true);
      return;
    }
    lastSavedRef.current = next;
    setSaveState('saved');
    setGuideMode(null);
    commitStoredRaw(next);
    setActiveFolio(0);
    clearTransient();
    showToast('Version de l’autre onglet chargée');
  };

  const handleNew = () =>
    confirmReplace(() => {
      setGuideMode(null);
      const next = createEmptyProject();
      resetWorkspace(next);
      showToast('Nouveau projet créé', next);
    });

  const handleDemo = () =>
    confirmReplace(() => {
      setGuideMode(null);
      const next = createDemoProject(symbolMap);
      resetWorkspace(next);
      showToast('Exemple chargé', next);
    });

  const step = useMemo(
    () => lessonStep(project.entities, symbolMap, tool === 'symbol' && activeSymbolKey !== null, exported),
    [project.entities, symbolMap, tool, activeSymbolKey, exported]
  );
  // Naming needs a selected symbol: on a small screen, a tap would often catch the wire instead.
  useEffect(() => {
    if (guideMode !== 'lesson' || step !== 'tag') return;
    const symbols = projectRef.current.entities.filter((e) => e.kind === 'symbol');
    const button = symbols.find((e) => e.symbolKey === LESSON_BUTTON) ?? symbols[0];
    setTool('select');
    if (button) setSelectedIds(new Set([button.id]));
    setInspectorTab('props');
  }, [guideMode, step]);

  const startLesson = () =>
    confirmReplace(() => {
      resetWorkspace(createEmptyProject('Mon premier schéma'));
      setMobilePanel(null);
      setExported(false);
      setGuideMode('lesson');
    });

  const toggleSimple = () => {
    setSimple(!simple);
    setSimpleDisplay(!simple);
    if (!simple) setInspectorTab('props');
  };

  const handleImport = async (file: File | undefined) => {
    if (!file) return;
    try {
      const next = await importProjectFile(file);
      confirmReplace(() => {
        setGuideMode(null);
        resetWorkspace(next);
        showToast('Projet importé', next);
      });
    } catch (e) {
      showToast(e instanceof Error ? e.message : 'Import impossible');
    }
  };

  const handleExportJson = () => {
    exportProjectJson(stored);
    showToast('Projet JSON exporté');
  };

  const handleExportPdf = async () => {
    if (pdfProgress) return;
    setPdfProgress({ done: 0, total: folioTotal });
    try {
      await exportProjectPdf(stored, symbolMap, (done, total) => setPdfProgress({ done, total }));
      setExported(true);
      showToast(`PDF exporté · ${folioTotal} folio${folioTotal > 1 ? 's' : ''} A3`);
    } catch (e) {
      showToast(e instanceof Error ? e.message : 'Export PDF impossible');
    } finally {
      setPdfProgress(null);
    }
  };

  const handleExportPng = async () => {
    try {
      await exportProjectPng(stored, activeFolio, symbolMap);
      showToast('Folio exporté en PNG');
    } catch (e) {
      showToast(e instanceof Error ? e.message : 'Export PNG impossible');
    }
  };

  const closePanel = useCallback(() => setMobilePanel(null), []);
  const openLibrary = () => {
    setMobilePanel('library');
    // On a phone the sheet is enough: focusing the field would raise the keyboard over it.
    if (!touchMode) librarySearchRef.current?.focus();
  };

  const onPickSymbol = useCallback((def: SymbolDef, tag: string | null = null) => {
    setMobilePanel(null);
    setLinkTag(tag);
    setActiveSymbolKey(def.key);
    setTool('symbol');
    setWireDraft([]);
    setRectDraft(null);
    setShapeDraft(null);
    setHoverId(null);
  }, []);

  const onPlaceCenter = useCallback(
    (def: SymbolDef) => {
      const cx = camera.x + size.w / 2 / camera.zoom;
      const cy = camera.y + size.h / 2 / camera.zoom;
      const p = snap ? snapToGrid({ x: cx, y: cy }) : { x: cx, y: cy };
      const ent: SymbolEntity = {
        id: uid(),
        kind: 'symbol',
        symbolKey: def.key,
        x: p.x,
        y: p.y,
        rotation,
        mirror,
        tag: newTag(def, project.entities),
        z: nextZ(project.entities)
      };
      commit({ ...project, entities: [...project.entities, ent] });
      setActiveSymbolKey(def.key);
      setSelectedIds(new Set([ent.id]));
      setTool('select');
      setInspectorTab('props');
      showToast(`${def.name} posé`);
    },
    [camera, size, snap, rotation, mirror, project, newTag, commit, showToast]
  );

  const onSelectEntity = useCallback((id: string) => {
    setSelectedIds(new Set([id]));
    setInspectorTab('props');
    setHighlightNet(null);
    setTool('select');
  }, []);

  const onHighlightNet = useCallback((index: number | null) => {
    setHighlightNet(index);
    if (index !== null) setInspectorTab('nets');
  }, []);

  // Pointer interaction.
  /** Click or tap with a placing tool: symbol, wire corner or text. */
  const applyTap = (world: Point, shiftKey: boolean) => {
    if (tool === 'symbol' && activeDef) {
      const place = placeSymbol(
        activeDef,
        world,
        rotation,
        mirror,
        project.entities,
        pins,
        snap,
        snapPx / camera.zoom
      );
      const ent: SymbolEntity = {
        id: uid(),
        kind: 'symbol',
        symbolKey: activeDef.key,
        x: place.x,
        y: place.y,
        rotation: place.rotation,
        mirror: place.mirror,
        tag: linkTag ?? newTag(activeDef, project.entities),
        z: nextZ(project.entities)
      };
      const opened = cutWires(project.entities, ent, activeDef);
      const placed = [...opened, ent];
      const cut = opened !== project.entities;
      commit({
        ...project,
        entities: cut && isPro ? autoNumber(placed, symbolMap, otherFolioNumbers, linkedNumbers) : placed
      });
      setSelectedIds(new Set([ent.id]));
      showToast(`${ent.tag} · ${activeDef.name}${cut ? ' · inséré dans le fil' : ''}`);
      return;
    }

    if (tool === 'wire') {
      const p = snapForWire(world);
      if (wireDraft.length === 0) {
        setWireDraft([{ x: p.x, y: p.y }]);
      } else {
        const last = wireDraft[wireDraft.length - 1];
        const path = orthogonalPath(last, { x: p.x, y: p.y }, shiftKey);
        const end = path[path.length - 1];
        if (Math.hypot(end.x - last.x, end.y - last.y) > 0.01) {
          const next = [...wireDraft, ...path.slice(1)];
          // Reaching a pin ends the wire, as in the Windows application.
          if (nearestPin(pins, end, 0.05)) finishWire(next);
          else setWireDraft(next);
        }
      }
      return;
    }

    if (tool === 'text') {
      const p = snap ? snapToGrid(world) : world;
      const ent: TextEntity = {
        id: uid(),
        kind: 'text',
        x: p.x,
        y: p.y,
        text: 'Nouveau texte',
        height: 3.5,
        z: nextZ(project.entities)
      };
      commit({ ...project, entities: [...project.entities, ent] });
      setSelectedIds(new Set([ent.id]));
      setTool('select');
      setInspectorTab('props');
      showToast('Texte ajouté');
    }
  };

  /** Ends a symbol drag; an unfinished one (second finger down) puts everything back. */
  const endMove = (drag: Extract<DragState, { type: 'move' }>, keep: boolean) => {
    setMovingSnapshot(null);
    if (!drag.moved) return;
    if (keep) commitTransient(drag.original);
    else setProject(() => drag.original);
  };

  /** Two fingers on the canvas: whatever the first finger started gives way to pinch and pan. */
  const startPinch = () => {
    const [a, b] = [...touchPointsRef.current.values()];
    const drag = dragRef.current;
    if (drag?.type === 'move') endMove(drag, false);
    setMarquee(null);
    setRectDraft(null);
    setShapeDraft(null);
    const mid = { x: (a.x + b.x) / 2, y: (a.y + b.y) / 2 };
    dragRef.current = {
      type: 'pinch',
      startDist: Math.max(1, Math.hypot(a.x - b.x, a.y - b.y)),
      startZoom: camera.zoom,
      anchor: screenToWorld(mid.x, mid.y, camera)
    };
  };

  const onPointerDown = (e: ReactPointerEvent<HTMLCanvasElement>) => {
    const canvas = canvasRef.current;
    if (!canvas) return;
    canvas.focus({ preventScroll: true });
    const { sx, sy, world } = getCanvasPoint(e);
    canvas.setPointerCapture(e.pointerId);
    const isTouch = e.pointerType === 'touch';
    setTouchMode(isTouch);

    if (isTouch) {
      touchPointsRef.current.set(e.pointerId, { x: sx, y: sy });
      if (touchPointsRef.current.size >= 2) {
        startPinch();
        return;
      }
    }

    if (readOnly && e.button === 0) {
      // Read mode: a click selects (to read its cross-references), a drag moves the view.
      const hit = hitTest(sortedDesc, symbolMap, world, camera.zoom, isTouch ? PICK_PX.touch : PICK_PX.mouse);
      setSelectedIds(hit ? new Set([hit.id]) : new Set());
      if (hit) setInspectorTab('props');
      dragRef.current = { type: 'pan', lastX: sx, lastY: sy };
      return;
    }

    if (e.button === 1 || tool === 'pan' || spaceRef.current) {
      dragRef.current = { type: 'pan', lastX: sx, lastY: sy };
      e.preventDefault();
      return;
    }
    if (e.button !== 0) return;
    if (tool === 'wire' && e.detail >= 2) return;

    if (tool === 'select') {
      const pick = isTouch ? PICK_PX.touch : PICK_PX.mouse;
      const hit = hitTest(sortedDesc, symbolMap, world, camera.zoom, pick);
      if (hit) {
        let nextSel = new Set(selectedIds);
        if (e.shiftKey) {
          if (nextSel.has(hit.id)) nextSel.delete(hit.id);
          else nextSel.add(hit.id);
        } else if (!nextSel.has(hit.id)) {
          nextSel = new Set([hit.id]);
        }
        setSelectedIds(nextSel);
        setInspectorTab('props');
        if (nextSel.has(hit.id)) {
          const originalWires = new Map<string, WireEntity>();
          for (const ent of project.entities) if (ent.kind === 'wire') originalWires.set(ent.id, ent);
          dragRef.current = {
            type: 'move',
            startWorld: world,
            original: project,
            selectedIds: nextSel,
            moved: false,
            attachments: findWireAttachments(project.entities, nextSel, symbolMap),
            originalWires,
            slide:
              hit.kind === 'wire' && nextSel.size === 1
                ? { wireId: hit.id, segment: wireSegmentAt(hit.points, world) }
                : null
          };
          setMovingSnapshot(project.entities);
        }
        return;
      }
      if (!e.shiftKey) setSelectedIds(new Set());
      dragRef.current = { type: 'marquee', startWorld: world, additive: e.shiftKey };
      setMarquee({ x1: world.x, y1: world.y, x2: world.x, y2: world.y });
      return;
    }

    if (tool === 'symbol' || tool === 'wire' || tool === 'text') {
      if (isTouch) {
        // A finger acts on release: a second finger (pinch) or a slide (pan) cancels the tap.
        dragRef.current = { type: 'tap', startX: sx, startY: sy, world, shiftKey: e.shiftKey };
        setCursorWorld(world);
      } else {
        applyTap(world, e.shiftKey);
      }
      return;
    }

    if (tool === 'rect') {
      const p = snap ? snapToGrid(world) : world;
      dragRef.current = { type: 'rect', startWorld: p };
      setRectDraft({ x1: p.x, y1: p.y, x2: p.x, y2: p.y });
      return;
    }

    if (tool === 'line' || tool === 'circle') {
      const p = snap ? snapToGrid(world) : world;
      dragRef.current = { type: tool, startWorld: p };
      setShapeDraft({
        id: 'draft',
        kind: 'shape',
        shape: tool,
        points: tool === 'line' ? [p, p] : [p],
        radius: 0,
        z: 0
      });
    }
  };

  const onPointerMove = (e: ReactPointerEvent<HTMLCanvasElement>) => {
    const { sx, sy, world } = getCanvasPoint(e);
    const drag = dragRef.current;

    if (e.pointerType === 'touch' && touchPointsRef.current.has(e.pointerId)) {
      touchPointsRef.current.set(e.pointerId, { x: sx, y: sy });
      if (drag?.type === 'pinch') {
        const [a, b] = [...touchPointsRef.current.values()];
        if (!a || !b) return;
        const mid = { x: (a.x + b.x) / 2, y: (a.y + b.y) / 2 };
        const zoom = clamp((drag.startZoom * Math.hypot(a.x - b.x, a.y - b.y)) / drag.startDist, 0.25, 24);
        // The world point first under the fingers stays under them: zoom and pan in one gesture.
        setCamera({ zoom, x: drag.anchor.x - mid.x / zoom, y: drag.anchor.y - mid.y / zoom });
        return;
      }
    }
    if (drag?.type === 'pinch') return;

    if (drag?.type === 'tap') {
      // A finger that slides is panning the view, not placing.
      if (Math.hypot(sx - drag.startX, sy - drag.startY) > 10) {
        dragRef.current = { type: 'pan', lastX: sx, lastY: sy };
      }
      return;
    }

    setCursorWorld(world);
    setShiftDown(e.shiftKey);
    if (!drag) {
      if (tool === 'select' && e.pointerType !== 'touch') {
        const hit = hitTest(sortedDesc, symbolMap, world, camera.zoom, pickPx);
        setHoverId(hit?.id ?? null);
      } else {
        setHoverId(null);
      }
      return;
    }

    if (drag.type === 'pan') {
      const dx = sx - drag.lastX;
      const dy = sy - drag.lastY;
      drag.lastX = sx;
      drag.lastY = sy;
      setCamera((prev) => ({ ...prev, x: prev.x - dx / prev.zoom, y: prev.y - dy / prev.zoom }));
      return;
    }

    if (drag.type === 'move') {
      const dx = world.x - drag.startWorld.x;
      const dy = world.y - drag.startWorld.y;
      if (Math.abs(dx) > 0.2 || Math.abs(dy) > 0.2) drag.moved = true;
      if (drag.slide) {
        const wire = drag.originalWires.get(drag.slide.wireId);
        const from = wire?.points[drag.slide.segment];
        if (from) {
          const moved = { x: from.x + dx, y: from.y + dy };
          const to = snap ? snapToGrid(moved) : moved;
          const slid = slideWireSegment(
            drag.original.entities,
            drag.slide.wireId,
            drag.slide.segment,
            drag.moved ? { x: to.x - from.x, y: to.y - from.y } : { x: 0, y: 0 },
            allPins(drag.original.entities, symbolMap)
          );
          if (slid) {
            setProject((prev) => ({ ...prev, entities: slid }));
            return;
          }
        }
      }
      const deltas = new Map<string, Point>();
      const movedEntities = drag.original.entities.map((ent) => {
        if (!drag.selectedIds.has(ent.id)) return ent;
        const next = moveEntity(ent, dx, dy, snap);
        if (ent.kind === 'symbol' && next.kind === 'symbol') {
          deltas.set(ent.id, { x: next.x - ent.x, y: next.y - ent.y });
        }
        return next;
      });
      const nextEntities = followAttachedWires(movedEntities, drag.originalWires, drag.attachments, deltas);
      setProject((prev) => ({ ...prev, entities: nextEntities }));
      return;
    }

    if (drag.type === 'marquee') {
      setMarquee({ x1: drag.startWorld.x, y1: drag.startWorld.y, x2: world.x, y2: world.y });
      return;
    }

    if (drag.type === 'rect') {
      const p = snap ? snapToGrid(world) : world;
      setRectDraft({ x1: drag.startWorld.x, y1: drag.startWorld.y, x2: p.x, y2: p.y });
      return;
    }

    if (drag.type === 'line' || drag.type === 'circle') {
      const p = snap ? snapToGrid(world) : world;
      setShapeDraft({
        id: 'draft',
        kind: 'shape',
        shape: drag.type,
        points: drag.type === 'line' ? [drag.startWorld, p] : [drag.startWorld],
        radius: drag.type === 'circle' ? Math.hypot(p.x - drag.startWorld.x, p.y - drag.startWorld.y) : 0,
        z: 0
      });
    }
  };

  const onPointerUp = (e: ReactPointerEvent<HTMLCanvasElement>) => {
    const canvas = canvasRef.current;
    try {
      canvas?.releasePointerCapture(e.pointerId);
    } catch {
      // Pointer capture can already be released.
    }
    touchPointsRef.current.delete(e.pointerId);
    const drag = dragRef.current;
    if (drag?.type === 'pinch') {
      // The gesture ends with the last finger; a finger left behind does nothing.
      if (touchPointsRef.current.size === 0) dragRef.current = null;
      return;
    }
    dragRef.current = null;
    if (!drag) return;

    if (drag.type === 'tap') {
      applyTap(drag.world, drag.shiftKey);
      return;
    }

    if (drag.type === 'move') {
      endMove(drag, true);
      return;
    }

    if (drag.type === 'marquee') {
      const { world } = getCanvasPoint(e);
      const r = {
        x1: drag.startWorld.x,
        y1: drag.startWorld.y,
        x2: world.x,
        y2: world.y
      };
      const b = {
        minX: Math.min(r.x1, r.x2),
        minY: Math.min(r.y1, r.y2),
        maxX: Math.max(r.x1, r.x2),
        maxY: Math.max(r.y1, r.y2)
      };
      const hits = project.entities
        .filter((ent) => boundsIntersect(entityBounds(ent, symbolMap), b))
        .map((ent) => ent.id);
      if (hits.length > 0) {
        setSelectedIds((prev) => (drag.additive ? new Set([...prev, ...hits]) : new Set(hits)));
        setInspectorTab('props');
      }
      setMarquee(null);
      return;
    }

    if (drag.type === 'rect') {
      const { world } = getCanvasPoint(e);
      const p = snap ? snapToGrid(world) : world;
      const r = { x1: drag.startWorld.x, y1: drag.startWorld.y, x2: p.x, y2: p.y };
      setRectDraft(null);
      if (Math.abs(r.x2 - r.x1) > 1.5 && Math.abs(r.y2 - r.y1) > 1.5) {
        const ent: ShapeEntity = {
          id: uid(),
          kind: 'shape',
          shape: 'rect',
          points: [
            { x: r.x1, y: r.y1 },
            { x: r.x2, y: r.y2 }
          ],
          z: nextZ(project.entities)
        };
        commit({ ...project, entities: [...project.entities, ent] });
        setSelectedIds(new Set([ent.id]));
        setTool('select');
        setInspectorTab('props');
        showToast('Rectangle ajouté');
      }
      return;
    }

    if (drag.type === 'line' || drag.type === 'circle') {
      const { world } = getCanvasPoint(e);
      const p = snap ? snapToGrid(world) : world;
      const start = drag.startWorld;
      const radius = Math.hypot(p.x - start.x, p.y - start.y);
      const length = Math.hypot(p.x - start.x, p.y - start.y);
      setShapeDraft(null);
      const valid = drag.type === 'line' ? length > 1.5 : radius > 1.5;
      if (valid) {
        const ent: ShapeEntity = {
          id: uid(),
          kind: 'shape',
          shape: drag.type,
          points: drag.type === 'line' ? [start, p] : [start],
          radius: drag.type === 'circle' ? radius : undefined,
          z: nextZ(project.entities)
        };
        commit({ ...project, entities: [...project.entities, ent] });
        setSelectedIds(new Set([ent.id]));
        setTool('select');
        setInspectorTab('props');
        showToast(drag.type === 'line' ? 'Ligne ajoutée' : 'Cercle ajouté');
      }
    }
  };

  const onPointerCancel = (e: ReactPointerEvent<HTMLCanvasElement>) => {
    touchPointsRef.current.delete(e.pointerId);
    const drag = dragRef.current;
    if (drag?.type === 'move') endMove(drag, true);
    dragRef.current = null;
    setMarquee(null);
    setRectDraft(null);
    setShapeDraft(null);
    try {
      canvasRef.current?.releasePointerCapture(e.pointerId);
    } catch {
      // Ignore.
    }
  };

  const onDoubleClick = (e: ReactMouseEvent<HTMLCanvasElement>) => {
    if (tool === 'wire') finishWire();
    if (tool !== 'select' || readOnly) return;
    const rect = e.currentTarget.getBoundingClientRect();
    const p = screenToWorld(e.clientX - rect.left, e.clientY - rect.top, camera);
    const { x, y, w, h } = TITLE_BLOCK;
    if (p.x >= x && p.x <= x + w && p.y >= y && p.y <= y + h) setDialog('title');
  };

  const onPickBlock = (block: Block) => {
    setDialog(null);
    const tags = [...otherFolioEntities, ...project.entities].flatMap((e) => (e.kind === 'symbol' ? [e.tag] : []));
    const cables = otherFolioEntities.flatMap((e) => (e.kind === 'wire' && e.cable ? [e.cable] : []));
    const added = insertBlock(block, project.entities, [...tags, ...cables], symbolMap);
    if (!added) {
      showToast('Pas assez de place sur ce folio : ajoutez un folio, puis réessayez');
      return;
    }
    commit({ ...project, entities: [...project.entities, ...added] });
    setTool('select');
    setSelectedIds(new Set(added.map((e) => e.id)));
    setInspectorTab('props');
    fitView();
    showToast(`« ${block.name} » ajouté · glissez pour le déplacer`);
  };

  const saveTitleBlock = (name: string, folio: string, info: ProjectState['info']) => {
    const { info: _previous, ...rest } = stored;
    commitStored(renameFolio({ ...rest, name, ...(info ? { info } : {}) }, activeFolio, folio));
    showToast('Cartouche mis à jour');
  };

  const coilTags = useMemo(
    () =>
      [
        ...new Set(
          [...otherFolioEntities, ...project.entities].flatMap((e) =>
            e.kind === 'symbol' && e.tag && !e.tag.includes('?') && symbolMap.get(e.symbolKey)?.role === 'coil'
              ? [e.tag]
              : []
          )
        )
      ].sort((a, b) => a.localeCompare(b, 'fr', { numeric: true })),
    [otherFolioEntities, project.entities, symbolMap]
  );

  const onPlaceContact = useCallback(
    (symbolKey: string, tag: string) => {
      const def = symbolMap.get(symbolKey);
      if (def) onPickSymbol(def, tag);
    },
    [symbolMap, onPickSymbol]
  );

  // Keyboard shortcuts only apply while the pointer is over the canvas or the canvas has focus.
  useEffect(() => {
    const isTyping = () => {
      const el = document.activeElement;
      if (!el) return false;
      const tag = el.tagName;
      return (
        tag === 'INPUT' ||
        tag === 'TEXTAREA' ||
        tag === 'SELECT' ||
        (el as HTMLElement).isContentEditable
      );
    };
    const canvasActive = () =>
      hoveringCanvasRef.current || document.activeElement === canvasRef.current;

    const onKeyDown = (e: KeyboardEvent) => {
      if (isTyping() || document.querySelector('dialog[open]')) return;
      if (!canvasActive()) return;

      if (e.code === 'Space') {
        spaceRef.current = true;
        setSpaceDown(true);
        e.preventDefault();
        return;
      }
      const key = e.key.toLowerCase();
      if (readOnly && key !== 'pageup' && key !== 'pagedown' && key !== 'escape' && !['+', '=', '-', '0'].includes(key)) {
        return;
      }
      if (key === 'escape') {
        setWireDraft([]);
        setRectDraft(null);
        setShapeDraft(null);
        setMarquee(null);
        setTool('select');
        setSelectedIds(new Set());
        setHighlightNet(null);
        return;
      }
      if (key === 'delete' || key === 'backspace') {
        e.preventDefault();
        deleteSelected();
        return;
      }
      if ((e.ctrlKey || e.metaKey) && key === 'z') {
        e.preventDefault();
        if (e.shiftKey) redo();
        else undo();
        return;
      }
      if ((e.ctrlKey || e.metaKey) && key === 'y') {
        e.preventDefault();
        redo();
        return;
      }
      if ((e.ctrlKey || e.metaKey) && key === 'd') {
        e.preventDefault();
        duplicateSelected();
        return;
      }
      if ((e.ctrlKey || e.metaKey) && key === 'c') {
        e.preventDefault();
        copySelected();
        return;
      }
      if ((e.ctrlKey || e.metaKey) && key === 'v') {
        e.preventDefault();
        pasteClipboard();
        return;
      }
      if ((e.ctrlKey || e.metaKey) && key === 'a') {
        e.preventDefault();
        setSelectedIds(new Set(project.entities.map((x) => x.id)));
        return;
      }
      if (e.ctrlKey || e.metaKey || e.altKey) return;

      const arrows: Record<string, [number, number]> = {
        arrowleft: [-1, 0],
        arrowright: [1, 0],
        arrowup: [0, -1],
        arrowdown: [0, 1]
      };
      if (arrows[key] && selectedIds.size > 0) {
        e.preventDefault();
        // One grid step, or 1 mm with Shift for fine placement.
        const step = e.shiftKey ? 1 : FOLIO.grid;
        nudgeSelected(arrows[key][0] * step, arrows[key][1] * step);
        return;
      }

      if (key === 'pageup' || key === 'pagedown') {
        e.preventDefault();
        goToFolio(activeFolio + (key === 'pageup' ? -1 : 1));
        return;
      }
      if (key === 'enter') {
        if (tool === 'wire') {
          e.preventDefault();
          finishWire();
        }
        return;
      }
      if (key === 'r') {
        setRotation((r) => (r + 90) % 360);
        rotateSelected();
        return;
      }
      if (key === 'm') {
        setMirror((m) => !m);
        mirrorSelected();
        return;
      }
      if (key === '+' || key === '=') {
        e.preventDefault();
        setCamera((prev) => zoomAt(prev, size.w / 2, size.h / 2, 1.2));
        return;
      }
      if (key === '-') {
        e.preventDefault();
        setCamera((prev) => zoomAt(prev, size.w / 2, size.h / 2, 1 / 1.2));
        return;
      }
      if (key === '0') {
        fitView();
      }
    };

    const onKeyUp = (e: KeyboardEvent) => {
      if (e.code === 'Space') {
        spaceRef.current = false;
        setSpaceDown(false);
      }
    };

    window.addEventListener('keydown', onKeyDown);
    window.addEventListener('keyup', onKeyUp);
    return () => {
      window.removeEventListener('keydown', onKeyDown);
      window.removeEventListener('keyup', onKeyUp);
    };
  }, [
    project,
    tool,
    size,
    deleteSelected,
    duplicateSelected,
    rotateSelected,
    mirrorSelected,
    undo,
    redo,
    finishWire,
    fitView,
    copySelected,
    pasteClipboard,
    nudgeSelected,
    selectedIds,
    goToFolio,
    activeFolio,
    readOnly
  ]);

  const hint = useMemo(() => {
    if (tool === 'select') return 'Cliquez pour sélectionner · Maj+clic pour ajouter · glissez pour déplacer';
    if (tool === 'symbol') {
      return activeDef
        ? `Posez « ${activeDef.name} » · R pivoter · M miroir · Échap annuler`
        : 'Choisissez un symbole dans la bibliothèque';
    }
    if (tool === 'wire') {
      return wireDraft.length === 0
        ? 'Cliquez une broche ou un point pour commencer le fil'
        : touchMode
          ? 'Touchez une broche pour terminer, ailleurs pour un coude'
          : 'Cliquez une broche pour terminer, ailleurs pour un coude · Entrée termine dans le vide';
    }
    if (tool === 'text') return 'Cliquez sur le folio pour poser un texte';
    if (tool === 'rect') return 'Glissez pour tracer un rectangle';
    if (tool === 'line') return 'Cliquez et glissez pour tracer une ligne';
    if (tool === 'circle') return 'Cliquez au centre et glissez pour tracer un cercle';
    return 'Glissez pour déplacer la vue';
  }, [tool, activeDef, wireDraft.length, touchMode]);

  const cursor =
    tool === 'pan' || spaceDown
      ? 'grab'
      : tool === 'select'
        ? 'default'
        : tool === 'text'
          ? 'text'
          : 'crosshair';

  const canUndoToast = !readOnly && !!toast?.undoOf && toast.undoOf === stored;
  const emptyFolio = project.entities.length === 0 && tool === 'select' && guideMode === null;
  const emptyProject = emptyFolio && otherFolioEntities.length === 0;

  const viewToggles = [
    { label: 'Grille', title: 'Afficher la grille', on: showGrid, toggle: () => setShowGrid((v) => !v), icon: <Icon name="grid" size={16} /> },
    { label: 'Accrochage', title: 'Accrochage grille et broches', on: snap, toggle: () => setSnap((v) => !v), icon: <Icon name="magnet" size={16} /> },
    { label: 'Broches', title: 'Afficher les broches', on: showPins, toggle: () => setShowPins((v) => !v), icon: <span className="pin-dot-btn" /> }
  ];

  /** The button is its own progress bar: a long project shows which folio is being drawn. */
  const pdfButton = (className: string) => (
    <button
      type="button"
      className={`cad-text-btn cad-pdf ${className}`}
      onClick={handleExportPdf}
      data-guide="pdf"
      aria-busy={pdfProgress !== null}
      title="Tous les folios en PDF A3"
    >
      <i style={{ transform: `scaleX(${pdfProgress ? pdfProgress.done / pdfProgress.total : 0})` }} />
      <Icon name="file" size={14} />
      <span>{pdfProgress ? `${pdfProgress.done}/${pdfProgress.total}` : 'PDF'}</span>
    </button>
  );

  const zoomPercent = Math.round((camera.zoom / 3) * 100);

  return (
    <div
      ref={shellRef}
      className={`cad-shell ${fullscreen ? 'cad-shell--full' : ''} ${readOnly ? 'is-readonly' : ''} ${simple ? 'is-simple' : ''}`}
    >
      <div className="cad-topbar">
        <div className="cad-brand">
          <span className="cad-brand-mark">
            <Icon name="symbol" size={17} />
          </span>
          <span className="cad-brand-text">
            LammeCAD <em>Atelier</em>
          </span>
        </div>

        <div className="cad-project">
          <span className="cad-project-dot" />
          <ProjectNameInput
            name={project.name}
            onCommit={(name) => commit({ ...project, name })}
          />
          <span className="cad-project-meta">
            {activeFolio + 1}/{folioTotal} · {folioName(stored, activeFolio)}
          </span>
        </div>

        <div className="cad-top-actions">
          <button type="button" className="cad-icon-btn" onClick={undo} disabled={readOnly || !canUndo} title="Annuler (Ctrl+Z)">
            <Icon name="undo" size={16} />
          </button>
          <button type="button" className="cad-icon-btn" onClick={redo} disabled={readOnly || !canRedo} title="Rétablir (Ctrl+Y)">
            <Icon name="redo" size={16} />
          </button>
          <button
            type="button"
            className={`cad-text-btn ${guideMode !== null ? 'tour-on' : ''}`}
            onClick={() => setGuideMode(guideMode === null ? 'welcome' : null)}
            title="Mise en route : apprendre, visiter l’écran, guide"
          >
            <Icon name="help" size={15} /> <span className="cad-guide-label">Mise en route</span>
          </button>
          {pdfButton('cad-phone-only')}
          <button
            type="button"
            className={`cad-text-btn cad-phone-only ${moreOpen ? 'tour-on' : ''}`}
            onClick={() => setMoreOpen((v) => !v)}
            aria-expanded={moreOpen}
            aria-controls="cad-plus"
            data-guide="file"
          >
            <span className="cad-more-phone">Plus</span>
            <span className="cad-more-desktop">
              Fichier <Icon name="chevronDown" size={13} />
            </span>
          </button>
          <div
            id="cad-plus"
            className={`cad-more ${moreOpen ? 'is-open' : ''}`}
            onClick={(e) => {
              if ((e.target as HTMLElement).closest('button:not([data-keep]), a')) setMoreOpen(false);
            }}
          >
            <span className="cad-sep" />
            <button type="button" className="cad-text-btn" onClick={handleNew} disabled={readOnly}>
              Nouveau
            </button>
            <button type="button" className="cad-text-btn" onClick={handleDemo} disabled={readOnly}>
              Exemple
            </button>
            <button type="button" className="cad-text-btn" onClick={() => setDialog('blocks')} disabled={readOnly}>
              Schémas types
            </button>
            <button type="button" className="cad-text-btn" onClick={() => setDialog('title')} disabled={readOnly}>
              Cartouche
            </button>
            <button type="button" className="cad-text-btn" onClick={() => setDialog('lists')}>
              Listes
            </button>
            <button type="button" className="cad-text-btn" onClick={() => fileInputRef.current?.click()} disabled={readOnly}>
              <Icon name="upload" size={14} /> Importer
            </button>
            <button type="button" className="cad-text-btn" onClick={handleExportJson}>
              <Icon name="download" size={14} /> Exporter le projet
            </button>
            <button type="button" className="cad-text-btn primary" onClick={handleExportPng}>
              <Icon name="image" size={14} /> Image PNG
            </button>
            {pdfButton('cad-desktop-only')}
            <button
              type="button"
              className={`cad-text-btn ${readOnly ? 'tour-on' : ''}`}
              onClick={() => {
                setReadOnly((v) => !v);
                setGuideMode(null);
                setTool('select');
                setWireDraft([]);
                showToast(readOnly ? 'Modification réactivée' : 'Mode lecture : le folio ne peut plus être modifié');
              }}
              aria-pressed={readOnly}
              title="Mode lecture : consulter sans risque de modifier"
            >
              Lecture
            </button>
            <button type="button" className="cad-text-btn" onClick={toggleSimple} aria-pressed={!simple}>
              {simple ? 'Tout afficher' : 'Affichage simple'}
            </button>
            {fullscreen ? (
              <a className="cad-text-btn" href="#application" title="Revenir au site">
                <Icon name="close" size={14} /> Quitter
              </a>
            ) : (
              <a className="cad-text-btn" href="#atelier" title="Ouvrir l’atelier en plein écran">
                <Icon name="fit" size={14} /> Plein écran
              </a>
            )}
            {ACCOUNTS_ENABLED && (
              <button
                type="button"
                className={`cad-text-btn ${accountOpen ? 'tour-on' : ''}`}
                onClick={() => setAccountOpen(true)}
                title="Compte en ligne"
              >
                <Icon name="user" size={14} /> Compte
              </button>
            )}
            <button
              type="button"
              className={`cad-icon-btn ${helpOpen ? 'active' : ''}`}
              onClick={() => setHelpOpen((v) => !v)}
              title="Aide et raccourcis"
            >
              <Icon name="help" size={16} />
              <span className="cad-phone-only">Aide et raccourcis</span>
            </button>
            {viewToggles.map((v) => (
              <button
                key={v.label}
                type="button"
                data-keep
                className={`cad-text-btn cad-phone-only ${v.on ? 'is-on' : ''}`}
                onClick={v.toggle}
                aria-pressed={v.on}
              >
                {v.icon} {v.label}
              </button>
            ))}
          </div>
          <input
            ref={fileInputRef}
            type="file"
            accept="application/json,.json"
            className="sr-only"
            onChange={(e) => {
              void handleImport(e.target.files?.[0]);
              e.target.value = '';
            }}
          />
        </div>
      </div>

      {saveState !== 'saved' && (
        <div className="cad-save-alert" role="alert">
          <span>
            {saveState === 'conflict'
              ? 'Le projet a été modifié dans un autre onglet. La sauvegarde est en pause ici.'
              : 'La sauvegarde dans le navigateur a échoué (stockage plein ou bloqué). Exportez le projet pour ne rien perdre.'}
          </span>
          <span className="cad-save-alert-actions">
            {saveState === 'conflict' ? (
              <>
                <button type="button" className="btn-soft" onClick={handleReloadStored}>
                  Charger l’autre version
                </button>
                <button type="button" className="btn-soft" onClick={() => persist(stored, true)}>
                  Garder celle-ci
                </button>
              </>
            ) : (
              <button type="button" className="btn-soft" onClick={handleExportJson}>
                Exporter en JSON
              </button>
            )}
          </span>
        </div>
      )}

      <div className={`cad-body ${mobilePanel ? `show-${mobilePanel}` : ''}`}>
        <SymbolLibrary
          symbols={symbols}
          activeKey={activeSymbolKey}
          onPick={onPickSymbol}
          onPlaceCenter={onPlaceCenter}
          onClose={closePanel}
          searchRef={librarySearchRef}
          simple={simple}
        />

        <div className="cad-stage">
          <div className="cad-toolbar">
            <div className="cad-tools" data-guide="tools">
              {(simple ? SIMPLE_TOOLS : TOOLS).map((t) => (
                <button
                  key={t}
                  type="button"
                  data-guide={`tool:${t}`}
                  className={`cad-tool ${tool === t ? 'active' : ''}`}
                  onClick={() => {
                    if (t === 'symbol' && !activeDef) {
                      openLibrary();
                      showToast('Choisissez un symbole dans la bibliothèque');
                      return;
                    }
                    setTool(t);
                    setWireDraft([]);
                    setRectDraft(null);
                    setShapeDraft(null);
                    setMarquee(null);
                  }}
                  title={`${TOOL_LABELS[t]}${t === 'select' ? ' (Échap)' : ''}`}
                >
                  <Icon name={TOOL_ICONS[t]} size={16} />
                  <span>{TOOL_LABELS[t]}</span>
                </button>
              ))}
            </div>
            <div className="cad-view-tools">
              <button
                type="button"
                className="cad-icon-btn"
                onClick={() => setCamera((prev) => zoomAt(prev, size.w / 2, size.h / 2, 1 / 1.2))}
                title="Zoom arrière (-)"
              >
                <Icon name="zoomOut" size={16} />
              </button>
              <span className="cad-zoom">{zoomPercent} %</span>
              <button
                type="button"
                className="cad-icon-btn"
                onClick={() => setCamera((prev) => zoomAt(prev, size.w / 2, size.h / 2, 1.2))}
                title="Zoom avant (+)"
              >
                <Icon name="zoomIn" size={16} />
              </button>
              <button type="button" className="cad-icon-btn" onClick={fitView} title="Ajuster à la feuille (0)">
                <Icon name="fit" size={16} />
              </button>
              <span className="cad-view-toggles">
                <span className="cad-sep" />
                {viewToggles.map((v) => (
                  <button
                    key={v.label}
                    type="button"
                    className={`cad-icon-btn ${v.on ? 'active' : ''}`}
                    onClick={v.toggle}
                    title={v.title}
                    aria-pressed={v.on}
                  >
                    {v.icon}
                  </button>
                ))}
              </span>
            </div>
          </div>

          <div className="cad-canvas-wrap" ref={wrapRef} data-guide="canvas">
            <canvas
              ref={canvasRef}
              className="cad-canvas"
              style={{ cursor }}
              tabIndex={0}
              aria-label="Folio de dessin électrique"
              onPointerDown={onPointerDown}
              onPointerMove={onPointerMove}
              onPointerUp={onPointerUp}
              onPointerCancel={onPointerCancel}
              onDoubleClick={onDoubleClick}
              onPointerEnter={() => {
                hoveringCanvasRef.current = true;
              }}
              onPointerLeave={() => {
                hoveringCanvasRef.current = false;
                if (!dragRef.current) {
                  setHoverId(null);
                  setCursorWorld(null);
                }
              }}
            />
            {tool === 'wire' && !simple && (
              <label className="cad-wire-set">
                Conducteurs
                <select
                  value={wireSet.id}
                  onChange={(e) => setWireSet(WIRE_SETS.find((s) => s.id === e.target.value) ?? WIRE_SETS[0])}
                  title="Conducteurs tracés ensemble, espacés de 10 mm"
                >
                  {WIRE_SETS.map((s) => (
                    <option key={s.id} value={s.id}>
                      {s.label}
                    </option>
                  ))}
                </select>
              </label>
            )}
            {tool === 'wire' && wireDraft.length > 0 && (
              <div className="cad-wire-actions">
                <button type="button" className="btn-soft btn-small" onClick={() => setWireDraft([])}>
                  Annuler le fil
                </button>
                <button
                  type="button"
                  className="cad-tour-next"
                  onClick={() => finishWire()}
                  disabled={wireDraft.length < 2}
                >
                  Terminer le fil
                </button>
              </div>
            )}
            <div className="cad-hint">
              <span className="cad-hint-dot" />
              {hint}
            </div>
            {emptyFolio && (
              <div className="cad-empty">
                <strong>Folio vide</strong>
                <p>Choisissez un symbole dans la bibliothèque ou tracez un fil.</p>
                {!readOnly && (
                  <div>
                    <button type="button" className="btn-soft is-main" onClick={openLibrary}>
                      Poser un symbole
                    </button>
                    <button type="button" className="btn-soft" onClick={() => setDialog('blocks')}>
                      Partir d’un schéma type
                    </button>
                    {emptyProject && (
                      <button type="button" className="btn-soft" onClick={handleDemo}>
                        Charger l’exemple 24 V
                      </button>
                    )}
                  </div>
                )}
              </div>
            )}
            <div role="status">
              {toast && (
                <div className="cad-toast" key={toast.message}>
                  {toast.message}
                  {canUndoToast && (
                    <button
                      type="button"
                      onClick={() => {
                        undo();
                        setSelectedIds(new Set());
                        showToast('Action annulée');
                      }}
                    >
                      Annuler
                    </button>
                  )}
                </div>
              )}
            </div>
            {guideMode !== null && (
              <Onboarding
                shell={shellRef}
                mode={guideMode}
                onMode={setGuideMode}
                step={step}
                touch={touchMode || size.w < 560}
                hasProject={!isDisposable(stored, symbolMap)}
                readOnly={readOnly}
                onStartLesson={startLesson}
                onEmpty={handleNew}
                onExample={handleDemo}
              />
            )}
            {helpOpen && (
              <div className="cad-help" role="dialog" aria-label="Aide et raccourcis">
                <div className="cad-help-head">
                  <strong>Aide et raccourcis</strong>
                  <button type="button" className="cad-icon-btn" onClick={() => setHelpOpen(false)}>
                    <Icon name="close" size={15} />
                  </button>
                </div>
                <p>
                  Les raccourcis s’activent quand la souris est sur le folio. Pour le reste, <a href="#guide">ouvrez le guide</a>.
                </p>
                <ul>
                  <li><kbd>Molette</kbd><span>Zoom autour du curseur</span></li>
                  <li><kbd>Espace</kbd> + glisser<span>Déplacer la vue</span></li>
                  <li><kbd>R</kbd> / <kbd>M</kbd><span>Pivoter / miroir un symbole</span></li>
                  <li><kbd>Ctrl</kbd> + <kbd>D</kbd><span>Dupliquer la sélection</span></li>
                  <li><kbd>Ctrl</kbd> + <kbd>C</kbd> / <kbd>V</kbd><span>Copier / coller</span></li>
                  <li><kbd>Flèches</kbd><span>Déplacer de 5 mm (Maj : 1 mm)</span></li>
                  <li>Glisser un fil<span>Déplacer un segment, les extrémités restent raccordées</span></li>
                  <li>Poser sur un fil<span>Le symbole s’insère et coupe le fil</span></li>
                  <li>Double-clic sur le cartouche<span>Le remplir</span></li>
                  <li>Deux doigts<span>Zoomer et déplacer la vue (tactile)</span></li>
                  <li><kbd>Suppr</kbd><span>Supprimer la sélection</span></li>
                  <li><kbd>Ctrl</kbd> + <kbd>Z</kbd><span>Annuler</span></li>
                  <li><kbd>Échap</kbd><span>Annuler l’outil et la sélection</span></li>
                  <li><kbd>0</kbd><span>Ajuster la feuille</span></li>
                  <li><kbd>Page préc.</kbd> / <kbd>Page suiv.</kbd><span>Folio précédent / suivant</span></li>
                </ul>
                <div className="cad-help-type">
                  <span><i className="dot power" /> Puissance</span>
                  <span><i className="dot control" /> Commande</span>
                  <span><i className="dot neutral" /> Neutre</span>
                </div>
              </div>
            )}
          </div>

          <div className="cad-folios" data-guide="folios" role="tablist" aria-label="Folios du projet">
            <div className="cad-folio-tabs">
              {allFolios(stored).map((folio, index) =>
                renamingFolio === index ? (
                  <input
                    key={`rename-${index}`}
                    className="cad-folio-rename"
                    defaultValue={folio.name}
                    autoFocus
                    maxLength={120}
                    aria-label="Nom du folio"
                    onBlur={(e) => {
                      handleRenameFolio(index, e.currentTarget.value);
                      setRenamingFolio(null);
                    }}
                    onKeyDown={(e) => {
                      if (e.key === 'Enter') e.currentTarget.blur();
                      if (e.key === 'Escape') setRenamingFolio(null);
                    }}
                  />
                ) : (
                  <button
                    key={index}
                    type="button"
                    role="tab"
                    aria-selected={index === activeFolio}
                    className={`cad-folio-tab ${index === activeFolio ? 'active' : ''}`}
                    onClick={() => goToFolio(index)}
                    onDoubleClick={() => !readOnly && setRenamingFolio(index)}
                    title="Double-clic pour renommer · Page préc./suiv. pour changer de folio"
                  >
                    <span className="cad-folio-num">{index + 1}</span>
                    {folio.name}
                  </button>
                )
              )}
            </div>
            <div className="cad-folio-actions">
              <button type="button" className="cad-icon-btn" onClick={handleAddFolio} disabled={readOnly} title="Nouveau folio après celui-ci">
                <Icon name="plus" size={15} />
              </button>
              <button
                type="button"
                className="cad-icon-btn"
                onClick={() => handleMoveFolio(-1)}
                disabled={readOnly || activeFolio === 0}
                title="Avancer le folio"
              >
                <span aria-hidden="true">‹</span>
              </button>
              <button
                type="button"
                className="cad-icon-btn"
                onClick={() => handleMoveFolio(1)}
                disabled={readOnly || activeFolio >= folioTotal - 1}
                title="Reculer le folio"
              >
                <span aria-hidden="true">›</span>
              </button>
              <button
                type="button"
                className="cad-icon-btn"
                onClick={handleRemoveFolio}
                disabled={readOnly || folioTotal <= 1}
                title="Supprimer ce folio (Ctrl+Z pour annuler)"
              >
                <Icon name="trash" size={15} />
              </button>
            </div>
          </div>
        </div>

        <Inspector
          isPro={isPro}
          simple={simple && !isPro}
          tab={inspectorTab}
          onTab={setInspectorTab}
          project={project}
          selectedEntities={selectedEntities}
          symbolMap={symbolMap}
          potentials={potentials}
          issues={issues}
          highlightNet={highlightNet}
          onHighlightNet={onHighlightNet}
          onUpdate={updateSelected}
          coilTags={coilTags}
          onPlaceContact={onPlaceContact}
          onEditTitleBlock={() => setDialog('title')}
          onDelete={deleteSelected}
          onDuplicate={duplicateSelected}
          onRotate={rotateSelected}
          onMirror={mirrorSelected}
          onAutoNumber={autoNumberAll}
          onSelectEntity={onSelectEntity}
          crossLinks={crossLinks}
          onGoTo={goToEntity}
          onClose={closePanel}
        />
      </div>

      <div className="cad-mobile-bar">
        <button
          type="button"
          className={`cad-text-btn ${mobilePanel === 'library' ? 'tour-on' : ''}`}
          data-guide="library-open"
          onClick={() => setMobilePanel((p) => (p === 'library' ? null : 'library'))}
          disabled={readOnly}
        >
          <Icon name="symbol" size={14} /> Symboles
        </button>
        <button
          type="button"
          className={`cad-text-btn ${mobilePanel === 'inspector' ? 'tour-on' : ''}`}
          data-guide="inspector-open"
          onClick={() => setMobilePanel((p) => (p === 'inspector' ? null : 'inspector'))}
        >
          <Icon name="cursor" size={14} /> Propriétés{selectedIds.size > 0 ? ` (${selectedIds.size})` : ''}
        </button>
        <button type="button" className="cad-icon-btn" onClick={fitView} title="Ajuster à la feuille">
          <Icon name="fit" size={16} />
        </button>
      </div>

      {pendingReplace && (
        <Modal label="Remplacer le projet en cours" className="cad-confirm" onClose={() => setPendingReplace(null)}>
          <div className="cad-account-head">
            <strong>Remplacer le projet en cours ?</strong>
          </div>
          <p>
            « {stored.name} » va être remplacé dans l’atelier. « Annuler » (Ctrl+Z) le fait revenir tant que
            cette page reste ouverte. Pour le garder ensuite, exportez-le d’abord en JSON.
          </p>
          <div className="cad-confirm-actions">
            {/* First, so that the dialog opens with the harmless choice focused. */}
            <button type="button" className="btn-soft" onClick={() => setPendingReplace(null)}>
              Garder mon projet
            </button>
            <button type="button" className="btn-soft" onClick={handleExportJson}>
              Exporter en JSON
            </button>
            <button
              type="button"
              className="btn-soft danger"
              onClick={() => {
                setPendingReplace(null);
                pendingReplace();
              }}
            >
              Remplacer
            </button>
          </div>
        </Modal>
      )}

      {dialog === 'title' && (
        <TitleBlockDialog
          project={stored}
          folioName={folioName(stored, activeFolio)}
          onSave={saveTitleBlock}
          onClose={() => setDialog(null)}
        />
      )}
      {dialog === 'blocks' && <BlocksDialog onPick={onPickBlock} onClose={() => setDialog(null)} />}
      {dialog === 'lists' && (
        <ListsDialog project={stored} symbolMap={symbolMap} isPro={isPro} onClose={() => setDialog(null)} />
      )}

      {accountOpen && (
        <Suspense>
          <AccountPanel
            project={stored}
            isPro={isPro}
            onAccount={refreshPlan}
            onClose={() => setAccountOpen(false)}
            onOpenProject={(next) => {
              confirmReplace(() => {
                setGuideMode(null);
                resetWorkspace(next);
                showToast('Projet ouvert depuis le serveur');
              });
            }}
          />
        </Suspense>
      )}

      <div className="cad-status">
        {simple ? (
          <span>
            Affichage simple{' '}
            <button type="button" className="cad-status-link" onClick={toggleSimple}>
              Tout afficher
            </button>
          </span>
        ) : (
          <>
            <span>
              X {cursorWorld ? Math.round(cursorWorld.x) : '—'} · Y {cursorWorld ? Math.round(cursorWorld.y) : '—'} mm
            </span>
            <span>Zoom {zoomPercent} %</span>
            <span>Grille {FOLIO.grid} mm {showGrid ? 'affichée' : 'masquée'}</span>
            <span>Accrochage {snap ? 'actif' : 'inactif'}</span>
            <span>Outil : {TOOL_LABELS[tool]}</span>
            <span>
              {project.entities.length} objet{project.entities.length > 1 ? 's' : ''}
              {isPro && ` · ${potentials.nets.length} potentiel${potentials.nets.length > 1 ? 's' : ''}`}
            </span>
          </>
        )}
        <span className={`cad-status-right ${saveState === 'saved' ? '' : 'warn'}`}>
          {saveState === 'saved'
            ? 'Sauvegarde locale automatique'
            : saveState === 'conflict'
              ? 'Sauvegarde en pause'
              : 'Projet non sauvegardé'}
        </span>
      </div>
    </div>
  );
}
