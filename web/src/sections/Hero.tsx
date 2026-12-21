import { useRef, type CSSProperties, type PointerEvent as ReactPointerEvent } from 'react';
import { Icon } from '../components/Icons';

const TITLE = ['Vos', 'schémas', 'électriques,', 'repérés', 'et', 'contrôlés.'];
const MARKED = new Set(['repérés', 'contrôlés.']);

export function Hero() {
  const heroRef = useRef<HTMLElement>(null);

  const onMove = (e: ReactPointerEvent<HTMLElement>) => {
    const el = heroRef.current;
    if (!el) return;
    const r = el.getBoundingClientRect();
    if (r.width <= 0 || r.height <= 0) return;
    el.style.setProperty('--mx', ((e.clientX - r.left) / r.width - 0.5).toFixed(3));
    el.style.setProperty('--my', ((e.clientY - r.top) / r.height - 0.5).toFixed(3));
  };

  const onLeave = () => {
    const el = heroRef.current;
    if (!el) return;
    el.style.setProperty('--mx', '0');
    el.style.setProperty('--my', '0');
  };

  return (
    <section className="hero" id="top" ref={heroRef} onPointerMove={onMove} onPointerLeave={onLeave}>
      <div className="hero-bg" aria-hidden="true">
        <svg className="hero-wires" viewBox="0 0 1440 900" preserveAspectRatio="xMidYMid slice">
          <g className="hero-wire hero-wire-flow">
            <path d="M1080 120 H 1260 V 250 H 1460" />
            <path d="M1460 640 H 1250 V 520" />
            <path d="M980 860 V 760 H 1120" />
          </g>
          <g className="hero-wire hero-wire-soft">
            <path d="M1310 330 H 1460" />
            <path d="M700 40 V 96" />
          </g>
          <circle className="hero-node" cx="1120" cy="760" r="6" />
          <circle className="hero-node" cx="1250" cy="640" r="6" />
        </svg>
        <div className="hero-grid-lines" />
      </div>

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
            Dessinez votre folio gratuitement dans le navigateur. Avec Pro, LammeCAD calcule les potentiels,
            numérote les fils, contrôle le schéma et monte le dossier complet sous Windows.
          </p>
          <div className="hero-cta hero-enter" style={{ '--enter': 2 } as CSSProperties}>
            <a href="#application" className="btn btn-dark">
              Dessiner gratuitement <Icon name="play" size={15} />
            </a>
            <a href="#tarifs" className="btn btn-ghost">
              Voir l’offre Pro <span aria-hidden="true">→</span>
            </a>
          </div>
          <p className="hero-meta hero-enter" style={{ '--enter': 3 } as CSSProperties}>
            <span>634 symboles</span>
            <span>IEC · ANSI · JIC · ISO</span>
            <span>Gratuit en ligne</span>
          </p>
        </div>

        <div className="hero-stage" aria-label="Aperçu de LammeCAD">
          <div className="hero-stage-halo" aria-hidden="true" />
          <figure className="hero-visual">
            <img
              src="/visuals/hero-folio.png"
              alt="Folio A3 dessiné avec LammeCAD : circuit de commande 24 V avec arrêt d’urgence, marche, arrêt, relais K1, voyant et alarme."
              loading="eager"
              decoding="async"
            />
          </figure>

          <figure className="hero-float hero-float-b">
            <img
              src="/screenshots/crop-symboles-1.png"
              alt="Symboles de commande IEC"
              loading="eager"
              decoding="async"
            />
            <figcaption>634 symboles</figcaption>
          </figure>

          <div className="hero-callout hero-callout-a">
            <i aria-hidden="true" />
            <div>
              <strong>
                Potentiels recalculés <span className="pro-pill">Pro</span>
              </strong>
            </div>
          </div>
          <div className="hero-callout hero-callout-b">
            <span className="hero-callout-check" aria-hidden="true">✓</span>
            <div>
              <strong>
                Contrôle intégré <span className="pro-pill">Pro</span>
              </strong>
            </div>
          </div>
        </div>
      </div>

      <a href="#produit" className="hero-cue" aria-label="Faire défiler vers la présentation">
        <span>Faire défiler pour explorer</span>
        <span aria-hidden="true">↓</span>
      </a>
    </section>
  );
}
