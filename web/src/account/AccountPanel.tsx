import { useCallback, useEffect, useState } from 'react';
import type { ProjectState } from '../cad/types';
import { Icon } from '../components/Icons';
import { ProDownloads } from './ProDownloads';
import {
  CloudError,
  deleteProject,
  getProject,
  listProjects,
  loadAccount,
  login,
  logout,
  register,
  saveProject,
  storeAccount,
  type CloudAccount,
  type CloudProject
} from './cloud';

function when(iso: string): string {
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return '';
  return d.toLocaleString('fr-FR', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' });
}

const errorText = (e: unknown) => (e instanceof CloudError || e instanceof Error ? e.message : 'Action impossible.');

export function AccountPanel({
  project,
  isPro,
  onAccount,
  onClose,
  onOpenProject
}: {
  project: ProjectState;
  isPro: boolean;
  onAccount: (account: CloudAccount | null) => void;
  onClose: () => void;
  onOpenProject: (next: ProjectState) => void;
}) {
  const [account, setAccount] = useState<CloudAccount | null>(() => loadAccount());
  const [mode, setMode] = useState<'signin' | 'signup'>('signin');
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [projects, setProjects] = useState<CloudProject[]>([]);
  const [confirmDelete, setConfirmDelete] = useState<string | null>(null);

  const refresh = useCallback(async (current: CloudAccount) => {
    const list = await listProjects(current.token);
    setProjects(list);
  }, []);

  useEffect(() => onAccount(account), [account, onAccount]);

  useEffect(() => {
    if (!account) return;
    setError(null);
    refresh(account).catch((e: unknown) => {
      if (e instanceof CloudError && e.status === 401) {
        storeAccount(null);
        setAccount(null);
      }
      setError(errorText(e));
    });
  }, [account, refresh]);

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (busy) return;
    setBusy(true);
    setError(null);
    setNotice(null);
    try {
      const next = mode === 'signup' ? await register(email.trim(), password) : await login(email.trim(), password);
      storeAccount(next);
      setAccount(next);
      setPassword('');
      setNotice(mode === 'signup' ? 'Compte créé. Vous êtes connecté.' : 'Connexion réussie.');
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  };

  const signOut = async () => {
    if (!account) return;
    const token = account.token;
    storeAccount(null);
    setAccount(null);
    setProjects([]);
    setNotice(null);
    await logout(token);
  };

  const pushCurrent = async () => {
    if (!account || busy) return;
    setBusy(true);
    setError(null);
    setNotice(null);
    try {
      const name = project.name.trim();
      const existing = projects.find((p) => p.name === name) ?? null;
      const saved = await saveProject(account.token, project, existing ? existing.id : null);
      setNotice(existing ? `Projet « ${saved.name} » remplacé sur le serveur.` : `Projet « ${saved.name} » enregistré sur le serveur.`);
      await refresh(account);
    } catch (err) {
      if (err instanceof CloudError && err.status === 401) {
        storeAccount(null);
        setAccount(null);
      }
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  };

  const openRemote = async (id: string) => {
    if (!account || busy) return;
    setBusy(true);
    setError(null);
    try {
      const next = await getProject(account.token, id);
      onOpenProject(next);
      onClose();
    } catch (err) {
      if (err instanceof CloudError && err.status === 401) {
        storeAccount(null);
        setAccount(null);
      }
      setError(errorText(err));
      setBusy(false);
    }
  };

  const removeRemote = async (id: string) => {
    if (!account || busy) return;
    setBusy(true);
    setError(null);
    try {
      await deleteProject(account.token, id);
      setConfirmDelete(null);
      setNotice('Projet supprimé du serveur.');
      await refresh(account);
    } catch (err) {
      if (err instanceof CloudError && err.status === 401) {
        storeAccount(null);
        setAccount(null);
      }
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="cad-account-backdrop" role="presentation" onClick={onClose}>
      <div
        className="cad-account"
        role="dialog"
        aria-label="Compte en ligne"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="cad-account-head">
          <strong>Compte en ligne</strong>
          <button type="button" className="cad-icon-btn" onClick={onClose} title="Fermer">
            <Icon name="close" size={15} />
          </button>
        </div>

        <p className="cad-account-note">
          Développement : les comptes et les projets sont stockés dans un fichier JSON local, sans base de données.
        </p>

        {error && <div className="cad-account-msg error">{error}</div>}
        {notice && <div className="cad-account-msg ok">{notice}</div>}

        {!account ? (
          <form className="cad-account-form" onSubmit={submit}>
            <div className="cad-account-tabs">
              <button
                type="button"
                className={mode === 'signin' ? 'active' : ''}
                onClick={() => {
                  setMode('signin');
                  setError(null);
                }}
              >
                Se connecter
              </button>
              <button
                type="button"
                className={mode === 'signup' ? 'active' : ''}
                onClick={() => {
                  setMode('signup');
                  setError(null);
                }}
              >
                Créer un compte
              </button>
            </div>
            <label>
              Adresse e-mail
              <input
                type="email"
                value={email}
                onChange={(e) => setEmail(e.target.value)}
                autoComplete="email"
                required
                maxLength={200}
              />
            </label>
            <label>
              Mot de passe
              <input
                type="password"
                value={password}
                onChange={(e) => setPassword(e.target.value)}
                autoComplete={mode === 'signup' ? 'new-password' : 'current-password'}
                minLength={mode === 'signup' ? 8 : undefined}
                required
                maxLength={200}
              />
            </label>
            <button type="submit" className="cad-account-btn" disabled={busy}>
              {busy ? 'Patientez…' : mode === 'signup' ? 'Créer le compte' : 'Se connecter'}
            </button>
          </form>
        ) : (
          <>
            <div className="cad-account-who">
              <span>
                Connecté : <strong>{account.email}</strong> · offre {isPro ? 'Pro' : 'Découverte'}
              </span>
              <button type="button" className="cad-account-link" onClick={() => void signOut()}>
                Se déconnecter
              </button>
            </div>

            <ProDownloads token={account.token} isPro={isPro} />

            <button type="button" className="cad-account-btn" disabled={busy} onClick={() => void pushCurrent()}>
              <Icon name="upload" size={14} /> Enregistrer « {project.name.trim() || 'Projet sans nom'} » sur le serveur
            </button>
            <p className="cad-account-hint">
              Un projet du même nom est remplacé. L’application Windows envoie tout le projet (tous ses folios) avec la
              commande « Envoyer le projet en ligne ». Un projet à plusieurs folios s’ouvre ici sur son premier folio ;
              les autres folios sont conservés tels quels.
            </p>

            <div className="cad-account-sublabel">Mes projets sur le serveur</div>
            {projects.length === 0 ? (
              <p className="cad-account-empty">Aucun projet pour l’instant.</p>
            ) : (
              <ul className="cad-account-list">
                {projects.map((p) => (
                  <li key={p.id} className="cad-account-item">
                    <div>
                      <strong>{p.name}</strong>
                      <span>{when(p.updatedAt)}</span>
                    </div>
                    <div className="cad-account-actions">
                      <button type="button" className="cad-account-btn soft" disabled={busy} onClick={() => void openRemote(p.id)}>
                        Ouvrir
                      </button>
                      {confirmDelete === p.id ? (
                        <>
                          <button
                            type="button"
                            className="cad-account-btn danger"
                            disabled={busy}
                            onClick={() => void removeRemote(p.id)}
                          >
                            Confirmer
                          </button>
                          <button
                            type="button"
                            className="cad-account-btn soft"
                            onClick={() => setConfirmDelete(null)}
                          >
                            Annuler
                          </button>
                        </>
                      ) : (
                        <button
                          type="button"
                          className="cad-account-btn soft"
                          disabled={busy}
                          title="Supprimer du serveur"
                          onClick={() => setConfirmDelete(p.id)}
                        >
                          <Icon name="trash" size={13} />
                        </button>
                      )}
                    </div>
                  </li>
                ))}
              </ul>
            )}
          </>
        )}
      </div>
    </div>
  );
}
