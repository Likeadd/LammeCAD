# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

# LammeCAD — CAO électrique desktop (WPF / .NET 8)

Application Windows de schémas électriques. Équivalent fonctionnel d'un logiciel de CAO électrique professionnel ; **aucun asset, symbole, format ni texte propriétaire repris** : tout est recréé à partir des normes publiques (IEC 60617 / NF EN 60617, ANSI/NEMA, JIC).
Exception (autorisée par l'utilisateur le 2026-11-30) : export d'interopérabilité vers le format projet `.seexpprj` de SEE Electrical Expert, construit uniquement à partir de fichiers créés par l'utilisateur ; aucun symbole, asset ni texte de SEE n'est copié dans le dépôt.
Exception (autorisée par l'utilisateur le 2026-12-11, ADR-0022) : import de ses propres projets `.seexpprj` ; les dessins de symboles et de cartouches de SEE ne sont ni lus ni copiés, aucun projet réel dans le dépôt.

## Commandes
```
dotnet build LammeCAD.slnx -warnaserror
dotnet test  LammeCAD.slnx
dotnet test  tests/LammeCAD.Application.Tests --filter "FullyQualifiedName~CommandRegistryTests"   # une classe ou un test
dotnet run --project src/LammeCAD.UI
dotnet run --project src/LammeCAD.Cli -- check <fichier.vcad>      # check, export, diff : docs/cli.md
dotnet run --project tools/SymbolCheck -- assets/symbols           # après toute modification de symboles
```
- Après un changement **voulu** de rendu ou d'export : relancer les tests concernés avec `LAMMECAD_UPDATE_REFERENCES=1`, puis relire le diff des références. `LAMMECAD_REGEN_DOCS=1` régénère `docs/user/fr/raccourcis.md` et `licences.md`, générés et comparés par les tests.
- La CI (`.github/workflows/ci.yml`) exécute `LammeCAD.UI.Tests` dans un job séparé (`ui-tests`, résultats TRX joints ; écran réglé en 1920 × 1080, mesures `Category=Perf` dans un processus à part) ; les tests qui exigent une vraie session graphique restent à lancer en local.
- Version publiée : `<Version>` de `LammeCAD.UI.csproj` ; un tag `v*` déclenche la release (`build/publish.ps1`, `build/installer.ps1`).

SDK installé : .NET 10 ; les projets ciblent `net8.0` (`RollForward=LatestMajor`, runtime 8.0.11 présent).

## Couches (Clean architecture) — les dépendances ne vont que vers le bas
| Projet | Rôle | Dépend de |
|---|---|---|
| `LammeCAD.Domain` | Entités immuables, géométrie, moteur de potentiels, règles. **Aucune dépendance.** | — |
| `LammeCAD.Application` | Document, transactions, undo/redo, commandes, registre de commandes, outils | Domain |
| `LammeCAD.Infrastructure` | SQLite (`.vcad`/`.vlib`), import/export, fichiers | Domain, Application |
| `LammeCAD.Rendering` | Rendu SkiaSharp (caméra, grille, hit-testing) — testable sans écran (raster → PNG) | Domain, Application |
| `LammeCAD.UI` | WPF, MVVM (CommunityToolkit.Mvvm), AvalonDock | Domain, Application, Infrastructure, Rendering |
| `LammeCAD.Cli` | `lammecad` : vérification, export, comparaison, en lecture seule | Domain, Application, Infrastructure |

## Parcours d'une fonctionnalité
- **Modification** : service d'`Application` → `ProjectDocument.Begin(nom)` → `Transaction` (`Add`/`Update`/`Remove`, puis `Commit` ; sans `Commit`, `Dispose` annule). Les transactions s'imbriquent en une seule étape d'annulation.
- **Commande** : déclarée une fois dans le `CommandRegistry` (id stable en minuscules, `folio.add`), depuis le fichier partiel `MainViewModel.<Domaine>.cs`. Le registre alimente menus, barres, palette, raccourcis et macros ; `Panels/CommandGroups.cs` la range dans la barre d'après le préfixe de son id.
- **Écran** : un ViewModel ne crée jamais de fenêtre, il passe par `IUiServices`. Une nouvelle méthode a une implémentation WPF et une doublure dans `FakeUi` (`tests/LammeCAD.UI.Tests/Rig.cs`).
- **Textes** : `Text.Get(clé)`, dans `Application/Localization/Strings*.resx` (français) **et** `Strings*.en.resx` ; titres de commandes sous `cmd.<id>`. Un nouveau dictionnaire s'ajoute à `Text.Dictionaries`.
- **Nouvelle entité** : `record` dérivé de `Entity`, déclaré par `[JsonDerivedType]` dans `Domain/Entities/Entities.cs`. Tout type ou membre qu'un ancien lecteur ignorerait impose d'incrémenter `ProjectStore.CurrentVersion`, avec sa migration (ADR-0001).
- **Logique pure dans `Domain`, orchestration dans `Application`** : ex. `PotentialEngine` / `PotentialService`.
- **Aide utilisateur** : `docs/user/{fr,en,de,es}`, embarquée dans l'application ; les quatre langues évoluent ensemble.
- **Fixtures de test communes** : `tests/_shared`, liées par `<Compile Include>` dans chaque `.csproj`.

Le pourquoi des choix est dans `docs/adr`, les specs dans `docs/specs`, l'avancement et les reports dans `docs/PROGRESS.md`.

## Règles
- **Document = magasin d'entités immuables** (`record`) ; toute modification passe par une `Transaction` qui produit un `ChangeSet` (avant/après) → undo/redo exact (ADR-0003). Jamais de mutation directe.
- Unités : **millimètres** (double) partout dans le modèle ; le rendu convertit.
- Les `Potential` sont **calculés**, jamais saisis ni persistés comme vérité.
- Pas de `TODO`, `NotImplementedException`, ni de donnée factice non signalée. Tout report est noté dans `docs/PROGRESS.md`.
- Tests avec le code. Cible : Domain > 90 %, Application > 80 %. Les modules **[CRITIQUE]** (potentiels, repérage, calculs, fichier projet, undo/redo) sont relus par l'agent `reviewer`.
- Tables normatives : champ `source` + commentaire `// À VALIDER par un électricien/BE avant usage réel`. Aucun calcul n'est présenté comme conforme sans test doré.
- Fichiers projet : écriture atomique (fichier temporaire puis remplacement), `PRAGMA integrity_check` à l'ouverture, entrées DXF/Excel traitées comme non fiables.
- Langue : code en anglais, interface et docs en français (i18n prévu en/de/es).

## Orchestration des modèles
| Modèle | Rôle | Ne pas lui confier |
|---|---|---|
| Opus/Fable (`architect`, `reviewer`) | Architecture, ADR, algorithmes critiques, revues | Génération en masse, CRUD |
| Sonnet (`builder`) | Implémentation à partir d'une spec (`docs/specs`) | Choix d'architecture |
| Haiku (`worker`) | Symboles JSON en masse, traductions, boilerplate, docs, vérifications mécaniques | Logique métier, sécurité |

Escalade : Haiku échoue 2 fois → Sonnet ; Sonnet échoue 2 fois ou décision de conception → Opus. Un module **[CRITIQUE]** est écrit par Opus (ou Sonnet sous spec Opus) puis relu par un `reviewer` qui ne l'a pas écrit. Deux agents ne travaillent jamais sur le même fichier.

Note d'environnement : les définitions `.claude/agents/*.md` ne sont chargées qu'au démarrage d'une session ; dans la session de création, les agents sont lancés comme `general-purpose` avec le paramètre `model` correspondant.

## Pièges connus
- `rm` sur joker refusé par le sandbox : supprimer par chemin explicite.
- La session Windows de développement peut être déconnectée : ne pas compter sur une capture d'écran WPF ; **valider le rendu par Skia raster → PNG** (`LammeCAD.Rendering.Tests`).
- FluentAssertions fixé en 6.12.x (Apache-2.0) : la v8 est commerciale.
- QuestPDF : licence Community, à vérifier avant diffusion commerciale.
