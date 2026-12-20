import { useState } from 'react';
import type { FormEvent } from 'react';
import { Reveal } from '../components/Reveal';

const PLANS = [
  { id: 'pro', label: 'Pro — 29 €/mois (23 €/mois à l’année)' },
  { id: 'studio', label: 'Studio — 79 €/mois (63 €/mois à l’année), 5 postes' }
];

function buildIssueUrl(fields: { name: string; contact: string; plan: string; message: string }) {
  const planLabel = PLANS.find((p) => p.id === fields.plan)?.label ?? fields.plan;
  const title = `Pré-inscription — ${fields.name.trim()}`;
  const body = [
    'Demande de pré-inscription envoyée depuis le site LammeCAD.',
    '',
    `Nom ou organisation : ${fields.name.trim()}`,
    `Pseudo GitHub : ${fields.contact.trim() || 'non renseigné'}`,
    `Offre souhaitée : ${planLabel}`,
    `Contexte : ${fields.message.trim() || 'non renseigné'}`
  ].join('\n');
  return `https://github.com/Likeadd/LammeCAD/issues/new?title=${encodeURIComponent(title)}&body=${encodeURIComponent(body)}`;
}

export function Preorder() {
  const [name, setName] = useState('');
  const [contact, setContact] = useState('');
  const [plan, setPlan] = useState('pro');
  const [message, setMessage] = useState('');
  const [preparedUrl, setPreparedUrl] = useState<string | null>(null);

  const onSubmit = (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    if (!name.trim()) return;
    const url = buildIssueUrl({ name, contact, plan, message });
    setPreparedUrl(url);
    window.open(url, '_blank', 'noopener,noreferrer');
  };

  return (
    <Reveal className="preorder" >
      <div className="preorder-copy" id="preinscription">
        <p className="section-kicker">Pré-inscription</p>
        <h3>Réservez votre place sur Pro ou Studio.</h3>
        <p>
          La facturation en ligne n’est pas encore active : les offres payantes sont attribuées
          manuellement. Ce formulaire n’envoie rien à un serveur et ne crée aucun compte. Il rédige une
          demande sur le dépôt GitHub, que vous relisez avant publication.
        </p>
      </div>

      <form className="preorder-form" onSubmit={onSubmit}>
        <label className="preorder-field">
          <span>Nom ou organisation</span>
          <input
            required
            maxLength={120}
            value={name}
            onChange={(e) => {
              setName(e.target.value);
              setPreparedUrl(null);
            }}
            placeholder="Atelier Martin"
          />
        </label>
        <label className="preorder-field">
          <span>Pseudo GitHub (visible publiquement)</span>
          <input
            maxLength={160}
            value={contact}
            onChange={(e) => {
              setContact(e.target.value);
              setPreparedUrl(null);
            }}
            placeholder="facultatif"
          />
        </label>
        <label className="preorder-field">
          <span>Offre souhaitée</span>
          <select
            value={plan}
            onChange={(e) => {
              setPlan(e.target.value);
              setPreparedUrl(null);
            }}
          >
            {PLANS.map((p) => (
              <option key={p.id} value={p.id}>
                {p.label}
              </option>
            ))}
          </select>
        </label>
        <label className="preorder-field">
          <span>Contexte (nombre de postes, besoin)</span>
          <textarea
            rows={3}
            maxLength={600}
            value={message}
            onChange={(e) => {
              setMessage(e.target.value);
              setPreparedUrl(null);
            }}
            placeholder="3 postes, migration de dossiers SEE…"
          />
        </label>
        <div className="preorder-actions">
          <button type="submit" className="btn btn-dark">
            Préparer la demande <span aria-hidden="true">→</span>
          </button>
          {preparedUrl && (
            <a href={preparedUrl} target="_blank" rel="noreferrer" className="text-link">
              Ouvrir la demande préparée <span aria-hidden="true">→</span>
            </a>
          )}
        </div>
        <p className="preorder-note">
          La demande est publiée dans une issue du dépôt public GitHub : n’y mettez pas de donnée
          confidentielle. Vous pouvez aussi écrire directement sur{' '}
          <a
            className="text-link"
            href="https://github.com/Likeadd/LammeCAD/issues/new"
            target="_blank"
            rel="noreferrer"
          >
            GitHub
          </a>
          .
        </p>
      </form>
    </Reveal>
  );
}
