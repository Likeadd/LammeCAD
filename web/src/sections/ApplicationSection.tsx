import { useEffect, useState } from 'react';
import { CadStudio } from '../cad/CadStudio';
import { Reveal } from '../components/Reveal';
import { Icon } from '../components/Icons';
import { Words } from '../components/Words';

const STEPS = [
  {
    number: '01',
    title: 'Ouvrez un projet',
    body: 'Partez d’un folio vide, chargez l’exemple 24 V ou importez un projet JSON exporté depuis LammeCAD.'
  },
  {
    number: '02',
    title: 'Dessinez et câblez',
    body: 'Posez les symboles, tracez les fils broche à broche, complétez les repères et les numéros de fil.'
  },
  {
    number: '03',
    title: 'Emportez le folio',
    body: 'Exportez le folio en PNG pour le partager ou en JSON pour le rouvrir. La sauvegarde locale reste automatique.'
  }
];





const SMALL_SCREEN = '(max-width: 760px)';

/** Sur téléphone, l'atelier se dessine mal au doigt : on montre une capture, l'atelier reste à un clic. */
function StudioOrPreview() {
  const [small, setSmall] = useState(() => typeof window !== 'undefined' && window.matchMedia(SMALL_SCREEN).matches);
  const [forced, setForced] = useState(false);

  useEffect(() => {
    const mq = window.matchMedia(SMALL_SCREEN);
    const onChange = () => setSmall(mq.matches);
    mq.addEventListener('change', onChange);
    return () => mq.removeEventListener('change', onChange);
  }, []);

  if (!small || forced) return <CadStudio />;
  return (
    <div className="app-mobile-preview">
      <img
        src="/screenshots/atelier-demo.png"
        alt="Atelier en ligne LammeCAD : bibliothèque de symboles, folio A3 câblé et panneau de propriétés."
        loading="lazy"
        decoding="async"
      />
      <div className="app-mobile-preview-card">
        <strong>L’atelier est pensé pour l’ordinateur.</strong>
        <p>Ouvrez cette page sur votre PC pour dessiner à la souris, ou essayez-le quand même ici.</p>
        <button type="button" className="btn btn-dark" onClick={() => setForced(true)}>
          Ouvrir l’atelier ici <Icon name="play" size={14} />
        </button>
      </div>
    </div>
  );
}

export function ApplicationSection() {
  return (
    <section className="app-section" id="application">
      <div className="container">
        <div className="app-head">
          <Reveal>
            <p className="section-kicker light">L’atelier en ligne · gratuit</p>
            <h2>
              <Words text="Essayez maintenant, sans rien installer." />
            </h2>
          </Reveal>
          <Reveal delay={100}>
            <p>
              Ouvrez un projet, posez des symboles, tracez des fils et annotez votre folio,
              gratuitement. Rien à installer : le projet et l’historique restent dans votre navigateur, et
              vous pouvez exporter le folio en PNG ou en JSON à tout moment.
            </p>
            <a href="#tarifs" className="text-link light">
              Voir l’offre Pro <span aria-hidden="true">→</span>
            </a>
          </Reveal>
        </div>

        <div className="app-theater">
          <div className="app-theater-glow" aria-hidden="true" />
          <Reveal delay={140} className="app-frame">
            <div className="app-browser">
              <div className="app-browser-bar">
                <span className="app-dots" aria-hidden="true">
                  <i />
                  <i />
                  <i />
                </span>
                <span className="app-url">
                  <span className="app-url-dot" aria-hidden="true" />
                  lammecad · atelier en ligne
                </span>
                <span className="app-browser-tag">
                  <i aria-hidden="true" />
                  En direct
                </span>
              </div>
              <StudioOrPreview />
            </div>
          </Reveal>

          <div className="app-chip app-chip-a" aria-hidden="true">
            <span className="app-chip-icon">
              <Icon name="wire" size={16} />
            </span>
            <div>
              <strong>Fils orthogonaux</strong>
              <span>accrochés aux broches</span>
            </div>
          </div>
          <div className="app-chip app-chip-b" aria-hidden="true">
            <span className="app-chip-icon">
              <Icon name="symbol" size={16} />
            </span>
            <div>
              <strong>634 symboles</strong>
              <span>IEC · ANSI · JIC · ISO</span>
            </div>
          </div>
          <div className="app-chip app-chip-c" aria-hidden="true">
            <span className="app-chip-icon">
              <Icon name="download" size={16} />
            </span>
            <div>
              <strong>PNG · JSON</strong>
              <span>export en un clic</span>
            </div>
          </div>
        </div>

        <div className="app-steps">
          {STEPS.map((step, i) => (
            <Reveal key={step.number} delay={i * 90} className="app-step">
              <span className="app-step-number">{step.number}</span>
              <div>
                <strong>{step.title}</strong>
                <p>{step.body}</p>
              </div>
            </Reveal>
          ))}
        </div>

        <Reveal>
          <p className="app-note">
            <strong>Version gratuite.</strong> Le fichier projet .vcad complet, les rapports, les
            calculs et l’implantation d’armoire sont dans l’application Windows, incluse dans Pro. Un
            compte Pro débloque aussi les potentiels, le repérage et le contrôle en ligne.{' '}
            <a className="text-link light" href="#tarifs">
              Voir l’offre Pro <span aria-hidden="true">→</span>
            </a>
          </p>
        </Reveal>
      </div>
    </section>
  );
}
