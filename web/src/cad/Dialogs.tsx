import { useEffect, useMemo, useState } from 'react';
import type { ProjectInfo, ProjectState, SymbolDef } from './types';
import { Modal } from '../components/Modal';
import { Icon } from '../components/Icons';
import { loadBlocks, type Block } from './blocks';
import { LISTS, toCsv, type ListId } from './lists';
import { cleanInfo, downloadBlob, INFO_FIELDS, safeFileName } from './storage';

const INFO_LABELS: Record<(typeof INFO_FIELDS)[number], { label: string; hint: string }> = {
  client: { label: 'Client', hint: 'Nom du client' },
  affair: { label: 'N° d’affaire', hint: 'Ex. A-2042' },
  author: { label: 'Dessiné par', hint: 'Nom ou initiales' },
  date: { label: 'Date', hint: 'Ex. 12/03/2027' },
  revision: { label: 'Révision', hint: 'Ex. A' }
};

function DialogHead({ title, onClose }: { title: string; onClose: () => void }) {
  return (
    <div className="cad-dialog-head">
      <h2>{title}</h2>
      <button type="button" className="cad-icon-btn" onClick={onClose} title="Fermer">
        <Icon name="close" size={16} />
      </button>
    </div>
  );
}

/** Title block: one form for the whole project, plus the name of the folio on screen. */
export function TitleBlockDialog({
  project,
  folioName,
  onSave,
  onClose
}: {
  project: ProjectState;
  folioName: string;
  onSave: (name: string, folioName: string, info: ProjectInfo | undefined) => void;
  onClose: () => void;
}) {
  return (
    <Modal label="Cartouche" onClose={onClose}>
      <DialogHead title="Cartouche" onClose={onClose} />
      <form
        className="cad-dialog-form"
        onSubmit={(e) => {
          e.preventDefault();
          const data = Object.fromEntries(new FormData(e.currentTarget)) as Record<string, string>;
          onSave(data.name.trim() || project.name, data.folio.trim() || folioName, cleanInfo(data));
          onClose();
        }}
      >
        <label className="prop-field">
          <span>Projet</span>
          <input name="name" defaultValue={project.name} maxLength={120} />
        </label>
        <label className="prop-field">
          <span>Titre de ce folio</span>
          <input name="folio" defaultValue={folioName} maxLength={120} />
        </label>
        {INFO_FIELDS.map((field) => (
          <label className="prop-field" key={field}>
            <span>{INFO_LABELS[field].label}</span>
            <input
              name={field}
              defaultValue={project.info?.[field] ?? ''}
              placeholder={INFO_LABELS[field].hint}
              maxLength={60}
            />
          </label>
        ))}
        <p className="cad-panel-note">Ces informations s’impriment sur tous les folios du projet.</p>
        <button type="submit" className="btn-soft is-main">
          Enregistrer
        </button>
      </form>
    </Modal>
  );
}

/** Ready-made circuits to drop on the folio. */
export function BlocksDialog({ onPick, onClose }: { onPick: (block: Block) => void; onClose: () => void }) {
  const [blocks, setBlocks] = useState<Block[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  useEffect(() => {
    let alive = true;
    loadBlocks().then(
      (list) => alive && setBlocks(list),
      () => alive && setError('Les schémas types n’ont pas pu être chargés. Vérifiez la connexion, puis réessayez.')
    );
    return () => {
      alive = false;
    };
  }, []);
  return (
    <Modal label="Schémas types" className="cad-dialog-wide" onClose={onClose}>
      <DialogHead title="Schémas types" onClose={onClose} />
      <p className="cad-panel-note">
        Des circuits déjà câblés, à adapter. Valeurs indicatives, à faire valider par un électricien avant usage réel.
      </p>
      {error && <p role="alert">{error}</p>}
      {!error && !blocks && <p role="status">Chargement…</p>}
      <ul className="cad-blocks">
        {blocks?.map((b) => (
          <li key={b.name}>
            <button type="button" onClick={() => onPick(b)}>
              <small>{b.category}</small>
              <strong>{b.name}</strong>
              <span>{b.description}</span>
            </button>
          </li>
        ))}
      </ul>
    </Modal>
  );
}

/** Parts, terminals, cables and wires of the project. Reading is free, the export belongs to Pro. */
export function ListsDialog({
  project,
  symbolMap,
  isPro,
  onClose
}: {
  project: ProjectState;
  symbolMap: Map<string, SymbolDef>;
  isPro: boolean;
  onClose: () => void;
}) {
  const [id, setId] = useState<ListId>('parts');
  const list = LISTS[id];
  const table = useMemo(() => list.build(project, symbolMap), [list, project, symbolMap]);
  return (
    <Modal label="Listes du projet" className="cad-dialog-wide" onClose={onClose}>
      <DialogHead title="Listes du projet" onClose={onClose} />
      <div className="inspector-tabs" role="tablist">
        {(Object.keys(LISTS) as ListId[]).map((key) => (
          <button
            key={key}
            type="button"
            role="tab"
            aria-selected={key === id}
            className={key === id ? 'active' : ''}
            onClick={() => setId(key)}
          >
            {LISTS[key].label}
          </button>
        ))}
      </div>
      {table.rows.length === 0 ? (
        <p className="cad-list-empty">{list.empty}</p>
      ) : (
        <div className="cad-list-scroll" tabIndex={0} role="region" aria-label={list.label}>
          <table className="cad-list">
            <thead>
              <tr>
                {table.columns.map((c) => (
                  <th key={c} scope="col">
                    {c}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {table.rows.map((row, i) => (
                <tr key={i}>
                  {row.map((v, j) => (
                    <td key={j}>{v || '—'}</td>
                  ))}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {isPro ? (
        <button
          type="button"
          className="btn-soft is-main"
          disabled={table.rows.length === 0}
          onClick={() =>
            downloadBlob(
              `${safeFileName(project.name)}-${safeFileName(list.label)}.csv`,
              new Blob([toCsv(table)], { type: 'text/csv;charset=utf-8' })
            )
          }
        >
          <Icon name="download" size={14} /> Exporter en CSV
        </button>
      ) : (
        <p className="cad-panel-note">
          L’export en tableur (CSV, Excel) et en PDF est dans l’
          <a href="#tarifs">offre Pro</a>.
        </p>
      )}
    </Modal>
  );
}
