import { useEffect, useState } from 'react';
import { Header } from './sections/Header';
import { Hero } from './sections/Hero';
import { FeatureSections } from './sections/FeatureSections';
import { NewsSection } from './sections/NewsSection';
import { ApplicationSection } from './sections/ApplicationSection';
import { UseCases } from './sections/UseCases';
import { Pricing } from './sections/Pricing';
import { Faq } from './sections/Faq';
import { Footer } from './sections/Footer';
import { LegalPage, type LegalKind } from './sections/Legal';
import { ScrollProgress } from './components/ScrollProgress';
import { Marquee } from './components/Marquee';

const HASHES: Record<string, LegalKind> = {
  '#mentions-legales': 'mentions',
  '#confidentialite': 'confidentialite'
};

function legalFromHash(): LegalKind | null {
  return HASHES[window.location.hash.toLowerCase()] ?? null;
}

export default function App() {
  const [legal, setLegal] = useState<LegalKind | null>(() => legalFromHash());

  useEffect(() => {
    const onHash = () => setLegal(legalFromHash());
    window.addEventListener('hashchange', onHash);
    return () => window.removeEventListener('hashchange', onHash);
  }, []);

  const closeLegal = () => {
    window.history.replaceState(null, '', window.location.pathname + window.location.search);
    setLegal(null);
  };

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
          <FeatureSections />
          <NewsSection />
          <ApplicationSection />
          <UseCases />
          <Pricing />
          <Faq />
        </main>
      )}
      <Footer />
    </>
  );
}
