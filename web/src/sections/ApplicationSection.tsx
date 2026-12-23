import { useEffect, useState } from 'react';
import { LazyCadStudio } from '../cad/LazyCadStudio';
import { Reveal } from '../components/Reveal';
import { Icon } from '../components/Icons';
import { Words } from '../components/Words';
import { ACCOUNTS_ENABLED } from '../config';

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
    body: 'Exportez vos folios en PDF ou en PNG pour les partager, ou en JSON pour les rouvrir. La sauvegarde locale reste automatique.'
  }
];

const SMALL_SCREEN = '(max-width: 760px)';

/** Sur téléphone, la page montre une capture : l'atelier s'ouvre en plein écran, où il a la place. */
function StudioOrPreview() {
  const [small, setSmall] = useState(() => typeof window === 'undefined' || window.matchMedia(SMALL_SCREEN).matches);

  useEffect(() => {
    const mq = window.matchMedia(SMALL_SCREEN);
    const onChange = () => setSmall(mq.matches);
    mq.addEventListener('change', onChange);
    return () => mq.removeEventListener('change', onChange);
  }, []);

  if (!small) return <LazyCadStudio />;
  return (
    <div className="app-mobile-preview">
      <img
        src="/screenshots/atelier-demo.webp"
        alt="Atelier en ligne LammeCAD : bibliothèque de symboles, folio A3 câblé et panneau de propriétés."
        loading="lazy"
        decoding="async"
      />
      <div className="app-mobile-preview-card">
        <strong>L’atelier s’ouvre aussi sur téléphone.</strong>
        <p>Pincez pour zoomer, glissez à deux doigts, et consultez vos folios en mode lecture.</p>
        <a className="btn btn-dark" href="#atelier">
          Ouvrir l’atelier en plein écran <Icon name="play" size={14} />
        </a>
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
            <h2>
              <Words text="Essayez maintenant, sans rien installer." />
            </h2>
          </Reveal>
          <Reveal delay={100}>
            <p>
              Ouvrez un projet, posez des symboles, tracez des fils et annotez votre folio,
              gratuitement. Rien à installer : le projet et l’historique restent dans votre navigateur, et
              vous pouvez exporter vos folios en PDF, en PNG ou en JSON à tout moment.
            </p>
            <a href="#tarifs" className="text-link light">
              Voir l’offre Pro <span aria-hidden="true">→</span>
            </a>
          </Reveal>
        </div>

        <div className="app-theater">
          <Reveal delay={140} className="app-frame">
            <div className="app-browser">
              <StudioOrPreview />
            </div>
          </Reveal>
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
            calculs et l’implantation d’armoire sont dans l’application Windows, incluse dans Pro.{' '}
            {ACCOUNTS_ENABLED
              ? 'Un compte Pro débloque aussi les potentiels, le repérage et le contrôle en ligne.'
              : 'Les potentiels, le repérage et le contrôle arriveront en ligne avec les comptes Pro.'}{' '}
            <a className="text-link light" href="#tarifs">
              Voir l’offre Pro <span aria-hidden="true">→</span>
            </a>
          </p>
        </Reveal>
      </div>
    </section>
  );
}
