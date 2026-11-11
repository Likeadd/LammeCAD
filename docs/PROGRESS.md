# Avancement VoltCAD

Dernière vérification indépendante : `dotnet build VoltCAD.slnx -warnaserror` = 0 avertissement ; tests Domain 63, Application 94, Infrastructure 47, Rendering 15 = **219 verts** ; 581 symboles, 0 erreur de validation.

| Phase | État |
|---|---|
| P0 fondations | **Fait** : solution .NET 8, ADR 0001-0004, domaine immuable, document transactionnel + undo/redo (FsCheck), persistance SQLite `.vcad`/`.vlib` (atomique, migrations, récupération, verrou), registre de commandes, coquille WPF AvalonDock (explorateur, bibliothèque, propriétés, résultats, onglets de folios, palette Ctrl+Maj+P, raccourcis reconfigurables, Jump List, association `.vcad`, glisser-déposer, autosave). **Non exercé** : clic réel sur le canevas, ouverture/enregistrement d'un `.vcad` depuis l'UI, Jump List, récupération après plantage (aucun test d'interface automatisé ; session Windows sans écran). Thème sombre non appliqué aux menus/barre d'outils ; thème non persisté (`AppSettings` sans champ). |
| P1 moteur 2D | **Fait** : caméra, quadtree, accrochage (objets puis grille), outils sélection/ligne/rectangle/cercle/arc/polyligne/texte, rendu Skia + export PNG, tests PNG. **Écart** : rendu du pire cas (5 000 symboles + 20 000 segments tous visibles) ~105 ms folio entier / ~62 ms vue zoomée en rastérisation logicielle (cible 60 fps non tenue dans ce cas). Pistes P11 : rendu GPU `SKGLElement`, image en cache pendant le pan, regroupement par type à ZOrder égal. |
| P2 symboles | **Fait (premier jet)** : format JSON + validateur + 581 symboles (IEC 421, ANSI 80, JIC 50, ISO 30), outil d'insertion. **À faire** : éditeur de symboles intégré (dessin vectoriel + broches), macros. **Écart** : 581/600 ; aucune relecture normative par un électricien (échantillon contrôlé visuellement). |
| P3 câblage et potentiels | **Fait côté moteur** : outil Fil orthogonal, moteur de potentiels (spec phase-3, ADR-0004, 3 propriétés FsCheck, relu puis corrigé). **À faire** : brancher le moteur dans l'Application/UI (points de jonction au rendu, anomalies dans le panneau Résultats, mise à jour incrémentale sur `Changed`), retenue de câblage (fils qui suivent un symbole déplacé). |
| P4-P11 | à faire |

Revues indépendantes : `docs/reviews/review-p0-critical.md` (1 bloquant + 9 majeurs corrigés), `docs/reviews/review-p3-potentials.md` (1 bloquant + 2 majeurs corrigés). Matrice de parité : `docs/PARITY.md` (148 commandes, 18 « partiel »).
