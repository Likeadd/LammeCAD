import { useEffect, useMemo, useState, type ReactNode } from 'react';
import { Icon } from '../components/Icons';
import { guideFromHash, searchGuide, type Block, type Platform } from './content';

/** **bold** and `key` marks of the guide texts. */
function inline(text: string): ReactNode[] {
  return text.split(/(\*\*[^*]+\*\*|`[^`]+`)/).map((part, i) => {
    if (part.startsWith('**')) return <strong key={i}>{part.slice(2, -2)}</strong>;
    if (part.startsWith('`')) return <kbd key={i}>{part.slice(1, -1)}</kbd>;
    return part;
  });
}

function BlockView({ block }: { block: Block }) {
  if (typeof block === 'string') return <p>{inline(block)}</p>;
  if ('steps' in block) {
    return (
      <ol className="guide-steps">
        {block.steps.map((s) => (
          <li key={s}>{inline(s)}</li>
        ))}
      </ol>
    );
  }
  if ('tip' in block) return <p className="guide-tip">{inline(block.tip)}</p>;
  if ('list' in block) {
    return (
      <dl className="guide-list">
        {block.list.map(([term, text]) => (
          <div key={term}>
            <dt>{term}</dt>
            <dd>{inline(text)}</dd>
          </div>
        ))}
      </dl>
    );
  }
  if ('keys' in block) {
    return (
      <dl className="guide-keys">
        {block.keys.map(([keys, text]) => (
          <div key={keys}>
            <dt>{inline(keys)}</dt>
            <dd>{text}</dd>
          </div>
        ))}
      </dl>
    );
  }
  const { src, width, height, alt, markers } = block.figure;
  return (
    <figure className="guide-figure">
      <div>
        <img src={src} width={width} height={height} alt={alt} loading="lazy" />
        {markers.map((m, i) => (
          <span key={m.title} style={{ left: `${m.x}%`, top: `${m.y}%` }} aria-hidden="true">
            {i + 1}
          </span>
        ))}
      </div>
      <figcaption>
        <ol>
          {markers.map((m) => (
            <li key={m.title}>
              <strong>{m.title}</strong> {inline(m.text)}
            </li>
          ))}
        </ol>
      </figcaption>
    </figure>
  );
}

const PLATFORMS: { id: Platform; href: string; label: string }[] = [
  { id: 'atelier', href: '#guide', label: 'Atelier en ligne' },
  { id: 'windows', href: '#guide/windows', label: 'Logiciel Windows' }
];

export function GuidePage({ hash }: { hash: string }) {
  const { platform, topic } = guideFromHash(hash);
  const [query, setQuery] = useState('');
  const chapters = useMemo(() => searchGuide(platform, query), [platform, query]);

  useEffect(() => {
    const previous = document.title;
    document.title = 'Guide · LammeCAD';
    return () => {
      document.title = previous;
    };
  }, []);

  useEffect(() => {
    const target = topic ? document.getElementById(topic) : null;
    if (target) target.scrollIntoView({ behavior: 'instant' });
    else window.scrollTo({ top: 0, behavior: 'instant' });
  }, [platform, topic]);

  return (
    <div className="guide-page">
      <div className="container">
        <header className="guide-head">
          <h1>Apprendre LammeCAD</h1>
          <p>
            Vous n’avez jamais dessiné de schéma électrique ? Commencez par le premier schéma, puis revenez ici chaque
            fois que vous vous demandez comment faire.
          </p>
          <div className="guide-tools">
            <nav className="guide-switch" aria-label="Version de LammeCAD">
              {PLATFORMS.map((p) => (
                <a key={p.id} href={p.href} aria-current={p.id === platform ? 'page' : undefined}>
                  {p.label}
                </a>
              ))}
            </nav>
            <label className="guide-search">
              <Icon name="search" size={16} />
              <input
                type="search"
                value={query}
                onChange={(e) => setQuery(e.target.value)}
                placeholder="Que voulez-vous faire ?"
                aria-label="Chercher dans le guide"
              />
            </label>
          </div>
        </header>

        <div className="guide-body">
          <nav className="guide-toc" aria-label="Sommaire du guide">
            {chapters.map((c) => (
              <div key={c.title}>
                <p>{c.title}</p>
                {c.topics.map((t) => (
                  <a key={t.id} href={`#guide/${t.id}`} aria-current={t.id === topic ? 'true' : undefined}>
                    {t.title}
                  </a>
                ))}
              </div>
            ))}
          </nav>

          <div className="guide-content">
            {chapters.length === 0 && (
              <p role="status">
                Aucune réponse pour « {query} ». Essayez un mot plus simple, comme fil, relais ou imprimer.
              </p>
            )}
            {chapters.map((c) => (
              <section key={c.title} aria-label={c.title}>
                {c.topics.map((t) => (
                  <article key={t.id} id={t.id}>
                    <h2>{t.title}</h2>
                    {t.blocks.map((b, i) => (
                      <BlockView key={i} block={b} />
                    ))}
                    {t.id === 'premier-schema' && (
                      <a className="btn btn-dark" href="#atelier">
                        Ouvrir l’atelier
                      </a>
                    )}
                  </article>
                ))}
              </section>
            ))}
          </div>
        </div>
      </div>
    </div>
  );
}
