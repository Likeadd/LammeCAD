import { useEffect, useRef, useState } from 'react';
import type { CSSProperties, ReactNode } from 'react';

// Un seul observateur partagé par toutes les apparitions au défilement.
type Show = () => void;
const callbacks = new WeakMap<Element, Show>();
let observer: IntersectionObserver | null = null;

function getObserver() {
  if (observer || typeof IntersectionObserver === 'undefined') return observer;
  observer = new IntersectionObserver(
    (entries) => {
      for (const entry of entries) {
        if (!entry.isIntersecting) continue;
        callbacks.get(entry.target)?.();
        callbacks.delete(entry.target);
        observer?.unobserve(entry.target);
      }
    },
    // L'élément apparaît quand il a franchi le bas de l'écran de 10 %,
    // pour que le fondu se voie au lieu de se jouer hors champ.
    { threshold: 0, rootMargin: '0px 0px -10% 0px' }
  );
  return observer;
}

export function Reveal({
  children,
  className = '',
  delay = 0
}: {
  children: ReactNode;
  className?: string;
  delay?: number;
}) {
  const ref = useRef<HTMLDivElement>(null);
  const [visible, setVisible] = useState(false);

  useEffect(() => {
    const el = ref.current;
    if (!el) return;
    const io = getObserver();
    if (!io) {
      setVisible(true);
      return;
    }
    // Déjà au-dessus de l'écran (ancre, rechargement en bas de page) : pas d'animation.
    if (el.getBoundingClientRect().bottom < 0) {
      setVisible(true);
      return;
    }
    callbacks.set(el, () => setVisible(true));
    io.observe(el);
    return () => {
      callbacks.delete(el);
      io.unobserve(el);
    };
  }, []);

  return (
    <div
      ref={ref}
      className={`reveal ${visible ? 'is-visible' : ''} ${className}`}
      style={{ '--reveal-delay': `${delay}ms` } as CSSProperties}
    >
      {children}
    </div>
  );
}
