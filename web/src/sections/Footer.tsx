import { Icon } from '../components/Icons';
import { Reveal } from '../components/Reveal';
import { ACCOUNTS_ENABLED } from '../config';

const COLS = [
  {
    title: 'Produit',
    links: [
      { label: 'Fonctions', href: '#fonctions' },
      { label: 'Atelier en ligne', href: '#application' },
      { label: 'Cas d’usage', href: '#cas-usage' },
      { label: 'Tarifs', href: '#tarifs' },
      { label: 'Pré-inscription', href: '#preinscription' },
      ...(ACCOUNTS_ENABLED ? [{ label: 'Télécharger (espace Pro)', href: '#application' }] : [])
    ]
  },
  {
    title: 'Ressources',
    links: [
      { label: 'Guide utilisateur', href: 'https://github.com/Likeadd/LammeCAD/tree/main/docs/user/fr' },
      { label: 'Raccourcis clavier', href: 'https://github.com/Likeadd/LammeCAD/blob/main/docs/user/fr/raccourcis.md' },
      { label: 'Limites connues', href: 'https://github.com/Likeadd/LammeCAD/blob/main/docs/user/fr/limites.md' },
      { label: 'Dépôt GitHub', href: 'https://github.com/Likeadd/LammeCAD' }
    ]
  },
  {
    title: 'Informations',
    links: [
      { label: 'Licence propriétaire', href: 'https://github.com/Likeadd/LammeCAD/blob/main/LICENSE' },
      { label: 'CLUF (licence utilisateur)', href: 'https://github.com/Likeadd/LammeCAD/blob/main/CLUF.md' },
      { label: 'Mentions légales', href: '#mentions-legales' },
      { label: 'Politique de confidentialité', href: '#confidentialite' },
      { label: 'Questions fréquentes', href: '#faq' },
      { label: 'Signaler un problème', href: 'https://github.com/Likeadd/LammeCAD/issues' }
    ]
  }
];

export function Footer() {
  return (
    <footer className="site-footer">
      <div className="container footer-top">
        <Reveal className="footer-statement">
          <h2>
            Vos schémas restent des fichiers,
            <br />
            sur votre poste.
          </h2>
        </Reveal>
        <Reveal delay={120} className="footer-cta">
          <p>Prêt à dessiner votre prochain schéma ?</p>
          <a href="#application" className="btn btn-yellow">
            Dessiner gratuitement <Icon name="play" size={15} />
          </a>
        </Reveal>
      </div>

      <div className="container footer-grid">
        <Reveal className="footer-brand">
          <a href="#top" className="brand brand-light">
            LammeCAD
          </a>
          <p>
            CAO électrique pour Windows. Schémas, repérage, câblage, vérification et dossier complet.
          </p>
          <div className="footer-tags">
            <span>Windows 10 / 11</span>
            <span>Fichiers locaux</span>
            <span>.vcad</span>
          </div>
        </Reveal>
        {COLS.map((col, i) => (
          <Reveal key={col.title} delay={(i + 1) * 80}>
          <nav className="footer-col" aria-label={col.title}>
            <p>{col.title}</p>
            {col.links.map((link) => (
              <a
                key={link.label}
                href={link.href}
                {...(link.href.startsWith('http') ? { target: '_blank', rel: 'noreferrer' } : {})}
              >
                {link.label}
              </a>
            ))}
          </nav>
          </Reveal>
        ))}
      </div>

      <div className="container footer-bottom">
        <p>© 2026 LammeCAD. Logiciel propriétaire, tous droits réservés.</p>
        <p className="footer-warning">
          Les calculs et tables normatives sont indicatifs et doivent être validés par un électricien ou un
          bureau d’études avant tout usage réel.
        </p>
      </div>
    </footer>
  );
}
