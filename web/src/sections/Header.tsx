import { useEffect, useRef, useState } from 'react';
import { Icon } from '../components/Icons';

const LINKS = [
  { href: '#produit', label: 'Produit' },
  { href: '#fonctions', label: 'Fonctions' },
  { href: '#application', label: 'Application' },
  { href: '#tarifs', label: 'Tarifs' }
];

export function Header() {
  const [open, setOpen] = useState(false);
  const toggleRef = useRef<HTMLButtonElement>(null);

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
          LammeCAD<sup>®</sup>
        </a>
        <nav
          id="nav-principale"
          className={`nav-pills ${open ? 'is-open' : ''}`}
          aria-label="Navigation principale"
        >
          {LINKS.map((link) => (
            <a key={link.href} href={link.href} onClick={() => setOpen(false)}>
              {link.label}
            </a>
          ))}
        </nav>
        <div className="header-actions">
          <a href="#application" className="pill pill-dark header-cta" onClick={() => setOpen(false)}>
            Essayer en ligne <Icon name="play" size={13} />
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
