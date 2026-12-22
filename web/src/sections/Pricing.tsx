import { useState } from 'react';
import { Icon } from '../components/Icons';
import { Reveal } from '../components/Reveal';
import { Words } from '../components/Words';
import { AnimatedNumber } from '../components/AnimatedNumber';
import { Preorder } from './Preorder';
import { ACCOUNTS_ENABLED } from '../config';
import { CompareTable } from '../components/CompareTable';

const PLANS = [
  {
    id: 'decouverte',
    name: 'Découverte',
    monthly: 0,
    yearly: 0,
    tagline: 'Pour dessiner, essayer et partager vos folios.',
    features: [
      'Dessin en ligne, sans installation',
      '646 symboles IEC, ANSI, JIC et ISO',
      'Jusqu’à 50 folios, sauvegarde locale dans le navigateur',
      'Renvois bobine / contacts',
      '12 schémas types, cartouche et listes à l’écran',
      'Export PDF A3, PNG et JSON',
      'Repères et numéros de fil saisis à la main'
    ],
    cta: 'Dessiner gratuitement',
    href: '#application',
    external: false,
    tone: 'light',
    badge: ''
  },
  {
    id: 'pro',
    name: 'Pro',
    monthly: 29,
    yearly: 23,
    tagline: 'Pour l’électricien indépendant et le bureau d’études.',
    features: [
      'Application Windows complète',
      'Folios et projets illimités',
      'Potentiels calculés et numérotation automatique',
      'Repérage automatique et contrôle du schéma',
      'Rapports PDF, Excel, CSV et export DXF',
      'Import Excel, DXF et projets .seexpprj',
      ACCOUNTS_ENABLED
        ? 'Automatismes aussi dans l’atelier en ligne'
        : 'Automatismes en ligne dès l’ouverture des comptes',
      'Mises à jour incluses'
    ],
    cta: 'Demander l’offre Pro',
    href: '#preinscription',
    external: false,
    tone: 'dark',
    badge: 'Recommandé'
  },
  {
    id: 'studio',
    name: 'Studio',
    monthly: 79,
    yearly: 63,
    tagline: 'Pour les équipes qui produisent des dossiers complets.',
    features: [
      'Tout le plan Pro',
      '5 postes inclus',
      'Modèles de projet et bibliothèque de macros',
      'Accompagnement au démarrage',
      'Facturation annuelle simplifiée'
    ],
    cta: 'Demander l’offre Studio',
    href: '#preinscription',
    external: false,
    tone: 'forest',
    badge: 'Équipes'
  }
];

export function Pricing() {
  const [yearly, setYearly] = useState(false);

  return (
    <section className="pricing-section" id="tarifs">
      <div className="container">
        <div className="pricing-head">
          <Reveal>
            <p className="section-kicker">Tarifs</p>
            <h2>
              <Words text={'Le dessin est gratuit.\nPro à 29 € par mois.'} />
            </h2>
          </Reveal>
          <Reveal delay={100} className="pricing-head-side">
            <p>
              Dessinez gratuitement en ligne. Passez à Pro pour l’application Windows et les automatismes.
              Choisissez le rythme qui vous convient.
            </p>
            <div className={`billing-toggle ${yearly ? 'is-yearly' : ''}`} role="group" aria-label="Période de facturation">
              <button
                type="button"
                className={!yearly ? 'active' : ''}
                onClick={() => setYearly(false)}
                aria-pressed={!yearly}
              >
                Mensuel
              </button>
              <button
                type="button"
                className={yearly ? 'active' : ''}
                onClick={() => setYearly(true)}
                aria-pressed={yearly}
              >
                Annuel <span>−20 %</span>
              </button>
            </div>
          </Reveal>
        </div>

        <div className="pricing-grid">
          {PLANS.map((plan, i) => {
            const price = yearly ? plan.yearly : plan.monthly;
            return (
              <Reveal key={plan.id} delay={i * 100} className={`price-card ${plan.tone} ${plan.badge ? 'featured' : ''}`}>
                <div className="price-top">
                  <div>
                    <p className="price-name">{plan.name}</p>
                    <p className="price-tagline">{plan.tagline}</p>
                  </div>
                  {plan.badge && <span className="price-badge">{plan.badge}</span>}
                </div>
                <div className="price-amount">
                  <strong>
                    <AnimatedNumber value={price} /> €
                  </strong>
                  <span>{price === 0 ? 'pour toujours' : `/ mois${yearly ? ', facturé annuellement' : ''}`}</span>
                </div>
                <ul className="price-features">
                  {plan.features.map((feature) => (
                    <li key={feature}>
                      <span>
                        <Icon name="check" size={12} />
                      </span>
                      {feature}
                    </li>
                  ))}
                </ul>
                <a
                  href={plan.href}
                  className={`price-cta ${plan.tone === 'light' ? 'btn btn-dark' : 'btn btn-light'}`}
                  {...(plan.external ? { target: '_blank', rel: 'noreferrer' } : {})}
                >
                  {plan.cta}
                </a>
              </Reveal>
            );
          })}
        </div>

        <Reveal>
          <CompareTable />
        </Reveal>

        <Reveal>
          <p className="pricing-note">
            <strong>Offres de lancement.</strong> Tarifs TTC en euros, sans engagement. La facturation en ligne
            n’est pas encore activée : les offres payantes sont attribuées manuellement. Les calculs et les
            tables normatives sont indicatifs et doivent être validés par un électricien ou un bureau d’études
            avant tout usage réel.
          </p>
        </Reveal>

        <Preorder />
      </div>
    </section>
  );
}
