import { allFolios } from '../cad/folios';
import type { ProjectState } from '../cad/types';
import { sanitizeProject } from '../cad/storage';

// Client du serveur de développement (web/server/dev-server.mjs, relais Vite sur /api).
// Développement uniquement : jeton gardé dans localStorage, aucun chiffrement TLS requis en local.

const TOKEN_KEY = 'lammecad-cloud-token';
const EMAIL_KEY = 'lammecad-cloud-email';

export type CloudAccount = { token: string; email: string };
export type CloudProject = { id: string; name: string; updatedAt: string };

export class CloudError extends Error {
  status: number;
  constructor(message: string, status = 0) {
    super(message);
    this.status = status;
  }
}

const MESSAGES: Record<string, string> = {
  invalid_email: 'Adresse e-mail invalide.',
  invalid_password: 'Le mot de passe doit contenir au moins 8 caractères.',
  email_taken: 'Un compte existe déjà avec cette adresse.',
  bad_credentials: 'Adresse e-mail ou mot de passe incorrect.',
  unauthorized: 'Session expirée : reconnectez-vous.',
  not_found: 'Projet introuvable sur le serveur.',
  invalid_name: 'Nom de projet invalide.',
  invalid_data: 'Le serveur a refusé le projet (format ou taille).',
  too_many_projects: 'Limite de projets du compte atteinte.',
  too_large: 'Projet trop volumineux (3 Mo maximum).',
  server_error: 'Erreur du serveur. Réessayez plus tard.',
  pro_required: 'Le téléchargement est réservé aux comptes Pro.',
  downloads_unconfigured: 'Téléchargements pas encore configurés sur le serveur.',
  no_release: 'Aucune version publiée pour l’instant.'
};

export function loadAccount(): CloudAccount | null {
  try {
    const token = localStorage.getItem(TOKEN_KEY);
    const email = localStorage.getItem(EMAIL_KEY);
    return token && email ? { token, email } : null;
  } catch {
    return null;
  }
}

export function storeAccount(account: CloudAccount | null): void {
  try {
    if (account) {
      localStorage.setItem(TOKEN_KEY, account.token);
      localStorage.setItem(EMAIL_KEY, account.email);
    } else {
      localStorage.removeItem(TOKEN_KEY);
      localStorage.removeItem(EMAIL_KEY);
    }
  } catch {
    // Local storage indisponible : la session reste en mémoire.
  }
}

const UNREACHABLE = import.meta.env.DEV
  ? 'Serveur de développement injoignable. Lancez « npm run server » dans web/.'
  : 'Les comptes en ligne sont indisponibles pour le moment. Réessayez plus tard.';

async function request<T>(
  path: string,
  options: { method?: string; body?: unknown; token?: string } = {}
): Promise<T> {
  const headers: Record<string, string> = {};
  if (options.body !== undefined) headers['Content-Type'] = 'application/json';
  if (options.token) headers.Authorization = `Bearer ${options.token}`;
  let response: Response;
  try {
    response = await fetch(`/api${path}`, {
      method: options.method ?? 'GET',
      headers,
      body: options.body === undefined ? undefined : JSON.stringify(options.body)
    });
  } catch {
    throw new CloudError(UNREACHABLE);
  }
  if (response.status === 204) return undefined as T;
  let payload: unknown = null;
  try {
    payload = await response.json();
  } catch {
    payload = null;
  }
  if (!response.ok) {
    const code =
      payload && typeof payload === 'object' && typeof (payload as { error?: unknown }).error === 'string'
        ? (payload as { error: string }).error
        : '';
    const message =
      response.status === 404 && !code
        ? UNREACHABLE
        : (MESSAGES[code] ?? 'Le serveur a refusé la demande.');
    throw new CloudError(message, response.status);
  }
  return payload as T;
}

export async function register(email: string, password: string): Promise<CloudAccount> {
  return request<CloudAccount>('/auth/register', { method: 'POST', body: { email, password } });
}

export async function login(email: string, password: string): Promise<CloudAccount> {
  return request<CloudAccount>('/auth/login', { method: 'POST', body: { email, password } });
}

/** Offre du compte, donnée par le serveur ; jamais lue dans le navigateur. */
export async function fetchIsPro(token: string): Promise<boolean> {
  const me = await request<{ plan?: string }>('/me', { token });
  return me?.plan === 'pro';
}

export type ReleaseAsset = { id: number; name: string; size: number };
export type LatestRelease = { tag: string; name: string; publishedAt: string; notes: string; assets: ReleaseAsset[] };

/** Dernière version de l'application Windows (comptes Pro). */
export async function fetchLatestRelease(token: string): Promise<LatestRelease> {
  return request<LatestRelease>('/downloads/latest', { token });
}

/** Lien de téléchargement temporaire d'un fichier de la dernière version. */
export async function fetchAssetUrl(token: string, assetId: number): Promise<string> {
  const data = await request<{ url: string }>(`/downloads/assets/${assetId}`, { token });
  return data.url;
}

export async function logout(token: string): Promise<void> {
  try {
    await request<void>('/auth/logout', { method: 'POST', token });
  } catch {
    // Déconnexion locale même si le serveur ne répond pas.
  }
}

export async function listProjects(token: string): Promise<CloudProject[]> {
  const data = await request<{ projects?: CloudProject[] }>('/projects', { token });
  return Array.isArray(data.projects) ? data.projects : [];
}

export async function getProject(token: string, id: string): Promise<ProjectState> {
  const data = await request<{ id: string; name: string; updatedAt: string; data?: unknown }>(
    `/projects/${id}`,
    { token }
  );
  const raw = data?.data && typeof data.data === 'object' ? { name: data.name, ...(data.data as object) } : null;
  return sanitizeProject(raw);
}

export async function deleteProject(token: string, id: string): Promise<void> {
  await request<void>(`/projects/${id}`, { method: 'DELETE', token });
}

export async function saveProject(
  token: string,
  project: ProjectState,
  existingId: string | null
): Promise<CloudProject> {
  // Plusieurs folios : même format que l'application Windows (liste `folios`, dans l'ordre).
  const data = project.extraFolios?.length || project.firstFolioName
    ? { name: project.name, folios: allFolios(project) }
    : { name: project.name, entities: project.entities };
  const body = { name: project.name.trim() || 'Projet sans nom', data };
  if (existingId) {
    return request<CloudProject>(`/projects/${existingId}`, { method: 'PUT', token, body });
  }
  return request<CloudProject>('/projects', { method: 'POST', token, body });
}
