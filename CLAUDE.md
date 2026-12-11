# LammeCAD — CAO électrique desktop (WPF / .NET 8)

Application Windows de schémas électriques. Équivalent fonctionnel d'un logiciel de CAO électrique professionnel ; **aucun asset, symbole, format ni texte propriétaire repris** : tout est recréé à partir des normes publiques (IEC 60617 / NF EN 60617, ANSI/NEMA, JIC).
Exception (autorisée par l'utilisateur le 2026-11-30) : export d'interopérabilité vers le format projet `.seexpprj` de SEE Electrical Expert, construit uniquement à partir de fichiers créés par l'utilisateur ; aucun symbole, asset ni texte de SEE n'est copié dans le dépôt.
Exception (autorisée par l'utilisateur le 2026-12-11, ADR-0022) : import de ses propres projets `.seexpprj` ; les dessins de symboles et de cartouches de SEE ne sont ni lus ni copiés, aucun projet réel dans le dépôt.

## Commandes
```
dotnet build LammeCAD.sln -warnaserror
dotnet test  LammeCAD.sln
dotnet run --project src/LammeCAD.UI
```
SDK installé : .NET 10 ; les projets ciblent `net8.0` (`RollForward=LatestMajor`, runtime 8.0.11 présent).

## Couches (Clean architecture) — les dépendances ne vont que vers le bas
| Projet | Rôle | Dépend de |
|---|---|---|
| `LammeCAD.Domain` | Entités immuables, géométrie, moteur de potentiels, règles. **Aucune dépendance.** | — |
| `LammeCAD.Application` | Document, transactions, undo/redo, commandes, registre de commandes, outils | Domain |
| `LammeCAD.Infrastructure` | SQLite (`.vcad`/`.vlib`), import/export, fichiers | Domain, Application |
| `LammeCAD.Rendering` | Rendu SkiaSharp (caméra, grille, hit-testing) — testable sans écran (raster → PNG) | Domain, Application |
| `LammeCAD.UI` | WPF, MVVM (CommunityToolkit.Mvvm), AvalonDock | tous |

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
