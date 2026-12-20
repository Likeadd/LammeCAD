import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type { PointerEvent as ReactPointerEvent } from 'react';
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
  fitCamera,
  hitTest,
  moveEntity,
  nextZ,
  orthogonalPath,
  screenToWorld,
  snapToGrid,
  sortByZDesc,
  transformLocal,
  uid,
  zoomAt
} from './geometry';
import { allPins, entityBounds, nearestPin, nextTag } from './symbols';
import { autoNumber, computePotentials, NO_POTENTIALS, verify } from './potentials';
import { renderScene } from './render';
import { createDemoProject, createEmptyProject } from './demo';
import {
  exportProjectJson,
  exportProjectPng,
  importProjectFile,
  loadProject,
  saveProject
} from './storage';
import { useHistory } from './useHistory';
import { SymbolLibrary } from './SymbolLibrary';
import { Inspector, type InspectorTab } from './Inspector';
import { Icon } from '../components/Icons';
import { AccountPanel } from '../account/AccountPanel';
import { fetchIsPro, loadAccount, type CloudAccount } from '../account/cloud';

type DragState =
  | { type: 'pan'; lastX: number; lastY: number }
  | {
      type: 'move';
      startWorld: Point;
      original: ProjectState;
      selectedIds: Set<string>;
      moved: boolean;
    }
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

const TOOLS: Tool[] = ['select', 'symbol', 'wire', 'text', 'rect', 'line', 'circle', 'pan'];

const TOUR: { title: string; body: string }[] = [
  {
    title: 'Un folio complet, déjà câblé',
    body: 'L’atelier charge un exemple 24 V : alimentation, boutons, bobine K1, voyant et alarme. Tous les objets restent modifiables.'
  },
  {
    title: 'Sélectionnez et inspectez',
    body: 'La bobine K1 est sélectionnée. L’inspecteur affiche son repère, sa rotation, son miroir et l’état de ses broches.'
  },
  {
    title: 'Les potentiels se calculent',
    body: 'Ouvrez l’onglet Potentiels : chaque fil rejoint son potentiel. Cliquez un potentiel pour le mettre en évidence sur le folio.'
  },
  {
    title: 'Le contrôle suit le dessin',
    body: 'L’onglet Contrôle vérifie le folio : broche non connectée, repère en double, fil sans segment. Sur cet exemple, tout est cohérent ; sur le vôtre, chaque anomalie est cliquable.'
  },
  {
    title: 'Emportez le folio',
    body: 'Exportez en PNG pour partager ou en JSON pour rouvrir le projet. La sauvegarde locale du navigateur reste automatique.'
  }
];

/** Tour steps that differ when the plan does not include the electrical engine. */
const TOUR_FREE: Record<number, { title: string; body: string }> = {
  1: {
    title: 'Sélectionnez et modifiez',
    body: 'La bobine K1 est sélectionnée. L’inspecteur affiche son repère, sa position, sa rotation et son miroir.'
  },
  2: {
    title: 'Avec Pro, les potentiels se calculent',
    body: 'Chaque fil rejoint son potentiel et reçoit son numéro automatiquement. Dans la version gratuite, vous numérotez les fils à la main.'
  },
  3: {
    title: 'Avec Pro, le contrôle suit le dessin',
    body: 'Broche non connectée, repère en double, fil sans segment : Pro signale chaque anomalie et vous y emmène en un clic.'
  }
};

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

export function CadStudio() {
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
      <div className="cad-loading">
        <span className="cad-spinner" />
        <span>Chargement de la bibliothèque de symboles…</span>
      </div>
    );
  }
  return <CadWorkspace symbols={symbols} symbolMap={symbolMap} />;
}

function CadWorkspace({
  symbols,
  symbolMap
}: {
  symbols: SymbolDef[];
  symbolMap: Map<string, SymbolDef>;
}) {
  const initialProject = useMemo(() => loadProject() ?? createDemoProject(symbolMap), [symbolMap]);
  const {
    state: project,
    setState: setProject,
    commit,
    commitTransient,
    undo,
    redo,
    reset,
    canUndo,
    canRedo
  } = useHistory<ProjectState>(initialProject);

  const [size, setSize] = useState({ w: 900, h: 620 });
  const [camera, setCamera] = useState<Camera>({ x: 0, y: 0, zoom: 2 });
  const [selectedIds, setSelectedIds] = useState<Set<string>>(new Set());
  const [hoverId, setHoverId] = useState<string | null>(null);
  const [tool, setTool] = useState<Tool>('select');
  const [activeSymbolKey, setActiveSymbolKey] = useState<string | null>(null);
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
  const [tourStep, setTourStep] = useState<number | null>(null);
  const [marquee, setMarquee] = useState<{ x1: number; y1: number; x2: number; y2: number } | null>(null);
  const [inspectorTab, setInspectorTab] = useState<InspectorTab>('props');
  const [highlightNet, setHighlightNet] = useState<number | null>(null);
  const [toast, setToast] = useState<string | null>(null);
  const [helpOpen, setHelpOpen] = useState(false);
  const [accountOpen, setAccountOpen] = useState(false);
  const [spaceDown, setSpaceDown] = useState(false);
  const [isPro, setIsPro] = useState(false);

  // The plan always comes from the server; without an answer the workshop stays on the free plan.
  const planRequest = useRef(0);
  const refreshPlan = useCallback((account: CloudAccount | null) => {
    const id = ++planRequest.current;
    const apply = (pro: boolean) => {
      if (id !== planRequest.current) return;
      setIsPro(pro);
      if (!pro) setHighlightNet(null);
    };
    if (!account) apply(false);
    else fetchIsPro(account.token).then(apply, () => apply(false));
  }, []);
  useEffect(() => refreshPlan(loadAccount()), [refreshPlan]);

  const wrapRef = useRef<HTMLDivElement>(null);
  const canvasRef = useRef<HTMLCanvasElement>(null);
  const fileInputRef = useRef<HTMLInputElement>(null);
  const dragRef = useRef<DragState | null>(null);
  const spaceRef = useRef(false);
  const hoveringCanvasRef = useRef(false);
  const fittedRef = useRef(false);
  const projectRef = useRef(project);
  projectRef.current = project;

  const showToast = useCallback((message: string) => setToast(message), []);
  useEffect(() => {
    if (!toast) return;
    const t = setTimeout(() => setToast(null), 2600);
    return () => clearTimeout(t);
  }, [toast]);

  // Debounced autosave: dragging and typing no longer write to localStorage on every frame.
  useEffect(() => {
    const id = window.setTimeout(() => saveProject(project), 350);
    return () => window.clearTimeout(id);
  }, [project]);
  useEffect(() => {
    const flush = () => saveProject(projectRef.current);
    window.addEventListener('pagehide', flush);
    return () => window.removeEventListener('pagehide', flush);
  }, []);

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

  const potentials = useMemo(
    () => (isPro ? computePotentials(project.entities, symbolMap) : NO_POTENTIALS),
    [isPro, project.entities, symbolMap]
  );
  const issues = useMemo(
    () => (isPro ? verify(project.entities, symbolMap, potentials) : []),
    [isPro, project.entities, symbolMap, potentials]
  );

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
    const near = nearestPin(pins, cursorWorld, 6 / camera.zoom);
    if (near) return { x: near.x, y: near.y };
    return snap ? snapToGrid(cursorWorld) : cursorWorld;
  }, [tool, cursorWorld, pins, camera.zoom, snap]);

  const symbolNearPin = useMemo(() => {
    if (tool !== 'symbol' || !cursorWorld) return null;
    return nearestPin(pins, cursorWorld, 6 / camera.zoom);
  }, [tool, cursorWorld, pins, camera.zoom]);

  const ghost = useMemo(() => {
    if (tool !== 'symbol' || !activeDef || !cursorWorld) return null;
    if (symbolNearPin && activeDef.connectionPoints && activeDef.connectionPoints.length > 0) {
      const local = activeDef.connectionPoints[0].position;
      const t = transformLocal({ x: local[0], y: local[1] }, rotation, mirror);
      return {
        def: activeDef,
        x: symbolNearPin.x - t.x,
        y: symbolNearPin.y - t.y,
        rotation,
        mirror
      };
    }
    const p = snap ? snapToGrid(cursorWorld) : cursorWorld;
    return { def: activeDef, x: p.x, y: p.y, rotation, mirror };
  }, [tool, activeDef, cursorWorld, symbolNearPin, snap, rotation, mirror]);

  const wirePreview = useMemo(() => {
    if (tool !== 'wire' || wireDraft.length === 0 || !wireSnapPoint) return null;
    return orthogonalPath(wireDraft[wireDraft.length - 1], wireSnapPoint, shiftDown);
  }, [tool, wireDraft, wireSnapPoint, shiftDown]);

  const snapIndicator = useMemo(() => {
    if (tool === 'wire') return wireSnapPoint;
    if (tool === 'symbol' && symbolNearPin) return { x: symbolNearPin.x, y: symbolNearPin.y };
    return null;
  }, [tool, wireSnapPoint, symbolNearPin]);

  // Main canvas render.
  useEffect(() => {
    const canvas = canvasRef.current;
    if (!canvas) return;
    const dpr = Math.min(window.devicePixelRatio || 1, 2);
    const cw = Math.max(1, Math.round(size.w * dpr));
    const ch = Math.max(1, Math.round(size.h * dpr));
    // Resizing clears the canvas and reallocates its backing store, so only touch it on change.
    if (canvas.width !== cw) canvas.width = cw;
    if (canvas.height !== ch) canvas.height = ch;
    const ctx = canvas.getContext('2d');
    if (!ctx) return;
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    renderScene(ctx, {
      project,
      symbolMap,
      camera,
      width: size.w,
      height: size.h,
      selectedIds,
      hoverId,
      highlightWireIds,
      highlightPinKeys,
      showGrid,
      showPins,
      ghost,
      wireDraft,
      wirePreview,
      rectDraft,
      shapeDraft,
      marquee,
      snapPoint: snapIndicator
    });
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
    rectDraft,
    shapeDraft,
    marquee,
    snapIndicator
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
      const near = nearestPin(pins, world, 6 / camera.zoom);
      if (near) return { x: near.x, y: near.y };
      return snap ? snapToGrid(world) : world;
    },
    [pins, camera.zoom, snap]
  );

  const finishWire = useCallback(() => {
    if (wireDraft.length < 2) {
      setWireDraft([]);
      return;
    }
    const points = wireDraft.filter(
      (p, i, arr) => i === 0 || Math.hypot(p.x - arr[i - 1].x, p.y - arr[i - 1].y) > 0.01
    );
    if (points.length < 2) {
      setWireDraft([]);
      return;
    }
    const ent: WireEntity = {
      id: uid(),
      kind: 'wire',
      points,
      wireClass: 'control',
      z: nextZ(project.entities)
    };
    const withWire = [...project.entities, ent];
    const nextEntities = isPro ? autoNumber(withWire, symbolMap) : withWire;
    commit({ ...project, entities: nextEntities });
    setWireDraft([]);
    showToast(isPro ? 'Fil ajouté et numéroté par potentiel' : 'Fil ajouté');
  }, [wireDraft, project, symbolMap, isPro, commit, showToast]);

  // Automatic tagging is a Pro feature: the free plan only gets the letter, to complete by hand.
  const newTag = useCallback(
    (def: SymbolDef, entities: Entity[]) =>
      isPro ? nextTag(def, entities) : `${(def.functionLetter || 'A').toUpperCase()}?`,
    [isPro]
  );

  const deleteSelected = useCallback(() => {
    if (selectedIds.size === 0) return;
    commit({ ...project, entities: project.entities.filter((e) => !selectedIds.has(e.id)) });
    setSelectedIds(new Set());
    setHighlightNet(null);
    showToast('Sélection supprimée');
  }, [selectedIds, project, commit, showToast]);

  const duplicateSelected = useCallback(() => {
    const selected = project.entities.filter((e) => selectedIds.has(e.id));
    if (selected.length === 0) return;
    const nextEntities = [...project.entities];
    const copies: Entity[] = [];
    for (const e of selected) {
      if (e.kind === 'symbol') {
        const def = symbolMap.get(e.symbolKey);
        const copy: SymbolEntity = {
          ...e,
          id: uid(),
          x: e.x + 10,
          y: e.y + 10,
          tag: def ? newTag(def, nextEntities) : e.tag,
          z: nextZ(nextEntities)
        };
        nextEntities.push(copy);
        copies.push(copy);
      } else if (e.kind === 'wire') {
        const copy: WireEntity = {
          ...e,
          id: uid(),
          points: e.points.map((p) => ({ x: p.x + 10, y: p.y + 10 })),
          z: nextZ(nextEntities)
        };
        nextEntities.push(copy);
        copies.push(copy);
      } else if (e.kind === 'text') {
        const copy: TextEntity = { ...e, id: uid(), x: e.x + 10, y: e.y + 10, z: nextZ(nextEntities) };
        nextEntities.push(copy);
        copies.push(copy);
      } else {
        const copy: ShapeEntity = {
          ...e,
          id: uid(),
          points: e.points.map((p) => ({ x: p.x + 10, y: p.y + 10 })),
          z: nextZ(nextEntities)
        };
        nextEntities.push(copy);
        copies.push(copy);
      }
    }
    commit({ ...project, entities: nextEntities });
    setSelectedIds(new Set(copies.map((c) => c.id)));
    showToast('Sélection dupliquée');
  }, [selectedIds, project, symbolMap, newTag, commit, showToast]);

  const rotateSelected = useCallback(() => {
    if (!project.entities.some((e) => selectedIds.has(e.id) && e.kind === 'symbol')) return;
    const next = project.entities.map((e) =>
      selectedIds.has(e.id) && e.kind === 'symbol'
        ? { ...e, rotation: (((e.rotation || 0) + 90) % 360 + 360) % 360 }
        : e
    );
    commit({ ...project, entities: next });
  }, [selectedIds, project, commit]);

  const mirrorSelected = useCallback(() => {
    if (!project.entities.some((e) => selectedIds.has(e.id) && e.kind === 'symbol')) return;
    const next = project.entities.map((e) =>
      selectedIds.has(e.id) && e.kind === 'symbol' ? { ...e, mirror: !e.mirror } : e
    );
    commit({ ...project, entities: next });
  }, [selectedIds, project, commit]);

  const updateSelected = useCallback(
    (patch: Record<string, unknown>) => {
      if (!selectedEntity) return;
      const updated = { ...selectedEntity, ...patch } as Entity;
      commit({
        ...project,
        entities: project.entities.map((e) => (e.id === selectedEntity.id ? updated : e))
      });
    },
    [selectedEntity, project, commit]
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
    commit({ ...project, entities: autoNumber(project.entities, symbolMap) });
    showToast('Fils numérotés par potentiel');
  }, [isPro, project, symbolMap, commit, showToast]);

  const resetWorkspace = useCallback(
    (next: ProjectState) => {
      reset(next);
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
    [reset, fitView]
  );

  const handleNew = () => {
    setTourStep(null);
    resetWorkspace(createEmptyProject());
    showToast('Nouveau folio créé');
  };

  const handleDemo = () => {
    setTourStep(null);
    resetWorkspace(createDemoProject(symbolMap));
    showToast('Exemple chargé');
  };

  // Guided tour: each step sets up the workspace so the user sees the point described.
  const applyTourStep = useCallback(
    (step: number) => {
      setTourStep(step);
      setWireDraft([]);
      setRectDraft(null);
      setShapeDraft(null);
      setMarquee(null);
      setHighlightNet(null);
      setSelectedIds(new Set());
      setTool('select');
      setInspectorTab('props');
      if (step === 0) {
        resetWorkspace(createDemoProject(symbolMap));
        setInspectorTab(isPro ? 'nets' : 'props');
      } else if (step === 1) {
        const coil =
          projectRef.current.entities.find(
            (e) => e.kind === 'symbol' && e.tag === 'K1' && e.symbolKey.includes('coil')
          ) ??
          projectRef.current.entities.find((e) => e.kind === 'symbol' && e.tag === 'K1');
        if (coil) setSelectedIds(new Set([coil.id]));
        setInspectorTab('props');
      } else if (step === 2) {
        let best = -1;
        let maxPins = -1;
        potentials.nets.forEach((net, index) => {
          if (net.pins.length > maxPins) {
            maxPins = net.pins.length;
            best = index;
          }
        });
        if (best >= 0) setHighlightNet(best);
        setInspectorTab('nets');
      } else if (step === 3) {
        setInspectorTab('check');
      }
    },
    [resetWorkspace, symbolMap, potentials, isPro]
  );

  const handleImport = async (file: File | undefined) => {
    if (!file) return;
    try {
      const next = await importProjectFile(file);
      resetWorkspace(next);
      showToast('Projet importé');
    } catch (e) {
      showToast(e instanceof Error ? e.message : 'Import impossible');
    }
  };

  const handleExportJson = () => {
    exportProjectJson(project);
    showToast('Projet JSON exporté');
  };

  const handleExportPng = async () => {
    try {
      await exportProjectPng(project, symbolMap);
      showToast('Folio exporté en PNG');
    } catch (e) {
      showToast(e instanceof Error ? e.message : 'Export PNG impossible');
    }
  };

  const onPickSymbol = useCallback((def: SymbolDef) => {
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
  const onPointerDown = (e: ReactPointerEvent<HTMLCanvasElement>) => {
    const canvas = canvasRef.current;
    if (!canvas) return;
    canvas.focus({ preventScroll: true });
    const { sx, sy, world } = getCanvasPoint(e);
    canvas.setPointerCapture(e.pointerId);

    if (e.button === 1 || tool === 'pan' || spaceRef.current) {
      dragRef.current = { type: 'pan', lastX: sx, lastY: sy };
      e.preventDefault();
      return;
    }
    if (e.button !== 0) return;
    if (tool === 'wire' && e.detail >= 2) return;

    if (tool === 'select') {
      const hit = hitTest(sortedDesc, symbolMap, world, camera.zoom);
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
          dragRef.current = {
            type: 'move',
            startWorld: world,
            original: project,
            selectedIds: nextSel,
            moved: false
          };
        }
        return;
      }
      if (!e.shiftKey) setSelectedIds(new Set());
      dragRef.current = { type: 'marquee', startWorld: world, additive: e.shiftKey };
      setMarquee({ x1: world.x, y1: world.y, x2: world.x, y2: world.y });
      return;
    }

    if (tool === 'symbol' && activeDef) {
      let gx: number;
      let gy: number;
      if (symbolNearPin && activeDef.connectionPoints && activeDef.connectionPoints.length > 0) {
        const local = activeDef.connectionPoints[0].position;
        const t = transformLocal({ x: local[0], y: local[1] }, rotation, mirror);
        gx = symbolNearPin.x - t.x;
        gy = symbolNearPin.y - t.y;
      } else {
        const p = snap ? snapToGrid(world) : world;
        gx = p.x;
        gy = p.y;
      }
      const ent: SymbolEntity = {
        id: uid(),
        kind: 'symbol',
        symbolKey: activeDef.key,
        x: gx,
        y: gy,
        rotation,
        mirror,
        tag: newTag(activeDef, project.entities),
        z: nextZ(project.entities)
      };
      commit({ ...project, entities: [...project.entities, ent] });
      setSelectedIds(new Set([ent.id]));
      showToast(`${ent.tag} · ${activeDef.name}`);
      return;
    }

    if (tool === 'wire') {
      const p = snapForWire(world);
      if (wireDraft.length === 0) {
        setWireDraft([{ x: p.x, y: p.y }]);
      } else {
        const last = wireDraft[wireDraft.length - 1];
        const path = orthogonalPath(last, { x: p.x, y: p.y }, e.shiftKey);
        const end = path[path.length - 1];
        if (Math.hypot(end.x - last.x, end.y - last.y) > 0.01) {
          setWireDraft([...wireDraft, ...path.slice(1)]);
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
    setCursorWorld(world);
    setShiftDown(e.shiftKey);
    const drag = dragRef.current;
    if (!drag) {
      if (tool === 'select') {
        const hit = hitTest(sortedDesc, symbolMap, world, camera.zoom);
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
      const nextEntities = drag.original.entities.map((ent) =>
        drag.selectedIds.has(ent.id) ? moveEntity(ent, dx, dy, snap) : ent
      );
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
    const drag = dragRef.current;
    dragRef.current = null;
    if (!drag) return;

    if (drag.type === 'move') {
      if (drag.moved) commitTransient(drag.original);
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
    const drag = dragRef.current;
    if (drag?.type === 'move' && drag.moved) commitTransient(drag.original);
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

  const onDoubleClick = () => {
    if (tool === 'wire') finishWire();
  };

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
      if (isTyping()) return;
      if (!canvasActive()) return;

      if (e.code === 'Space') {
        spaceRef.current = true;
        setSpaceDown(true);
        e.preventDefault();
        return;
      }
      const key = e.key.toLowerCase();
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
      if ((e.ctrlKey || e.metaKey) && key === 'a') {
        e.preventDefault();
        setSelectedIds(new Set(project.entities.map((x) => x.id)));
        return;
      }
      if (e.ctrlKey || e.metaKey || e.altKey) return;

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
    fitView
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
        : 'Cliquez pour le coude suivant · Maj = vertical d’abord · Entrée ou double-clic pour terminer';
    }
    if (tool === 'text') return 'Cliquez sur le folio pour poser un texte';
    if (tool === 'rect') return 'Glissez pour tracer un rectangle';
    if (tool === 'line') return 'Cliquez et glissez pour tracer une ligne';
    if (tool === 'circle') return 'Cliquez au centre et glissez pour tracer un cercle';
    return 'Glissez pour déplacer la vue';
  }, [tool, activeDef, wireDraft.length]);

  const cursor =
    tool === 'pan' || spaceDown
      ? 'grab'
      : tool === 'select'
        ? 'default'
        : tool === 'text'
          ? 'text'
          : 'crosshair';

  const tour = (step: number) => (isPro ? undefined : TOUR_FREE[step]) ?? TOUR[step];

  const zoomPercent = Math.round((camera.zoom / 3) * 100);

  return (
    <div className="cad-shell">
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
            1 · Folio 1{project.extraFolios && project.extraFolios.length > 0 ? ` · +${project.extraFolios.length} folio(s) conservé(s)` : ''}
          </span>
        </div>

        <div className="cad-top-actions">
          <button type="button" className="cad-icon-btn" onClick={undo} disabled={!canUndo} title="Annuler (Ctrl+Z)">
            <Icon name="undo" size={16} />
          </button>
          <button type="button" className="cad-icon-btn" onClick={redo} disabled={!canRedo} title="Rétablir (Ctrl+Y)">
            <Icon name="redo" size={16} />
          </button>
          <span className="cad-sep" />
          <button type="button" className="cad-text-btn" onClick={handleNew}>
            Nouveau
          </button>
          <button type="button" className="cad-text-btn" onClick={handleDemo}>
            Exemple
          </button>
          <button
            type="button"
            className={`cad-text-btn ${tourStep !== null ? 'tour-on' : ''}`}
            onClick={() => applyTourStep(tourStep === null ? 0 : tourStep)}
            title="Visite guidée de l’atelier"
          >
            <Icon name="play" size={13} /> Visite
          </button>
          <button type="button" className="cad-text-btn" onClick={() => fileInputRef.current?.click()}>
            <Icon name="upload" size={14} /> Importer
          </button>
          <button type="button" className="cad-text-btn" onClick={handleExportJson}>
            <Icon name="download" size={14} /> JSON
          </button>
          <button type="button" className="cad-text-btn primary" onClick={handleExportPng}>
            <Icon name="image" size={14} /> PNG
          </button>
          <button
            type="button"
            className={`cad-text-btn ${accountOpen ? 'tour-on' : ''}`}
            onClick={() => setAccountOpen((v) => !v)}
            title="Compte en ligne (serveur de développement)"
          >
            <Icon name="user" size={14} /> Compte
          </button>
          <button
            type="button"
            className={`cad-icon-btn ${helpOpen ? 'active' : ''}`}
            onClick={() => setHelpOpen((v) => !v)}
            title="Aide et raccourcis"
          >
            <Icon name="help" size={16} />
          </button>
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

      <div className="cad-body">
        <SymbolLibrary
          symbols={symbols}
          activeKey={activeSymbolKey}
          onPick={onPickSymbol}
          onPlaceCenter={onPlaceCenter}
        />

        <div className="cad-stage">
          <div className="cad-toolbar">
            <div className="cad-tools">
              {TOOLS.map((t) => (
                <button
                  key={t}
                  type="button"
                  className={`cad-tool ${tool === t ? 'active' : ''}`}
                  onClick={() => {
                    if (t === 'symbol' && !activeDef) {
                      showToast('Choisissez d’abord un symbole dans la bibliothèque');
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
              <span className="cad-sep" />
              <button
                type="button"
                className={`cad-icon-btn ${showGrid ? 'active' : ''}`}
                onClick={() => setShowGrid((v) => !v)}
                title="Afficher la grille"
                aria-pressed={showGrid}
              >
                <Icon name="grid" size={16} />
              </button>
              <button
                type="button"
                className={`cad-icon-btn ${snap ? 'active' : ''}`}
                onClick={() => setSnap((v) => !v)}
                title="Accrochage grille et broches"
                aria-pressed={snap}
              >
                <Icon name="magnet" size={16} />
              </button>
              <button
                type="button"
                className={`cad-icon-btn ${showPins ? 'active' : ''}`}
                onClick={() => setShowPins((v) => !v)}
                title="Afficher les broches"
                aria-pressed={showPins}
              >
                <span className="pin-dot-btn" />
              </button>
            </div>
          </div>

          <div className="cad-canvas-wrap" ref={wrapRef}>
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
            <div className="cad-hint">
              <span className="cad-hint-dot" />
              {hint}
            </div>
            {toast && <div className="cad-toast">{toast}</div>}
            {tourStep !== null && (
              <div className="cad-tour" role="dialog" aria-label="Visite guidée">
                <div className="cad-tour-head">
                  <span className="cad-tour-count">
                    Visite · {tourStep + 1}/{TOUR.length}
                  </span>
                  <button
                    type="button"
                    className="cad-icon-btn"
                    onClick={() => setTourStep(null)}
                    title="Quitter la visite"
                  >
                    <Icon name="close" size={15} />
                  </button>
                </div>
                <strong>{tour(tourStep).title}</strong>
                <p>{tour(tourStep).body}</p>
                <div className="cad-tour-actions">
                  <button
                    type="button"
                    className="btn-soft btn-small"
                    disabled={tourStep === 0}
                    onClick={() => applyTourStep(tourStep - 1)}
                  >
                    Précédent
                  </button>
                  {tourStep < TOUR.length - 1 ? (
                    <button
                      type="button"
                      className="cad-tour-next"
                      onClick={() => applyTourStep(tourStep + 1)}
                    >
                      Suivant <span aria-hidden="true">→</span>
                    </button>
                  ) : (
                    <button
                      type="button"
                      className="cad-tour-next"
                      onClick={() => {
                        setTourStep(null);
                        showToast('Visite terminée — à vous de dessiner');
                      }}
                    >
                      Terminer
                    </button>
                  )}
                </div>
              </div>
            )}
            {helpOpen && (
              <div className="cad-help" role="dialog" aria-label="Aide et raccourcis">
                <div className="cad-help-head">
                  <strong>Aide et raccourcis</strong>
                  <button type="button" className="cad-icon-btn" onClick={() => setHelpOpen(false)}>
                    <Icon name="close" size={15} />
                  </button>
                </div>
                <p>Les raccourcis s’activent quand la souris est sur le folio.</p>
                <ul>
                  <li><kbd>Molette</kbd><span>Zoom autour du curseur</span></li>
                  <li><kbd>Espace</kbd> + glisser<span>Déplacer la vue</span></li>
                  <li><kbd>R</kbd> / <kbd>M</kbd><span>Pivoter / miroir un symbole</span></li>
                  <li><kbd>Ctrl</kbd> + <kbd>D</kbd><span>Dupliquer la sélection</span></li>
                  <li><kbd>Suppr</kbd><span>Supprimer la sélection</span></li>
                  <li><kbd>Ctrl</kbd> + <kbd>Z</kbd><span>Annuler</span></li>
                  <li><kbd>Échap</kbd><span>Annuler l’outil et la sélection</span></li>
                  <li><kbd>0</kbd><span>Ajuster la feuille</span></li>
                </ul>
                <div className="cad-help-type">
                  <span><i className="dot power" /> Puissance</span>
                  <span><i className="dot control" /> Commande</span>
                  <span><i className="dot neutral" /> Neutre</span>
                </div>
              </div>
            )}
          </div>
        </div>

        <Inspector
          isPro={isPro}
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
          onDelete={deleteSelected}
          onDuplicate={duplicateSelected}
          onRotate={rotateSelected}
          onMirror={mirrorSelected}
          onAutoNumber={autoNumberAll}
          onSelectEntity={onSelectEntity}
        />
      </div>

      {accountOpen && (
        <AccountPanel
          project={project}
          isPro={isPro}
          onAccount={refreshPlan}
          onClose={() => setAccountOpen(false)}
          onOpenProject={(next) => {
            setTourStep(null);
            resetWorkspace(next);
            showToast('Projet ouvert depuis le serveur');
          }}
        />
      )}

      <div className="cad-status">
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
        <span className="cad-status-right">Sauvegarde locale automatique</span>
      </div>
    </div>
  );
}
