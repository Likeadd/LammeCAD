import { Reveal } from '../components/Reveal';

const STATS = [
  { value: '634', label: 'symboles normalisés' },
  { value: '4', label: 'normes : IEC, ANSI, JIC, ISO' },
  { value: '16', label: 'modèles de rapports' },
  { value: '100 %', label: 'local, sans cloud obligatoire' }
];

export function Manifesto() {
  return (
    <section className="manifesto" id="manifeste">
      <div className="container manifesto-grid">
        <Reveal className="manifesto-copy">
          <p className="section-kicker light">LammeCAD® · Fondé en 2026</p>
          <h2>Un outil de CAO doit s’effacer derrière le schéma.</h2>
          <p>
            Pas de surcharge, pas de boîte noire : des gestes simples, un rendu net, des règles
            compréhensibles. LammeCAD est développé en .NET 8, avec une architecture propre, des fichiers
            locaux et des tests automatisés.
          </p>
          <blockquote>
            « Nous croyons à un logiciel de CAO électrique qui associe précision technique, lisibilité et
            plaisir d’usage. »
          </blockquote>
          <a href="#fonctions" className="text-link light">
            Explorer les fonctions <span aria-hidden="true">→</span>
          </a>
        </Reveal>

        <Reveal className="manifesto-media" delay={120}>
          <div className="manifesto-shot main">
            <img
              src="/screenshots/crop-folio-clair.png"
              alt="Folio électrique dans LammeCAD, thème clair."
              loading="lazy"
              decoding="async"
            />
          </div>
          <div className="manifesto-shot small">
            <img
              src="/screenshots/crop-symboles-2.png"
              alt="Extrait de la planche de symboles de relais."
              loading="lazy"
              decoding="async"
            />
          </div>
          <div className="manifesto-badge">
            <span>Windows 10 / 11</span>
            <span>.NET 8</span>
            <span>.vcad</span>
          </div>
        </Reveal>
      </div>

      <div className="container stat-row">
        {STATS.map((s, i) => (
          <Reveal key={s.label} delay={i * 80} className="stat">
            <strong>{s.value}</strong>
            <span>{s.label}</span>
          </Reveal>
        ))}
      </div>
    </section>
  );
}
