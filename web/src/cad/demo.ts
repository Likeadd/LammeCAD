import type { Entity, Point, ProjectState, SymbolDef, SymbolEntity, TextEntity, WireEntity } from './types';
import { uid } from './geometry';
import { allFolios } from './folios';
import { autoNumber } from './potentials';

export function createEmptyProject(name = 'Nouveau projet'): ProjectState {
  return { name, entities: [] };
}

export function createDemoProject(symbolMap: Map<string, SymbolDef>): ProjectState {
  const entities: Entity[] = [];
  let z = 1;

  const addSymbol = (
    symbolKey: string,
    x: number,
    y: number,
    tag: string,
    rotation = 0,
    mirror = false
  ): SymbolEntity => {
    const e: SymbolEntity = {
      id: uid(),
      kind: 'symbol',
      symbolKey,
      x,
      y,
      rotation,
      mirror,
      tag,
      z: z++
    };
    entities.push(e);
    return e;
  };

  const addWire = (points: Point[], wireClass = 'control', number?: string): WireEntity => {
    const e: WireEntity = { id: uid(), kind: 'wire', points, wireClass, number, z: z++ };
    entities.push(e);
    return e;
  };

  const addText = (x: number, y: number, text: string, height = 2.8): TextEntity => {
    const e: TextEntity = { id: uid(), kind: 'text', x, y, text, height, z: z++ };
    entities.push(e);
    return e;
  };

  // Alimentation 24 V DC
  addSymbol('iec.mach.battery', 50, 130, 'G1');

  // Rails +24 V et 0 V
  addWire([{ x: 50, y: 115 }, { x: 50, y: 55 }, { x: 360, y: 55 }], 'power');
  addWire([{ x: 50, y: 145 }, { x: 50, y: 235 }, { x: 360, y: 235 }], 'neutral');

  // Chaine de commande : arrêt d'urgence, arrêt, marche, bobine K1
  addSymbol('iec.ctrl.estop', 100, 85, 'S1');
  addSymbol('iec.ctrl.pb_nc', 100, 125, 'S2');
  addSymbol('iec.ctrl.pb_no', 100, 165, 'S3');
  addSymbol('iec.relay.coil_aux', 100, 205, 'K1');

  addWire([{ x: 100, y: 55 }, { x: 100, y: 75 }], 'power');
  addWire([{ x: 100, y: 95 }, { x: 100, y: 115 }], 'control');
  addWire([{ x: 100, y: 135 }, { x: 100, y: 155 }], 'control');
  addWire([{ x: 100, y: 175 }, { x: 100, y: 195 }], 'control');
  addWire([{ x: 100, y: 215 }, { x: 100, y: 235 }], 'neutral');

  // Contact de maintien K1 en parallèle du bouton marche
  addSymbol('iec.relay.contact_no', 160, 165, 'K1');
  addWire([{ x: 100, y: 135 }, { x: 160, y: 135 }, { x: 160, y: 155 }], 'control');
  addWire([{ x: 160, y: 175 }, { x: 100, y: 175 }], 'control');

  // Voyant de présence tension
  addSymbol('iec.ctrl.led', 260, 140, 'H1');
  addWire([{ x: 260, y: 55 }, { x: 260, y: 130 }], 'power');
  addWire([{ x: 260, y: 150 }, { x: 260, y: 235 }], 'neutral');

  // Alarme
  addSymbol('iec.ctrl.buzzer', 330, 140, 'H2');
  addWire([{ x: 330, y: 55 }, { x: 330, y: 130 }], 'power');
  addWire([{ x: 330, y: 150 }, { x: 330, y: 235 }], 'neutral');

  // Textes de repérage
  addText(38, 172, '24 V DC', 3.0);
  addText(113, 88, "Arrêt d'urgence", 2.7);
  addText(113, 128, 'Arrêt', 2.7);
  addText(113, 168, 'Marche', 2.7);
  addText(173, 168, 'Maintien K1', 2.7);
  addText(273, 143, 'Voyant', 2.7);
  addText(343, 143, 'Alarme', 2.7);
  addText(40, 36, 'Circuit de commande 24 V', 4.4);
  addText(40, 43, "Démarrage direct d'un moteur — folio de démonstration", 2.6);

  return {
    name: 'Démo — Démarrage direct 24 V',
    entities: autoNumber(entities, symbolMap)
  };
}

/** True when replacing the project loses no work: every folio is empty, or it is the untouched example. */
export function isDisposable(project: ProjectState, symbolMap: Map<string, SymbolDef>): boolean {
  if (allFolios(project).every((f) => f.entities.length === 0)) return true;
  // Ids are drawn at random each time the example is built.
  const content = (p: ProjectState) => JSON.stringify([p.name, allFolios(p)], (key, value) => (key === 'id' ? undefined : value));
  return content(project) === content(createDemoProject(symbolMap));
}
