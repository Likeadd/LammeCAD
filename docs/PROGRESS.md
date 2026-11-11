# Avancement VoltCAD

| Phase | État |
|---|---|
| P0 fondations | Solution .NET 8, ADR 0001-0003, domaine immuable, document transactionnel + undo/redo (FsCheck), registre de commandes, CLAUDE.md : **fait**. Persistance SQLite (agent builder) : **en cours**. Coquille WPF/AvalonDock, Jump List, association `.vcad` : **à faire**. |
| P1 moteur 2D | Caméra, index spatial (quadtree), accrochage, outils (sélection, ligne, rectangle, cercle, arc, polyligne, texte), rendu Skia + export PNG : **écrit, compilation du rendu à finaliser, tests de rendu à faire** ; hôte `SKElement` WPF à faire. |
| P2 symboles | Format JSON + validateur + 581 symboles (IEC 421, ANSI 80, JIC 50, ISO 30), 0 erreur : **fait (premier jet, revue normative humaine nécessaire)**. Éditeur de symboles, outil d'insertion : **à faire**. |
| P3 câblage et potentiels | **à faire** |
| P4-P11 | à faire |

Écarts : 581 symboles sur ~600 visés ; symboles non relus par un électricien (échantillon contrôlé visuellement).

Revue P0 (2026-11-11) : bloquant et 9 majeurs corrigés, voir « Suites données » dans `docs/reviews/review-p0-critical.md`. Reports : m12 (verrou à trois états + ouverture en lecture seule — demande une évolution de l'UI) ; côté UI, `AutosaveNow` doit capturer `SqliteException`/`InvalidDataException` (m10) et le panneau Propriétés peut rejeter NaN/Infini dès la saisie (le document les refuse déjà).
