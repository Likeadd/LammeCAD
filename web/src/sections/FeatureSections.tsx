import { Reveal } from '../components/Reveal';
import { Icon } from '../components/Icons';
import { Words } from '../components/Words';

type Feature = {
  id: string;
  number: string;
  label: string;
  pro?: boolean;
  title: string;
  body: string;
  points: string[];
  image: string;
  alt: string;
  accent: string;
  link: string;
  linkLabel: string;
  external: boolean;
  imageClass: string;
  caption: string;
  imageB?: string;
  altB?: string;
  liveTag?: string;
};

const FEATURES: Feature[] = [
  {
    id: 'schemas',
    number: '01',
    label: 'Schémas & folios',
    title: 'Des folios propres, du premier trait au cartouche.',
    body:
      'Folios multifilaires et unifilaires, cartouches personnalisables, renvois croisés, calques et historique d’annulation : ce que vous annulez revient exactement à l’identique.',
    points: [
      'Un folio A3 dans la version gratuite',
      'Folios illimités, cartouches et révisions avec Pro',
      'Renvois bobine / contacts et calques avec Pro'
    ],
    image: '/screenshots/atelier-demo.png',
    alt: 'Atelier en ligne LammeCAD : bibliothèque de symboles, folio A3 câblé et panneau de propriétés.',
    accent: '#bacfa3',
    link: '#application',
    linkLabel: 'Dessiner gratuitement',
    external: false,
    imageClass: 'full',
    caption: 'Atelier en ligne : bibliothèque de symboles et folio A3 d’un circuit de commande 24 V.'
  },
  {
    id: 'symboles',
    number: '02',
    label: 'Bibliothèque',
    title: '634 symboles, dessinés à partir des normes publiques.',
    body:
      'IEC, ANSI, JIC et ISO : chaque symbole est vectoriel, lisible à tout zoom et décrit par ses broches. Recherchez par famille, posez au clic, faites pivoter ou reflétez sans perdre les connexions.',
    points: [
      '634 symboles vectoriels, avec leurs broches',
      'Recherche par norme, famille et mot-clé',
      'Broches, renvois et étiquettes gérés par le moteur'
    ],
    image: '/screenshots/planche-ctrl.png',
    alt: 'Planche de symboles de commande IEC dessinée par LammeCAD : boutons poussoirs, contacts, bobines, voyants.',
    accent: '#e9e778',
    link: '#application',
    linkLabel: 'Dessiner gratuitement',
    external: false,
    imageClass: 'sheet',
    caption: 'Planche de symboles de commande IEC — dessinée par LammeCAD, issue des normes publiques.'
  },
  {
    id: 'cablage',
    number: '03',
    label: 'Câblage & potentiels',
    pro: true,
    title: 'Les fils suivent la logique. Les potentiels se calculent.',
    body:
      'Tracez des fils orthogonaux, posez des symboles sur un fil, numérotez par potentiel. Le moteur relie broches, points de jonction et liens internes : aucun potentiel n’est saisi à la main.',
    points: [
      'Fils orthogonaux, coudes et jonctions automatiques',
      'Classes de conducteurs : puissance, commande, neutre, PE, signal',
      'Potentiels calculés et numérotation des fils par potentiel'
    ],
    image: '/screenshots/atelier-potentiels.png',
    alt: 'Folio câblé dans l’atelier LammeCAD, avec la liste des cinq potentiels calculés et leurs broches.',
    accent: '#85a1c5',
    link: '#tarifs',
    linkLabel: 'Voir l’offre Pro',
    external: false,
    imageClass: 'full',
    caption: 'Avec Pro, chaque fil porte le numéro de son potentiel, calculé à partir des broches.'
  },
  {
    id: 'verification',
    number: '04',
    label: 'Vérification & contrôle',
    pro: true,
    title: 'Le contrôle est dans le dessin, pas ajouté après.',
    body:
      'Broches non connectées, repères en double, fils sans segment : les anomalies remontent au fil de la saisie. Dans l’application Windows, la vérification complète couvre aussi les câbles, les tensions et l’implantation.',
    points: [
      'Anomalies cliquables, liées à l’objet concerné',
      'Règles activables et gravité par règle dans l’application',
      'Export du contrôle en Excel, CSV, PDF et JSON'
    ],
    image: '/screenshots/atelier-controle.png',
    alt: 'Panneau Contrôle de l’atelier LammeCAD : trois broches non connectées et un repère H1 en double.',
    accent: '#f76c46',
    link: '#tarifs',
    linkLabel: 'Voir l’offre Pro',
    external: false,
    imageClass: 'full',
    caption: 'Avec Pro, cliquez une anomalie pour sélectionner l’objet concerné sur le folio.'
  },
  {
    id: 'dossier',
    number: '05',
    label: 'Dossier & échanges',
    pro: true,
    title: 'Du schéma au dossier complet, sans ressaisie.',
    body:
      'Nomenclature, listes de câbles, borniers, câblage et étiquettes : 16 modèles de rapports, export PDF, Excel et DXF. Importez aussi vos projets SEE Electrical Expert (.seexpprj) et vos listes Excel.',
    points: [
      '16 modèles de rapports et export PDF vectoriel',
      'Import DXF, Excel et projets .seexpprj',
      'Macros, révisions et documents joints'
    ],
    image: '/screenshots/planche-term.png',
    alt: 'Planche de bornes et connecteurs dessinée par LammeCAD : bornes simples, doubles, terre, neutre, fusibles.',
    accent: '#c6af88',
    link: '#tarifs',
    linkLabel: 'Voir l’offre Pro',
    external: false,
    imageClass: 'sheet',
    caption: 'Planche de bornes et connecteurs : bornes simples, doubles, terre, neutre et fusibles.'
  }
];

export function FeatureSections() {
  return (
    <div id="fonctions">
      <section className="intro" id="produit">
        <div className="container">
          <Reveal>
            <p className="section-kicker">Conçu pour durer</p>
          </Reveal>
          <Reveal delay={80}>
            <h2 className="statement">
              Un schéma n’est pas une image. C’est un document qui doit rester{' '}
              <mark>juste</mark>, <mark>lisible</mark> et <mark>vérifiable</mark>.
            </h2>
          </Reveal>
          <div className="intro-bottom">
            <Reveal delay={140}>
              <p>
                LammeCAD est né d’une idée simple : un outil de CAO électrique doit s’effacer derrière le
                schéma. Pas de surcharge, pas de boîte noire. Des gestes directs, un rendu net et des règles
                que l’on comprend.
              </p>
            </Reveal>
            <Reveal delay={200} className="intro-note">
              <span className="intro-note-mark">L</span>
              <p>
                Sous Windows, vos projets restent dans des fichiers sur votre poste, et vous travaillez hors
                ligne. Les symboles sont dessinés à partir des normes publiques.
              </p>
            </Reveal>
          </div>
        </div>
      </section>

      <nav className="feature-index" aria-label="Sommaire des fonctions">
        <div className="container feature-index-inner">
          {FEATURES.map((f) => (
            <a key={f.id} href={`#${f.id}`}>
              <span>{f.number}</span>
              {f.label}
              {f.pro && <em className="pro-pill">Pro</em>}
            </a>
          ))}
        </div>
      </nav>

      <div className="features">
        {FEATURES.map((f, i) => (
          <section
            key={f.id}
            id={f.id}
            className={`feature ${i % 2 === 1 ? 'feature-reverse' : ''}`}
            style={{ ['--accent' as string]: f.accent }}
          >
            <div className="container feature-grid">
              <Reveal className="feature-copy">
                <div className="feature-topline">
                  <span className="feature-number">{f.number}</span>
                  <span className="feature-label">{f.label}</span>
                  {f.pro && <span className="pro-pill">Pro</span>}
                </div>
                <h2>
                  <Words text={f.title} />
                </h2>
                <p className="feature-body">{f.body}</p>
                <ul className="feature-list">
                  {f.points.map((point) => (
                    <li key={point}>
                      <span className="feature-check">
                        <Icon name="check" size={13} />
                      </span>
                      {point}
                    </li>
                  ))}
                </ul>
                <a
                  className="text-link"
                  href={f.link}
                  {...(f.external ? { target: '_blank', rel: 'noreferrer' } : {})}
                >
                  {f.linkLabel} <span aria-hidden="true">→</span>
                </a>
              </Reveal>

              <Reveal className="feature-media" delay={120}>
                <div className={`media-frame ${f.imageClass}`}>
                  <div className="media-bar" aria-hidden="true">
                    <span />
                    <span />
                    <span />
                    <em>LammeCAD</em>
                  </div>
                  {f.imageB ? (
                    <div className="media-stack">
                      <img src={f.image} alt={f.alt} loading="lazy" decoding="async" />
                      <img
                        className="media-fade"
                        src={f.imageB}
                        alt={f.altB ?? ''}
                        loading="lazy"
                        decoding="async"
                      />
                      {f.liveTag && (
                        <span className="media-live-tag">
                          <i aria-hidden="true" />
                          {f.liveTag}
                        </span>
                      )}
                    </div>
                  ) : (
                    <img src={f.image} alt={f.alt} loading="lazy" decoding="async" />
                  )}
                </div>
                <p className="media-caption">{f.caption}</p>
              </Reveal>
            </div>
          </section>
        ))}
      </div>
    </div>
  );
}
