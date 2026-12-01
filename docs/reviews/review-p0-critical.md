# Revue P0 — modules [CRITIQUE] (document, undo/redo, persistance)

**Relecteur** : agent `reviewer` (indépendant, n'a écrit aucun des modules relus) · **Date** : 2026-11-11
**Périmètre** : `src/LammeCAD.Application/Documents/*`, `src/LammeCAD.Domain/ValueCollections.cs`, `src/LammeCAD.Domain/Entities/Entities.cs` (+ `EntityEdit.cs`), `src/LammeCAD.Infrastructure/{Persistence,Libraries,Recovery,Locking,Settings}/*`. Référentiel : `CLAUDE.md`, ADR-0001 à 0003.

**Tests existants** : Domain 20/20, Application 12/12, Infrastructure 30/30 réussis.
**Sondes de revue** : `artifacts/review-tmp/ReviewProbe/` (projet xUnit jetable, 30 tests ; chaque `Bug_*` **réussit tant que le défaut est présent**, chaque `Ok_*` vérifie un comportement correct). Lancement : `dotnet test artifacts/review-tmp/ReviewProbe`.

Synthèse : **1 bloquant · 9 majeurs · 12 mineurs**.

---

## BLOQUANT

### B1. Coordonnées / cotes non finies (NaN, ±Infini) acceptées → projet définitivement impossible à enregistrer
- **Où** : `ProjectDocument.cs:164-196` (`Validate` ne contrôle aucune valeur finie ; `Folio` : `f.Width <= 0` est faux pour NaN, ligne 193) ; `Entities.cs:151` (`NumberHandling = Strict` → `JsonSerializer` lève `ArgumentException` sur NaN/Infini) ; chemin d'entrée réel : `src/LammeCAD.UI/ViewModels/PanelViewModels.cs:146,151` (`double.Parse("1e999")` = +Infini, `"NaN"` accepté).
- **Scénario** : dans le panneau Propriétés, saisir `1e999` comme hauteur d'un texte (ou `NaN` dans une position). La transaction est validée. Ensuite *toute* sauvegarde échoue (`ProjectStore.Save` → `ArgumentException`, message « Échec de l'enregistrement ») et chaque tick d'autosave lève une exception non filtrée (`MainViewModel.Commands.cs:293` ne capture que `IOException`/`UnauthorizedAccessException`) → boîte d'erreur globale répétée. L'utilisateur ne sait pas quelle entité est fautive ; s'il ferme, tout le travail depuis la dernière sauvegarde est perdu. Reproduit : `Bug_NaNCoordinateAccepted_ThenSaveImpossible`, `Bug_InfinityInWire_PassesValidation`.
- **Correction** : dans `Validate` (point unique par lequel passent `Add`/`Update`), rejeter toute valeur non finie : `Points`, `Position`, `Radius`, `StartAngle`, `SweepAngle`, `Height`, `Angle`, `Stroke.Width`, `Folio.Width/Height/GridSpacing` (`double.IsFinite`). Écrire `Folio` en `!(f.Width > 0)` pour attraper NaN. Le même contrôle s'appliquera à l'ouverture (voir M3).

---

## MAJEURS

### M1. Transactions imbriquées : une transaction enfant survit à son parent et modifie le document hors historique
- **Où** : `ProjectDocument.cs:83-88` (`Begin` : `_active` ne pointe que sur la racine), `208-215`, `219-222` (`Check` ignore l'état du parent), `286-297` (`Rollback` enfant après fin du parent).
- **Scénarios** (reproduits) :
  1. `outer = Begin; inner = Begin; outer.Add(a); inner.Add(b); outer.Commit(); inner.Dispose();` → l'étape d'annulation contient `b` mais `b` a été retiré du document ; `Undo(); Redo();` le ressuscite : l'invariant ADR-0003 « undo;redo ≡ état après » est violé (`Bug_InnerTransactionDisposedAfterOuterCommit_DesyncsDocumentAndHistory`). C'est précisément l'ordre de libération de deux `using var` dans une même portée si le parent est validé explicitement.
  2. Après le commit du parent, `inner.Add(x)` est toujours accepté : `x` entre dans le document sans jamais être annulable (`Bug_InnerTransactionUsedAfterRootCommit_MutatesOutsideHistory`).
  3. Opérations entrelacées : `inner = Begin; outer.Add(a); inner.Rollback();` annule aussi `a` (suppression par index `_start`), alors que `outer` le croit ajouté.
- **Correction** : faire de `_active` la transaction **la plus interne** (pile) ; n'autoriser `Add/Update/Remove/Commit` que sur `_doc._active == this` ; `Commit`/`Rollback` d'un enfant rend la main au parent ; `Commit`/`Rollback` d'un parent dont un enfant est ouvert lève `InvalidOperationException` (ou annule l'enfant d'abord) ; `Check()` vérifie aussi que la racine n'est pas terminée.

### M2. `UndoLimit` : après éviction, le document se déclare « enregistré » alors qu'il diffère du fichier
- **Où** : `ProjectDocument.cs:34` (`TopId` = `Guid.Empty` quand la pile est vide), `37`, `100`.
- **Scénario** : `UndoLimit = 2` ; ouvrir un projet ; 3 modifications ; 2 annulations → pile vide → `IsDirty == false` alors que la 1re modification est toujours appliquée. Fermeture sans invite → perte silencieuse (`Bug_UndoLimitEviction_ReportsCleanWhileContentDiffers`). Latent aujourd'hui (aucun appelant ne fixe `UndoLimit`), mais la propriété est publique. De plus, abaisser `UndoLimit` n'évince qu'un seul élément par commit (`if` au lieu de `while`).
- **Correction** : champ `_baseId` (initialisé à `Guid.Empty`, remis à zéro par `Load`) ; à l'éviction `_baseId = _undo[0].Id` ; `TopId => _undo.Count == 0 ? _baseId : _undo[^1].Id` ; `while (_undo.Count > Math.Max(0, UndoLimit)) …`.

### M3. Aucune validation du domaine à l'ouverture (fichier corrompu ou malveillant)
- **Où** : `ProjectDocument.cs:70-78` (`Load` → `SetRaw` sans contrôle) ; `ProjectStore.cs:181-218`.
- **Scénario** (reproduit, `Bug_OpenDoesNotValidateDomainInvariants_OrphanAndInvalidShapeLoad`, `Bug_DuplicateRowsSameId_SilentlyMerged`) : un `.vcad` modifié contenant un `TextItem` dont `FolioId` n'existe pas, une `GraphicShape` Line à 0 point, ou deux lignes de même `id` (table sans clé primaire) s'ouvre sans erreur. Conséquences : l'entité orpheline ne peut plus être modifiée (`Validate` lève « folio inconnu ») ; une forme sans point ou un fil non orthogonal arrivent au rendu/au moteur de potentiels (invariant ADR-0002 n°4 violé) ; le doublon est avalé alors que `entity_count` concorde. Idem pour plusieurs `ProjectInfo`, `ComponentId` pendant, NaN impossible en JSON strict mais valeurs ≤ 0.
- **Correction** : dans `Load` (partagé par ouverture et récupération), refuser les `id` en double et valider chaque entité avec les règles de `Validate` (folios et composants d'abord, puis le reste) ; lever une exception dédiée que `ProjectStore` convertit en `ProjectCorruptedException` (ou proposer un mode « réparer » qui écarte les entités invalides en le signalant). Dans `ProjectStore.Read`, contrôler l'unicité des `id` lus.

### M4. Exceptions brutes non converties en `ProjectCorruptedException` à l'ouverture
- **Où** : `Entities.cs:18,20` (`EntityId.Parse(r.GetString()!)` : JSON `null` → `ArgumentNullException`) ; `ProjectStore.cs:197-212` (`GetString` sur colonne NULL → `InvalidCastException`/`InvalidOperationException`, filtre limité à `JsonException|NotSupportedException|FormatException`) ; `ProjectStore.cs:23-47` (migration v0 : `JsonDocument.Parse` → `JsonException` non convertie) ; `ProjectStore.cs:157` (seule `SqliteException` est convertie).
- **Scénario** (reproduits : `Bug_NullGuidInJson_Leaks`, `Bug_NullJsonColumn_Leaks`, `Bug_MigrationV0_MalformedJson_LeaksJsonException`) : `"FolioId":null` dans un JSON d'entité ; colonne `json` NULL dans une table recréée sans `NOT NULL` ; fichier v0 avec un JSON tronqué. L'appelant qui attend `ProjectCorruptedException` (contrat documenté) reçoit une autre exception ; tout appelant plus strict que `MainViewModel.Open` (ex. CLI, récupération, import) plante.
- **Correction** : `EntityIdConverter.Read` : `Guid.TryParse` sinon `throw new JsonException(...)` ; dans `ReadEntities`, un unique `catch (Exception ex) when (ex is not (ProjectCorruptedException or UnsupportedVersionException or FileNotFoundException or OutOfMemoryException))` → `ProjectCorruptedException`.

### M5. Supprimer puis recréer la même entité dans une transaction est fusionné en « mise à jour » de type ou de folio → index spatial corrompu
- **Où** : `ProjectDocument.cs:107-117` (`Coalesce`) ; règles contournées : `237` (type) et `170` (folio). Le message de la ligne 170 recommande justement « supprimer puis recréer ».
- **Scénario** (reproduits : `Bug_RemoveThenAddSameIdDifferentType_CoalescesToTypeChange`, `Bug_RemoveThenAddSameId_OtherFolio_CoalescesToFolioChange`) : `tx.Remove(t.Id); tx.Add(t with { FolioId = f2 }); tx.Commit();` → un seul `EntityChange(Before: folio F1, After: folio F2)`. `SceneIndex.OnChanged` (`src/LammeCAD.Application/Scene/SceneIndex.cs:72-74`) fait `Put(fe)` dans l'arbre de F2 sans retirer de F1 : entité fantôme sélectionnable sur F1. Même chose à l'annulation (sens inverse).
- **Correction** : dans `Coalesce`, si `Before` et `After` sont non nuls et que le type ou le `FolioId` diffère, émettre deux changements (`Before→null`, puis `null→After`) ; l'annulation reste exacte puisque `SetRaw` est appliqué dans l'ordre inverse.

### M6. Enregistrer pendant une transaction ouverte marque comme « enregistré » un état qui n'existera plus
- **Où** : `ProjectStore.cs:73-77` ; `ProjectDocument.cs:39` (`MarkSaved` sans contrôle de `_active`).
- **Scénario** (reproduit, `Bug_SaveDuringOpenTransaction_ThenRollback_FileHasPhantomButDocClean`) : une transaction est ouverte (outil interactif, boîte modale qui pompe les messages et laisse passer le `DispatcherTimer` d'autosave ou un Ctrl+S) ; `Save` écrit l'entité non validée et fixe `_savedTop` ; la transaction est annulée → `IsDirty == false` mais le fichier contient l'entité fantôme ; fermeture sans invite.
- **Correction** : exposer `ProjectDocument.InTransaction` ; `MarkSaved` lève si `_active != null` ; `ProjectStore.Save` et `AutosaveManager.Write` refusent (ou reportent) pendant une transaction.

### M7. Remplacement de fichier : le temporaire est supprimé même si la cible a disparu
- **Où** : `SqliteFile.cs:75-82` (`File.Replace(tmp, full, null)` puis suppression inconditionnelle de `tmp` dans `finally`) ; même schéma dans `AppSettings.cs:35-37`.
- **Scénario** : documentation Win32 de `ReplaceFile` : en cas d'`ERROR_UNABLE_TO_MOVE_REPLACEMENT` **sans fichier de sauvegarde**, « le fichier remplacé n'existe plus et le fichier de remplacement garde son nom d'origine ». Le `finally` supprime alors ce temporaire : **l'original et la nouvelle version sont perdus**. Non reproduit ici (les cas testés — temporaire tenu ouvert par un antivirus simulé avec `FileShare.Read`/`ReadWrite`/`ReadWrite|Delete` — échouent proprement, cible intacte : `Probe_ReplaceWhileTempHeldOpen`), mais le chemin d'échec existe et n'est pas gardé.
- **Correction** : dans le `finally`, ne supprimer `tmp` que si `File.Exists(full)` ; sinon tenter `File.Move(tmp, full)` puis, en dernier recours, laisser le temporaire et le signaler dans l'exception. Alternative plus simple : `File.Move(tmp, full, overwrite: true)` (MoveFileEx `REPLACE_EXISTING`, atomique sur un même volume NTFS). Ajouter quelques tentatives espacées (100–300 ms) sur `IOException` de partage (antivirus/indexeur).

### M8. Copies de récupération partagées entre documents/instances, et supprimables par une autre instance
- **Où** : `AutosaveManager.cs:22-27` (clé fixe `"untitled"`), `46-63` (`FindRecoverable` ne vérifie pas si le projet est encore ouvert) ; usage `MainViewModel.Commands.cs:302-309`.
- **Scénarios** : (a) deux instances avec chacune un projet non enregistré écrivent le même fichier `….autosave.vcad` (reproduit : `Bug_TwoUntitledDocuments_ShareOneAutosaveFile`) ; après un plantage, une seule copie survit. (b) L'instance B démarre pendant que A édite le projet X : B propose de « restaurer » la copie vivante de A ; si l'utilisateur refuse, `Discard(src)` **supprime la copie de récupération de A**, qui n'est plus protégée jusqu'au prochain tick.
- **Correction** : nom de fichier par document (GUID de session + pid stocké en méta) pour les projets sans fichier ; dans `FindRecoverable`, ignorer les entrées dont le projet source est verrouillé (`ProjectFileLock.TryAcquire` échoue) ou dont le processus propriétaire est vivant ; ou plus simple : verrou exclusif sur un fichier `.autosave.lock` tenu par l'instance propriétaire.

### M9. Bibliothèque `.vlib` lue sans validation : symbole `null`, clés en double, symboles invalides
- **Où** : `SymbolLibraryStore.cs:95-96` (`Deserialize<…>(…)!`, seule `JsonException` capturée), `111` (`ToDictionary`).
- **Scénario** (reproduit, `Bug_VlibNullSymbol_NullReference`) : une ligne `json = 'null'` donne un élément `null` dans la liste ; `new SqliteSymbolCatalog(path)` lève `NullReferenceException`. Une table `symbols` sans clé primaire avec deux lignes de même clé lève `ArgumentException` ; un symbole géométriquement invalide (jamais repassé par `SymbolValidator`) atteint le rendu et le moteur de potentiels. Un `.vlib` échangé entre utilisateurs est une entrée non fiable.
- **Correction** : rejeter `null` ; capturer aussi `NotSupportedException` ; appeler `SymbolValidator.ValidateLibrary(list)` dans `ReadAll` et lever `LibraryValidationException`/`ProjectCorruptedException` ; vérifier `count` de `meta`.

---

## MINEURS

| # | Où | Scénario | Correction |
|---|---|---|---|
| m1 | `ProjectDocument.cs:126-129`, `138-141` | Un abonné de `Changed` qui ouvre et valide une transaction pendant la notification d'un `Undo` vide la pile de rétablissement qui vient d'être remplie (`Bug_ChangedHandlerCommittingDuringUndo_ClearsRedo`). | Drapeau `_notifying` : `Begin` lève pendant une notification (ou file d'attente post-notification). |
| m2 | `ProjectDocument.cs:103,129,141` | Un abonné qui lève interrompt la diffusion multicast : les abonnés suivants (index, potentiels) ne sont pas mis à jour, l'état document est pourtant déjà changé. | Parcourir `GetInvocationList()`, appeler chaque abonné, relancer une `AggregateException` à la fin. |
| m3 | `ProjectDocument.cs:32` | `UndoHistory => _undo` : un appelant peut caster en `List<ChangeSet>` et modifier l'historique. | `_undo.AsReadOnly()` (mis en cache). |
| m4 | `ProjectDocument.cs:256`, `272` | `Remove(Component)` parcourt toutes les entités : supprimer k composants = O(k·n) (5 000 composants × 100 000 entités ≈ 5·10⁸ tests). | Index inverse `ComponentId → SymbolInstance` maintenu par `SetRaw`. |
| m5 | `Entities.cs:106` | `"SymbolKey": null` passe le contrôle `required` de System.Text.Json (`Probe_SymbolKeyNull_Accepted`) → `NullReferenceException` plus loin. | Couvert par la validation à l'ouverture (M3) : `SymbolKey` non vide. |
| m6 | `ValueCollections.cs:130` | `{"x": null}` dans des attributs produit une valeur `null` dans un `ValueMap` déclaré non nullable (`Probe_ValueMapNullValue_RoundTrip`). | Rejeter (`JsonException`) ou convertir en `""` à la lecture. |
| m7 | `ProjectStore.cs:42-47` | La migration v0→v1 parse chaque JSON sans la limite de 16 Mo appliquée par `Read`. | Appliquer `length(CAST(json AS BLOB))` comme dans `Read`. |
| m8 | `ProjectStore.cs:158` | Seul le fichier de migration temporaire est supprimé ; `-journal`/`-wal` éventuels restent dans `%TEMP%`. | Supprimer aussi `temp + "-journal"`, `"-wal"`, `"-shm"`. |
| m9 | `ProjectStore.cs:181-197`, `SymbolLibraryStore.cs:85-91` | Fichier SQLite non fiable : `entities`/`symbols` peuvent être des **vues** (CTE récursive → blocage à l'ouverture) ; triggers exécutés pendant la migration. | Vérifier `sqlite_master.type='table'` pour `entities`, `meta`, `symbols` ; `PRAGMA trusted_schema=OFF` à la connexion. |
| m10 | `AutosaveManager.cs:60`, `ProjectStore.cs:132` | Une valeur `meta` NULL → `InvalidCastException` non capturée → `FindRecoverable` lève au démarrage (`MainViewModel.Startup`). `ReadMeta` ne fait ni contrôle d'intégrité ni contrôle de format. | `r.IsDBNull` → ignorer ; élargir le filtre ; vérifier `format`. Côté UI, `AutosaveNow` doit aussi capturer `SqliteException` (disque plein) et `ArgumentException`. |
| m11 | `AppSettings.cs:35-37` | Nom de temporaire fixe `settings.json.tmp` : deux instances qui enregistrent simultanément se marchent dessus (`FileNotFoundException` dans `File.Replace`) ; temporaire laissé en cas d'échec ; entrées `null` possibles dans `RecentProjects`. | Temporaire unique (`Guid`) + suppression en `finally` ; filtrer les `null`/vides au chargement. |
| m12 | `ProjectFileLock.cs:31-32` | Projet dans un dossier en lecture seule (partage, clé USB protégée) : `UnauthorizedAccessException` → `null` → l'interface affiche « déjà ouvert (autre instance) », impossible d'ouvrir même en lecture. `ImportJsonFiles` (`SymbolLibraryStore.cs:36`) ne capture pas `UnauthorizedAccessException` et lit des fichiers sans taille maximale. | Distinguer « verrouillé » et « non verrouillable » (résultat à trois états) et proposer l'ouverture en lecture seule ; capturer `UnauthorizedAccessException` et plafonner la taille lue. |

---

## Vérifié et trouvé correct

- **Undo/redo aléatoire** : 50 séquences × 30 transactions (ajout, mise à jour, suppression, suppression+recréation, ~20 % de rollback par `Dispose`) puis annulation complète → état initial exact, `IsDirty == false`, index par folio cohérent (`Ok_RandomOpsThenUndoAll_RestoresInitial`).
- **Rollback** d'une transaction racine : restauration exacte dans l'ordre inverse, aucun `ChangeSet` empilé, aucun `Changed` émis ; `Dispose` après `Commit` est sans effet ; `Commit` après `Rollback` lève.
- **Exception dans `Add`/`Update`** : validation avant écriture, pas d'état partiel ; `Update<T>` dont la fonction lève ne modifie rien ; `using` annule le reste de la transaction.
- **Coalesce** : ajout puis suppression = rien ; A→B→A = rien ; pas de `ChangeSet` vide empilé ; ordre de première apparition conservé ; chaque id une seule fois, donc l'application `SetRaw` est indépendante de l'ordre.
- **IsDirty** par identifiant de `ChangeSet` : revenir par annulation à l'état enregistré le remet à faux ; une nouvelle transaction après annulation rend l'état enregistré inaccessible (dirty permanent) — correct.
- **`Changed`** : jamais émis pendant une transaction ; `Effective` exprimé dans le sens de l'effet (inverse pour l'annulation).
- **`EntitiesOf`** : supprimer en itérant ne lève pas (le `HashSet` n'invalide pas l'énumération sur `Remove`) (`Ok_EntitiesOfIsLiveView_RemovingWhileIterating`).
- **Égalité structurelle** : `ValueList`/`ValueMap` par défaut ≡ `Empty` (égalité et hash), `ValueMap` indépendante de l'ordre d'insertion, aller-retour JSON exact d'une forme sans points (`Ok_ValueCollections_DefaultEqualsEmpty`) ; `NaN` est égal à lui-même dans `EqualityComparer<double>` (pas de faux « changement »).
- **JSON polymorphe** : discriminant absent → `NotSupportedException` convertie en `ProjectCorruptedException` ; GUID invalide → `FormatException` convertie ; discriminant non placé en tête → rejet ; propriété `required` absente → rejet.
- **Culture** : aller-retour exact sous `fr-FR` (virgule décimale) y compris `0.1+0.2` et `1e-300` (`Ok_CultureCommaDecimal_RoundTrip`) ; `saved_utc` en ISO 8601 relu correctement même sous `th-TH` (calendrier bouddhiste) ; `ToLowerInvariant` pour la clé d'autosave ; entiers de méta sans séparateur.
- **SQL** : toutes les valeurs passent par paramètres (`$i`, `$j`…) ; seuls `CurrentVersion`/`v + 1` (entiers internes) sont interpolés — pas d'injection.
- **Écriture atomique** : temporaire voisin + `PRAGMA integrity_check` avant remplacement ; échec de remplacement (cible ouverte par un lecteur, temporaire tenu ouvert) → cible intacte et lisible (`Bug_SaveWhileTargetOpenByAnotherReader_Fails`, `Probe_ReplaceWhileTempHeldOpen`) ; disque plein → `SqliteException` levée avant le remplacement, cible intacte (vérifié par lecture du code, non simulé) ; `Pooling = false` libère les poignées.
- **Ouverture** : `integrity_check` avant lecture, limite 2 Go par fichier et 16 Mo par entité mesurée côté SQLite avant lecture du texte, contrôle `format` et `entity_count`, identifiant de ligne comparé à l'identifiant JSON, version future → `UnsupportedVersionException`, migrations appliquées sur une **copie** dans une transaction avec `user_version` mis à jour dans la même transaction.
- **Verrou** : `FileShare.Read` + `DeleteOnClose` → une seconde instance échoue proprement ; un `.lock` orphelin (sans poignée) n'empêche pas l'ouverture ; `ReadOwner` lit pendant que le verrou est tenu ; le verrou est un fichier distinct et ne gêne pas le remplacement du `.vcad`.
- **Autosave** : n'appelle pas `MarkSaved` ; écriture atomique ; copie proposée seulement si plus récente que la source.
- **Préférences** : fichier illisible → valeurs par défaut sans bloquer le démarrage ; récents dédoublonnés sans tenir compte de la casse et bornés à 10.

---

## Suites données (architecte, 2026-11-11)

Tests de non-régression : `tests/LammeCAD.Application.Tests/ReviewP0RegressionTests.cs`, `tests/LammeCAD.Domain.Tests/JsonRobustnessTests.cs`, `tests/LammeCAD.Infrastructure.Tests/ReviewP0RegressionTests.cs` (repris des sondes ; les sondes `Bug_*` correspondantes échouent désormais). Décisions consignées dans l'amendement d'ADR-0003.

| # | Statut | Correction |
|---|---|---|
| B1 | **Corrigé** | `ValidateCore` (partagé édition/chargement) exige `double.IsFinite` pour points, positions, rayon, angles, hauteur, épaisseur de trait, dimensions et pas de grille de folio (`!(x > 0)` attrape NaN). |
| M1 | **Corrigé** | Pile de transactions (`_active` = la plus interne) ; parent inutilisable tant qu'un enfant est ouvert ; `Commit` parent refusé, `Rollback` parent annule d'abord les enfants. |
| M2 | **Corrigé** | `_baseId` mémorisé à l'éviction ; `while` au lieu de `if`. |
| M3 | **Corrigé** | `Load` valide tout sur un document de transit (id uniques, un seul `ProjectInfo`, références, règles d'entité) puis applique ; `InvalidDataException` convertie en `ProjectCorruptedException` par `ProjectStore.Open` (message : id + type + règle). |
| M4 | **Corrigé** | `EntityIdConverter` → `JsonException` ; `ProjectStore.IsCorruption` : toute exception de lecture hors E/S disque devient `ProjectCorruptedException` (lecture, migration, `ReadMeta`). |
| M5 | **Corrigé** | `Coalesce` émet suppression + insertion si type ou folio diffèrent (vérifié avec `SceneIndex`). |
| M6 | **Corrigé** | `ProjectDocument.InTransaction` ; `MarkSaved` et `ProjectStore.Save` refusent pendant une transaction. **Écart assumé** : `AutosaveManager.Write` reste permis (il ne touche pas `IsDirty` ; lever ferait planter le minuteur de l'UI qui ne capture que `IOException`). |
| M7 | **Corrigé** | `SqliteFile.ReplaceFile` : `File.Replace` avec sauvegarde, 3 tentatives espacées, reconstitution de la cible (nouvelle version, sinon ancienne) si elle a disparu ; le temporaire n'est jamais supprimé si la cible manque après remplacement entamé. Utilisé aussi par `AppSettings`. |
| M8 | **Corrigé** | Copie « sans fichier » propre à chaque `AutosaveManager` (session) ; fichier `.owner` exclusif (`DeleteOnClose`) : copies d'une instance vivante ni proposées ni supprimées. `Discard(null)` retire aussi les orphelines sans fichier listées par `FindRecoverable` (l'UI n'a pas changé). `AutosaveManager` devient `IDisposable` (libère sans supprimer). La sonde `Bug_TwoUntitledDocuments_ShareOneAutosaveFile` utilise **un seul** gestionnaire pour deux documents : c'est le cas « une instance = un document », conservé. |
| M9 | **Corrigé** | `ReadAll` : tables réelles, `null` refusé, clé ligne = clé JSON, `count` contrôlé, taille ≤ 16 Mo, `SymbolValidator.ValidateLibrary` → `LibraryValidationException`. |
| m1 | **Corrigé** | `Begin/Undo/Redo/Load` interdits pendant la diffusion de `Changed`. |
| m2 | **Corrigé** | Diffusion abonné par abonné, exceptions relancées à la fin. |
| m3 | **Corrigé** | `UndoHistory` = `AsReadOnly()` en cache. |
| m4 | **Corrigé** | Index `ComponentId → SymbolInstance` maintenu par `SetRaw` ; API `SymbolsOf(componentId)`. |
| m5 | **Corrigé** | Par M3 (`SymbolKey` non vide, textes/calque non nuls, rotation définie). |
| m6 | **Corrigé** | `ValueMapConverter` rejette les valeurs nulles (`JsonException`). |
| m7 | **Corrigé** | Limite de 16 Mo appliquée dans la migration v0. |
| m8 | **Corrigé** | Suppression de `-journal`, `-wal`, `-shm` de la copie de migration. |
| m9 | **Corrigé** | `PRAGMA trusted_schema=OFF` à chaque connexion ; `entities`/`meta`/`symbols` doivent être des tables ; déclencheurs supprimés de la copie avant migration v0. |
| m10 | **Corrigé (partie Infrastructure)** | `ReadMeta` ignore les NULL et convertit ; `FindRecoverable` ignore aussi `IOException`. **Reporté** : capture élargie dans `AutosaveNow` (UI, hors périmètre). |
| m11 | **Corrigé** | Temporaire unique, supprimé en cas d'échec ; récents nuls/vides filtrés. |
| m12 | **Partiel** | `ImportJsonFiles` capture `UnauthorizedAccessException` et refuse > 16 Mo. **Écarté pour l'instant** : verrou à trois états + ouverture en lecture seule — change le contrat de `TryAcquire` et le flux d'ouverture de l'UI (hors périmètre) ; noté dans `docs/PROGRESS.md`. |
