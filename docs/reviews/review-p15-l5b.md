# Revue [CRITIQUE] P15 / L5-b — catalogues versionnés, retour arrière, doublons, profils, import tableur

Relecteur indépendant (n'a pas écrit le lot). Périmètre : commits `8184802` (ADR-0019, spec 16) et `15521a5` (L5-b), contre spec 16 § 4, § 8, § 9, § 11, ADR-0003/0019, CLAUDE.md. Date : 2026-11-22.

## Vérifications exécutées

- Tests ciblés (`--no-build`, binaires du commit) : Infrastructure 38/38 (CatalogVersioning, ImportMappingStore, ExampleCatalog, SqliteArticle), Domain 135/135 (Catalog, ImportMapping, ArticlePlanner, ArticleDuplicates), Application 35/35 (CatalogVersionService, ImportService), UI 9/9 (CatalogCommandsUiTests). Tous verts.
- Sonde hors dépôt (console liée aux DLL du commit) : 6 scénarios d'attaque/cohérence, résultats cités ci-dessous.
- Conformes (§ 9) : version + historique dans la même transaction `BEGIN IMMEDIATE` que les articles (`Commit`) ; échec injecté = rien d'écrit (B5) ; état attendu contrôlé dans la transaction (B4) ; rétention 200 correcte (`ORDER BY id DESC LIMIT 200`, orphelins purgés, B6) ; `.vlib` P14 ouvert sans version (B7) ; source = nom de fichier seul ; anti-formule à l'export conservée ; profils validés champ par champ (taille avant lecture, profondeur, unicité, champs du schéma) ; jeu d'exemple fictif conforme I18 ; catalogue hors `Transaction` du document (révision inchangée, testée).

## Bilan

| Sévérité | Nombre |
|---|---|
| Bloquant | 1 |
| Majeur | 1 |
| Mineur | 12 |

## Bloquant

### B-1 Le retour arrière réécrit des articles d'historique NON validés : catalogue rendu impossible à ouvrir (viole I19), données hostiles injectées
- `src/LammeCAD.Infrastructure/Articles/SqliteArticleCatalog.cs:392-411` (`ReadChanges` désérialise `before_json`/`after_json`, contrôle seulement la clé, jamais `ArticleValidator.Error`) ; `:173-184` (`Rollback` ne valide pas `plan.Upserts`) ; `:365-376` (`ReadHistory` : seul `json_valid`) ; `src/LammeCAD.Domain/Catalog/CatalogVersions.cs:70-75` (le plan reprend `chain[0].Before` tel quel).
- Scénario (reproduit) : `.vlib` partagé ou abîmé dont une ligne `catalog_history.before_json` est un JSON valide, même clé, avec `"price": -5` et `"datasheetUrl": "file:///C:/Windows/System32/calc.exe"`. Sonde : `Open` OK, `HistoryUsable = True`, plan accepté, `Rollback` écrit l'article ; en mémoire `price=-5`, URL `file:` (validateur : « prix hors [0, 1000000000] ») ; réouverture → `LibraryValidationException` : **le catalogue ne s'ouvre plus**. Seule issue : le `.bak`, écrasé au prochain import. Contredit I19 (« l'historique corrompu n'empêche jamais d'ouvrir le catalogue ») et ADR-0007 (`.vlib` non fiable, toute ligne relue est revalidée).
- Correction : dans `ReadChanges`, `ArticleValidator.Error(a) != null` pour `before`/`after` → `InvalidDataException` → `CatalogHistoryException` (`HistoryUsable = false`) ; défense en profondeur dans `Rollback` : revalider chaque `plan.Upserts` avant la transaction ; test B8-bis (JSON valide mais article invalide : prix négatif, URL non http, référence trop longue → retour refusé, catalogue toujours ouvrable).

## Majeur

### M-1 Mémoire et fichier divergent quand l'écriture est sans effet dans le fichier (deuxième instance) : `Upsert`/`Remove` mentent
- `SqliteArticleCatalog.cs:130-134`, `:206-208`, `:256`, `:280-281` (seuls les changements `applied` sont reportés dans `_d`).
- Scénario (reproduit) : instances 1 et 2 sur le même `.vlib` ; l'instance 2 écrit A = « 1 » ; l'instance 1 fait `Upsert(A = « 1 »)` : rien d'appliqué, `Upsert` **retourne** l'article « 1 » mais `i1.Find("A")` vaut toujours « 0 ». Idem `Remove` : deux utilisateurs suppriment le même doublon → l'instance 1 renvoie `true` mais garde l'article en mémoire, toujours proposé à l'affectation et en nomenclature (article absent du fichier) ; ensuite `StaleCatalogException` en boucle sur les imports et retours arrière refusés (« modifié hors de l'historique ») jusqu'à réouverture.
- Correction : dans `Commit`, recaler la mémoire sur l'état lu (`before`) pour chaque clé non appliquée. Test : les deux scénarios à deux instances.

## Mineurs

1. **Écriture sans version (devise)** — `SqliteArticleCatalog.cs:258-259` : `SetMeta("currency")` validé même si `applied.Count == 0` (sonde : devise `USD` adoptée, toujours 1 version). Contredit « aucune écriture sans version » (§ 4.3, I19) ; un retour arrière ne rétablit jamais la devise. Correction : n'adopter qu'avec au moins un changement effectif, ou journaliser la devise dans la version.
2. **Trous d'historique d'une version antérieure de LammeCAD** — `CatalogVersions.cs:65-77` : le plan ne considère que les clés touchées par l'historique ; si un poste P14 modifie le `.vlib` (tables ignorées), « Retour à la version t » produit un état différent de l'état après `t` sans avertissement. Correction : documenter dans PROGRESS/aide ; option : mémoriser `meta.count` dans chaque version et refuser si le compte courant diffère de celui de la dernière version.
3. **Écart spec : `LayoutKey` non contrôlée** — `src/LammeCAD.Domain/Catalog/ArticleDuplicates.cs:79` : `ArticleSymbolCheck.Unknown` ignore `LayoutKey` (§ 4.3 « ou `LayoutKey` »). Correction : l'ajouter ou noter l'écart dans PROGRESS.
4. **Écart spec : « case décochable » remplacée par une question Oui/Non** — `src/LammeCAD.UI/ViewModels/MainViewModel.Reports.cs` (`AssignArticle`/`CompatibleArticles`), non signalé dans PROGRESS. Correction : consigner ou implémenter la case.
5. **`Updated` du fichier JSON perdu** — `src/LammeCAD.Application/Articles/CatalogVersionService.cs:102` passe par `UpsertMany` (`SqliteArticleCatalog.cs:165`, `Updated = now`) alors que l'ancien `Import` gardait `a.Updated ?? now`. Changement de comportement non signalé. Correction : conserver ou noter.
6. **`Import(ArticleFile)` sans `.bak`** — `SqliteArticleCatalog.cs:215-230` : § 4.3 « la copie `.bak` reste faite avant chaque import » ; méthode publique encore utilisable. Correction : `Backup()` si `changed.Count > 0`.
7. **Profil avec BOM UTF-8 refusé** — `src/LammeCAD.Domain/Exchange/ImportMapping.cs:64-65` (sonde : « profil illisible : 0xEF is an invalid start of a value ») : un profil réenregistré par un éditeur Windows ou par PowerShell 5 (`Out-File -Encoding utf8`) devient illisible. Correction : retirer un BOM initial avant `CheckUniqueKeys`/`Parse` + test.
8. **`ImportMappingStore.Load` ne vérifie ni nom ni nature décodés** — `src/LammeCAD.Infrastructure/Import/ImportMappingStore.cs:68-74` : un fichier remplacé par un profil `components` est appliqué dans la fenêtre Articles (correspondance absurde silencieuse). Correction : refuser si nom plié différent du nom demandé ou `Kind` différent de la nature attendue.
9. **Historique non borné en taille** — `SqliteArticleCatalog.cs:271-272` : avant+après par article modifié ; une liste de prix de 50 000 articles réimportée chaque semaine représente environ 100 Mo par version, plusieurs Go en un an malgré 200 versions ; `ReadHistory` (`:365-377`) parcourt et passe `json_valid` sur toutes les lignes à chaque ouverture. Accepté par l'ADR mais non mesuré. Correction : consigner, plafond en octets optionnel, validation paresseuse.
10. **Bruit des doublons probables** — `ArticleDuplicates.cs:41-42` : un groupe préexistant est resignalé à chaque import modifiant un membre (simple mise à jour de prix). Conforme à la lettre ; option : ne signaler que les groupes nouveaux.
11. **Tests faibles ou tautologiques** :
    - `tests/LammeCAD.Infrastructure.Tests/CatalogVersioningTests.cs:162` (B3) : `MaxTest = 6`, 16 opérations, `System.Random` (pas de réduction), jamais au-delà de la rétention, jamais la cible `min − 1`, jamais après `Open`. Correction : au moins 50 cas, réouverture aléatoire, un cas à plus de 200 versions.
    - `tests/LammeCAD.Infrastructure.Tests/ExampleCatalogTests.cs:71-74` (B1) : « ré-exportée neutralisée » vérifié en appelant `Neutralize`/`Restore` directement, pas via un export réel. Correction : exporter et relire la cellule.
    - `tests/LammeCAD.Domain.Tests/Catalog/ImportMappingTests.cs:47` (B9) : profondeur testée 10, pas 9 ; borne exacte (8 acceptée, 9 refusée) non vérifiée.
    - B8 : seul un JSON syntaxiquement invalide est testé (voir B-1).
12. **`Create` : deux horodatages** — `SqliteArticleCatalog.cs:73-74` : `GetUtcNow()` appelé deux fois, `Versions[0].CreatedUtc` en mémoire différent du fichier. Correction : une seule lecture.

## Conclusion

Lot **non acceptable en l'état** tant que B-1 n'est pas corrigé et testé (le retour arrière écrit des données non fiables sans revalidation). M-1 à corriger dans le même commit de correction. Mineurs 1, 3, 4, 5 : au minimum une ligne d'écart dans `docs/PROGRESS.md`.

## Traité / non traité (correction)

- Traités : B-1 (+ test B8-bis), M-1 (+ test deux instances), mineurs 1 (devise), 6 (`.bak` à l'`Import`), 7 (BOM), 8 (nom ; la nature reste non contrôlée : l'API `Load` n'a pas la nature attendue), 11 (B3 : 40 cas, réouverture, cible min−1 ; borne de profondeur 7/8), 12 (un seul horodatage).
- Non traités, notés dans PROGRESS : 2, 3, 4, 5, 9, 10, et 11 (B1 via export réel ; B3 sans plus de 200 versions, couvert par B6).
