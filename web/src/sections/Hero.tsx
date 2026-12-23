import type { CSSProperties } from 'react';
import { Icon } from '../components/Icons';

const TITLE = ['Vos', 'schémas', 'électriques,', 'repérés', 'et', 'contrôlés.'];

export function Hero() {
  return (
    <section className="hero" id="top">
      <div className="container hero-grid">
        <div className="hero-copy">
          <p className="eyebrow hero-enter" style={{ '--enter': 0 } as CSSProperties}>
            CAO électrique, Windows et navigateur
          </p>
          <h1 aria-label={TITLE.join(' ')}>
            {TITLE.map((word, i) => (
              <span className="hero-word" key={word} aria-hidden="true" style={{ '--i': i } as CSSProperties}>
                <span>{word}</span>
              </span>
            ))}
          </h1>
          <p className="hero-sub hero-enter" style={{ '--enter': 1 } as CSSProperties}>
            Dessinez vos folios gratuitement dans le navigateur. Avec Pro, LammeCAD calcule les potentiels,
            numérote les fils, contrôle le schéma et monte le dossier complet sous Windows.
          </p>
          <div className="hero-cta hero-enter" style={{ '--enter': 2 } as CSSProperties}>
            <a href="#application" className="btn btn-dark btn-hero">
              Dessiner gratuitement <Icon name="play" size={20} />
            </a>
            <a href="#tarifs" className="text-link">
              Voir l’offre Pro
            </a>
          </div>
          <p className="hero-meta hero-enter" style={{ '--enter': 3 } as CSSProperties}>
            <span>646 symboles</span>
            <span>IEC · ANSI · JIC · ISO</span>
            <span>Gratuit en ligne</span>
          </p>
        </div>

        <div className="hero-stage" aria-label="Aperçu de LammeCAD">
          <figure className="hero-visual">
            <img
              src="/visuals/hero-folio.webp"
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
