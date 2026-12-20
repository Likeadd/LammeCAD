import { useEffect } from 'react';
import { Icon } from '../components/Icons';

export type LegalKind = 'mentions' | 'confidentialite';

type Block = { heading: string; paragraphs: string[] };

const CONTENT: Record<LegalKind, { title: string; blocks: Block[] }> = {
  mentions: {
    title: 'Mentions légales',
    blocks: [
      {
        heading: 'Éditeur du site',
        paragraphs: [
          'Le site lammecad.com et l’application LammeCAD sont édités par LammeCAD.',
          'Informations à compléter avant la mise en ligne publique : nom ou raison sociale, forme juridique, adresse, adresse e-mail de contact, numéro d’immatriculation et directeur de la publication.'
        ]
      },
      {
        heading: 'Hébergement',
        paragraphs: [
          'Le site vitrine et l’application en ligne sont hébergés sur un serveur statique. L’identité et l’adresse de l’hébergeur sont à compléter avant la mise en ligne publique.',
          'Le compte en ligne présenté aujourd’hui est un serveur de développement local (http://127.0.0.1:8787) : il n’est pas exposé sur Internet.'
        ]
      },
      {
        heading: 'Propriété intellectuelle',
        paragraphs: [
          'Le logiciel LammeCAD, son code, ses textes, ses visuels et sa documentation sont protégés par le droit d’auteur. Toute copie, modification ou redistribution sans autorisation écrite est interdite.',
          'Les symboles et les tables fournis suivent des conventions publiques. Les composants tiers restent soumis à leurs propres licences, listées dans le dépôt.'
        ]
      },
      {
        heading: 'Responsabilité',
        paragraphs: [
          'Les calculs, tables normatives et vérifications affichés par LammeCAD sont indicatifs. Ils doivent être validés par un électricien ou un bureau d’études avant tout usage réel.',
          'Le site est fourni en l’état, sans garantie de disponibilité ni d’absence d’erreur.'
        ]
      }
    ]
  },
  confidentialite: {
    title: 'Politique de confidentialité',
    blocks: [
      {
        heading: 'Atelier en ligne',
        paragraphs: [
          'Votre projet de dessin est enregistré uniquement dans le stockage local de votre navigateur. Il n’est envoyé à aucun serveur tant que vous ne créez pas de compte ni n’enregistrez le projet sur le serveur.',
          'L’historique d’annulation reste en mémoire de la page et disparaît à sa fermeture.'
        ]
      },
      {
        heading: 'Compte en ligne (développement)',
        paragraphs: [
          'Si vous créez un compte, le serveur de développement enregistre votre adresse e-mail, une empreinte de votre mot de passe (calculée avec sel, jamais le mot de passe en clair) et vos projets.',
          'Un jeton de session est conservé dans le stockage local du navigateur. La déconnexion efface ce jeton et le retire du serveur.',
          'Ce serveur de développement stocke ses données dans un fichier JSON local, sans chiffrement TLS. Ne l’utilisez pas sur un réseau public et n’y mettez pas de donnée confidentielle.'
        ]
      },
      {
        heading: 'Formulaire de pré-inscription',
        paragraphs: [
          'Le formulaire de pré-inscription n’envoie aucune donnée à un serveur. Il prépare une demande que vous publiez vous-même sur GitHub : les informations que vous y mettez sont alors visibles publiquement dans une issue du dépôt.',
          'N’y indiquez pas de donnée confidentielle.'
        ]
      },
      {
        heading: 'Cookies et mesure d’audience',
        paragraphs: [
          'Le site n’utilise aucun cookie publicitaire ni outil de mesure d’audience. Seul le stockage local du navigateur est utilisé pour l’atelier et le compte en ligne.'
        ]
      },
      {
        heading: 'Vos droits',
        paragraphs: [
          'Pour consulter, corriger ou supprimer vos données, utilisez la suppression de projet et de compte ou écrivez à l’éditeur. Les coordonnées de contact sont à compléter avant la mise en ligne publique.'
        ]
      }
    ]
  }
};

export function LegalPage({ kind, onClose }: { kind: LegalKind; onClose: () => void }) {
  const content = CONTENT[kind];
  useEffect(() => {
    window.scrollTo({ top: 0, behavior: 'instant' as ScrollBehavior });
  }, [kind]);

  return (
    <section className="legal-page">
      <div className="container legal-inner">
        <p className="section-kicker">LammeCAD</p>
        <h1>{content.title}</h1>
        <p className="legal-updated">Dernière mise à jour : 19 décembre 2026.</p>
        {content.blocks.map((block) => (
          <div key={block.heading} className="legal-block">
            <h2>{block.heading}</h2>
            {block.paragraphs.map((p) => (
              <p key={p}>{p}</p>
            ))}
          </div>
        ))}
        <button type="button" className="btn btn-dark" onClick={onClose}>
          Retour au site <Icon name="close" size={13} />
        </button>
      </div>
    </section>
  );
}
