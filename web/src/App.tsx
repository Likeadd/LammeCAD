import { useEffect, useState } from 'react';
import { Header } from './sections/Header';
import { Hero } from './sections/Hero';
import { FeatureSections } from './sections/FeatureSections';
import { ApplicationSection } from './sections/ApplicationSection';
import { UseCases } from './sections/UseCases';
import { Pricing } from './sections/Pricing';
import { Faq } from './sections/Faq';
import { Footer } from './sections/Footer';
import { LegalPage, type LegalKind } from './sections/Legal';
import { ScrollProgress } from './components/ScrollProgress';
import { Marquee } from './components/Marquee';
import { CadStudio } from './cad/CadStudio';

/** `#atelier` opens the workshop alone, full screen (phone, installed app). */
const isAtelierHash = () => window.location.hash.toLowerCase() === '#atelier';

const HASHES: Record<string, LegalKind> = {
  '#mentions-legales': 'mentions',
  '#confidentialite': 'confidentialite'
};

function legalFromHash(): LegalKind | null {
  return HASHES[window.location.hash.toLowerCase()] ?? null;
}

export default function App() {
  const [legal, setLegal] = useState<LegalKind | null>(() => legalFromHash());
  const [atelier, setAtelier] = useState(() => isAtelierHash());

  useEffect(() => {
    const onHash = () => {
      setLegal(legalFromHash());
      setAtelier(isAtelierHash());
    };
    window.addEventListener('hashchange', onHash);
    return () => window.removeEventListener('hashchange', onHash);
  }, []);

  const closeLegal = () => {
    window.history.replaceState(null, '', window.location.pathname + window.location.search);
    setLegal(null);
  };

  if (atelier) {
    return (
      <main className="atelier-full">
        <CadStudio fullscreen />
      </main>
    );
  }

  return (
    <>
      <ScrollProgress />
      <Header />
      {legal ? (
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
