import { lazy, Suspense, useEffect, useRef, useState } from 'react';

const CadStudio = lazy(() => import('./CadStudio').then((m) => ({ default: m.CadStudio })));

const placeholder = <div className="cad-loading">Chargement de l’atelier…</div>;

/** The workshop is most of the site's code: on the home page it loads when the visitor gets close to it. */
export function LazyCadStudio({ fullscreen = false }: { fullscreen?: boolean }) {
  const [near, setNear] = useState(fullscreen);
  const anchor = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (near || !anchor.current) return;
    if (typeof IntersectionObserver === 'undefined') {
      setNear(true);
      return;
    }
    const io = new IntersectionObserver(
      (entries) => {
        if (entries.some((e) => e.isIntersecting)) setNear(true);
      },
      { rootMargin: '400px 0px' }
    );
    io.observe(anchor.current);
    return () => io.disconnect();
  }, [near]);

  if (!near) return <div ref={anchor}>{placeholder}</div>;
  return (
    <Suspense fallback={placeholder}>
      <CadStudio fullscreen={fullscreen} />
    </Suspense>
  );
}
