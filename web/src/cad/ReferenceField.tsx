import { useDeferredValue, useEffect, useMemo, useRef, useState } from 'react';
import type { ArticleRef } from './types';
import { importArticles, loadArticles, searchArticles, type Article } from './references';
import { Icon } from '../components/Icons';

const LIMIT = 30;

/** Article reference of a symbol, chosen in the user's own base (kept in this browser). */
export function ReferenceField({
  value,
  onChange
}: {
  value: ArticleRef | undefined;
  onChange: (value: ArticleRef | undefined) => void;
}) {
  const [articles, setArticles] = useState<Article[] | null>(null);
  const [query, setQuery] = useState('');
  const [error, setError] = useState('');
  const fileRef = useRef<HTMLInputElement>(null);
  const deferred = useDeferredValue(query);

  useEffect(() => {
    let alive = true;
    void loadArticles().then((list) => alive && setArticles(list));
    return () => {
      alive = false;
    };
  }, []);

  const results = useMemo(() => searchArticles(articles ?? [], deferred, LIMIT), [articles, deferred]);
  const count = articles?.length ?? 0;

  const onFile = async (file: File | undefined) => {
    if (!file) return;
    setError('');
    try {
      setArticles(await importArticles(file));
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Import impossible.');
    }
  };

  return (
    <div className="ref-field">
      <p className="prop-section-label">Référence du matériel</p>
      {value && (
        <div className="ref-current">
          <span>
            <strong>{value.reference}</strong> {value.manufacturer}
            <small>{value.designation}</small>
          </span>
          <button type="button" className="btn-soft" onClick={() => onChange(undefined)}>
            Retirer
          </button>
        </div>
      )}
      {count > 0 && (
        <input
          type="search"
          value={query}
          placeholder={`Chercher dans ${count.toLocaleString('fr-FR')} références`}
          aria-label="Chercher une référence"
          onChange={(e) => setQuery(e.target.value)}
        />
      )}
      {count > 0 && deferred.trim() && (
        <div className="ref-results">
          {results.length === 0 && <p>Aucune référence ne correspond.</p>}
          {results.map((a) => (
            <button
              key={`${a.manufacturer}|${a.reference}`}
              type="button"
              onClick={() => {
                onChange({ reference: a.reference, manufacturer: a.manufacturer, designation: a.designation });
                setQuery('');
              }}
            >
              <span>
                <strong>{a.reference}</strong> {a.manufacturer}
              </span>
              <small>{a.designation}</small>
            </button>
          ))}
        </div>
      )}
      <input
        ref={fileRef}
        type="file"
        accept=".json,application/json"
        hidden
        onChange={(e) => {
          void onFile(e.target.files?.[0]);
          e.target.value = '';
        }}
      />
      {articles && (
        <button type="button" className="btn-soft btn-block" onClick={() => fileRef.current?.click()}>
          <Icon name="upload" size={15} /> {count > 0 ? 'Remplacer mes références' : 'Charger mes références'}
        </button>
      )}
      {error ? (
        <p className="ref-error" role="alert">
          {error}
        </p>
      ) : (
        count === 0 && articles && <p className="ref-note">Fichier d’articles LammeCAD (.json). Il reste dans ce navigateur.</p>
      )}
    </div>
  );
}
