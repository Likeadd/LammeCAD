import { Reveal } from '../components/Reveal';
import { Icon } from '../components/Icons';

const NEWS: {
  tag: string;
  title: string;
  body: string;
  points: string[];
  icon: 'symbol' | 'rect' | 'file' | 'download';
  accent: string;
}[] = [
  {
    tag: 'Interface',
    title: 'Un atelier plus calme : rail et dock flottant.',
    body: 'Le préréglage épuré regroupe les commandes dans un rail de huit espaces de travail. Un dock d’outils et une carte de propriétés flottent au-dessus du folio.',
    points: ['Rail de 8 espaces de travail', 'Dock d’outils personnalisable', 'Carte de propriétés épinglable'],
    icon: 'symbol',
    accent: '#e9e778'
  },
  {
    tag: 'Apparence',
    title: 'Thèmes, accents et noir & blanc.',
    body: 'Thème 2026 clair, sombre ou système, accent au choix parmi huit pastilles, et thèmes enregistrables au format .vctheme à importer ou exporter.',
    points: ['Clair, sombre, système, contraste élevé', 'Palettes de folio et noir & blanc', 'Thèmes .vctheme import / export'],
    icon: 'rect',
    accent: '#85a1c5'
  },
  {
    tag: 'Cartouche',
    title: 'Logo et tableau des révisions.',
    body: 'Insérez un logo dans le cartouche et suivez jusqu’à trois révisions. L’indice est reporté sur les folios dont le contenu a changé.',
    points: ['Cartouche complet avec logo', 'Révisions datées et empreintes par folio', 'Cartouches personnalisés .vtb'],
    icon: 'file',
    accent: '#c6af88'
  },
  {
    tag: 'Dossier',
    title: 'Blocs, calques et synoptique.',
    body: 'Réutilisez des blocs entre projets, organisez le dessin par calques et générez le synoptique multi-tableaux en un clic.',
    points: ['Bibliothèque de blocs .vblock', 'Calques masqués ou verrouillés', 'Synoptique paginé automatique'],
    icon: 'download',
    accent: '#bacfa3'
  }
];

export function NewsSection() {
  return (
    <section className="news-section" id="nouveautes">
      <div className="container">
        <div className="news-head">
          <Reveal>
            <p className="section-kicker">Nouveautés</p>
            <h2>Ce qui a changé, concrètement.</h2>
          </Reveal>
          <Reveal delay={100}>
            <p>
              Les derniers chantiers livrés dans l’application Windows : moins de bruit à l’écran, une
              apparence que l’on règle, un cartouche complet et un dossier qui se construit sans ressaisie.
            </p>
            <a
              href="https://github.com/Likeadd/LammeCAD/releases/latest"
              target="_blank"
              rel="noreferrer"
              className="text-link"
            >
              Télécharger la dernière version Windows (Pro) <span aria-hidden="true">→</span>
            </a>
          </Reveal>
        </div>

        <div className="news-grid">
          {NEWS.map((item, i) => (
            <Reveal
              key={item.title}
              delay={i * 70}
              className="news-card"
            >
              <span className="news-tag" style={{ background: item.accent }}>
                <Icon name={item.icon} size={13} /> {item.tag}
              </span>
              <h3>{item.title}</h3>
              <p>{item.body}</p>
              <ul>
                {item.points.map((point) => (
                  <li key={point}>
                    <Icon name="check" size={12} /> {point}
                  </li>
                ))}
              </ul>
            </Reveal>
          ))}
        </div>
      </div>
    </section>
  );
}
