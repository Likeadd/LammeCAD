/**
 * Texts of the user guide (`#guide`). Inline marks: **bold** for what is written on screen,
 * `key` for a keyboard key.
 */
export type Platform = 'atelier' | 'windows';

export interface Marker {
  /** Position on the picture, in percent. */
  x: number;
  y: number;
  title: string;
  text: string;
}

export type Block =
  | string
  | { steps: string[] }
  | { tip: string }
  | { list: [term: string, text: string][] }
  | { keys: [keys: string, text: string][] }
  | { figure: { src: string; width: number; height: number; alt: string; markers: Marker[] } };

export interface Topic {
  /** Hash of the topic: `#guide/<id>`. */
  id: string;
  title: string;
  blocks: Block[];
}

export interface Chapter {
  title: string;
  topics: Topic[];
}

const ATELIER: Chapter[] = [
  {
    title: 'Débuter',
    topics: [
      {
        id: 'premier-schema',
        title: 'Votre premier schéma en trois minutes',
        blocks: [
          'Un schéma se dessine toujours de la même façon : on pose des symboles, on les relie par des fils, puis on leur donne un nom, appelé repère. Vous allez dessiner un bouton qui allume un voyant.',
          {
            steps: [
              'Ouvrez l’atelier. Rien à installer, aucun compte à créer.',
              'Dans la liste **Symboles**, cliquez **Bouton poussoir à fermeture (NO)**, puis cliquez sur la feuille.',
              'Cliquez **Voyant à LED**, puis cliquez sur la feuille, sous le bouton.',
              'Choisissez l’outil **Fil**. Cliquez la broche du bas du bouton (le petit point rouge), puis la broche du haut du voyant. Le fil se termine tout seul.',
              'Reprenez l’outil **Sélection**, cliquez le bouton et écrivez S1 dans la case **Repère**, à droite. Validez avec `Entrée`.',
              'Cliquez **PDF** en haut à droite : votre schéma est prêt à imprimer.'
            ]
          },
          { tip: 'L’atelier peut vous accompagner geste par geste : cliquez **Mise en route**, en haut, puis **Apprendre en dessinant**.' }
        ]
      },
      {
        id: 'ecran',
        title: 'L’écran de l’atelier',
        blocks: [
          'À gauche, ce que vous pouvez poser. Au centre, la feuille. À droite, les détails de ce que vous avez cliqué.',
          {
            figure: {
              src: '/guide/atelier.webp',
              width: 1920,
              height: 1140,
              alt: 'L’atelier en ligne avec l’exemple « Démarrage direct 24 V »',
              markers: [
                { x: 9.2, y: 34, title: 'Symboles', text: 'La recherche et la liste des symboles les plus utilisés.' },
                { x: 49.5, y: 10, title: 'Outils', text: 'Sélection, Symbole, Fil et Texte.' },
                { x: 40, y: 45, title: 'Feuille', text: 'Votre dessin. Chaque feuille d’un dossier s’appelle un folio.' },
                { x: 88.5, y: 27, title: 'Propriétés', text: 'Le repère et les réglages de l’objet sélectionné.' },
                { x: 27, y: 93, title: 'Folios', text: 'Les feuilles du projet. Le bouton + en ajoute une.' },
                { x: 90, y: 7, title: 'Fichier', text: 'Nouveau, exemple, schémas types, cartouche, listes, import et export.' },
                { x: 97, y: 7, title: 'PDF', text: 'Tous les folios dans un seul document A3.' }
              ]
            }
          }
        ]
      },
      {
        id: 'affichage',
        title: 'Affichage simple ou complet',
        blocks: [
          'L’atelier s’ouvre en affichage simple : quatre outils et les symboles les plus courants. Cela suffit pour dessiner un circuit de commande.',
          'Cliquez **Tout afficher**, en bas à gauche, pour retrouver toutes les familles de symboles, les formes (ligne, rectangle, cercle), la grille et l’accrochage. **Affichage simple**, dans le menu **Fichier** ou dans la barre du haut, fait le chemin inverse. Votre choix est retenu.'
        ]
      }
    ]
  },
  {
    title: 'Dessiner',
    topics: [
      {
        id: 'symbole',
        title: 'Trouver et poser un symbole',
        blocks: [
          {
            steps: [
              'Tapez un mot dans **Rechercher un symbole** : contact, moteur, fusible…',
              'Cliquez le symbole voulu. Il suit la souris.',
              'Cliquez sur la feuille pour le poser. Cliquez encore pour en poser un autre.',
              'Appuyez sur `Échap` quand vous avez fini.'
            ]
          },
          'Un double-clic dans la liste pose le symbole au centre de la feuille.',
          'Posé sur un fil, un symbole le coupe et s’y branche tout seul.',
          { tip: 'Pendant la recherche, tous les symboles sont proposés, même en affichage simple.' }
        ]
      },
      {
        id: 'tourner',
        title: 'Tourner ou retourner un symbole',
        blocks: [
          'Avant de poser le symbole ou une fois qu’il est sélectionné, `R` le tourne d’un quart de tour et `M` le retourne comme dans un miroir. Les boutons **Pivoter** et **Miroir** sont aussi dans le panneau de droite.',
          { tip: 'Les fils déjà posés suivent la rotation et contournent le symbole.' }
        ]
      },
      {
        id: 'fil',
        title: 'Relier deux symboles par un fil',
        blocks: [
          {
            steps: [
              'Choisissez l’outil **Fil**.',
              'Cliquez une broche : c’est le petit point rouge au bout du symbole.',
              'Pour faire un angle, cliquez à l’endroit du coude.',
              'Cliquez la broche d’arrivée. Le fil est terminé.'
            ]
          },
          'Pour finir un fil dans le vide, appuyez sur `Entrée` ou cliquez **Terminer le fil**. `Échap` abandonne le fil en cours.',
          'Un fil qui arrive sur un autre fil s’y raccorde, et un point noir marque la jonction. Si vous déplacez un symbole, ses fils suivent.',
          'Pour décaler une partie de fil, glissez-la avec l’outil **Sélection** : le reste du fil s’adapte.'
        ]
      },
      {
        id: 'fils-multiples',
        title: 'Tracer trois phases d’un coup',
        blocks: [
          'En affichage complet, l’outil **Fil** propose le choix **Conducteurs** au-dessus de la feuille. Avec trois phases, un seul tracé dessine L1, L2 et L3 côte à côte, espacés de 10 mm.'
        ]
      },
      {
        id: 'type-de-fil',
        title: 'Changer le type et le numéro d’un fil',
        blocks: [
          'Cliquez le fil avec l’outil **Sélection**. À droite, **Classe de conducteur** indique s’il s’agit d’un fil de puissance, de commande, de neutre ou de terre, et sa couleur change. **Numéro de fil** se saisit à la main, comme la section et le nom du câble.',
          { tip: 'Dans le logiciel Windows, les numéros de tous les fils se posent en une commande.' }
        ]
      },
      {
        id: 'repere',
        title: 'Nommer un appareil (repère)',
        blocks: [
          'Le repère est le nom de l’appareil : S1 pour un bouton, K1 pour un relais, H1 pour un voyant, Q1 pour un disjoncteur, M1 pour un moteur.',
          {
            steps: ['Cliquez le symbole avec l’outil **Sélection**.', 'Écrivez son nom dans la case **Repère**.', 'Validez avec `Entrée`.']
          },
          'Un point d’interrogation, comme K?, signale un repère encore à compléter.'
        ]
      },
      {
        id: 'relais',
        title: 'Dessiner un relais et ses contacts',
        blocks: [
          'Un relais se dessine en plusieurs morceaux : une bobine, et des contacts qui peuvent être ailleurs, même sur un autre folio. C’est le repère qui les relie.',
          {
            steps: [
              'Posez **Bobine de relais auxiliaire** et donnez-lui le repère K1.',
              'Posez **Contact de relais à fermeture** et donnez-lui aussi le repère K1.',
              'L’atelier écrit à côté de chacun où se trouve l’autre. « /2.5 » veut dire folio 2, colonne 5.'
            ]
          },
          'Plus rapide : sélectionnez la bobine et ajoutez un contact depuis le panneau de droite. Il reçoit le même repère.',
          'Sélectionnez la bobine ou le contact : la liste **Renvois**, à droite, vous y emmène d’un clic.'
        ]
      },
      {
        id: 'texte',
        title: 'Écrire un texte',
        blocks: ['Choisissez l’outil **Texte**, cliquez sur la feuille, puis écrivez dans la case **Contenu**, à droite. **Hauteur** règle la taille des lettres en millimètres.']
      }
    ]
  },
  {
    title: 'Corriger et organiser',
    topics: [
      {
        id: 'schemas-types',
        title: 'Partir d’un schéma tout fait',
        blocks: [
          '**Fichier**, puis **Schémas types** : départ moteur, inverseur, étoile-triangle, pompe, éclairage, arrêt d’urgence… Le schéma choisi arrive déjà câblé, et ses repères ne se mélangent pas avec les vôtres.',
          { tip: 'Ces schémas sont indicatifs. Faites valider un schéma réel par un électricien ou un bureau d’études.' }
        ]
      },
      {
        id: 'cartouche',
        title: 'Remplir le cartouche',
        blocks: ['**Fichier**, puis **Cartouche** : client, affaire, auteur, date et révision. Ces informations s’écrivent en bas de chaque folio et dans le PDF.']
      },
      {
        id: 'listes',
        title: 'Voir la liste du matériel, des bornes et des fils',
        blocks: [
          '**Fichier**, puis **Listes** : le matériel, les borniers, les câbles, les fils et les liaisons entre folios, tenus à jour à partir du dessin. L’export en tableur fait partie de LammeCAD Pro.',
          'Pour chaque fil, le **tenant** est l’appareil d’où il part et l’**aboutissant** celui où il arrive. Une adresse entre parenthèses, comme `(2.5)`, indique un appareil dessiné sur un autre folio : folio 2, colonne 5.'
        ]
      },
      {
        id: 'modifier',
        title: 'Déplacer, copier, supprimer, annuler',
        blocks: [
          {
            list: [
              ['Sélectionner', 'Cliquez l’objet. Ajoutez-en d’autres avec `Maj` maintenue, ou entourez-les en glissant depuis un endroit vide.'],
              ['Déplacer', 'Glissez l’objet, ou utilisez les flèches du clavier : 5 mm par appui, 1 mm avec `Maj`.'],
              ['Copier', '`Ctrl` + `D` fait un double. `Ctrl` + `C` puis `Ctrl` + `V` fonctionne aussi d’un folio à l’autre.'],
              ['Supprimer', '`Suppr`, ou le bouton **Supprimer** à droite.'],
              ['Annuler', '`Ctrl` + `Z`, ou la flèche en haut. `Ctrl` + `Y` rétablit.']
            ]
          },
          { tip: 'Vous pouvez tout essayer sans crainte : chaque action s’annule.' }
        ]
      },
      {
        id: 'vue',
        title: 'Zoomer et se déplacer sur la feuille',
        blocks: [
          'La molette zoome là où se trouve la souris. Maintenez `Espace` et glissez pour déplacer la vue. La touche `0`, ou le bouton à quatre coins, affiche toute la feuille.'
        ]
      },
      {
        id: 'folios',
        title: 'Ajouter et ranger des folios',
        blocks: [
          'Les folios sont en bas. Le bouton **+** en ajoute un après celui qui est ouvert, un double-clic sur l’onglet le renomme, les deux flèches le déplacent et la corbeille le supprime. Un projet contient jusqu’à 50 folios.',
          { tip: 'Une habitude pratique : un folio pour la puissance (moteurs, disjoncteurs) et un autre pour la commande (boutons, relais, voyants).' }
        ]
      },
      {
        id: 'liaisons',
        title: 'Continuer un fil sur un autre folio',
        blocks: [
          'Quand un fil doit continuer sur une autre feuille, posez un **renvoi** à chaque bout.',
          {
            steps: [
              'Sur le premier folio, cherchez « renvoi » dans les symboles et posez **Renvoi de potentiel (départ)** au bout du fil.',
              'Sur l’autre folio, posez **Renvoi de potentiel (arrivée)** et reliez-le au reste du circuit.',
              'Donnez le même repère aux deux, par exemple `24V`.'
            ]
          },
          'Chaque renvoi affiche alors l’adresse de l’autre, comme `/2.5`. **Fichier**, puis **Listes**, onglet **Liaisons** les montre toutes et signale celles à qui il manque un bout.'
        ]
      }
    ]
  },
  {
    title: 'Garder et partager',
    topics: [
      {
        id: 'enregistrer',
        title: 'Où est mon travail ?',
        blocks: [
          'L’atelier enregistre tout seul, dans ce navigateur et sur cet appareil. Quand vous revenez, votre projet est là. Il n’est envoyé nulle part.',
          'Il n’y a qu’un projet à la fois. Avant d’en commencer un autre, de changer d’appareil ou d’effacer les données du navigateur, gardez une copie : **Fichier**, puis **Exporter le projet**. **Fichier**, puis **Importer** rouvre cette copie.'
        ]
      },
      {
        id: 'imprimer',
        title: 'Imprimer ou envoyer le schéma',
        blocks: ['**PDF** crée un document A3 avec tous les folios. **Fichier**, puis **Image PNG** enregistre le folio ouvert comme une image, pratique pour un message.']
      },
      {
        id: 'telephone',
        title: 'Dessiner sur un téléphone',
        blocks: [
          'Tout se fait au doigt. **Symboles** et **Propriétés** sont en bas de l’écran. Un doigt sélectionne et déplace, deux doigts zooment et déplacent la feuille. Le bouton **Plus**, en haut, regroupe l’import, l’export et l’aide.',
          { tip: '**Plus**, puis **Lecture** verrouille le dessin pour le consulter sur un chantier sans rien modifier.' }
        ]
      }
    ]
  },
  {
    title: 'Aide-mémoire',
    topics: [
      {
        id: 'raccourcis',
        title: 'Raccourcis clavier',
        blocks: [
          'Ils agissent quand la souris est sur la feuille.',
          {
            keys: [
              ['`R`', 'Tourner'],
              ['`M`', 'Miroir'],
              ['`Suppr`', 'Supprimer'],
              ['`Échap`', 'Arrêter l’outil en cours'],
              ['`Entrée`', 'Terminer un fil dans le vide'],
              ['`Ctrl` + `Z`', 'Annuler'],
              ['`Ctrl` + `Y`', 'Rétablir'],
              ['`Ctrl` + `D`', 'Dupliquer'],
              ['`Ctrl` + `C` / `V`', 'Copier, coller'],
              ['`Ctrl` + `A`', 'Tout sélectionner'],
              ['`0`', 'Voir toute la feuille'],
              ['`Page préc.` / `Page suiv.`', 'Changer de folio']
            ]
          }
        ]
      },
      {
        id: 'blocage',
        title: 'Quelque chose ne marche pas',
        blocks: [
          {
            list: [
              ['Mon clic pose encore un symbole', 'L’outil Symbole est resté actif. Appuyez sur `Échap`.'],
              ['Mon fil ne s’arrête pas', 'Cliquez une broche, ou appuyez sur `Entrée`.'],
              ['Un fil n’est pas raccordé', 'Son bout doit tomber sur le point rouge de la broche. Zoomez, supprimez le fil et retracez-le en cliquant les deux broches.'],
              ['Je ne vois plus la feuille', 'Appuyez sur `0`.'],
              ['Je ne trouve pas un symbole', 'Essayez un mot plus court, ou cliquez **Tout afficher** pour parcourir toutes les familles.'],
              ['Mon projet a disparu', 'Il est lié à l’appareil et au navigateur utilisés. Rouvrez le même navigateur, ou importez votre copie.'],
              ['« Projet modifié dans un autre onglet »', 'L’atelier est ouvert deux fois. Choisissez la version à garder, puis fermez l’autre onglet.']
            ]
          }
        ]
      }
    ]
  }
];

const WINDOWS: Chapter[] = [
  {
    title: 'Débuter',
    topics: [
      {
        id: 'installer',
        title: 'Installer LammeCAD',
        blocks: [
          'Il faut un ordinateur sous Windows 10 ou 11, en 64 bits. Le logiciel fait partie de l’offre Pro.',
          {
            steps: [
              'Double-cliquez le fichier **LammeCAD-…-setup.exe**.',
              'Si Windows affiche « Windows a protégé votre ordinateur », c’est que le logiciel n’est pas encore signé. Vérifiez que le fichier vient bien de LammeCAD, cliquez **Informations complémentaires**, puis **Exécuter quand même**.',
              'Choisissez la langue et validez. Aucun mot de passe d’administrateur n’est demandé.',
              'Ouvrez **LammeCAD** depuis le menu Démarrer.'
            ]
          },
          'La version portable ne s’installe pas : décompressez le fichier .zip dans un dossier, puis lancez **LammeCAD.exe**.'
        ]
      },
      {
        id: 'premier-projet',
        title: 'Créer votre premier projet',
        blocks: [
          {
            steps: [
              'Sur l’écran d’accueil, cliquez **Nouveau projet**.',
              'Donnez-lui un nom et choisissez son dossier. Le projet devient un seul fichier, terminé par .vcad.',
              'Appuyez sur `S`, tapez « bouton », choisissez un symbole et cliquez sur la feuille.',
              'Posez un voyant de la même façon, sous le bouton.',
              'Avec l’outil **Sélection**, cliquez la broche libre du bouton : un fil démarre. Cliquez la broche du voyant pour le terminer.',
              'Enregistrez avec `Ctrl` + `S`.'
            ]
          },
          { tip: 'À l’ouverture, le panneau **Mise en route** suit ces étapes avec vous et les coche au fur et à mesure. Pour le revoir : menu **Aide**, puis **Mise en route**.' }
        ]
      },
      {
        id: 'ecran-windows',
        title: 'L’écran du logiciel',
        blocks: [
          'Les outils pour dessiner sont en bas. Les espaces de travail sont à gauche. Tout le reste est dans le menu.',
          {
            figure: {
              src: '/screenshots/lammecad-clair.png',
              width: 1920,
              height: 1080,
              alt: 'Le logiciel LammeCAD pour Windows, espace Symboles ouvert',
              markers: [
                { x: 58, y: 1.9, title: 'Recherche', text: 'Tapez ce que vous voulez faire : « borne », « imprimer », « grille ». Raccourci `Ctrl` + `K`.' },
                { x: 3.3, y: 25, title: 'Espaces', text: 'Projet, Symboles, Macros, Bornes, Câbles, Automates, Armoire, Rapports, Contrôle.' },
                { x: 13.5, y: 45, title: 'Panneau de l’espace', text: 'Ici la bibliothèque. Un second clic sur l’espace, ou `Échap`, le ferme.' },
                { x: 55, y: 52, title: 'Feuille', text: 'Le folio en cours. Les autres folios s’ouvrent en onglets, en haut.' },
                { x: 92, y: 31, title: 'Propriétés', text: 'Le repère et les réglages de l’objet sélectionné.' },
                { x: 50.5, y: 89.6, title: 'Dock d’outils', text: 'Sélection, Symbole, Fil, Câble, Texte, Repérer. Le + ajoute vos outils préférés.' },
                { x: 3.3, y: 97, title: 'Menu', text: 'Toutes les commandes, rangées par sujet.' }
              ]
            }
          }
        ]
      },
      {
        id: 'simple-windows',
        title: 'Affichage simple et projet d’exemple',
        blocks: [
          'Au tout premier lancement, seules les commandes utiles pour débuter sont montrées. **Tout afficher**, en bas du menu, les rend toutes. **Affichage simple**, dans le menu **Affichage**, fait le chemin inverse. La recherche `Ctrl` + `K` trouve toujours tout.',
          'Pour voir un dossier terminé, cliquez **Projet d’exemple** sur l’écran d’accueil : quatre folios à explorer et à modifier sans risque.'
        ]
      },
      {
        id: 'ouvrir-atelier',
        title: 'Continuer un projet de l’atelier en ligne',
        blocks: [
          {
            steps: [
              'Dans l’atelier en ligne : **Fichier**, puis **Exporter le projet**.',
              'Dans le logiciel : menu **Fichier**, puis **Ouvrir un fichier de l’atelier en ligne…**.',
              'Enregistrez le nouveau projet avec `Ctrl` + `S`.'
            ]
          },
          'Les folios, le cartouche, les câbles et les sections des fils sont repris. Vérifiez les couleurs des conducteurs : l’atelier ne les connaît pas.'
        ]
      },
      {
        id: 'dwg',
        title: 'Importer ou exporter un dessin DWG ou DXF',
        blocks: [
          'Pour afficher un plan reçu d’un autre logiciel : **Importer un dessin DXF ou DWG…**. Pour envoyer vos folios : **Exporter en DWG**. La recherche `Ctrl` + `K` trouve les deux.',
          { tip: 'Un fichier DWG ne contient que des traits et des textes : les liaisons électriques restent dans votre projet .vcad.' }
        ]
      },
      {
        id: 'menus',
        title: 'Où se trouve chaque menu',
        blocks: [
          'Cliquez **Menu**, en bas à gauche. Si vous ne savez pas où chercher, `Ctrl` + `K` trouve n’importe quelle commande par son nom.',
          {
            list: [
              ['Fichier', 'Nouveau, ouvrir, enregistrer, sauvegardes, imprimer, importer, exporter en PDF ou DXF.'],
              ['Édition', 'Annuler, copier, répéter, aligner, renommer ou supprimer un folio.'],
              ['Affichage', 'Zoom, grille, accrochage, apparence, simulation.'],
              ['Insertion', 'Folios, symboles, fils, textes, formes, macros.'],
              ['Composants', 'Repères, contacts d’un relais, matériel associé.'],
              ['Fils/Câbles', 'Numéros de fils, couleurs, sections, câbles.'],
              ['Borniers/Connecteurs', 'Borniers, bornes, ponts, folios de borniers.'],
              ['Automates', 'Automates, entrées et sorties.'],
              ['Implantation', 'Armoire, rails, goulottes, appareils posés à l’échelle.'],
              ['Catalogue d’articles', 'Références du matériel et import de catalogues.'],
              ['Rapports', 'Nomenclature, listes, dossier complet.'],
              ['Vérification', 'Contrôles du schéma et réparation du projet.'],
              ['Révisions', 'Versions du projet, comparaison, retour en arrière.'],
              ['Tableaux et circuits', 'Départs, bilan de puissance, calculs indicatifs.'],
              ['Projet et Outils', 'Réglages du projet, paramètres du logiciel, automatisation.'],
              ['Fenêtre et Aide', 'Panneaux, passage d’un folio à l’autre, mise en route et documentation.']
            ]
          }
        ]
      }
    ]
  },
  {
    title: 'Dessiner',
    topics: [
      {
        id: 'symbole-windows',
        title: 'Poser un symbole',
        blocks: [
          'Appuyez sur `S`, tapez un mot, puis `Entrée` et cliquez sur la feuille. Vous pouvez aussi ouvrir l’espace **Symboles**, à gauche, et double-cliquer un symbole.',
          '`R` tourne le symbole, `M` le retourne, `Maj` + `S` reprend le dernier utilisé.',
          { tip: 'Posé sur un fil, le symbole coupe ce fil et s’y raccorde tout seul.' },
          'Pour vos symboles habituels : clic droit dans la bibliothèque, **Ajouter aux favoris**. Les touches `1` à `9` les posent ensuite directement.'
        ]
      },
      {
        id: 'fil-windows',
        title: 'Tracer un fil',
        blocks: [
          'Avec l’outil **Sélection**, cliquez une broche libre, puis la broche d’arrivée. Le tracé contourne les symboles. L’outil **Fil** (`W`) sert à dessiner soi-même les coudes.',
          'Pour une arrivée triphasée, `Maj` + `W` trace d’un seul geste L1, L2, L3, avec le neutre et la terre si besoin.',
          'Pour changer le type d’un fil sélectionné : `Alt` + `1` à `9`, ou le panneau **Propriétés**.'
        ]
      },
      {
        id: 'puissance-commande',
        title: 'Partir d’un folio déjà préparé',
        blocks: [
          'Menu **Insertion**, puis **Nouveau folio de puissance** : les barres L1, L2, L3, N et PE sont déjà tracées. **Nouveau folio de commande** place le 24 V en haut et le 0 V en bas. Il reste à poser les appareils entre les deux.'
        ]
      },
      {
        id: 'relais-windows',
        title: 'Relais, contacteurs et contacts',
        blocks: [
          'Sélectionnez la bobine, puis appuyez sur `Maj` + `C`. Choisissez un contact : il reçoit le bon repère et les bons numéros de bornes, par exemple 13-14 puis 23-24.',
          'Le logiciel écrit sous la bobine où sont ses contacts, et près de chaque contact où est sa bobine. `Ctrl` + `Maj` + `X` vous y emmène.'
        ]
      },
      {
        id: 'folios-windows',
        title: 'Gérer les folios',
        blocks: [
          'L’espace **Projet**, à gauche, montre tous les folios : un double-clic ouvre un folio. En haut à droite, les flèches passent de l’un à l’autre. Pour ajouter un folio : menu **Insertion**, puis **Nouveau folio**.'
        ]
      },
      {
        id: 'bornes-cables',
        title: 'Bornes et câbles',
        blocks: [
          {
            steps: [
              'Menu **Borniers/Connecteurs**, puis **Nouveau bornier**. Donnez-lui un repère, par exemple X1.',
              'Appuyez sur `B` pour lui ajouter des bornes.',
              'Appuyez sur `C` pour créer un câble, puis menu **Fils/Câbles**, **Affecter des fils à un câble**.'
            ]
          }
        ]
      }
    ]
  },
  {
    title: 'Laisser le logiciel travailler',
    topics: [
      {
        id: 'automatismes',
        title: 'Ce qui se fait tout seul',
        blocks: [
          'Vous dessinez, LammeCAD tient à jour :',
          {
            list: [
              ['Les repères', 'Chaque symbole posé reçoit le prochain numéro libre : K1, K2, K3.'],
              ['Les potentiels', 'Tous les fils reliés entre eux sont reconnus comme un même point électrique.'],
              ['Les renvois', 'Bobines et contacts indiquent leur position respective, même après un déplacement.'],
              ['Les fils coupés', 'Un symbole posé sur un fil s’y insère.'],
              ['Les sauvegardes', 'Des copies de secours sont faites pendant que vous travaillez.']
            ]
          }
        ]
      },
      {
        id: 'en-un-clic',
        title: 'Ce qui se fait en une commande',
        blocks: [
          {
            list: [
              ['Repérer tout le projet', '`N`. Complète tous les repères manquants.'],
              ['Numéroter les fils', '`Maj` + `N`. Un même numéro pour tous les fils reliés entre eux.'],
              ['Vérifier', '`F6`. Broches oubliées, moteur sans protection, bobine court-circuitée. Un double-clic va au défaut.'],
              ['Simuler', '`Ctrl` + `F6`. Cliquez un bouton du schéma : les fils sous tension passent en rouge et les relais basculent.'],
              ['Nomenclature', 'Menu **Rapports**, **Nomenclature**. La liste du matériel à commander.'],
              ['Implantation', 'Menu **Implantation**, **Générer l’implantation**. Rails, goulottes et appareils dans l’armoire.'],
              ['Dossier complet', 'Menu **Rapports**, **Générer le dossier**. Page de garde, folios, listes, prêts à remettre.']
            ]
          },
          { tip: 'Les calculs, les tables et les contrôles sont indicatifs. Faites valider un schéma réel par un électricien ou un bureau d’études.' }
        ]
      },
      {
        id: 'references',
        title: 'Associer du matériel et des références',
        blocks: [
          {
            steps: [
              'Pour partir vite, menu **Catalogue d’articles**, puis **Charger la base d’articles de départ**. **Importer un catalogue** lit aussi un fichier fabricant.',
              'Sélectionnez un symbole.',
              'Menu **Composants**, puis **Affecter un article à la sélection**.'
            ]
          },
          'La référence se retrouve alors dans la nomenclature.'
        ]
      }
    ]
  },
  {
    title: 'Enregistrer et régler',
    topics: [
      {
        id: 'sauvegardes',
        title: 'Enregistrer, sauvegarder, exporter',
        blocks: [
          '`Ctrl` + `S` enregistre. La pastille à côté du nom du projet est verte quand tout est enregistré, orange sinon.',
          {
            list: [
              ['PDF', 'Menu **Fichier**, **Exporter en PDF**.'],
              ['Imprimer', 'Menu **Fichier**, **Imprimer**.'],
              ['Revenir en arrière', 'Menu **Fichier**, **Restaurer une sauvegarde**.'],
              ['Après une coupure', 'Menu **Fichier**, **Copies de récupération**.']
            ]
          }
        ]
      },
      {
        id: 'parametres',
        title: 'Régler le logiciel',
        blocks: [
          '`Ctrl` + `Virgule` ouvre les **Paramètres**. Chaque réglage s’applique aussitôt, et la petite flèche en face d’une ligne remet la valeur d’origine. Les réglages d’origine conviennent pour débuter. Les plus utiles ensuite :',
          {
            list: [
              ['Dessin et grille', 'Grille, accrochage, règles.'],
              ['Projet et folios', 'Format des feuilles et cartouche des nouveaux projets.'],
              ['Repérage et renvois', 'La façon de nommer les appareils.'],
              ['Fichiers et sauvegarde', 'Fréquence des sauvegardes et dossier par défaut.'],
              ['Interface', 'Panneaux et éléments affichés.'],
              ['Général', 'Langue, thème clair ou sombre, écran d’accueil, mise en route.']
            ]
          }
        ]
      }
    ]
  },
  {
    title: 'Aide-mémoire',
    topics: [
      {
        id: 'raccourcis-windows',
        title: 'Raccourcis clavier',
        blocks: [
          'Dans le logiciel, `Maj` + `F1` affiche la liste complète, à imprimer.',
          {
            keys: [
              ['`Ctrl` + `K`', 'Trouver une commande'],
              ['`S`', 'Symbole'],
              ['`Maj` + `S`', 'Dernier symbole'],
              ['`W`', 'Fil'],
              ['`Maj` + `W`', 'Fils multiples'],
              ['`T`', 'Texte'],
              ['`B`', 'Bornes'],
              ['`C`', 'Câble'],
              ['`N`', 'Repérer tout le projet'],
              ['`Maj` + `N`', 'Numéroter les fils'],
              ['`Maj` + `C`', 'Contact de l’appareil'],
              ['`R` / `M`', 'Tourner, miroir'],
              ['`Ctrl` + `0`', 'Voir toute la feuille'],
              ['`F6`', 'Vérifier'],
              ['`Ctrl` + `F6`', 'Simuler'],
              ['`F1`', 'Aide']
            ]
          }
        ]
      },
      {
        id: 'blocage-windows',
        title: 'Quelque chose ne marche pas',
        blocks: [
          {
            list: [
              ['Une touche ne fait rien', 'Le curseur est sans doute dans une case de texte. Cliquez la feuille, puis réessayez.'],
              ['Je suis perdu dans un outil', '`Échap` revient à l’outil Sélection.'],
              ['Un panneau a disparu', 'Recliquez l’espace voulu, à gauche. Pour tout remettre en place : **Paramètres**, section **Interface**.'],
              ['Le symbole ne se pose pas où je veux', 'L’accrochage à la grille est actif. `G` l’active ou le coupe.'],
              ['Une croix rouge reste sur une broche', 'Cette broche n’est pas raccordée. Tracez son fil jusqu’à la croix.'],
              ['Le projet s’ouvre en lecture seule', 'Il est déjà ouvert ailleurs, ou le fichier est protégé. Fermez l’autre fenêtre ou enregistrez une copie.']
            ]
          }
        ]
      }
    ]
  }
];

export const GUIDE: Record<Platform, Chapter[]> = { atelier: ATELIER, windows: WINDOWS };

/** Page asked by the hash, or null when the hash is not a guide one. */
export function guideFromHash(hash: string): { platform: Platform; topic: string | null } | null {
  if (hash !== '#guide' && !hash.startsWith('#guide/')) return null;
  const id = hash.slice('#guide/'.length);
  if (id === 'windows') return { platform: 'windows', topic: null };
  for (const platform of ['atelier', 'windows'] as const) {
    if (GUIDE[platform].some((c) => c.topics.some((t) => t.id === id))) return { platform, topic: id };
  }
  return { platform: 'atelier', topic: null };
}

const fold = (s: string) =>
  s
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .replace(/[’`*]/g, (c) => (c === '’' ? "'" : ''))
    .toLowerCase();

function textOf(topic: Topic): string {
  const parts = topic.blocks.map((b) => {
    if (typeof b === 'string') return b;
    if ('steps' in b) return b.steps.join(' ');
    if ('tip' in b) return b.tip;
    if ('list' in b) return b.list.flat().join(' ');
    if ('keys' in b) return b.keys.flat().join(' ');
    return b.figure.markers.map((m) => `${m.title} ${m.text}`).join(' ');
  });
  return fold([topic.title, ...parts].join(' '));
}

/** Topics holding every word of the query; accents and case do not matter. */
export function searchGuide(platform: Platform, query: string): Chapter[] {
  const words = fold(query).split(/\s+/).filter(Boolean);
  if (words.length === 0) return GUIDE[platform];
  return GUIDE[platform]
    .map((c) => ({ ...c, topics: c.topics.filter((t) => words.every((w) => textOf(t).includes(w))) }))
    .filter((c) => c.topics.length > 0);
}
