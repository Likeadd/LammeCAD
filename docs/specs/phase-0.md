# Spécification phase 0 — fondations

Découpage et responsables (voir CLAUDE.md pour la règle d'orchestration).

| Tâche | Modèle | État |
|---|---|---|
| ADR 0001-0003, CLAUDE.md, solution, packages centralisés | Opus (architecte) | fait |
| Domaine : géométrie, entités immuables, JSON, symboles, validateur | Opus | fait |
| Document transactionnel + undo/redo **[CRITIQUE]** | Opus | fait, tests FsCheck |
| Persistance SQLite `.vcad` / `.vlib`, migrations, sauvegarde atomique, récupération | Sonnet (builder) | voir § Persistance |
| Registre de commandes, sélection, index spatial, outils | Opus + Sonnet | voir phase 1 |
| Coquille WPF + AvalonDock + intégration Windows | Sonnet | voir § UI |
| Matrice de parité initiale | Haiku (worker) | fait (`docs/PARITY.md`) |

## Persistance (`LammeCAD.Infrastructure`)
Fichier projet `.vcad` = base SQLite.
- Schéma v1 : `meta(key TEXT PK, value TEXT)` ; `entities(id TEXT PK, kind TEXT NOT NULL, folio_id TEXT NULL, json TEXT NOT NULL)` ; index sur `kind` et `folio_id`. `PRAGMA user_version = 1`. `kind` = discriminant `$kind` du JSON (`DomainJson`). Clés `meta` : `format`=`lammecad-project`, `app_version`, `saved_utc`.
- `ProjectStore.Save(doc, path)` : **écriture atomique** (fichier temporaire dans le même dossier → `PRAGMA integrity_check` → fermeture → `File.Replace`/`Move`) ; en cas d'échec le fichier d'origine est intact et le temporaire supprimé ; appelle `doc.MarkSaved()`.
- `ProjectStore.Open(path)` : `PRAGMA integrity_check` = `ok` sinon `ProjectCorruptedException` ; `user_version` supérieur au schéma connu → `UnsupportedVersionException` ; migrations ordonnées `IMigration { int From; void Apply(SqliteConnection) }` appliquées en transaction ; JSON inconnu/invalide → exception explicite (jamais d'entité silencieusement ignorée) ; construit un `ProjectDocument` via `Load`.
- Tailles bornées (fichier > 2 Go ou JSON > 16 Mo par entité refusés).
- `.vlib` : `SymbolLibraryStore` (SQLite `symbols(key PK, standard, category, json)`), import depuis fichiers JSON `lammecad-symbols/1` (validation par `SymbolValidator`, clés en double refusées), `SqliteSymbolCatalog : ISymbolCatalog` (cache mémoire, recherche par texte/catégorie/norme), `LibraryBuilder.Build(assetsDir, outputVlib)`.
- `AutosaveManager` : copie périodique dans `%LOCALAPPDATA%\LammeCAD\autosave\`, détection de récupération au démarrage. `ProjectFileLock` : fichier `.lock` (verrouillage de fichier). `AppSettings` (JSON dans `%APPDATA%\LammeCAD`) : projets récents, surcharges de raccourcis.
- Tests (xUnit) : aller-retour de tous les types d'entités ; suppression d'un fichier en cours d'écriture simulée par exception → original intact ; fichier tronqué → `ProjectCorruptedException` ; migration synthétique v0→v1 ; import de bibliothèque avec clé en double.

## UI (phase 0 → coquille)
`LammeCAD.UI` : MVVM (CommunityToolkit.Mvvm), fenêtre principale AvalonDock (explorateur, bibliothèque, propriétés, résultats, document central), thèmes clair/sombre, DPI PerMonitorV2 (manifeste), association `.vcad`, Jump List (`System.Windows.Shell.JumpList`), glisser-déposer d'un `.vcad`, démarrage < 2 s.
