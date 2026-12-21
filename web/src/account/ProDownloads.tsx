import { useEffect, useState } from 'react';
import { Icon } from '../components/Icons';
import { CloudError, fetchAssetUrl, fetchLatestRelease, type LatestRelease } from './cloud';

function size(bytes: number): string {
  if (bytes >= 1024 * 1024) return `${(bytes / 1024 / 1024).toFixed(1).replace('.', ',')} Mo`;
  return `${Math.max(1, Math.round(bytes / 1024))} Ko`;
}

function day(iso: string): string {
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? '' : d.toLocaleDateString('fr-FR', { day: 'numeric', month: 'long', year: 'numeric' });
}

/** Zone de téléchargement de l'application Windows, réservée aux comptes Pro. */
export function ProDownloads({ token, isPro }: { token: string; isPro: boolean }) {
  const [release, setRelease] = useState<LatestRelease | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [pending, setPending] = useState<number | null>(null);

  useEffect(() => {
    if (!isPro) return;
    let alive = true;
    setError(null);
    fetchLatestRelease(token)
      .then((r) => alive && setRelease(r))
      .catch((e: unknown) => alive && setError(e instanceof CloudError ? e.message : 'Version introuvable.'));
    return () => {
      alive = false;
    };
  }, [token, isPro]);

  const download = async (assetId: number) => {
    setPending(assetId);
    setError(null);
    try {
      window.location.assign(await fetchAssetUrl(token, assetId));
    } catch (e) {
      setError(e instanceof CloudError ? e.message : 'Téléchargement impossible.');
    } finally {
      setPending(null);
    }
  };

  return (
    <section className="cad-downloads" aria-label="Téléchargement de l’application Windows">
      <div className="cad-account-sublabel">Application Windows</div>
      {!isPro ? (
        <p className="cad-account-empty">
          Le téléchargement de l’application Windows est inclus dans l’offre Pro.{' '}
          <a href="#tarifs">Voir l’offre Pro</a>
        </p>
      ) : error ? (
        <div className="cad-account-msg error">{error}</div>
      ) : !release ? (
        <p className="cad-account-empty">Recherche de la dernière version…</p>
      ) : (
        <>
          <p className="cad-downloads-version">
            <strong>{release.name}</strong>
            <span>publiée le {day(release.publishedAt)}</span>
          </p>
          {release.assets.length === 0 ? (
            <p className="cad-account-empty">Cette version n’a pas encore de fichier à télécharger.</p>
          ) : (
            <ul className="cad-account-list">
              {release.assets.map((a) => (
                <li key={a.id} className="cad-account-item">
                  <div>
                    <strong>{a.name}</strong>
                    <span>{size(a.size)}</span>
                  </div>
                  <button
                    type="button"
                    className="cad-account-btn"
                    disabled={pending !== null}
                    onClick={() => void download(a.id)}
                  >
                    <Icon name="download" size={14} /> {pending === a.id ? 'Préparation…' : 'Télécharger'}
                  </button>
                </li>
              ))}
            </ul>
          )}
        </>
      )}
    </section>
  );
}
