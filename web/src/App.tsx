import { lazy, Suspense, useEffect, useRef, useState } from 'react';
import { Header } from './sections/Header';
import { Hero } from './sections/Hero';
import { FeatureSections } from './sections/FeatureSections';
import { ApplicationSection } from './sections/ApplicationSection';
import { UseCases } from './sections/UseCases';
import { Pricing } from './sections/Pricing';
import { Faq } from './sections/Faq';
import { Footer } from './sections/Footer';
import { LegalPage, type LegalKind } from './sections/Legal';
import { Marquee } from './components/Marquee';
import { LazyCadStudio } from './cad/LazyCadStudio';

const GuidePage = lazy(() => import('./guide/GuidePage').then((m) => ({ default: m.GuidePage })));

/** `#atelier` opens the workshop alone, full screen (phone, installed app). */
const currentHash = () => (typeof window === 'undefined' ? '' : window.location.hash.toLowerCase());
const isAtelierHash = () => currentHash() === '#atelier';

/** `#guide` or `#guide/<topic>`, null elsewhere. */
const guideHash = () => (/^#guide(\/|$)/.test(currentHash()) ? currentHash() : null);

const HASHES: Record<string, LegalKind> = {
  '#mentions-legales': 'mentions',
  '#confidentialite': 'confidentialite'
};

function legalFromHash(): LegalKind | null {
  return HASHES[currentHash()] ?? null;
}

export default function App() {
  const [legal, setLegal] = useState<LegalKind | null>(() => legalFromHash());
  const [atelier, setAtelier] = useState(() => isAtelierHash());
  const [guide, setGuide] = useState(() => guideHash());

  useEffect(() => {
    const onHash = () => {
      setLegal(legalFromHash());
      setAtelier(isAtelierHash());
      setGuide(guideHash());
    };
    window.addEventListener('hashchange', onHash);
    return () => window.removeEventListener('hashchange', onHash);
  }, []);

  // Sections do not exist while the guide, a legal page or the full-screen workshop is shown, so the browser
  // cannot follow a link to them: once the home page is back, go to the requested section.
  const home = !legal && !atelier && !guide;
  const firstRender = useRef(true);
  useEffect(() => {
    const first = firstRender.current;
    firstRender.current = false;
    if (!home) return;
    const target = document.getElementById(currentHash().slice(1));
    if (target) target.scrollIntoView({ behavior: 'instant' });
    else if (!first) window.scrollTo({ top: 0, behavior: 'instant' });
  }, [home]);

  const closeLegal = () => {
    window.history.replaceState(null, '', window.location.pathname + window.location.search);
    setLegal(null);
  };

  if (atelier) {
    return (
      <main className="atelier-full">
        <LazyCadStudio fullscreen />
      </main>
    );
  }

  return (
    <>
      {/* Remounted with the sections it observes. */}
      <Header key={legal ?? (guide ? 'guide' : 'home')} page={guide ? 'guide' : undefined} />
      {guide ? (
        <main>
          <Suspense fallback={<div className="guide-page" />}>
            <GuidePage hash={guide} />
          </Suspense>
        </main>
      ) : legal ? (
        <main>
          <LegalPage kind={legal} onClose={closeLegal} />
        </main>
      ) : (
        <main>
          <Hero />
          <Marquee />
          <ApplicationSection />
          <FeatureSections />
          <UseCases />
          <Pricing />
          <Faq />
        </main>
      )}
      <Footer />
    </>
  );
}
