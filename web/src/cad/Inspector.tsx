import { memo, useEffect, useState } from 'react';
import type {
  Entity,
  Issue,
  PotentialResult,
  ProjectState,
  SymbolDef,
  SymbolEntity,
  TextEntity,
  WireEntity
} from './types';
import { WIRE_CLASSES } from './types';
import { getPins } from './symbols';
import { ReferenceField } from './ReferenceField';
import { Icon } from '../components/Icons';

export type InspectorTab = 'props' | 'nets' | 'check';

function TextField({
  label,
  value,
  onCommit,
  placeholder,
  mono = false
}: {
  label: string;
  value: string;
  onCommit: (value: string) => void;
  placeholder?: string;
  mono?: boolean;
}) {
  const [draft, setDraft] = useState(value);
  useEffect(() => setDraft(value), [value]);
  const commit = () => {
    if (draft !== value) onCommit(draft);
  };
  return (
    <label className="prop-field">
      <span>{label}</span>
      <input
        className={mono ? 'mono' : ''}
        value={draft}
        placeholder={placeholder}
        onChange={(e) => setDraft(e.target.value)}
        onBlur={commit}
        onKeyDown={(e) => {
          if (e.key === 'Enter') {
            e.currentTarget.blur();
          }
        }}
      />
    </label>
  );
}

function NumberField({
  label,
  value,
  onChange,
  step = 5
}: {
  label: string;
  value: number;
  onChange: (value: number) => void;
  step?: number;
}) {
  return (
    <label className="prop-field prop-field-number">
      <span>{label}</span>
      <input
        type="number"
        value={Number.isFinite(value) ? Math.round(value * 10) / 10 : 0}
        step={step}
        onChange={(e) => {
          const v = Number(e.target.value);
          if (Number.isFinite(v)) onChange(v);
        }}
      />
      <em>mm</em>
    </label>
  );
}

function TextAreaField({
  label,
  value,
  onCommit
}: {
  label: string;
  value: string;
  onCommit: (value: string) => void;
}) {
  const [draft, setDraft] = useState(value);
  useEffect(() => setDraft(value), [value]);
  return (
    <label className="prop-field">
      <span>{label}</span>
      <textarea
        rows={3}
        value={draft}
        onChange={(e) => setDraft(e.target.value)}
        onBlur={() => {
          if (draft !== value) onCommit(draft);
        }}
      />
    </label>
  );
}

/** Shown in place of a panel that belongs to the Pro plan. */
function ProLock({ title, points }: { title: string; points: string[] }) {
  return (
    <div className="inspector-body">
      <div className="pro-lock">
        <span className="pro-badge">Pro</span>
        <h3>{title}</h3>
        <ul>
          {points.map((point) => (
            <li key={point}>
              <Icon name="check" size={13} /> {point}
            </li>
          ))}
        </ul>
        <a href="#tarifs">
          Voir l’offre Pro <span aria-hidden="true">→</span>
        </a>
      </div>
    </div>
  );
}

export const Inspector = memo(function Inspector({
  isPro,
  simple,
  tab,
  onTab,
  project,
  selectedEntities,
  symbolMap,
  potentials,
  issues,
  highlightNet,
  onHighlightNet,
  onUpdate,
  coilTags,
  onPlaceContact,
  onEditTitleBlock,
  onDelete,
  onDuplicate,
  onRotate,
  onMirror,
  onAutoNumber,
  onSelectEntity,
  crossLinks = [],
  onGoTo,
  onClose
}: {
  isPro: boolean;
  /** Simple display: properties of the selection only. */
  simple: boolean;
  tab: InspectorTab;
  onTab: (tab: InspectorTab) => void;
  project: ProjectState;
  selectedEntities: Entity[];
  symbolMap: Map<string, SymbolDef>;
  potentials: PotentialResult;
  issues: Issue[];
  highlightNet: number | null;
  onHighlightNet: (index: number | null) => void;
  onUpdate: (patch: Record<string, unknown>) => void;
  /** Tags of the coils of the project, to attach a contact to. */
  coilTags: string[];
  /** Starts placing a contact that carries the tag of its coil. */
  onPlaceContact: (symbolKey: string, tag: string) => void;
  onEditTitleBlock: () => void;
  onDelete: () => void;
  onDuplicate: () => void;
  onRotate: () => void;
  onMirror: () => void;
  onAutoNumber: () => void;
  onSelectEntity: (id: string) => void;
  /** Same tag elsewhere in the project (coil, contacts), to jump to. */
  crossLinks?: { id: string; label: string; address: string }[];
  onGoTo?: (id: string) => void;
  /** Phone only: the inspector is a sheet over the folio. */
  onClose: () => void;
}) {
  const single = selectedEntities.length === 1 ? selectedEntities[0] : null;
  const symbolCount = project.entities.filter((e) => e.kind === 'symbol').length;
  const wireCount = project.entities.filter((e) => e.kind === 'wire').length;
  const netCount = potentials.nets.length;

  const tagOf = (entityId: string) => {
    const e = project.entities.find((x) => x.id === entityId);
    return e && e.kind === 'symbol' && e.tag ? e.tag : '?';
  };

  return (
    <aside className="cad-panel cad-inspector" data-guide="inspector" aria-label="Inspecteur">
      <button type="button" className="cad-panel-close" onClick={onClose}>
        <Icon name="close" size={16} /> Fermer
      </button>
      {!simple && (
        <div className="inspector-tabs" role="tablist">
          <button
            type="button"
            role="tab"
            aria-selected={tab === 'props'}
            className={tab === 'props' ? 'active' : ''}
            onClick={() => onTab('props')}
          >
            Propriétés
          </button>
          <button
            type="button"
            role="tab"
            aria-selected={tab === 'nets'}
            className={tab === 'nets' ? 'active' : ''}
            onClick={() => onTab('nets')}
          >
            Potentiels {isPro ? <span>{netCount}</span> : <span className="pro-badge">Pro</span>}
          </button>
          <button
            type="button"
            role="tab"
            aria-selected={tab === 'check'}
            className={tab === 'check' ? 'active' : ''}
            onClick={() => onTab('check')}
          >
            Contrôle{' '}
            {isPro ? (
              <span className={issues.length ? 'warn' : ''}>{issues.length}</span>
            ) : (
              <span className="pro-badge">Pro</span>
            )}
          </button>
        </div>
      )}

      {tab === 'props' && (
        <div className="inspector-body">
          {!single && selectedEntities.length === 0 && (
            <>
              <div className="inspector-empty">
                <span className="inspector-empty-icon">
                  <Icon name="cursor" size={20} />
                </span>
                <h3>Aucune sélection</h3>
                <p>Cliquez un symbole, un fil ou un texte sur le folio pour modifier ses propriétés.</p>
              </div>
              {!simple && (
                <>
                  <div className="stat-grid">
                    <div>
                      <strong>{project.entities.length}</strong>
                      <span>objets</span>
                    </div>
                    <div>
                      <strong>{symbolCount}</strong>
                      <span>symboles</span>
                    </div>
                    <div>
                      <strong>{wireCount}</strong>
                      <span>fils</span>
                    </div>
                    {isPro && (
                      <div>
                        <strong>{netCount}</strong>
                        <span>potentiels</span>
                      </div>
                    )}
                  </div>
                  <div className="inspector-tip">
                    <Icon name="symbol" size={16} />
                    <p>
                      Choisissez un symbole à gauche, posez-le sur le folio, puis tracez les fils d’une broche à
                      l’autre.{!isPro && ' Complétez ensuite les repères et les numéros de fil à la main.'}
                    </p>
                  </div>
                  <button type="button" className="btn-soft btn-block" onClick={onAutoNumber}>
                    Numéroter les fils par potentiel {!isPro && <span className="pro-badge">Pro</span>}
                  </button>
                  <button type="button" className="btn-soft btn-block" onClick={onEditTitleBlock}>
                    Remplir le cartouche
                  </button>
                </>
              )}
            </>
          )}

          {selectedEntities.length > 1 && (
            <>
              <div className="inspector-empty compact">
                <h3>{selectedEntities.length} objets sélectionnés</h3>
                <p>Déplacez la sélection ensemble ou appliquez une action.</p>
              </div>
              <div className="action-grid">
                <button type="button" className="btn-soft" onClick={onRotate}>
                  <Icon name="rotate" size={15} /> Pivoter
                </button>
                <button type="button" className="btn-soft" onClick={onMirror}>
                  <Icon name="mirror" size={15} /> Miroir
                </button>
                <button type="button" className="btn-soft" onClick={onDuplicate}>
                  <Icon name="copy" size={15} /> Dupliquer
                </button>
                <button type="button" className="btn-soft danger" onClick={onDelete}>
                  <Icon name="trash" size={15} /> Supprimer
                </button>
              </div>
            </>
          )}

          {single?.kind === 'symbol' && (
            <SymbolProps
              isPro={isPro}
              entity={single}
              def={symbolMap.get(single.symbolKey)}
              potentials={potentials}
              onUpdate={onUpdate}
              onHighlightNet={onHighlightNet}
              onDuplicate={onDuplicate}
              onDelete={onDelete}
              onRotate={onRotate}
              onMirror={onMirror}
            />
          )}

          {single?.kind === 'symbol' && (
            <CoilLink
              entity={single}
              def={symbolMap.get(single.symbolKey)}
              coilTags={coilTags}
              onUpdate={onUpdate}
              onPlaceContact={onPlaceContact}
            />
          )}

          {single?.kind === 'symbol' && crossLinks.length > 0 && (
            <div className="crossref-list">
              <span className="prop-kind">Renvois · {single.tag}</span>
              {crossLinks.map((link) => (
                <button key={link.id} type="button" className="crossref-item" onClick={() => onGoTo?.(link.id)}>
                  <span>{link.label}</span>
                  <strong>/{link.address}</strong>
                </button>
              ))}
            </div>
          )}

          {single?.kind === 'wire' && (
            <WireProps
              isPro={isPro}
              entity={single}
              potentials={potentials}
              onUpdate={onUpdate}
              onHighlightNet={onHighlightNet}
              onDuplicate={onDuplicate}
              onDelete={onDelete}
            />
          )}

          {single?.kind === 'text' && (
            <TextProps entity={single} onUpdate={onUpdate} onDuplicate={onDuplicate} onDelete={onDelete} />
          )}

          {single?.kind === 'shape' && (
            <>
              <div className="prop-title">
                <span className="prop-kind">Forme</span>
                <h3>{single.shape === 'rect' ? 'Rectangle' : single.shape === 'circle' ? 'Cercle' : 'Ligne'}</h3>
              </div>
              <div className="inspector-empty compact">
                <p>Forme graphique. Utilisez les poignées pour la déplacer, ou supprimez-la.</p>
              </div>
              <div className="action-grid">
                <button type="button" className="btn-soft" onClick={onDuplicate}>
                  <Icon name="copy" size={15} /> Dupliquer
                </button>
                <button type="button" className="btn-soft danger" onClick={onDelete}>
                  <Icon name="trash" size={15} /> Supprimer
                </button>
              </div>
            </>
          )}
        </div>
      )}

      {tab === 'nets' && !isPro && (
        <ProLock
          title="Les potentiels se calculent avec Pro"
          points={[
            'Chaque fil rejoint son potentiel',
            'Numérotation automatique des fils',
            'Potentiel mis en évidence sur le folio'
          ]}
        />
      )}

      {tab === 'nets' && isPro && (
        <div className="inspector-body">
          <div className="inspector-note">
            <Icon name="check" size={15} />
            <p>
              {netCount} potentiel{netCount > 1 ? 's' : ''} calculé{netCount > 1 ? 's' : ''} à partir des fils et
              des broches. Aucun potentiel n’est saisi à la main.
            </p>
          </div>
          {netCount === 0 && (
            <div className="inspector-empty compact">
              <h3>Aucun potentiel</h3>
              <p>Tracez un fil entre deux broches pour créer un premier potentiel.</p>
            </div>
          )}
          <div className="net-list">
            {potentials.nets.map((net) => {
              const pinSummary =
                net.pins.length > 0
                  ? net.pins
                      .slice(0, 4)
                      .map((p) => `${tagOf(p.entityId)}:${p.label}`)
                      .join(' · ') + (net.pins.length > 4 ? ` · +${net.pins.length - 4}` : '')
                  : 'Aucune broche';
              return (
                <button
                  key={net.index}
                  type="button"
                  className={`net-item ${highlightNet === net.index ? 'active' : ''}`}
                  onClick={() => onHighlightNet(highlightNet === net.index ? null : net.index)}
                >
                  <span className="net-badge">{net.label}</span>
                  <span className="net-body">
                    <strong>
                      {net.wires.length} fil{net.wires.length > 1 ? 's' : ''} · {net.pins.length} broche
                      {net.pins.length > 1 ? 's' : ''}
                    </strong>
                    <small>{pinSummary}</small>
                  </span>
                </button>
              );
            })}
          </div>
          <button type="button" className="btn-soft btn-block" onClick={onAutoNumber}>
            <Icon name="wire" size={15} /> Numéroter les fils par potentiel
          </button>
        </div>
      )}

      {tab === 'check' && !isPro && (
        <ProLock
          title="Le contrôle du folio est dans Pro"
          points={['Broches non connectées', 'Repères en double', 'Accès à l’objet concerné en un clic']}
        />
      )}

      {tab === 'check' && isPro && (
        <div className="inspector-body">
          {issues.length === 0 ? (
            <div className="check-ok">
              <span>
                <Icon name="check" size={22} />
              </span>
              <h3>Aucune anomalie détectée</h3>
              <p>Les broches sont connectées, les repères sont cohérents et les fils sont valides.</p>
            </div>
          ) : (
            <>
              <div className="inspector-note warn">
                <Icon name="alert" size={15} />
                <p>
                  {issues.length} point{issues.length > 1 ? 's' : ''} à contrôler. Cliquez une ligne pour
                  sélectionner l’objet concerné.
                </p>
              </div>
              <div className="issue-list">
                {issues.map((issue) => (
                  <button
                    key={issue.id}
                    type="button"
                    className="issue-item"
                    onClick={() => issue.entityId && onSelectEntity(issue.entityId)}
                  >
                    <span className={`issue-icon ${issue.kind}`}>
                      <Icon name="alert" size={14} />
                    </span>
                    <span>
                      <strong>{issue.message}</strong>
                      <small>
                        {issue.kind === 'pin'
                          ? 'Connexion'
                          : issue.kind === 'tag'
                            ? 'Repérage'
                            : issue.kind === 'wire'
                              ? 'Câblage'
                              : 'Texte'}
                      </small>
                    </span>
                  </button>
                ))}
              </div>
            </>
          )}
          <p className="cad-panel-note">
            Contrôle de démonstration : broches non connectées, repères en double et fils sans segment. La
            vérification complète est dans l’application Windows.
          </p>
        </div>
      )}
    </aside>
  );
});

function SymbolProps({
  isPro,
  entity,
  def,
  potentials,
  onUpdate,
  onHighlightNet,
  onDuplicate,
  onDelete,
  onRotate,
  onMirror
}: {
  isPro: boolean;
  entity: SymbolEntity;
  def: SymbolDef | undefined;
  potentials: PotentialResult;
  onUpdate: (patch: Record<string, unknown>) => void;
  onHighlightNet: (index: number | null) => void;
  onDuplicate: () => void;
  onDelete: () => void;
  onRotate: () => void;
  onMirror: () => void;
}) {
  const pins = getPins(entity, def);
  return (
    <>
      <div className="prop-title">
        <span className="prop-kind">Symbole</span>
        <h3>{def?.name ?? entity.symbolKey}</h3>
        <small>{def?.key}</small>
      </div>
      <TextField label="Repère" value={entity.tag} onCommit={(v) => onUpdate({ tag: v.trim() })} mono />
      <div className="prop-row">
        <NumberField label="X" value={entity.x} onChange={(v) => onUpdate({ x: v })} />
        <NumberField label="Y" value={entity.y} onChange={(v) => onUpdate({ y: v })} />
      </div>
      <div className="prop-row">
        <label className="prop-field">
          <span>Rotation</span>
          <select value={entity.rotation} onChange={(e) => onUpdate({ rotation: Number(e.target.value) })}>
            <option value={0}>0°</option>
            <option value={90}>90°</option>
            <option value={180}>180°</option>
            <option value={270}>270°</option>
          </select>
        </label>
        <label className="prop-field">
          <span>Miroir</span>
          <button
            type="button"
            className={`toggle-btn ${entity.mirror ? 'active' : ''}`}
            onClick={() => onUpdate({ mirror: !entity.mirror })}
          >
            <Icon name="mirror" size={15} /> {entity.mirror ? 'Activé' : 'Désactivé'}
          </button>
        </label>
      </div>
      <ReferenceField key={entity.id} value={entity.article} onChange={(article) => onUpdate({ article })} />
      <div className="pin-section">
        <p className="prop-section-label">Broches · {pins.length}</p>
        <ul className="pin-list">
          {pins.map((pin) => {
            const netIndex = potentials.pinNet[pin.key];
            const net = netIndex !== undefined ? potentials.nets[netIndex] : null;
            const connected = net && net.wires.length > 0;
            return (
              <li key={pin.key}>
                <button
                  type="button"
                  disabled={!isPro || !connected}
                  onClick={() => net && onHighlightNet(net.index)}
                  title={!isPro ? undefined : connected ? 'Mettre le potentiel en évidence' : 'Broche non connectée'}
                >
                  <span className="pin-name">{pin.label || pin.pinId}</span>
                  {isPro && (
                    <span className={connected ? 'net-ok' : 'net-off'}>
                      {connected && net ? `${net.label} · ${net.wires.length} fil${net.wires.length > 1 ? 's' : ''}` : 'Non connectée'}
                    </span>
                  )}
                </button>
              </li>
            );
          })}
        </ul>
      </div>
      <div className="action-grid">
        <button type="button" className="btn-soft" onClick={onRotate}>
          <Icon name="rotate" size={15} /> Pivoter
        </button>
        <button type="button" className="btn-soft" onClick={onMirror}>
          <Icon name="mirror" size={15} /> Miroir
        </button>
        <button type="button" className="btn-soft" onClick={onDuplicate}>
          <Icon name="copy" size={15} /> Dupliquer
        </button>
        <button type="button" className="btn-soft danger" onClick={onDelete}>
          <Icon name="trash" size={15} /> Supprimer
        </button>
      </div>
    </>
  );
}

const CONTACTS = [
  { key: 'iec.relay.contact_no', label: 'NO' },
  { key: 'iec.relay.contact_nc', label: 'NF' },
  { key: 'iec.relay.contact_power_3p', label: 'Puissance' }
];

/** Coil and contacts of one device: places contacts from the coil, attaches a contact to a coil. */
function CoilLink({
  entity,
  def,
  coilTags,
  onUpdate,
  onPlaceContact
}: {
  entity: SymbolEntity;
  def: SymbolDef | undefined;
  coilTags: string[];
  onUpdate: (patch: Record<string, unknown>) => void;
  onPlaceContact: (symbolKey: string, tag: string) => void;
}) {
  if (def?.role === 'coil') {
    const named = entity.tag !== '' && !entity.tag.includes('?');
    return (
      <div className="cad-coil-link">
        <span className="prop-section-label">Poser un contact de {named ? entity.tag : 'cette bobine'}</span>
        {named ? (
          <div className="action-grid">
            {CONTACTS.map((c) => (
              <button key={c.key} type="button" className="btn-soft" onClick={() => onPlaceContact(c.key, entity.tag)}>
                {c.label}
              </button>
            ))}
          </div>
        ) : (
          <p className="cad-panel-note">Donnez d’abord un repère à la bobine, par exemple K1.</p>
        )}
      </div>
    );
  }
  const isContact = def?.functionLetter === 'K' && /contact/i.test(def.role ?? '');
  if (!isContact || coilTags.length === 0) return null;
  return (
    <label className="prop-field">
      <span>Bobine qui le commande</span>
      <select
        value={coilTags.includes(entity.tag) ? entity.tag : ''}
        onChange={(e) => e.target.value && onUpdate({ tag: e.target.value })}
      >
        <option value="">Choisir…</option>
        {coilTags.map((tag) => (
          <option key={tag} value={tag}>
            {tag}
          </option>
        ))}
      </select>
    </label>
  );
}

function WireProps({
  isPro,
  entity,
  potentials,
  onUpdate,
  onHighlightNet,
  onDuplicate,
  onDelete
}: {
  isPro: boolean;
  entity: WireEntity;
  potentials: PotentialResult;
  onUpdate: (patch: Record<string, unknown>) => void;
  onHighlightNet: (index: number | null) => void;
  onDuplicate: () => void;
  onDelete: () => void;
}) {
  const netIndex = potentials.wireNet[entity.id];
  const net = netIndex !== undefined ? potentials.nets[netIndex] : null;
  return (
    <>
      <div className="prop-title">
        <span className="prop-kind">Fil</span>
        <h3>{net ? `Potentiel ${net.label}` : 'Fil'}</h3>
        <small>
          {entity.points.length} points · {Math.round(entity.points.reduce((sum, p, i) => (i === 0 ? 0 : sum + Math.hypot(p.x - entity.points[i - 1].x, p.y - entity.points[i - 1].y)), 0))} mm
        </small>
      </div>
      <TextField
        label="Numéro de fil"
        value={entity.number ?? ''}
        placeholder={isPro ? 'Automatique' : 'À saisir'}
        onCommit={(v) => onUpdate({ number: v.trim() || undefined })}
        mono
      />
      <label className="prop-field">
        <span>Classe de conducteur</span>
        <select
          value={entity.wireClass ?? 'control'}
          onChange={(e) => onUpdate({ wireClass: e.target.value })}
        >
          {Object.entries(WIRE_CLASSES).map(([id, wc]) => (
            <option key={id} value={id}>
              {wc.label}
            </option>
          ))}
        </select>
      </label>
      <div className="prop-row">
        <TextField
          label="Section (mm²)"
          value={entity.section ?? ''}
          placeholder="Ex. 1,5"
          onCommit={(v) => onUpdate({ section: v.trim().slice(0, 20) || undefined })}
        />
        <TextField
          label="Câble"
          value={entity.cable ?? ''}
          placeholder="Ex. W1"
          onCommit={(v) => onUpdate({ cable: v.trim().slice(0, 40) || undefined })}
          mono
        />
      </div>
      {isPro && <div className="prop-net">
        <span className="prop-section-label">Potentiel calculé</span>
        {net ? (
          <>
            <strong>
              {net.label} · {net.wires.length} fil{net.wires.length > 1 ? 's' : ''} · {net.pins.length} broche
              {net.pins.length > 1 ? 's' : ''}
            </strong>
            <button type="button" className="btn-soft btn-small" onClick={() => onHighlightNet(net.index)}>
              Mettre en évidence
            </button>
          </>
        ) : (
          <strong>—</strong>
        )}
      </div>}
      <div className="action-grid">
        <button type="button" className="btn-soft" onClick={onDuplicate}>
          <Icon name="copy" size={15} /> Dupliquer
        </button>
        <button type="button" className="btn-soft danger" onClick={onDelete}>
          <Icon name="trash" size={15} /> Supprimer
        </button>
      </div>
      <p className="cad-panel-note">
        {isPro
          ? 'Le numéro est porté par le potentiel : tous les fils connectés reçoivent le même numéro lors de la numérotation automatique.'
          : 'Saisissez le numéro à la main. Avec Pro, les fils d’un même potentiel sont numérotés ensemble.'}
      </p>
    </>
  );
}

function TextProps({
  entity,
  onUpdate,
  onDuplicate,
  onDelete
}: {
  entity: TextEntity;
  onUpdate: (patch: Record<string, unknown>) => void;
  onDuplicate: () => void;
  onDelete: () => void;
}) {
  return (
    <>
      <div className="prop-title">
        <span className="prop-kind">Texte</span>
        <h3>Annotation</h3>
        <small>Texte libre sur le folio</small>
      </div>
      <TextAreaField label="Contenu" value={entity.text} onCommit={(v) => onUpdate({ text: v })} />
      <div className="prop-row">
        <NumberField label="X" value={entity.x} onChange={(v) => onUpdate({ x: v })} />
        <NumberField label="Y" value={entity.y} onChange={(v) => onUpdate({ y: v })} />
      </div>
      <NumberField label="Hauteur" value={entity.height} step={0.5} onChange={(v) => onUpdate({ height: Math.max(1, v) })} />
      <div className="action-grid">
        <button type="button" className="btn-soft" onClick={onDuplicate}>
          <Icon name="copy" size={15} /> Dupliquer
        </button>
        <button type="button" className="btn-soft danger" onClick={onDelete}>
          <Icon name="trash" size={15} /> Supprimer
        </button>
      </div>
    </>
  );
}
