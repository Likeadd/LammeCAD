import { Reveal } from '../components/Reveal';
import { Words } from '../components/Words';

const QUESTIONS = [
  {
    q: 'LammeCAD est-il un logiciel libre ?',
    a: 'Non. LammeCAD est un logiciel propriétaire. Les symboles et les formats sont recréés à partir des normes publiques ; aucun asset, symbole ou texte propriétaire n’est repris.'
  },
  {
    q: 'Puis-je travailler hors ligne ?',
    a: 'Oui, avec Pro : l’application Windows fonctionne en local et enregistre vos projets dans des fichiers .vcad. La version gratuite s’ouvre dans le navigateur et y sauvegarde vos folios.'
  },
  {
    q: 'Les calculs sont-ils conformes aux normes ?',
    a: 'Non. Les tables de calculs sont fournies à titre indicatif et marquées « à valider ». Elles doivent être vérifiées par un électricien ou un bureau d’études avant tout usage réel.'
  },
  {
    q: 'Puis-je ouvrir mes projets SEE Electrical Expert ?',
    a: 'Oui, avec Pro. L’application Windows importe vos propres projets .seexpprj et exporte vers ce format pour l’interopérabilité. Les bibliothèques de SEE ne sont ni lues ni copiées.'
  },
  {
    q: 'Que contient la version gratuite ?',
    a: 'Gratuitement, le dessin de projets jusqu’à 50 folios A3 : 646 symboles, fils orthogonaux accrochés aux broches, classes de conducteurs, texte et formes, rotation, miroir, duplication, annuler/rétablir, renvois bobine et contacts, 12 schémas types, cartouche, nomenclature et listes à l’écran, import et export JSON, export PDF et PNG, et sauvegarde locale. Les repères et les numéros de fil se saisissent à la main. L’offre Pro ajoute le calcul des potentiels, la numérotation, le repérage automatique et le contrôle.'
  },
  {
    q: 'Combien de postes sont inclus dans l’offre Studio ?',
    a: 'Cinq postes. Pour un déploiement plus large, ouvrez une discussion sur le dépôt GitHub : nous adaptons l’offre à votre équipe.'
  }
];

export function Faq() {
  return (
    <section className="faq-section" id="faq">
      <div className="container faq-grid">
        <Reveal className="faq-head">
          <p className="section-kicker">Questions fréquentes</p>
          <h2>
            <Words text="Tout ce qu’il faut savoir avant de dessiner." />
          </h2>
          <p>
            Une autre question ? Le dépôt GitHub centralise la documentation et les retours.
          </p>
          <a
            className="text-link"
            href="https://github.com/Likeadd/LammeCAD"
            target="_blank"
            rel="noreferrer"
          >
            Ouvrir le dépôt GitHub
          </a>
        </Reveal>

        <div className="faq-list">
          {QUESTIONS.map((item, i) => (
            <Reveal key={item.q} delay={i * 50}>
              <details>
                <summary>
                  <span>{item.q}</span>
                  <span className="faq-plus" aria-hidden="true" />
                </summary>
                <p>{item.a}</p>
              </details>
            </Reveal>
          ))}
        </div>
      </div>
    </section>
  );
}
