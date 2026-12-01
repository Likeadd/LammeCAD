# ADR-0001 — Architecture générale

**Statut** : accepté · **Date** : 2026-11-11

## Contexte
Application desktop Windows de CAO électrique, gros schémas (5 000 symboles / 20 000 segments par folio à 60 fps), fichiers projet fiables, testabilité sans écran.

## Décision
- C# 12 / .NET 8, WPF + MVVM, AvalonDock, thèmes clair/sombre. Windows uniquement en v1.
- **Clean architecture** à 5 projets (voir `CLAUDE.md`). `Domain` et `Application` n'ont aucune dépendance UI/IO → portage possible (Qt/C++ documenté, non implémenté).
- **Rendu 2D maison SkiaSharp** (pas de WPF Shapes). Le rendu vit dans `LammeCAD.Rendering`, indépendant de WPF : un `SKSurface` raster permet de produire des PNG en test, y compris sans session graphique. WPF n'héberge que l'`SKElement`.
- **Persistance** : un projet = un fichier SQLite `.vcad` (Microsoft.Data.Sqlite + Dapper), schéma versionné (`PRAGMA user_version`) + migrations ordonnées. Bibliothèques `.vlib` : SQLite séparée.
  - *Versions (P24)* : 0 sans meta, 1 meta/folio_id, 2 table des révisions, 3 contenu JSON postérieur à la v2 (schéma SQL identique). Écriture toujours dans la version courante ; lecture d'une version inférieure par migration sur copie temporaire ; version supérieure refusée (« version plus récente »), jamais lue partiellement. Toute nouvelle entité ou tout nouveau membre qu'un ancien lecteur ignorerait ou refuserait comme « entité illisible » impose d'incrémenter la version.
- **Commandes** : un `ICommandRegistry` unique (ids stables `file.new`, `draw.wire`…) alimente menus, barre d'outils, palette Ctrl+Shift+P, raccourcis, menus contextuels et CLI.
- **Intégration Windows** : DPI PerMonitorV2, association `.vcad` (manifeste MSIX + clés registre pour la version portable), Jump List des projets récents, glisser-déposer, presse-papiers, impression Windows.
- **Tests** : xUnit, FluentAssertions 6.12, FsCheck (propriétés du moteur de potentiels), snapshots PNG de rendu.

## Conséquences
- Toute fonctionnalité passe par `Application` (commande + transaction), jamais directement par la vue.
- Le rendu et le hit-testing sont indexés spatialement (R-tree) ; voir spec P1.
- Dépendances tierces limitées et listées dans `Directory.Packages.props` (gestion centralisée).
