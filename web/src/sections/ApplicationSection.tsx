import { CadStudio } from '../cad/CadStudio';
import { Reveal } from '../components/Reveal';
import { Icon } from '../components/Icons';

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

const TOOLS: {
  icon: 'symbol' | 'rect' | 'wire' | 'fit' | 'alert' | 'rotate' | 'download' | 'help';
  title: string;
  body: string;
}[] = [
  {
    icon: 'symbol',
    title: '634 symboles normalisés',
    body: 'IEC, ANSI, JIC et ISO. Recherchez par norme, famille ou mot-clé, posez au clic ou au double-clic.'
  },
  {
    icon: 'rect',
    title: 'Folio A3, grille 5 mm',
    body: 'Zoom autour du curseur, déplacement de la vue, accrochage grille et broches, affichage des broches.'
  },
  {
    icon: 'wire',
    title: 'Fils orthogonaux',
    body: 'Tracez de broche à broche. Coudes, jonctions et accrochage sont gérés par le moteur. Cinq classes de conducteurs.'
  },
  {
    icon: 'fit',
    title: 'Potentiels calculés · Pro',
    body: 'Chaque fil rejoint son potentiel et reçoit son numéro. Les symboles posés sont repérés automatiquement.'
  },
  {
    icon: 'alert',
    title: 'Contrôle intégré · Pro',
    body: 'Broches non connectées, repères en double, fils sans segment : chaque anomalie est cliquable.'
  },
  {
    icon: 'rotate',
    title: 'Édition complète',
    body: 'Sélection simple ou multiple, déplacement, rotation, miroir, duplication, suppression, annuler et rétablir.'
  },
  {
    icon: 'download',
    title: 'Import et export',
    body: 'Ouvrez un projet JSON, exportez le folio en JSON ou en PNG, avec sauvegarde locale automatique.'
  },
  {
    icon: 'help',
    title: 'Texte, formes et aide',
    body: 'Ajoutez des annotations, des rectangles, des lignes et des cercles. La visite guidée présente l’atelier en cinq étapes ; l’aide rappelle les raccourcis clavier.'
  }
];

const COMPARE: { label: string; browser: string; desktop: string }[] = [
  { label: 'Symboles', browser: '634 symboles', desktop: '634 symboles' },
  { label: 'Folio', browser: '1 folio A3', desktop: 'Folios illimités, formats personnalisés' },
  { label: 'Câblage', browser: 'Oui', desktop: 'Oui' },
  { label: 'Repérage et numérotation', browser: 'À la main', desktop: 'Automatiques' },
  { label: 'Potentiels', browser: '—', desktop: 'Calculés' },
  {
    label: 'Contrôle',
    browser: '—',
    desktop: 'Règles complètes : câbles, tensions, implantation'
  },
  { label: 'Projets', browser: 'JSON, sauvegarde du navigateur', desktop: '.vcad, modèles, macros, révisions' },
  { label: 'Rapports', browser: '—', desktop: '16 modèles : PDF, Excel, CSV' },
  { label: 'Import', browser: 'JSON', desktop: 'DXF, Excel, .seexpprj' },
  { label: 'Export', browser: 'PNG, JSON', desktop: 'PDF vectoriel, DXF, Excel, CSV' },
  { label: 'Installation', browser: 'Aucune', desktop: 'Windows 10 / 11, .NET 8' }
];

export function ApplicationSection() {
  return (
    <section className="app-section" id="application">
      <div className="container">
        <div className="app-head">
          <Reveal>
            <p className="section-kicker light">L’application · LammeCAD Atelier</p>
            <h2>Le moteur de dessin, directement dans votre navigateur.</h2>
          </Reveal>
          <Reveal delay={100}>
            <p>
              Ouvrez un projet, posez des symboles, tracez des fils et annotez votre folio,
              gratuitement. Rien à installer : le projet et l’historique restent dans votre navigateur, et
              vous pouvez exporter le folio en PNG ou en JSON à tout moment.
            </p>
            <a href="#tarifs" className="text-link light">
              Voir les offres <span aria-hidden="true">→</span>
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
              <CadStudio />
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

        <div className="app-tools-head">
          <Reveal>
            <p className="section-kicker light">Fonctions de l’application en ligne</p>
            <h3>Ce que vous pouvez faire dans le navigateur.</h3>
          </Reveal>
          <Reveal delay={80}>
            <p>
              Les mêmes gestes que dans l’application Windows, sur un seul folio. Cliquez un outil dans la
              fenêtre ci-dessus pour l’essayer.
            </p>
          </Reveal>
        </div>

        <div className="app-tools">
          {TOOLS.map((tool, i) => (
            <Reveal key={tool.title} delay={i * 45} className="app-tool">
              <span className="app-tool-icon">
                <Icon name={tool.icon} size={17} />
              </span>
              <strong>{tool.title}</strong>
              <p>{tool.body}</p>
            </Reveal>
          ))}
        </div>

        <div className="app-compare-wrap">
          <Reveal className="app-compare-head">
            <p className="section-kicker light">Navigateur et Windows</p>
            <h3>La bonne version au bon moment.</h3>
            <p>
              La version gratuite suffit pour dessiner, câbler et partager un folio. Les automatismes, le
              contrôle et le dossier complet sont dans Pro, avec l’application Windows.
            </p>
            <figure className="app-compare-visual">
              <img
                src="/screenshots/lammecad-clair.png"
                alt="Application Windows LammeCAD : bibliothèque de symboles, folio A3 et propriétés d’un contacteur."
                loading="lazy"
                decoding="async"
              />
              <figcaption>Application Windows · folios illimités, rapports, implantation d’armoire</figcaption>
            </figure>
          </Reveal>
          <Reveal delay={100} className="app-compare-scroll">
            <table className="app-compare">
              <caption className="sr-only">
                Comparaison des fonctions entre la version gratuite en ligne et l’offre Pro sous Windows
              </caption>
              <thead>
                <tr>
                  <th scope="col">Fonction</th>
                  <th scope="col">
                    <span className="compare-tag">Gratuit</span> En ligne
                  </th>
                  <th scope="col">
                    <span className="compare-tag dark">Pro</span> Windows
                  </th>
                </tr>
              </thead>
              <tbody>
                {COMPARE.map((row) => (
                  <tr key={row.label}>
                    <th scope="row">{row.label}</th>
                    <td>{row.browser}</td>
                    <td>{row.desktop}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </Reveal>
        </div>

        <p className="app-note">
          <strong>Version gratuite.</strong> Le fichier projet .vcad complet, les rapports, les
          calculs et l’implantation d’armoire sont dans l’application Windows, incluse dans Pro. Un
          compte Pro débloque aussi les potentiels, le repérage et le contrôle en ligne.{' '}
          <a className="text-link light" href="#tarifs">
            Voir l’offre Pro <span aria-hidden="true">→</span>
          </a>{' '}
          <a className="text-link light" href="https://github.com/Likeadd/LammeCAD/releases/latest" target="_blank" rel="noreferrer">
            Dernière version Windows <span aria-hidden="true">→</span>
          </a>
        </p>
      </div>
    </section>
  );
}
