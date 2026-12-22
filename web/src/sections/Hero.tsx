import type { CSSProperties } from 'react';
import { Icon } from '../components/Icons';

const TITLE = ['Vos', 'schémas', 'électriques,', 'repérés', 'et', 'contrôlés.'];
const MARKED = new Set(['repérés', 'contrôlés.']);

export function Hero() {
  return (
    <section className="hero" id="top">
      <div className="container hero-grid">
        <div className="hero-copy">
          <p className="eyebrow hero-enter" style={{ '--enter': 0 } as CSSProperties}>
            CAO électrique · Windows et navigateur
          </p>
          <h1 aria-label={TITLE.join(' ')}>
            {TITLE.map((word, i) => (
              <span className={`hero-word ${MARKED.has(word) ? 'is-marked' : ''}`} key={word} aria-hidden="true" style={{ '--i': i } as CSSProperties}>
                <span>{word}</span>
              </span>
            ))}
          </h1>
          <p className="hero-sub hero-enter" style={{ '--enter': 1 } as CSSProperties}>
            Dessinez vos folios gratuitement dans le navigateur. Avec Pro, LammeCAD calcule les potentiels,
            numérote les fils, contrôle le schéma et monte le dossier complet sous Windows.
          </p>
          <div className="hero-cta hero-enter" style={{ '--enter': 2 } as CSSProperties}>
            <a href="#application" className="btn btn-dark">
              Dessiner gratuitement <Icon name="play" size={15} />
            </a>
            <a href="#tarifs" className="btn btn-ghost">
              Voir l’offre Pro
            </a>
          </div>
          <p className="hero-meta hero-enter" style={{ '--enter': 3 } as CSSProperties}>
            <span>634 symboles</span>
            <span>IEC · ANSI · JIC · ISO</span>
            <span>Gratuit en ligne</span>
          </p>
        </div>

        <div className="hero-stage" aria-label="Aperçu de LammeCAD">
          <figure className="hero-visual">
            <img
              src="/visuals/hero-folio.png"
              alt="Folio A3 dessiné avec LammeCAD : circuit de commande 24 V avec arrêt d’urgence, marche, arrêt, relais K1, voyant et alarme."
              loading="eager"
              decoding="async"
            />
          </figure>
        </div>
      </div>

      <a href="#application" className="hero-cue" aria-label="Faire défiler vers la présentation">
        <span>Faire défiler pour explorer</span>
        <span aria-hidden="true">↓</span>
      </a>
    </section>
  );
}
