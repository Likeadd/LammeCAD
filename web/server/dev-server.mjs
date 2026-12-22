// LammeCAD — serveur de développement pour les comptes et les projets partagés.
// BUT : développement uniquement. Pas de base de données : un fichier JSON (data/db.json).
// Aucun chiffrement TLS, pas de limitation de tentatives, pas de récupération de mot de passe.
// Ne pas exposer sur un réseau public.
//
// Démarrage : npm run server   (écoute sur http://127.0.0.1:8787)

import { createServer } from 'node:http';
import { randomBytes, randomUUID, scryptSync, timingSafeEqual } from 'node:crypto';
import { existsSync, mkdirSync, readFileSync, renameSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const PORT = Number(process.env.PORT) > 0 ? Number(process.env.PORT) : 8787;
const HOST = process.env.HOST || '127.0.0.1';
const HERE = path.dirname(fileURLToPath(import.meta.url));
const DATA_DIR = process.env.LAMMECAD_CLOUD_DATA || path.join(HERE, 'data');
const DB_FILE = path.join(DATA_DIR, 'db.json');
// Comptes Pro, attribués à la main : une adresse e-mail par ligne. Relu à chaque demande.
const PRO_FILE = path.join(DATA_DIR, 'pro-emails.txt');
const MAX_BODY = 4 * 1024 * 1024;
const MAX_PROJECTS_PER_USER = 200;
const MAX_SESSIONS_PER_USER = 20;
const EMAIL_RE = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;
// Zone de téléchargement Pro : dernière release du dépôt GitHub privé.
// Le jeton (lecture seule sur le dépôt, « Contents: read ») reste sur le serveur, jamais envoyé au navigateur.
const GITHUB_TOKEN = process.env.LAMMECAD_GITHUB_TOKEN || '';
const RELEASES_REPO = process.env.LAMMECAD_RELEASES_REPO || 'Likeadd/LammeCAD';

// ---------- stockage fichier ----------

function emptyDb() {
  return { users: [], sessions: [], projects: [] };
}

function loadDb() {
  try {
    if (!existsSync(DB_FILE)) return emptyDb();
    const parsed = JSON.parse(readFileSync(DB_FILE, 'utf8'));
    return {
      users: Array.isArray(parsed.users) ? parsed.users : [],
      sessions: Array.isArray(parsed.sessions) ? parsed.sessions : [],
      projects: Array.isArray(parsed.projects) ? parsed.projects : []
    };
  } catch {
    return emptyDb();
  }
}

let db = loadDb();

function saveDb() {
  mkdirSync(DATA_DIR, { recursive: true });
  const tmp = `${DB_FILE}.${randomUUID()}.tmp`;
  writeFileSync(tmp, JSON.stringify(db, null, 2), 'utf8');
  renameSync(tmp, DB_FILE);
}

// ---------- outils HTTP ----------

function corsHeaders(req) {
  const origin = req.headers.origin;
  const allowed = typeof origin === 'string' && /^http:\/\/(127\.0\.0\.1|localhost)(:\d+)?$/.test(origin);
  return {
    ...(allowed ? { 'Access-Control-Allow-Origin': origin, Vary: 'Origin' } : {}),
    'Access-Control-Allow-Headers': 'authorization, content-type',
    'Access-Control-Allow-Methods': 'GET, POST, PUT, DELETE, OPTIONS'
  };
}

function send(req, res, status, body) {
  const headers = { ...corsHeaders(req) };
  if (body === undefined) {
    res.writeHead(status, headers);
    res.end();
    return;
  }
  const text = JSON.stringify(body);
  headers['Content-Type'] = 'application/json; charset=utf-8';
  headers['Content-Length'] = Buffer.byteLength(text);
  res.writeHead(status, headers);
  res.end(text);
}

function fail(req, res, status, error) {
  send(req, res, status, { error });
}

function readJson(req) {
  return new Promise((resolve, reject) => {
    const chunks = [];
    let total = 0;
    req.on('data', (chunk) => {
      total += chunk.length;
      if (total > MAX_BODY) {
        reject(Object.assign(new Error('too_large'), { status: 413 }));
        req.destroy();
        return;
      }
      chunks.push(chunk);
    });
    req.on('end', () => {
      if (total === 0) return resolve({});
      try {
        const value = JSON.parse(Buffer.concat(chunks).toString('utf8'));
        resolve(value && typeof value === 'object' && !Array.isArray(value) ? value : {});
      } catch {
        reject(Object.assign(new Error('invalid_json'), { status: 400 }));
      }
    });
    req.on('error', reject);
  });
}

// ---------- comptes ----------

function hashPassword(password, salt) {
  return scryptSync(password, salt, 32).toString('hex');
}

function planOf(email) {
  try {
    const list = readFileSync(PRO_FILE, 'utf8').split(/\r?\n/).map((line) => line.trim().toLowerCase());
    return list.includes(email) ? 'pro' : 'free';
  } catch {
    return 'free';
  }
}

function publicUser(user) {
  return { id: user.id, email: user.email, createdAt: user.createdAt, plan: planOf(user.email) };
}

function newSession(userId) {
  const token = randomBytes(32).toString('hex');
  db.sessions.push({ token, userId, createdAt: new Date().toISOString() });
  const mine = db.sessions.filter((s) => s.userId === userId);
  if (mine.length > MAX_SESSIONS_PER_USER) {
    const keep = new Set(mine.slice(-MAX_SESSIONS_PER_USER).map((s) => s.token));
    db.sessions = db.sessions.filter((s) => s.userId !== userId || keep.has(s.token));
  }
  return token;
}

function currentUser(req) {
  const header = req.headers.authorization;
  if (typeof header !== 'string' || !header.startsWith('Bearer ')) return null;
  const token = header.slice(7).trim();
  if (!token) return null;
  const session = db.sessions.find((s) => s.token === token);
  if (!session) return null;
  return db.users.find((u) => u.id === session.userId) || null;
}

function validCredentials(body) {
  const email = typeof body.email === 'string' ? body.email.trim().toLowerCase() : '';
  const password = typeof body.password === 'string' ? body.password : '';
  if (email.length > 200 || !EMAIL_RE.test(email)) return { error: 'invalid_email' };
  if (password.length < 8 || password.length > 200) return { error: 'invalid_password' };
  return { email, password };
}

// ---------- projets ----------

function validProjectBody(body) {
  const name = typeof body.name === 'string' ? body.name.trim() : '';
  if (name.length < 1 || name.length > 200) return { error: 'invalid_name' };
  const data = body.data;
  if (!data || typeof data !== 'object' || Array.isArray(data)) return { error: 'invalid_data' };
  if (Buffer.byteLength(JSON.stringify(data)) > 3 * 1024 * 1024) return { error: 'invalid_data' };
  const dataName = typeof data.name === 'string' && data.name.trim() ? data.name.slice(0, 120) : name;
  let clean;
  if (Array.isArray(data.folios)) {
    if (data.folios.length < 1 || data.folios.length > 50) return { error: 'invalid_data' };
    let total = 0;
    const folios = [];
    for (const f of data.folios) {
      if (!f || typeof f !== 'object' || Array.isArray(f) || !Array.isArray(f.entities)) return { error: 'invalid_data' };
      if (f.entities.length > 10000 || total + f.entities.length > 10000) return { error: 'invalid_data' };
      total += f.entities.length;
      folios.push({
        name: typeof f.name === 'string' && f.name.trim() ? f.name.slice(0, 120) : `Folio ${folios.length + 1}`,
        entities: f.entities
      });
    }
    clean = { name: dataName, folios };
  } else {
    if (!Array.isArray(data.entities) || data.entities.length > 10000) return { error: 'invalid_data' };
    clean = { name: dataName, entities: data.entities };
  }
  // Title block: short texts only, like cleanInfo() in the atelier.
  if (data.info && typeof data.info === 'object' && !Array.isArray(data.info)) {
    const info = {};
    for (const field of ['client', 'affair', 'author', 'date', 'revision']) {
      const value = data.info[field];
      if (typeof value === 'string' && value.trim()) info[field] = value.trim().slice(0, 60);
    }
    if (Object.keys(info).length > 0) clean.info = info;
  }
  return { name, data: clean };
}

function projectInfo(project) {
  return { id: project.id, name: project.name, updatedAt: project.updatedAt };
}

// ---------- téléchargements Pro ----------

function github(pathname, accept = 'application/vnd.github+json') {
  return fetch(`https://api.github.com/repos/${RELEASES_REPO}${pathname}`, {
    headers: {
      Accept: accept,
      Authorization: `Bearer ${GITHUB_TOKEN}`,
      'User-Agent': 'lammecad-site',
      'X-GitHub-Api-Version': '2022-11-28'
    },
    redirect: 'manual'
  });
}

async function latestRelease() {
  const response = await github('/releases/latest');
  if (response.status === 404) return null;
  if (!response.ok) throw Object.assign(new Error('github'), { status: 502 });
  const release = await response.json();
  return {
    tag: release.tag_name,
    name: release.name || release.tag_name,
    publishedAt: release.published_at,
    notes: typeof release.body === 'string' ? release.body.slice(0, 4000) : '',
    assets: (release.assets || []).map((a) => ({ id: a.id, name: a.name, size: a.size }))
  };
}

// ---------- routes ----------

async function handle(req, res) {
  const url = new URL(req.url || '/', `http://${req.headers.host || '127.0.0.1'}`);
  const route = url.pathname.replace(/\/+$/, '') || '/';
  const method = req.method || 'GET';

  if (method === 'OPTIONS') return send(req, res, 204);

  if (route === '/api/health' && method === 'GET') return send(req, res, 200, { ok: true, dev: true });

  if (route === '/api/auth/register' && method === 'POST') {
    const body = await readJson(req);
    const parsed = validCredentials(body);
    if (parsed.error) return fail(req, res, 400, parsed.error);
    if (db.users.some((u) => u.email === parsed.email)) return fail(req, res, 409, 'email_taken');
    const salt = randomBytes(16).toString('hex');
    const user = {
      id: randomUUID(),
      email: parsed.email,
      salt,
      hash: hashPassword(parsed.password, salt),
      createdAt: new Date().toISOString()
    };
    db.users.push(user);
    const token = newSession(user.id);
    saveDb();
    return send(req, res, 201, { token, email: user.email });
  }

  if (route === '/api/auth/login' && method === 'POST') {
    const body = await readJson(req);
    const email = typeof body.email === 'string' ? body.email.trim().toLowerCase() : '';
    const password = typeof body.password === 'string' ? body.password : '';
    const user = db.users.find((u) => u.email === email);
    const candidate = user ? Buffer.from(hashPassword(password, user.salt), 'hex') : Buffer.alloc(32);
    const expected = user ? Buffer.from(user.hash, 'hex') : Buffer.alloc(32);
    const ok = timingSafeEqual(candidate, expected) && !!user;
    if (!ok) return fail(req, res, 401, 'bad_credentials');
    const token = newSession(user.id);
    saveDb();
    return send(req, res, 200, { token, email: user.email });
  }

  if (route === '/api/auth/logout' && method === 'POST') {
    const user = currentUser(req);
    if (!user) return fail(req, res, 401, 'unauthorized');
    const token = (req.headers.authorization || '').slice(7).trim();
    db.sessions = db.sessions.filter((s) => s.token !== token);
    saveDb();
    return send(req, res, 204);
  }

  if (route === '/api/me' && method === 'GET') {
    const user = currentUser(req);
    if (!user) return fail(req, res, 401, 'unauthorized');
    return send(req, res, 200, publicUser(user));
  }

  if (route === '/api/downloads/latest' && method === 'GET') {
    const user = currentUser(req);
    if (!user) return fail(req, res, 401, 'unauthorized');
    if (planOf(user.email) !== 'pro') return fail(req, res, 403, 'pro_required');
    if (!GITHUB_TOKEN) return fail(req, res, 503, 'downloads_unconfigured');
    const release = await latestRelease();
    if (!release) return fail(req, res, 404, 'no_release');
    return send(req, res, 200, release);
  }

  const asset = route.match(/^\/api\/downloads\/assets\/(\d+)$/);
  if (asset && method === 'GET') {
    const user = currentUser(req);
    if (!user) return fail(req, res, 401, 'unauthorized');
    if (planOf(user.email) !== 'pro') return fail(req, res, 403, 'pro_required');
    if (!GITHUB_TOKEN) return fail(req, res, 503, 'downloads_unconfigured');
    // Seuls les fichiers de la dernière release sont servis.
    const release = await latestRelease();
    if (!release || !release.assets.some((a) => String(a.id) === asset[1])) return fail(req, res, 404, 'not_found');
    const response = await github(`/releases/assets/${asset[1]}`, 'application/octet-stream');
    const location = response.headers.get('location');
    if (response.status < 300 || response.status >= 400 || !location) return fail(req, res, 502, 'server_error');
    // Lien signé par GitHub, valable quelques minutes, sans le jeton.
    return send(req, res, 200, { url: location });
  }

  if (route === '/api/projects' && method === 'GET') {
    const user = currentUser(req);
    if (!user) return fail(req, res, 401, 'unauthorized');
    const projects = db.projects
      .filter((p) => p.userId === user.id)
      .sort((a, b) => String(b.updatedAt).localeCompare(String(a.updatedAt)))
      .map(projectInfo);
    return send(req, res, 200, { projects });
  }

  if (route === '/api/projects' && method === 'POST') {
    const user = currentUser(req);
    if (!user) return fail(req, res, 401, 'unauthorized');
    const body = await readJson(req);
    const parsed = validProjectBody(body);
    if (parsed.error) return fail(req, res, 400, parsed.error);
    if (db.projects.filter((p) => p.userId === user.id).length >= MAX_PROJECTS_PER_USER) return fail(req, res, 400, 'too_many_projects');
    const project = {
      id: randomUUID(),
      userId: user.id,
      name: parsed.name,
      data: parsed.data,
      updatedAt: new Date().toISOString()
    };
    db.projects.push(project);
    saveDb();
    return send(req, res, 201, projectInfo(project));
  }

  const match = route.match(/^\/api\/projects\/([0-9a-f-]{36})$/);
  if (match) {
    const user = currentUser(req);
    if (!user) return fail(req, res, 401, 'unauthorized');
    const project = db.projects.find((p) => p.id === match[1] && p.userId === user.id);
    if (!project) return fail(req, res, 404, 'not_found');

    if (method === 'GET') return send(req, res, 200, { ...projectInfo(project), data: project.data });

    if (method === 'PUT') {
      const body = await readJson(req);
      const parsed = validProjectBody(body);
      if (parsed.error) return fail(req, res, 400, parsed.error);
      project.name = parsed.name;
      project.data = parsed.data;
      project.updatedAt = new Date().toISOString();
      saveDb();
      return send(req, res, 200, projectInfo(project));
    }

    if (method === 'DELETE') {
      db.projects = db.projects.filter((p) => p !== project);
      saveDb();
      return send(req, res, 204);
    }
  }

  return fail(req, res, 404, 'not_found');
}

const server = createServer((req, res) => {
  handle(req, res).catch((err) => {
    const status = err && typeof err.status === 'number' ? err.status : 500;
    const code = status === 413 ? 'too_large' : status === 400 ? 'invalid_json' : 'server_error';
    if (!res.headersSent) fail(req, res, status, code);
    else res.end();
  });
});

server.listen(PORT, HOST, () => {
  console.log(`LammeCAD dev cloud server: http://${HOST}:${PORT}`);
  console.log(`Data file: ${DB_FILE} (JSON, development only)`);
});
