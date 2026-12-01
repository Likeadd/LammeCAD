# Spec 12 — Disposition de la fenêtre principale (ergonomie de CAO électrique classique)

Statut : spec, 2026-11-19. Entrée : captures d'écran d'un logiciel de CAO électrique du marché fournies par l'utilisateur, utilisées **uniquement** comme référence d'ergonomie générale.

## 0. Règle de propriété (non négociable, cf. CLAUDE.md)
On reprend la **disposition générique** commune aux logiciels de CAO (panneaux ancrés à gauche et à droite, onglets de folios en bas, deux barres d'outils, barre d'état détaillée, canevas sombre). On ne reprend **aucun** nom de produit, logo, icône, libellé exact, couleur de marque, cartouche ni texte de ces captures. Toutes les icônes sont dessinées par nous (géométries `Path` vectorielles simples), tous les libellés passent par `Text.Get` / `{local:T}` (fr + en).

## 1. Cible de disposition
| Zone | Contenu | Remarque |
|---|---|---|
| Haut | Menu ; **deux** barres d'outils : (1) fichier, édition, annuler/rétablir, zoom, impression, langue (liste fr/en = `env.language.set`) ; (2) outils de dessin et d'insertion (sélection, ligne, fil, symbole, borne, texte, cote…) | Uniquement des commandes existantes du `CommandRegistry`. Icônes vectorielles 16 px avec infobulle = titre localisé + raccourci. |
| Gauche | Explorateur : **onglets verticaux** sur le bord gauche (folios, équipements, câbles/fils, bornes, erreurs de vérification… uniquement les vues qui existent), champ de recherche + filtre au-dessus de l'arbre | `TabStripPlacement=Left`, en-têtes pivotés de −90°. |
| Bas gauche | **Historique** : liste de la pile d'annulation (n°, action, heure si disponible) ; double clic = annuler/rétablir jusqu'à ce point si l'API le permet | Pas de colonne inventée : si l'heure n'existe pas dans `ChangeSet`, on ne l'affiche pas. |
| Centre | Folios en documents ; **onglets en bas** du document ; canevas | Le thème du canevas reste celui choisi (L3). Option « canevas sombre » déjà disponible via le thème sombre ; on ne change pas le défaut. |
| Droite haut | Propriétés de la sélection (onglet « Général ») | Existant, réorganisé en grille libellé/valeur compacte. |
| Droite milieu | Bibliothèque de symboles : recherche, arbre par famille | Déplacée depuis la gauche. |
| Droite bas | **Aperçu** du symbole sélectionné (rendu Skia, fond du thème du canevas) | Réutilise le rendu existant ; pas de nouveau moteur. |
| Bas | Barre d'état : chemin du projet, outil/mode, accrochage/pas de grille, coordonnées curseur (mm), nombre d'éléments sélectionnés | Données existantes seulement. |

## 2. Hors périmètre
Règles graduées autour du canevas, éditeur de bornier graphique 3D, gestionnaire d'extensions façon catalogue, faisceaux (non implémentés : pas d'onglet vide).

## 3. Critères d'acceptation
- U1 : `dotnet build LammeCAD.slnx -warnaserror` à 0 avertissement ; tous les tests UI verts.
- U2 : chaque bouton de barre d'outils correspond à un id de `CommandRegistry` (test) et chaque libellé ajouté a sa clé fr et en (test de parité existant).
- U3 : la disposition AvalonDock sérialisée contient les panneaux explorateur, historique, propriétés, bibliothèque, aperçu (test).
- U4 : **capture hors écran** : un test (ou outil) instancie `MainWindow` hors écran, la rend par `RenderTargetBitmap` en 1366 × 768 et 1920 × 1080, thème clair et sombre, et écrit les PNG dans `artifacts/ui-shots/`. Si le rendu WPF hors écran est impossible dans la session, le noter comme écart (pas de faux PNG).
- U5 : aucun texte, icône ou nom repris des captures (revue).
