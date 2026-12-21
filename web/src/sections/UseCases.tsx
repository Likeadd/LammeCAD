import { Reveal } from '../components/Reveal';
import { Words } from '../components/Words';

const CASES: {
  tag: string;
  title: string;
  body: string;
  points: string[];
  accent: string;
}[] = [
  {
    tag: 'Électricien indépendant',
    title: 'Un dossier propre, sans ressaisie.',
    body: 'Vous dessinez le schéma une fois. Les mêmes données produisent ensuite la nomenclature, les listes de câbles et les étiquettes.',
    points: [
      'Repérage automatique et renvois bobine / contacts',
      'Nomenclature et listes de câbles générées',
      'Export PDF vectoriel, Excel et DXF'
    ],
    accent: '#e9e778'
  },
  {
    tag: 'Bureau d’études',
    title: 'Des calculs tracés et vérifiables.',
    body: 'Bilan de puissance, unifilaire et implantation d’armoire partent des mêmes entités que le schéma, avec les hypothèses affichées.',
    points: [
      'Calculs indicatifs, hypothèses explicites',
      'Bilan de puissance et équilibrage des phases',
      'Implantation d’armoire contrôlée'
    ],
    accent: '#85a1c5'
  },
  {
    tag: 'Maintenance et intégration',
    title: 'Comprendre et échanger un schéma existant.',
    body: 'Reprenez un DXF ou un projet .seexpprj, retrouvez les potentiels, contrôlez le folio et partagez un état clair.',
    points: [
      'Import DXF, Excel et projets .seexpprj',
      'Vérification complète et comparaison de révisions',
      'Commande lammecad check pour l’automatisation'
    ],
    accent: '#bacfa3'
  }
];

export function UseCases() {
  return (
    <section className="cases-section" id="cas-usage">
      <div className="container">
        <div className="cases-head">
          <Reveal>
            <p className="section-kicker">Cas d’usage</p>
            <h2>
              <Words text="Trois façons de travailler avec LammeCAD." />
            </h2>
          </Reveal>
          <Reveal delay={100}>
            <p>
              Des parcours concrets selon votre métier. Chaque étape s’appuie sur des fonctions de
              l’application Windows, incluse dans Pro ; la version gratuite en ligne couvre le dessin et le câblage d’un
              folio.
            </p>
            <a href="#fonctions" className="text-link">
              Voir toutes les fonctions <span aria-hidden="true">→</span>
            </a>
          </Reveal>
        </div>

        <div className="cases-grid">
          {CASES.map((item, i) => (
            <Reveal key={item.tag} delay={i * 90} className="case-card">
              <div className="case-top" style={{ background: item.accent }}>
                <span>{String(i + 1).padStart(2, '0')}</span>
                <span>{item.tag}</span>
              </div>
              <div className="case-body">
                <h3>{item.title}</h3>
                <p>{item.body}</p>
                <ul>
                  {item.points.map((point) => (
                    <li key={point}>{point}</li>
                  ))}
                </ul>
              </div>
            </Reveal>
          ))}
        </div>

        <Reveal>
          <p className="cases-note">
            <strong>Pas de témoignages inventés.</strong> Ces parcours décrivent des usages réels des fonctions
            livrées, sans citation ni client fictif. Les calculs restent indicatifs et doivent être validés par
            un électricien ou un bureau d’études.
          </p>
        </Reveal>
      </div>
    </section>
  );
}
