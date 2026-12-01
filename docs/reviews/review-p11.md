# Revue P11 — audit final (L8) et revue indépendante de L1

Relecteur : architecte (Opus), n'a écrit aucun des lots L1-L4. Date : 2026-11-19. Spec : `docs/specs/11-polish.md` § 10.
Commits relus : L1 `fae7a72` + `d22d82b`, L2 `615dadc`, L3 `b957c17`, L4 `61d247e`, L5 `264616b`, L6 `cac337e` + `2170aaa`. **L7 (MSIX) partiel** : paquet non signé produit et dépaqueté (non relu par cette revue) ; signature, éditeur et certificat de diffusion = décision utilisateur ; voir § 5.

Bilan : **0 bloquant, 0 majeur, 4 mineurs** (L1) ; audit : 1 défaut documentaire corrigé (DxfExport sans `source`), reclassements de parité détaillés au § 2.

---

## 1. Résumé de l'audit

| Contrôle | Résultat | Preuve |
|---|---|---|
| Build | `dotnet build LammeCAD.slnx -warnaserror` : 0 avertissement, 0 erreur | exécuté à la fin du lot |
| Tests (un projet à la fois, sans collecteur) | Domain 1 064, Application 389, Infrastructure 232, Cli 50, Rendering 61, UI 152 = **1 948 verts** | `dotnet test` par projet |
| `TODO`, `NotImplementedException` | **0** dans `*.cs`, `*.xaml`, `*.csproj`, `*.props`, `*.ps1`, `*.py` | recherche sur tout le dépôt |
| Données factices | articles `DEMO-` (342) signalés à l'ouverture | `ReportsUiTests.First_start_proposes_the_demo_catalog_once_and_shows_the_fictitious_data_notice` |
| G1 parité | test automatisé vert | `AuditTests.G1_parity_rows_are_consistent_with_the_tests_and_the_registry`, `AuditTests.G1_parity_matrix_names_no_proprietary_product_or_format` |
| G2 couches | test automatisé vert (références de projets + `LammeCAD.*` dans les sources + `using` techniques interdits dans Domain/Application) | `AuditTests.G2_layers_only_depend_downwards_in_project_references_and_source` |
| Tables normatives | toutes portent une source et « À VALIDER » | `AuditTests.Normative_tables_carry_a_source_and_the_validation_warning` (Calc/Tables ×4, Selectivity, CableCheck, TagSettings, BuiltInAdapters, DxfExport) |
| Écriture atomique | couverte | `ProjectStoreTests.Failure_during_write_leaves_original_intact_and_removes_temp`, `ReviewP0RegressionTests.M7_failed_replace_that_moved_the_target_away_never_loses_both_versions`, `ReviewP0RegressionTests.M7_when_replacement_cannot_be_moved_the_previous_version_is_restored`, `ReviewP10DxfListTests.M6_atomic_writers_write_complete_content_and_leave_no_temporary_file`, `ArticlesAndReportExportTests.Pdf_export_writes_a_pdf_atomically`, `PowerExportTests.Pdf_is_written_atomically_and_is_a_pdf_with_many_pages_for_many_circuits`, `VerificationExportTests.Pdf_and_json_are_written_atomically_and_json_is_the_check_format` |
| Fichier corrompu / `integrity_check` | couvert | `ProjectStoreTests.Truncated_file_throws_ProjectCorrupted`, `ProjectStoreTests.Garbage_file_throws_ProjectCorrupted`, `ReviewP0RegressionTests.M4_*`, `ReviewP0RegressionTests.M9_null_symbol_row_is_reported_as_corruption`, `LibraryTests.Corrupted_library_throws` |
| Couverture (coverlet.collector 6.0.2, MIT) | Domain **93,99 %** lignes / 83,71 % branches (cible > 90 % : atteinte) ; Application **92,79 %** lignes / 82,06 % branches (cible > 80 % : atteinte) | voir § 3 |
| Stabilité | Rendering : 6 exécutions vertes sur 6 (3 seules, 3 sous charge), échec isolé L1 non reproduit ; UI : `ThemeTests.C1_*` instable (1/7) | voir § 4 |

## 2. Revue de parité (`docs/PARITY.md`)

Règles désormais **vérifiées par test** (G1) et écrites en tête de la matrice : `fait` cite au moins un test existant et son id est au registre ; `partiel` écrit sa lacune et son id est au registre (ou « (hors registre …) » si la fonction existe sans commande) ; `à faire` commence par « hors v1 » ou « report » (renvoi `PROGRESS.md`) et son id n'est **pas** au registre ; tout test cité existe (classe et méthode) ; aucun nom de produit ni format propriétaire.

État : **51 fait, 51 partiel, 80 à faire** (182 lignes de commandes ; les « 212 lignes » de la spec comptaient les tables de raccourcis et les en-têtes).

Reclassements (lignes signalées par L6 en priorité) :

| Ligne | Avant | Après | Motif |
|---|---|---|---|
| `view.pan` | partiel, id fictif | partiel, « (hors registre ; `view.pan` non créé) » | geste du canevas sans commande ; cache L1 non branché dans `FolioCanvas` |
| `file.recent.list` | partiel, id fictif | partiel, hors registre | menu Fichier + Jump List, sans commande ; tests `FileTests.Recent_projects_…`, `ThemeAndShortcutTests.AppSettings_recent_list_…` |
| `symbol.library.browse` | partiel, id fictif | partiel, hors registre | panneau Bibliothèque, sans commande dédiée |
| `layout.bom.sync` | partiel | **à faire** (report P8) | seule la liste « À placer » existe : pas de synchronisation |
| `report.export.excel` / `.csv` | fait, id fictif | fait, id `report.export` (.xlsx / .csv) | une seule commande, format par extension |
| `wire.number.auto`, `tag.auto` | fait sans test | fait, `TaggingUiTests.*` cités | — |
| `window.palette.open` | à faire | **fait**, id `tools.command-palette` | la palette existe depuis P0 (Ctrl+Maj+P), testée |
| `file.autosave.toggle` | à faire | à faire (hors v1), précisé | l'enregistrement automatique existe sans bascule |
| 15 lignes `partiel` à id générique (`component.search`, `cable.create`, `report.cable.list`, `calc.*`, …) | id absent du registre | id réel en tête (`window.data.explorer`, `cable.new`, `report.run`, `power.calc`, …), id générique entre parenthèses | id cité vérifiable |
| 15 lignes `partiel` sans lacune (`file.new/open/save/save.as`, `edit.*`, `view.zoom.*`, `symbol.insert`, `draw.*`, `env.shortcuts.config`) | vide | lacune + tests cités | ex. zoom : commandes exécutées en test sans assertion sur la caméra |
| `draw.text` | citait `MainViewModelTests` (classe inexistante) | `DrawToolTests`, `EditingTests` | citation cassée |
| 80 lignes `à faire` | non classées | « hors v1 » ou « report (PROGRESS.md Pn) » | `layout.zone.create`, `layout.auto.arrange`, `layout.clearance.check` (P8), `project.repair` (P9), `env.update.check` (P11/L7), `help.log.open` (P11/L6) = report ; le reste = hors v1 |

Table « Raccourcis par défaut » : marquée comme table d'objectif (plusieurs commandes citées sont `à faire`) avec renvoi au fichier généré `docs/user/fr/raccourcis.md`.
Commandes P11 : `env.language.set` (partiel, test cité), `view.theme.toggle` / `env.theme.set` (partiel), `help.*` (2 fait, 2 partiel, 5 à faire) : à jour.

## 3. Couverture

`coverlet.collector` 6.0.2 (MIT, nuspec vérifié) ajouté à `Directory.Packages.props` et aux seuls projets `LammeCAD.Domain.Tests` et `LammeCAD.Application.Tests` ; licence ajoutée à `LicensesDoc.Known` et `docs/user/fr/licences.md` régénéré (E2 vert). **Aucune exclusion** (`ExcludeFromCodeCoverage` absent du code, pas de `runsettings`).
Mesure (`dotnet test --collect:"XPlat Code Coverage"`, Debug) :

| Assemblage | Projet de test | Lignes | Branches |
|---|---|---|---|
| LammeCAD.Domain | Domain.Tests | 93,99 % (9 294 / 9 888) | 83,71 % |
| LammeCAD.Application | Application.Tests | 92,79 % | 82,06 % |

Les cibles portent sur les lignes ; les branches ne sont pas ciblées par CLAUDE.md. Mesure faite par projet de test seul (Domain n'est pas crédité des tests Application). Infrastructure, Rendering, UI : non mesurés (aucune cible fixée).
Effet de bord : sous instrumentation, 3 tests de performance Domain à seuil fixe échouent (`QuadTreeTests.Performance_25000_items_query_is_fast`, `ReportPerformanceTests.Reports_navigation_and_bom_on_5000_symbols_under_300_ms`, `LayoutPerformanceTests.Performance_on_2000_elements_on_one_face`) ; ils passent sans collecteur. C'est l'écart P4 connu (« seuils de perf fixes des tests Domain fragiles sous forte charge ») ; la mesure de couverture n'est pas affectée (le code est exécuté).

## 4. Stabilité de `LammeCAD.Rendering.Tests`

6 exécutions, 61/61 vertes à chaque fois : 3 seules, 3 en parallèle de `LammeCAD.Domain.Tests` (charge CPU). L'échec isolé observé en L1 **n'est pas reproduit** et n'a pas été consigné (nom du test perdu). Analyse des assertions dépendantes de la machine :
- `FolioRasterCacheTests.A3_A4_pan_cost_and_full_render_cost_on_the_worst_case` : `fullMs ≤ 1,1 × directMs` compare deux médianes de 11 d'environ 100 ms ; mesuré 0,97 à 1,003 (marge 10 %) — **suspect principal** : sous charge transitoire, une médiane peut dériver de plus de 10 % ; `panMs ≤ 40 ms` et `≤ 25 % du complet` ont une marge large (9,8 ms).
- `RenderTests` (pire cas, budgets 650/400 ms, médiane de 11) : marge ×4 à ×6.
- A1 et images de référence : déterministes (graine fixe, rendu raster), non instables par nature.
Suite : si l'échec revient, le journal `trx` donnera le nom ; ne pas élargir la marge A4 sans mesure (écart ouvert, mineur).

**Autre test instable trouvé (UI.Tests)** : `ThemeTests.C1_Chrome_text_contrast_from_the_xaml_dictionaries` (3 cas Dark/Light/HighContrast) a échoué **une fois sur 7** exécutions complètes de `LammeCAD.UI.Tests` (en 1 à 7 ms, donc au chargement du dictionnaire, pas sur un ratio) ; vert seul et dans les 6 autres exécutions. Message non capturé (exécution sans `trx`). Cause probable : chargement `pack://application` sur un fil STA éphémère alors que l'objet `System.Windows.Application` créé par `EnsurePackScheme` appartient à un autre fil STA déjà terminé, ou création concurrente par une autre classe exécutée en parallèle (xUnit). Non corrigé (correction sans message = conjecture) ; suite : exécuter avec `--logger trx` jusqu'à reproduction, puis charger les dictionnaires sur un seul fil STA partagé. Écart ouvert, mineur.

## 5. Écarts restants (non bloquants)

1. **L7 MSIX partiel** : paquet de développement non signé et non installé (`packaging/msix/`) ; `Publisher` non de confiance, aucune signature (F4 non fait), aucune installation ; éditeur et certificat de diffusion = décision utilisateur. `env.update.check` reste report.
2. Cache raster L1 **non consommé par l'UI** (`FolioCanvas`) : aucun gain visible pour l'utilisateur tant que l'intégration n'est pas faite (hors lot L1, PROGRESS P11).
3. Fenêtres WPF, gestes souris, Narrateur, impression physique : jamais exercés à l'écran (session sans écran) ; la logique est testée par doublures.
4. Messages Domain/Application en français seulement (ADR-0013) ; de/es et doc anglaise reportées.
5. Seuils de performance fixes (Domain, A4) sensibles à la charge (§ 3, § 4).
8. `ThemeTests.C1_*` instable (1 échec sur 7 exécutions complètes, § 4).
6. Aucun calcul n'est conforme à une norme ; tables « À VALIDER » ; glossaire fr/en à relire par un électricien/BE.
7. Licence de LammeCAD lui-même non définie ; QuestPDF Community à vérifier avant diffusion commerciale.

---

## 6. Revue indépendante de L1 [CRITIQUE : rendu partagé écran/papier]

Périmètre : `src/LammeCAD.Rendering/FolioRasterCache.cs`, `Camera.cs` (translation au 1/256 px), `SceneRenderer.RenderRegions/RenderOverlay`, `QuadTree.Query(IReadOnlyList<Rect2>)`, `SceneIndex`, `tests/LammeCAD.Rendering.Tests/FolioRasterCacheTests.cs`, ADR-0015.

### Vérifié et trouvé correct
- **Clé d'invalidation** : révision du document (monotone à l'annulation/rétablissement, `DocumentTests`), zoom exact, thème (égalité de valeur), taille, tous les champs de `RenderOptions` (7 drapeaux + 3 références de résultats + contexte et rapport d'implantation si le folio a des vues), catalogue par référence. Aucun champ de `RenderOptions` n'échappe à l'empreinte.
- **`Decide`** : différence de deux `float` calculée en `double` (exacte) ; décalage retenu seulement s'il est entier et < taille ; sinon rendu complet (repli sûr). Testé (`Decide_shifts_only_whole_pixel_translations_that_keep_part_of_the_image`).
- **`Shift`** : copie en place ligne par ligne, ordre de parcours selon le signe de `dy`, chevauchement horizontal géré par `Span.CopyTo` (sémantique memmove) ; bornes `x0/x1/y0/y1` correctes pour les quatre signes.
- **Bandes** : `Uncovered` rend des rectangles disjoints couvrant exactement la zone découverte (verticale pleine hauteur + horizontale sur le reste).
- **Échec en cours de rendu** : l'entrée est libérée (`Release`), jamais réutilisée à moitié rendue.
- **Rendu complet dans une image existante** : `SceneRenderer` efface le fond (`canvas.Clear`) ; pas de reste de l'image précédente.
- **Caméra** : translation recalculée depuis `Origin` à chaque pan (`d22d82b`), pas d'accumulation ; au-delà de 2^16 px de translation ou sur une frontière d'arrondi, la différence n'est plus entière → rendu complet (perte de performance seulement, jamais d'image fausse).
- **`PreviewTransform`** : formule (v' = v·s + (O − O')·z') vérifiée à la main ; nulle si autre chose que le zoom a changé.
- **Couches** : Rendering → Application/Domain seulement (G2).

### Mineurs
- **m1 (corrigé)** : le commentaire de classe annonçait encore l'invariant A1 « pixel pour pixel » et `Render` « équivalent pixel pour pixel », contraires à l'ADR-0015 amendée ; commentaires alignés sur les bornes du test (0,15 %, 8 px > 32, 300 px dans les bandes).
- **m2** : `Shift` écrit les pixels par `GetPixelSpan` sans `SKBitmap.NotifyPixelsChanged()`. Sans effet en raster logiciel (pas de cache par identifiant de génération) ; à corriger avant tout rendu GPU (`SKGLElement`, report) où une texture mise en cache par génération serait périmée.
- **m3** : `MakeKey` parcourt les entités du folio (`OfType<LayoutView>().Any()`) à chaque image, y compris au pan : O(n) par image, coût faible mesuré (pan ≈ 9,8 ms au total) mais évitable (drapeau mis en cache par révision).
- **m4** : `PROGRESS.md` (ligne P11) citait les bornes A1 d'avant `d22d82b` (0,2 % / 0,01 %) ; corrigé avec ce lot.

### Suites données
| Point | Suite |
|---|---|
| m1 | commentaires corrigés dans `FolioRasterCache.cs` (aucun changement de code) |
| m2 | report avec le rendu GPU (spec 11 § 2) ; noté ici |
| m3 | non corrigé (gain non mesurable dans le budget actuel) ; à reprendre lors du branchement dans `FolioCanvas` |
| m4 | `PROGRESS.md` corrigé |
| Instabilité L1 | non reproduite en 6 exécutions ; suspect A4 (marge 10 %) documenté § 4 |
| Audit | `DxfExport` : table ACI sans `source` → commentaire `source :` ajouté ; test des tables normatives ajouté |
