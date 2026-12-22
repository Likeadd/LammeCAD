import { useEffect, useRef, useState } from 'react';
import { Icon } from '../components/Icons';

const LINKS = [
  { href: '#application', label: 'Atelier' },
  { href: '#fonctions', label: 'Fonctions' },
  { href: '#cas-usage', label: 'Cas d’usage' },
  { href: '#tarifs', label: 'Tarifs' },
  { href: '#guide', label: 'Guide' }
];

/** Section visible au milieu de l'écran, pour surligner le lien du menu. */
function useActiveSection(ids: string[]) {
  const [active, setActive] = useState<string | null>(null);
  useEffect(() => {
    if (typeof IntersectionObserver === 'undefined') return;
    const io = new IntersectionObserver(
      (entries) => {
        for (const entry of entries) {
          if (entry.isIntersecting) setActive(entry.target.id);
        }
      },
      { rootMargin: '-45% 0px -50% 0px' }
    );
    const hero = document.getElementById('top');
    const els = [hero, ...ids.map((id) => document.getElementById(id))].filter((el): el is HTMLElement => !!el);
    els.forEach((el) => io.observe(el));
    return () => io.disconnect();
  }, [ids]);
  return active;
}

const IDS = LINKS.map((l) => l.href.slice(1));

/** `page`: link of the page shown in place of the home sections. */
export function Header({ page }: { page?: string }) {
  const [open, setOpen] = useState(false);
  const toggleRef = useRef<HTMLButtonElement>(null);
  const section = useActiveSection(IDS);
  const active = page ?? section;

  useEffect(() => {
    if (!open) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== 'Escape') return;
      setOpen(false);
      toggleRef.current?.focus();
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [open]);

  return (
    <header className="site-header">
      <div className="container header-inner">
        <a href="#top" className="brand" aria-label="LammeCAD, retour en haut">
          LammeCAD
        </a>
        <nav
          id="nav-principale"
          className={`nav-pills ${open ? 'is-open' : ''}`}
          aria-label="Navigation principale"
        >
          {LINKS.map((link) => (
            <a
              key={link.href}
              href={link.href}
              className={active === link.href.slice(1) ? 'is-active' : ''}
              aria-current={active === link.href.slice(1) ? 'true' : undefined}
              onClick={() => setOpen(false)}
            >
              {link.label}
            </a>
          ))}
        </nav>
        <div className="header-actions">
          <a href="#application" className="pill pill-dark header-cta" onClick={() => setOpen(false)}>
            <span className="cta-long">Dessiner gratuitement</span>
            <span className="cta-short">Dessiner</span> <Icon name="play" size={13} />
          </a>
          <button
            ref={toggleRef}
            type="button"
            className="nav-toggle"
            aria-expanded={open}
            aria-controls="nav-principale"
            aria-label={open ? 'Fermer le menu' : 'Ouvrir le menu'}
            onClick={() => setOpen((v) => !v)}
          >
            <Icon name={open ? 'close' : 'menu'} size={20} />
          </button>
        </div>
      </div>
    </header>
  );
}
