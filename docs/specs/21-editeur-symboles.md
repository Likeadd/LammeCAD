# Spec 21 — Éditeur de symboles intégré (P20/d)

Statut : spec, 2026-11-29. Ligne PROGRESS P2 « éditeur de symboles intégré ». Références : `docs/symbols-guide.md` (format, conventions IEC), `SymbolValidator`, `SymbolReplace.ConnectedPins`, `LibraryFileStore` (spec 20 § 3).

## 0. Existant réutilisé (ne pas recréer)
| Besoin | Existant |
|---|---|
| Modèle de symbole | `SymbolDefinition` / `SymbolPrimitive` / `ConnectionPoint` (Domain, **inchangé**) |
| Validation | `SymbolValidator.Validate` (clé, primitives, broches 2,5 mm, doublons, taille) + règles propres à l'éditeur (§ 3) |
| Broches raccordées | `SymbolReplace.ConnectedPins` + `LinkedPins` (fils posés sur la broche, bornes, âmes, voies d'E/S) |
| Bibliothèque de fichiers | `LibraryFileStore<T,THeader>` (écriture atomique, taille bornée avant lecture, refus intégral, nom unique) |
| Rendu | tracé des primitives de `SceneRenderer` (même dessin que le folio), vignettes `SymbolThumbnailCache` |

Domain n'est pas modifié : les métadonnées absentes du modèle sont portées par `SymbolDefinition.Attributes` (§ 2).

## 1. Modèle d'édition (Application, `SymbolEditing`)
- `SymbolEditorModel` : symbole courant (`SymbolDefinition` immuable), sélection (`SymbolItemRef(kind Primitive|Pin, index)`), **historique dédié** par instantanés (le symbole entier, ≤ 200 étapes) : chaque opération = un instantané avant → annuler/rétablir exacts ; le projet ouvert n'est jamais touché pendant l'édition.
- Opérations : ajouter/supprimer/remplacer une primitive ou une broche, déplacer la sélection (Δ accroché), rotation de 90° et miroir horizontal de la sélection autour d'un pivot sur la grille de 5 mm (broches conservées sur la grille), copier/coller (presse-papiers interne de l'éditeur, collage décalé de 5 mm, identifiants de broche renommés s'ils existent), métadonnées, point d'insertion (translation de tout le dessin pour que le point choisi devienne l'origine ; point accroché à 5 mm).
- Accrochage : grille affichée au pas de 1 mm (5 mm accentué) ; aimantation au choix 0,5 / 1 / 2,5 / 5 mm ; **broches toujours accrochées à 5 mm**.

## 2. Métadonnées
| Champ | Porté par |
|---|---|
| Identifiant | `Key` ; espace de noms **`user.`** obligatoire, forme `SymbolValidator` ; jamais une clé du catalogue livré |
| Nom fr / en | `Name` / attribut `name.en` |
| Catégorie, norme, lettre de repère, mots-clés | `Category`, `Standard`, `FunctionLetter`, `Keywords` |
| Type (bobine, contact NO/NF/inverseur/puissance…) | `Role` (pilote le tableau de contacts sous bobine) |
| Famille d'appareil | attribut `family` |
| Symboles associés (bobine ↔ contacts) | attribut `associated` (clés séparées par des virgules, informatif) |
| Point d'insertion | origine (0,0) du dessin |
| Origine | attribut `source.key` (copie d'un symbole livré) |

## 3. Validation en direct
`SymbolEditorRules.Check(def, context)` → liste de `SymbolIssue(Severity Error|Warning, Message, Item?)` (clic = sélection de l'élément) :
- erreurs de `SymbolValidator` (bloquantes) ; broche hors grille de raccordement **5 mm** (bloquante, sauf broche héritée telle quelle d'un symbole livré sur la grille de 2,5 mm : avertissement) ; clé hors `user.*`, clé du catalogue livré, clé d'un autre symbole utilisateur (bloquantes) ; nom anglais/mots-clés trop longs (≤ 128 / ≤ 16 × 64) ; > 2 000 primitives ou > 256 broches ; texte de primitive > 256 caractères ou avec caractère de contrôle.
- Enregistrement refusé tant qu'il reste une erreur.

## 4. Création, copie, modification, occurrences [CRITIQUE pour la connexion]
- Nouveau : modèle vide `user.nouveau_symbole_N`, rôle générique.
- Modifier une copie (symbole livré ou utilisateur) : clé `user.<clé sans norme>` libre (suffixe `_2`, `_3`…), `source.key` renseignée.
- Modifier (symbole utilisateur) : même clé. Si la clé est **utilisée dans le projet ouvert** : pour chaque occurrence, broches raccordées (`ConnectedPins`) ; une broche raccordée absente ou **déplacée** dans le nouveau dessin = **refus** avec la liste des fils (folio, numéro ou identifiant) et des liens logiques qui seraient déconnectés ; sinon question « mettre à jour les N occurrences ? » (oui = enregistrement, les occurrences suivent la clé ; non = rien n'est écrit). Jamais de déconnexion silencieuse.

## 5. Stockage
- Bibliothèque utilisateur : `%APPDATA%\LammeCAD\symbols\*.vsym` (un fichier `lammecad-symbols/1` contenant **un** symbole) via `LibraryFileStore` : taille ≤ 1 Mio vérifiée avant lecture, UTF-8, profondeur JSON ≤ 16, nombres finis, bornes du § 3, `SymbolValidator` + clé `user.*` ; refus intégral ; écriture atomique relue avant remplacement.
- Import : `.vsym` (un symbole) ou `.json` `lammecad-symbols/1` (lot ≤ 1 000 symboles, ≤ 16 Mio) ; chaque symbole décodé, validé, clé `user.*` libre ; un lot est refusé en entier à la première erreur. Export : un symbole (`.vsym`) ou tous les symboles utilisateur (`.json`).
- Catalogue de l'application = catalogue livré + symboles utilisateur (`LayeredSymbolCatalog`) ; après chaque écriture, bibliothèque (vignettes) et recherche S sont rafraîchies.

## 6. Interface
- Fenêtre « Éditeur de symboles » : barre d'outils (sélection, ligne, polyligne, rectangle, cercle, arc, texte, broche, point d'insertion), aimantation, zoom (molette), panoramique (bouton du milieu ou Espace+glisser), origine et grille visibles, aperçu du repère et des numéros de bornes posés automatiquement par le rendu (`DrawPlacement`), propriétés de la primitive/broche sélectionnée, métadonnées, liste des anomalies cliquable, Enregistrer / Fermer.
- Raccourcis de l'éditeur (table `SymbolEditorShortcuts`, validée par `ShortcutRules`, propres à la fenêtre) : Ctrl+Z, Ctrl+Y, Ctrl+C, Ctrl+V, Ctrl+X, Ctrl+A, Ctrl+S, Suppr, Échap (sélection), R (rotation), M (miroir), Ctrl+0 (cadrer) — mêmes sens que dans le folio.
- Entrées : tuile « Nouveau symbole » de l'espace Symboles du rail, clic droit dans la bibliothèque « Modifier une copie » / « Modifier » (symbole utilisateur) / « Supprimer » / « Exporter », menu ≡ Insertion (`symbol.editor.new`, `symbol.editor.copy`, `symbol.editor.edit`, `symbol.user.import`, `symbol.user.export`, `symbol.user.delete`). i18n fr + en (`Strings_SymbolEditor`), jetons `Volt.*` en `DynamicResource`.

## 7. Tests
Modèle (ajout/suppression/déplacement de primitives et broches, rotation/miroir, copier/coller, annuler/rétablir), règles (5 mm, doublons, primitives vides, taille, clé), unicité de clé et protection du livré, aller-retour fichier, fichiers hostiles (taille, profondeur, NaN, clé hors `user.*`, 2 000 mutations sans exception), mise à jour d'occurrences sans perte de connexion et refus quand une broche raccordée disparaît ou bouge, commandes UI, rendu Skia PNG d'un symbole créé (`artifacts/symbol-editor-shots/`).

## 8. Reports (écarts)
- **Textes d'attribut positionnables** (repère, numéros de bornes, désignation) : non faits — leur position est calculée par `DrawPlacement` (Domain, hors périmètre) ; l'éditeur en montre l'aperçu, les libellés de bornes se saisissent sur la broche.
- `associated` et `family` sont enregistrés mais pas encore exploités par le tableau de contacts (celui-ci suit le repère et le rôle).
- Symboles utilisateur non embarqués dans le `.vcad` (un projet échangé exige le `.vsym`).
