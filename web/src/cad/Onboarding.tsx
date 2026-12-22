import { useEffect, useState } from 'react';
import type { ReactNode, RefObject } from 'react';
import { createPortal } from 'react-dom';
import { Icon } from '../components/Icons';
import { LESSON_STEPS, setWelcomeWanted, welcomeWanted, type LessonStep } from './firstSteps';

export type OnboardingMode = 'welcome' | 'lesson' | 'tour' | null;

type Step = { title: string; body: ReactNode; touch?: ReactNode; targets: string[] };

/** `targets` are `data-guide` names, best first: the first one on screen gets the frame. */
const LESSON: Record<LessonStep, Step> = {
  pick: {
    title: 'Choisissez un bouton poussoir',
    body: 'Dans la bibliothèque à gauche, cliquez « Bouton poussoir à fermeture (NO) ». Il s’accroche à votre souris.',
    touch: 'Ouvrez « Symboles » en bas, puis touchez « Bouton poussoir à fermeture (NO) ».',
    targets: ['sym:iec.ctrl.pb_no', 'library', 'library-open']
  },
  place: {
    title: 'Posez-le sur la feuille',
    body: 'Cliquez dans la moitié haute de la feuille. Le symbole se cale tout seul sur la grille.',
    touch: 'Touchez la moitié haute de la feuille. Le symbole se cale tout seul sur la grille.',
    targets: ['canvas']
  },
  second: {
    title: 'Ajoutez un voyant en dessous',
    body: 'Cliquez « Voyant à LED » dans la bibliothèque, puis sur la feuille, plus bas que le bouton.',
    touch: 'Ouvrez « Symboles », touchez « Voyant à LED », puis la feuille, plus bas que le bouton.',
    targets: ['sym:iec.ctrl.led', 'library', 'library-open']
  },
  wire: {
    title: 'Reliez-les avec un fil',
    body: 'Prenez l’outil Fil. Cliquez le point rouge du bas du bouton, puis le point rouge du haut du voyant. Le fil se termine tout seul.',
    touch: 'Prenez l’outil Fil. Touchez le point rouge du bas du bouton, puis celui du haut du voyant.',
    targets: ['tool:wire']
  },
  tag: {
    title: 'Donnez un nom au bouton',
    body: (
      <>
        Le bouton est sélectionné. À droite, dans « Repère », remplacez <b>S?</b> par <b>S1</b>, puis appuyez sur
        Entrée.
      </>
    ),
    touch: (
      <>
        Le bouton est sélectionné. Ouvrez « Propriétés » en bas, puis remplacez <b>S?</b> par <b>S1</b> dans « Repère ».
      </>
    ),
    targets: ['inspector', 'inspector-open']
  },
  export: {
    title: 'Enregistrez votre schéma en PDF',
    body: 'Cliquez PDF en haut. Tous vos folios partent dans un seul fichier A3, prêt à imprimer ou à envoyer.',
    targets: ['pdf']
  }
};

const TOUR: Step[] = [
  {
    title: 'À gauche : les symboles',
    body: 'Cherchez par nom (« moteur », « disjoncteur »…), cliquez, puis posez. Le menu juste dessous range les symboles par famille.',
    touch: 'Le bouton « Symboles », en bas, ouvre la bibliothèque. Cherchez par nom, touchez, puis posez.',
    targets: ['library', 'library-open']
  },
  {
    title: 'Au-dessus de la feuille : les outils',
    body: 'Sélection pour choisir et déplacer, Fil pour relier, Texte pour annoter. Échap ramène toujours à Sélection.',
    touch: 'La flèche sélectionne et déplace, puis viennent le symbole, le fil et le texte.',
    targets: ['tools']
  },
  {
    title: 'Au centre : la feuille',
    body: 'La molette zoome là où se trouve la souris. Espace maintenu et glisser déplacent la vue. La touche 0 remontre toute la feuille.',
    touch: 'Pincez pour zoomer, glissez à deux doigts pour déplacer la vue.',
    targets: ['canvas']
  },
  {
    title: 'À droite : les propriétés',
    body: 'Cliquez un objet pour changer son repère, le tourner, le dupliquer ou choisir la couleur d’un fil.',
    touch: '« Propriétés », en bas, modifie l’objet sélectionné : repère, rotation, couleur du fil.',
    targets: ['inspector', 'inspector-open']
  },
  {
    title: 'En bas : les folios',
    body: 'Un folio est une page du projet. Le + en ajoute un, un double-clic sur l’onglet le renomme.',
    targets: ['folios']
  },
  {
    title: 'En haut : le projet',
    body: '« Fichier » contient nouveau, importer et exporter. Le dessin s’enregistre tout seul dans ce navigateur ; exportez le projet pour le garder ailleurs.',
    touch: '« Plus » contient nouveau, importer et exporter. Le dessin s’enregistre tout seul dans ce navigateur.',
    targets: ['file']
  },
  {
    title: 'Ce qui se fait tout seul',
    body: 'Les symboles s’alignent sur la grille, les fils suivent les symboles déplacés, et les contacts affichent le folio de leur bobine quand ils portent le même repère.',
    targets: ['canvas']
  }
];

/** Position of the first target on screen, in the shell's own coordinates. */
function useSpot(shell: RefObject<HTMLElement | null>, targets: string[] | null) {
  const [spot, setSpot] = useState<{ x: number; y: number; w: number; h: number } | null>(null);
  const key = targets?.join('|') ?? '';
  useEffect(() => {
    if (!key) {
      setSpot(null);
      return;
    }
    const names = key.split('|');
    let last = '';
    const measure = () => {
      const root = shell.current;
      if (!root) return;
      const base = root.getBoundingClientRect();
      let next: { x: number; y: number; w: number; h: number } | null = null;
      for (const name of names) {
        const el = root.querySelector(`[data-guide="${CSS.escape(name)}"]`);
        const r = el?.getBoundingClientRect();
        if (!el || !r || r.width < 4 || r.height < 4) continue;
        // Scrolled out of its list: the next target (the list itself) is the one to show.
        const list = el.closest('.lib-list')?.getBoundingClientRect();
        if (list && (r.top < list.top - 4 || r.bottom > list.bottom + 4)) continue;
        next = { x: r.left - base.left, y: r.top - base.top, w: r.width, h: r.height };
        break;
      }
      const signature = JSON.stringify(next);
      if (signature === last) return;
      last = signature;
      setSpot(next);
    };
    measure();
    // Panels open, scroll and resize without telling us: a light poll follows them all.
    const id = window.setInterval(measure, 200);
    return () => window.clearInterval(id);
  }, [shell, key]);
  return spot;
}

export function Onboarding({
  shell,
  mode,
  onMode,
  step,
  touch,
  hasProject,
  readOnly,
  onStartLesson,
  onEmpty,
  onExample
}: {
  shell: RefObject<HTMLElement | null>;
  mode: Exclude<OnboardingMode, null>;
  onMode: (mode: OnboardingMode) => void;
  /** Current step of the exercise, read from the drawing. */
  step: LessonStep | 'done';
  touch: boolean;
  /** The user already has a drawing of their own. */
  hasProject: boolean;
  readOnly: boolean;
  onStartLesson: () => void;
  onEmpty: () => void;
  onExample: () => void;
}) {
  const [stop, setStop] = useState(() => !welcomeWanted());
  const [tourIndex, setTourIndex] = useState(0);
  useEffect(() => {
    if (mode === 'tour') setTourIndex(0);
  }, [mode]);

  const current = mode === 'tour' ? TOUR[tourIndex] : mode === 'lesson' && step !== 'done' ? LESSON[step] : null;
  const spot = useSpot(shell, current?.targets ?? null);
  const text = current ? ((touch && current.touch) || current.body) : null;

  const stopBox = (
    <label className="onb-stop">
      <input
        type="checkbox"
        checked={stop}
        onChange={(e) => {
          setStop(e.target.checked);
          setWelcomeWanted(!e.target.checked);
        }}
      />
      Ne plus afficher à l’ouverture
    </label>
  );

  if (mode === 'welcome') {
    return (
      <div className="onb-veil">
        <section className="onb-welcome" aria-label="Mise en route">
          <button type="button" className="cad-icon-btn onb-close" onClick={() => onMode(null)} title="Fermer">
            <Icon name="close" size={16} />
          </button>
          <h2>{hasProject ? 'Bon retour dans l’atelier' : 'Votre premier schéma en 3 minutes'}</h2>
          <p>
            {hasProject
              ? 'Votre dessin est là où vous l’avez laissé.'
              : 'Pas besoin de connaître le logiciel : on vous montre chaque geste, et vous le faites.'}
          </p>
          <div className="onb-choices">
            {hasProject && (
              <button type="button" className="onb-choice is-main" onClick={() => onMode(null)}>
                <strong>Reprendre mon dessin</strong>
                <span>Fermer cette fenêtre et continuer.</span>
              </button>
            )}
            <button
              type="button"
              className={`onb-choice ${hasProject ? '' : 'is-main'}`}
              onClick={onStartLesson}
              disabled={readOnly}
            >
              <strong>Apprendre en dessinant</strong>
              <span>Un bouton, un voyant, un fil : 6 gestes guidés.</span>
            </button>
            <button type="button" className="onb-choice" onClick={() => onMode('tour')}>
              <strong>Voir où tout se trouve</strong>
              <span>La visite de l’écran, zone par zone.</span>
            </button>
            <button type="button" className="onb-choice" onClick={onEmpty} disabled={readOnly}>
              <strong>Partir d’une feuille vide</strong>
              <span>Pour dessiner tout de suite.</span>
            </button>
            <button type="button" className="onb-choice" onClick={onExample} disabled={readOnly}>
              <strong>Ouvrir un exemple</strong>
              <span>Un démarrage 24 V déjà câblé, à modifier.</span>
            </button>
          </div>
          <div className="onb-foot">
            {stopBox}
            <a href="#guide">Lire le guide complet</a>
          </div>
        </section>
      </div>
    );
  }

  const total = mode === 'tour' ? TOUR.length : LESSON_STEPS.length;
  const index = mode === 'tour' ? tourIndex : step === 'done' ? total : LESSON_STEPS.indexOf(step);
  // The card stays clear of what it talks about.
  const shellWidth = shell.current?.clientWidth ?? 0;
  const side = spot && spot.w < shellWidth / 2 && spot.x + spot.w / 2 > shellWidth / 2 ? 'is-left' : 'is-right';

  return (
    <>
      {spot && shell.current && createPortal(
        <div
          className={`onb-spot ${mode === 'tour' ? 'is-dim' : ''}`}
          style={{ left: spot.x, top: spot.y, width: spot.w, height: spot.h }}
          aria-hidden="true"
        />,
        shell.current
      )}
      <section
        className={`onb-card ${side}`}
        aria-label={mode === 'tour' ? 'Visite de l’écran' : 'Premier schéma guidé'}
        aria-live="polite"
      >
        <div className="onb-card-head">
          <span>
            {mode === 'lesson' && step === 'done' ? 'Terminé' : `${index + 1} sur ${total}`}
          </span>
          <button type="button" className="cad-icon-btn" onClick={() => onMode(null)} title="Quitter la mise en route">
            <Icon name="close" size={15} />
          </button>
        </div>
        <div className="onb-progress" aria-hidden="true">
          {Array.from({ length: total }, (_, i) => (
            <i key={i} className={i < index || (mode === 'tour' && i === index) ? 'is-done' : ''} />
          ))}
        </div>
        {current ? (
          <>
            <strong>{current.title}</strong>
            <p>{text}</p>
          </>
        ) : (
          <>
            <strong>Vous savez dessiner un schéma</strong>
            <p>
              Poser, relier, nommer, exporter : tout le reste part de ces gestes. Le guide explique la suite, action par
              action.
            </p>
          </>
        )}
        <div className="onb-actions">
          {mode === 'tour' ? (
            <>
              <button
                type="button"
                className="btn-soft btn-small"
                disabled={tourIndex === 0}
                onClick={() => setTourIndex((i) => i - 1)}
              >
                Précédent
              </button>
              {tourIndex < total - 1 ? (
                <button type="button" className="cad-tour-next" onClick={() => setTourIndex((i) => i + 1)}>
                  Suivant
                </button>
              ) : (
                <button type="button" className="cad-tour-next" onClick={() => onMode(null)}>
                  Commencer à dessiner
                </button>
              )}
            </>
          ) : step === 'done' ? (
            <>
              <a className="btn-soft btn-small" href="#guide">
                Ouvrir le guide
              </a>
              <button type="button" className="cad-tour-next" onClick={() => onMode(null)}>
                Continuer mon dessin
              </button>
            </>
          ) : (
            <span className="onb-wait">L’étape suivante s’affiche quand c’est fait.</span>
          )}
        </div>
        {(step === 'done' || tourIndex === total - 1) && stopBox}
      </section>
    </>
  );
}
