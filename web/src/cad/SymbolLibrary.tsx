import { memo, useEffect, useMemo, useState } from 'react';
import type { RefObject } from 'react';
import type { SymbolDef } from './types';
import { symbolSearchText } from './symbols';
import { COMMON_SYMBOLS } from './firstSteps';
import { SymbolGlyph } from '../components/SymbolGlyph';
import { Icon } from '../components/Icons';

/** Pseudo family of the simple display. */
const COMMON = 'common';

const STANDARDS = [
  { id: 'iec', label: 'IEC' },
  { id: 'ansi', label: 'ANSI' },
  { id: 'jic', label: 'JIC' },
  { id: 'iso', label: 'ISO' }
] as const;

export const SymbolLibrary = memo(function SymbolLibrary({
  symbols,
  activeKey,
  onPick,
  onPlaceCenter,
  onClose,
  searchRef,
  simple
}: {
  symbols: SymbolDef[];
  activeKey: string | null;
  onPick: (def: SymbolDef) => void;
  onPlaceCenter: (def: SymbolDef) => void;
  /** Phone only: the library is a sheet over the folio. */
  onClose: () => void;
  searchRef: RefObject<HTMLInputElement | null>;
  /** Simple display: IEC only, everyday symbols first. */
  simple: boolean;
}) {
  const [standard, setStandard] = useState<string>('iec');
  const [category, setCategory] = useState<string>(simple ? COMMON : 'all');
  const [query, setQuery] = useState('');
  const [visible, setVisible] = useState(60);

  const standardSymbols = useMemo(
    () => symbols.filter((s) => s.standard === standard),
    [symbols, standard]
  );
  const categories = useMemo(() => {
    const set = new Set<string>();
    for (const s of standardSymbols) if (s.category) set.add(s.category);
    return [...set].sort((a, b) => a.localeCompare(b, 'fr'));
  }, [standardSymbols]);

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    // A search always covers the whole standard, not only the everyday symbols.
    if (category === COMMON && !q) {
      return COMMON_SYMBOLS.flatMap((key) => standardSymbols.find((s) => s.key === key) ?? []);
    }
    return standardSymbols.filter((s) => {
      if (category !== 'all' && category !== COMMON && s.category !== category) return false;
      if (!q) return true;
      return symbolSearchText(s).includes(q);
    });
  }, [standardSymbols, category, query]);

  useEffect(() => {
    setVisible(60);
  }, [standard, category, query]);

  useEffect(() => {
    if (simple) setStandard('iec');
    setCategory(simple ? COMMON : 'all');
  }, [standard, simple]);

  const counts = useMemo(() => {
    const m: Record<string, number> = {};
    for (const s of symbols) m[s.standard] = (m[s.standard] ?? 0) + 1;
    return m;
  }, [symbols]);

  return (
    <aside className="cad-panel cad-library" data-guide="library" aria-label="Bibliothèque de symboles">
      <div className="cad-panel-head">
        <div>
          {!simple && <p className="cad-eyebrow">Bibliothèque</p>}
          <h3>{simple ? 'Symboles' : 'Symboles normalisés'}</h3>
        </div>
        {!simple && <span className="cad-count">{symbols.length}</span>}
        <button type="button" className="cad-panel-close" onClick={onClose}>
          <Icon name="close" size={16} /> Fermer
        </button>
      </div>

      <div className="lib-search">
        <Icon name="search" size={15} />
        <input
          ref={searchRef}
          type="search"
          placeholder="Rechercher un symbole…"
          value={query}
          onChange={(e) => setQuery(e.target.value)}
          aria-label="Rechercher un symbole"
        />
      </div>

      {!simple && (
        <div className="lib-tabs" role="tablist" aria-label="Norme">
          {STANDARDS.map((std) => (
            <button
              key={std.id}
              type="button"
              role="tab"
              aria-selected={standard === std.id}
              className={standard === std.id ? 'active' : ''}
              onClick={() => setStandard(std.id)}
            >
              {std.label}
              <span>{counts[std.id] ?? 0}</span>
            </button>
          ))}
        </div>
      )}

      <select
        className="lib-category"
        value={category}
        onChange={(e) => setCategory(e.target.value)}
        aria-label="Famille de symboles"
      >
        {simple && <option value={COMMON}>Les plus utilisés</option>}
        <option value="all">Toutes les familles</option>
        {categories.map((c) => (
          <option key={c} value={c}>
            {c}
          </option>
        ))}
      </select>

      <div className="lib-list">
        {filtered.length === 0 && (
          <div className="lib-empty">
            <p>Aucun symbole ne correspond à cette recherche.</p>
            <button
              type="button"
              className="btn-soft"
              onClick={() => {
                setQuery('');
                setCategory(simple ? COMMON : 'all');
                searchRef.current?.focus();
              }}
            >
              Effacer la recherche
            </button>
          </div>
        )}
        {filtered.slice(0, visible).map((def) => (
          <button
            key={def.key}
            data-guide={`sym:${def.key}`}
            type="button"
            className={`lib-item ${activeKey === def.key ? 'active' : ''}`}
            onClick={() => onPick(def)}
            onDoubleClick={() => onPlaceCenter(def)}
            title={`${def.name} — ${def.key}`}
          >
            <span className="lib-glyph">
              <SymbolGlyph def={def} />
            </span>
            <span className="lib-meta">
              <span className="lib-name">{def.name}</span>
              <span className="lib-cat">{def.category}</span>
            </span>
          </button>
        ))}
        {filtered.length > visible && (
          <button type="button" className="lib-more" onClick={() => setVisible((v) => v + 80)}>
            Afficher plus · {filtered.length - visible} restants
          </button>
        )}
      </div>
      <p className="cad-panel-note">
        Cliquez un symbole puis posez-le sur le folio. Double-cliquez pour le poser au centre.
      </p>
    </aside>
  );
});
