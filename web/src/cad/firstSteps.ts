import type { Entity, SymbolDef } from './types';
import { allPins } from './symbols';

/** Preferences of the workshop itself: kept apart from the project, so that importing one never changes them. */
const WELCOME_KEY = 'lammecad-mise-en-route';
const DISPLAY_KEY = 'lammecad-affichage';

function read(key: string): string | null {
  try {
    return window.localStorage.getItem(key);
  } catch {
    return null;
  }
}

function write(key: string, value: string | null): void {
  try {
    if (value === null) window.localStorage.removeItem(key);
    else window.localStorage.setItem(key, value);
  } catch {
    // Storage blocked: the choice only lasts as long as the page.
  }
}

/** The welcome card comes back at every opening until the user says otherwise. */
export const welcomeWanted = () => read(WELCOME_KEY) !== 'non';
export const setWelcomeWanted = (wanted: boolean) => write(WELCOME_KEY, wanted ? null : 'non');

/** Simple display (the default) shows only what a first drawing needs. */
export const simpleDisplay = () => read(DISPLAY_KEY) !== 'complet';
export const setSimpleDisplay = (simple: boolean) => write(DISPLAY_KEY, simple ? null : 'complet');

/** Symbols offered first in the simple display, in the order of a small control circuit. */
export const COMMON_SYMBOLS = [
  'iec.ctrl.pb_no',
  'iec.ctrl.led',
  'iec.ctrl.pb_nc',
  'iec.ctrl.estop',
  'iec.ctrl.sel2_hold',
  'iec.relay.coil_aux',
  'iec.relay.contact_no',
  'iec.relay.contact_nc',
  'iec.relay.contact_power_3p',
  'iec.prot.fuse',
  'iec.mach.smps_24v',
  'iec.mach.battery',
  'iec.mach.control_transformer',
  'iec.ctrl.limit_no',
  'iec.ctrl.buzzer',
  'iec.term.single',
  'iec.term.earth_pe'
];

export const LESSON_BUTTON = 'iec.ctrl.pb_no';

export type LessonStep = 'pick' | 'place' | 'second' | 'wire' | 'tag' | 'export';
export const LESSON_STEPS: LessonStep[] = ['pick', 'place', 'second', 'wire', 'tag', 'export'];

/** True when one wire joins pins of two different symbols. */
export function hasPinToPinWire(entities: Entity[], symbolMap: Map<string, SymbolDef>): boolean {
  const pins = allPins(entities, symbolMap);
  const at = (p: { x: number; y: number }) =>
    pins.filter((pin) => Math.hypot(pin.x - p.x, pin.y - p.y) < 0.1).map((pin) => pin.entityId);
  return entities.some((e) => {
    if (e.kind !== 'wire' || e.points.length < 2) return false;
    const from = at(e.points[0]);
    const to = at(e.points[e.points.length - 1]);
    return from.some((id) => to.some((other) => other !== id));
  });
}

/**
 * Step the user is on: the first one the drawing does not show as done. Nothing is counted apart,
 * so undoing or deleting brings the matching step back.
 */
export function lessonStep(
  entities: Entity[],
  symbolMap: Map<string, SymbolDef>,
  picking: boolean,
  exported: boolean
): LessonStep | 'done' {
  const symbols = entities.filter((e) => e.kind === 'symbol');
  if (symbols.length === 0) return picking ? 'place' : 'pick';
  if (new Set(symbols.map((s) => s.symbolKey)).size < 2) return 'second';
  if (!hasPinToPinWire(entities, symbolMap)) return 'wire';
  if (!symbols.some((s) => s.tag.trim() !== '' && !s.tag.includes('?'))) return 'tag';
  return exported ? 'done' : 'export';
}
