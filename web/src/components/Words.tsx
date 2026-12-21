import { Fragment, type CSSProperties } from 'react';

/**
 * Titre découpé en mots : dans un bloc <Reveal>, chaque mot monte à son tour.
 * Le texte complet reste lu d'un seul tenant par les lecteurs d'écran.
 */
export function Words({ text }: { text: string }) {
  // Un « \n » dans le texte force un retour à la ligne.
  const lines = text.split('\n').map((line) => line.split(' '));
  let index = 0;
  return (
    <span className="words">
      <span className="sr-only">{text.replace(/\n/g, ' ')}</span>
      {lines.map((words, l) => (
        <Fragment key={l}>
          {l > 0 && <br />}
          {words.map((word, i) => (
            <Fragment key={i}>
              <span className="word" aria-hidden="true" style={{ '--w': index++ } as CSSProperties}>
                <span>{word}</span>
              </span>
              {i < words.length - 1 ? ' ' : null}
            </Fragment>
          ))}
        </Fragment>
      ))}
    </span>
  );
}
