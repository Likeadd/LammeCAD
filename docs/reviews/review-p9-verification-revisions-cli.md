# Revue indépendante P9 — vérificateur, révisions, extensions, CLI

Relecteur : agent `reviewer` (n'a écrit aucun des fichiers relus). Date : 2026-11-18.
Périmètre : modules [CRITIQUE] de la spec `docs/specs/phase-9-verification-revisions-cli.md` (T6, T7, T10, T11, T13 § 7.2) et ADR-0011 :
`ProjectDocument.ValidateWhole` / `Transaction.ReplaceContent`, `RevisionService`/`RevisionLog`, `Infrastructure/Persistence/` (schéma v2, `RevisionCodec`, `OpenReadOnly`, `Save` avec journal), `Domain/Plugins/`, `Infrastructure/Plugins/`, `src/LammeCAD.Cli/**`, et leurs tests.

Tests exécutés (un à la fois, sans `dotnet clean`) : Domain 862/862, Infrastructure 148/148, Cli 39/39, Application filtré `ReplaceContent|Revision` 19/19 — tous verts.
Sondes jetables : `artifacts/review-p9/probe/` (programme console référençant des copies des DLL ; espace de travail `artifacts/review-p9/ws/`). Aucun fichier de `src/` ni `tests/` modifié.

Bilan : **0 bloquant, 4 majeurs, 9 mineurs.**

---

## Bloquant

Aucun. La restauration est atomique et en une étape, `OpenReadOnly` n'écrit pas le `.vcad` par la voie SQLite, le décodage GZip est borné par révision, aucun code d'extension n'est chargé.

---

## Majeur

### M1 — `export --out <projet>.vcad:flux.csv` écrit dans le `.vcad` (flux NTFS secondaire) : invariant 8 violé
- **Fichiers** : `src/LammeCAD.Cli/ExportCommand.cs:82-107` (`ValidateOut`), `src/LammeCAD.Infrastructure/Export/TableExport.cs:116-124` (`AtomicWrite`).
- **Cause** : `ValidateOut` contrôle l'extension de `Path.GetFullPath(outArg)` (`.csv`) et compare le chemin complet à l'entrée, mais n'interdit pas le `:` d'un flux de données alternatif. `TableExport.AtomicWrite` dérive le temporaire par `Path.ChangeExtension` → `g1b.vcad:x.<guid>.csv`, c'est-à-dire un **flux du fichier projet**.
- **Scénario reproduit** (sonde `ads`) : `lammecad export g1b.vcad --check --out g1b.vcad:x.csv` → le CSV est écrit dans un flux de `g1b.vcad`, puis `File.Move` échoue (« The parameter is incorrect »), le `finally` supprime le flux, code 4. Contenu SHA-256 inchangé mais **date de modification du `.vcad` changée** (`mtime changed=True`) ; un arrêt du processus entre l'écriture et le `finally` laisse un flux dans le projet. Même effet sur n'importe quel `.vcad`/`.vlib` (le refus d'extension est contourné) et sur un fichier existant **sans `--force`** (`File.Exists("a.csv:x")` est faux). Variante `--out g1.vcad::$DATA --force` : refusée par le système (code 4, aucun changement) — sans garantie de l'application.
- **Correction** : dans `ValidateOut`, refuser tout `:` après le préfixe de lecteur (`full.IndexOf(':', 2) >= 0`) (les préfixes de périphérique sont déjà refusés) ; ajouter un cas `"g1.vcad:x.csv"` et `"r.csv:s"` à `Forbidden_targets_exit_4_and_create_nothing` avec contrôle de la date de modification. Durcir aussi `TableExport.AtomicWrite` (temporaire construit par `Path.Combine(dir, nom + guid + ext)` et non par `ChangeExtension`).

### M2 — Aucune borne sur le nombre ni le volume des révisions à la lecture : déni de service à l'ouverture (UI) et pour `lammecad diff`
- **Fichiers** : `src/LammeCAD.Infrastructure/Persistence/ProjectStore.cs:405-415` (`Read`), `:420-439` (`ReadRows`), `:442-455` (`ToEntry` décompresse et hache chaque ligne) ; `RevisionCodec.cs:21,55` (marge de 256 Kio par charge utile).
- **Cause** : les limites 200 révisions / 1 Gio ne sont appliquées qu'à `Create` et à `Save`. À l'ouverture, toutes les lignes sont lues en mémoire puis **chacune** est décompressée en entier (`DecodeVerified`). La marge `RatioSlackBytes` autorise 256 Kio de sortie quel que soit le rapport : une charge de 283 octets se décompresse en 250 Kio (rapport 900) sans être arrêtée.
- **Scénario reproduit** (sonde `many`) : fichier v2 de **2 Mio** avec 5 000 lignes de 283 octets → `OpenProject` : 5 000 révisions acceptées (limite 200), **5,4 s et 3,7 Gio alloués** ; `lammecad diff many.vcad` : 5,3 s avant de répondre. Linéaire : un fichier forgé de 200 Mio ≈ 9 min, de 2 Go (limite acceptée) ≈ 1 h 30 de CPU, à chaque ouverture dans l'interface. Même sans forgerie, 200 révisions légitimes de 50 Mio canoniques font décompresser ~10 Gio à chaque ouverture.
- **Correction** : (1) refuser (ou marquer corrompues au-delà de la 200e) les tables de plus de `RevisionService.MaxRevisions` lignes et de plus de `MaxTotalBytes` compressés, en lisant `count(*)` et `sum(length(payload))` avant les charges utiles ; (2) budget global de décompression par ouverture (p. ex. 2 Gio) ; (3) idéalement ne vérifier l'empreinte qu'à l'emploi (`StoredRevisionContent.Load`) et, pour la CLI, uniquement pour la révision demandée ; (4) test : 5 000 lignes minuscules → ouverture < 1 s et avertissement.

### M3 — Lignes de révision au même identifiant : enregistrement impossible, suppression qui en retire deux
- **Fichiers** : `src/LammeCAD.Application/Revisions/RevisionLog.cs:61-65` (pas de contrôle d'unicité au chargement), `:102-106` (`RemoveAll`) ; `ProjectStore.cs:442-459` (`ToEntry` : id illisible ⇒ `Guid.NewGuid()` mais `row.Id` conservé) ; `ProjectStore.cs:208-210` (insertion sous clé primaire).
- **Scénario reproduit** (sonde `dup`), table `revisions` d'un `.vcad` reçu sans clé primaire :
  - deux lignes d'id identiques → le projet s'ouvre normalement, puis **tout** `Save` (même chemin ou « Enregistrer sous ») lève `SqliteException 19 UNIQUE constraint failed: revisions.id` : l'utilisateur ne peut plus enregistrer son travail, message SQLite brut ;
  - deux lignes d'id illisible (`not-a-guid`) → idem (corrompues, mais réécrites telles quelles avec le même id) ;
  - deux lignes au même GUID en casse différente → `Entries` contient deux entrées de même `Info.Id` ; `Delete` d'une seule en supprime **deux** ; `Rename` ne touche que la première.
- **Correction** : à la lecture, dédoublonner par GUID (la seconde ligne devient corrompue « identifiant en double », avec un nouvel id **et** un `row.Id` réécrit) ; à l'écriture, écrire `RevisionInfo.Id` normalisé (`"D"`) plutôt que `row.Id` ; `RevisionLog` refuse les doublons dans son constructeur. Test : table sans clé primaire avec doublons → ouverture, avertissement, `Save` réussi.

### M4 — Invariants 4 et 6 (restauration / atomicité) sans test FsCheck, écart non documenté
- **Fichiers** : `tests/LammeCAD.Application.Tests/RevisionServiceTests.cs` (uniquement des `[Fact]`), absence de `ReplaceContentTests.cs` prévu par la spec § 11 T6.
- **Constat** : la spec exige « FsCheck sur séquences aléatoires d'opérations P3–P8 entre R et S » pour l'invariant 4 et couvre l'invariant 6 sur plusieurs classes de cibles invalides. Seuls des cas fixes sont testés (G4, une cible invalide). Le cas « même Id, même type, **autre folio** » n'est pas testé (la sonde `folio` montre qu'il est correct : la coalescence le scinde en suppression + insertion, index par folio exacts après restauration, annulation et rétablissement). L'écart n'apparaît ni dans « Décisions du builder » ni dans `docs/PROGRESS.md`.
- **Correction** : ajouter la propriété FsCheck (générateur d'opérations Add/Update/Remove/RemoveCascade sur les fabriques existantes, R pris au hasard dans la séquence) vérifiant : ensemble = R, `UndoHistory.Count` +1 (ou +0 si identique), Undo = S, Redo = R, résumé = `ProjectDiff.Compare(S, R)` = `ChangeSetDiff.Net`, index `EntitiesOf`/`SymbolsOf` identiques à ceux d'un `Load(R)` ; plus un cas « changement de folio sous même Id » et « Add puis ReplaceContent dans la même transaction ».

---

## Mineur

### m1 — La lecture directe de la CLI fait échouer l'enregistrement de l'interface pendant l'analyse
- **Fichiers** : `src/LammeCAD.Cli/CliCommon.cs:31-33`, `ProjectStore.cs:243-244,286` (copie temporaire seulement pour le mode WAL).
- **Scénario reproduit** (sonde `lockrep`) : connexion SQLite en lecture seule ouverte sur `lr.vcad` (ce que fait `lammecad check` pendant toute la lecture) ; `ProjectStore.Save` de l'interface → `IOException` « being used by another process » après les 3 tentatives de `ReplaceFile`. Aucune perte (cible intacte), mais la spec annonce « aucun verrou » et prévoit explicitement l'analyse d'un projet ouvert dans l'interface (CI sur un dossier partagé).
- **Correction** : quand `<fichier>.lock` existe (ou toujours), copier d'abord le fichier vers `%TEMP%` avec `FileShare.ReadWrite | FileShare.Delete` (comme pour le mode WAL) et lire la copie.

### m2 — Caractères de mise en forme bidirectionnelle non neutralisés dans la sortie texte
- **Fichier** : `src/LammeCAD.Cli/CliText.cs:18`.
- **Scénario reproduit** (sonde `ansi`) : repère `Q1` + ESC `[2J` + U+009B + U+202E (RLO) : ESC et CSI sont remplacés, **U+202E arrive tel quel** sur stdout. Un repère forgé peut inverser l'affichage d'une ligne de rapport dans le terminal (usurpation visuelle, style « Trojan Source »). Conforme à la lettre de la spec § 7.2, pas à son intention.
- **Correction** : remplacer aussi U+200E/U+200F, U+202A à U+202E, U+2066 à U+2069, U+2028/U+2029 et les demi-codets isolés.

### m3 — Codes de sortie de `export` imprécis
- **Fichier** : `src/LammeCAD.Cli/ExportCommand.cs:36-64`.
- `Definition(report)` est dans le `try` : une définition `--report fichier.json` illisible par `IOException` (fichier verrouillé) rend **4** (« écriture impossible ») au lieu de 3.
- Toute `InvalidOperationException` levée par `ProjectVerifier.Run` / `ReportEngine.Run` (défaut interne) est présentée comme « écriture impossible », code 4 au lieu de 70.
- **Correction** : sortir `Definition` et les calculs du `try` ; n'envelopper que l'appel d'écriture.

### m4 — `--rules` inconnu évalué après l'ouverture : code 3 ou 6 au lieu de 2
- **Fichier** : `src/LammeCAD.Cli/CheckCommand.cs:16-20`. `lammecad check absent.vcad --rules bogus` rend 3. Justifié pour les règles d'extension (décision du builder 9), mais un identifiant ne commençant pas par `plugin.` peut être refusé avant l'ouverture. **Correction** : valider les identifiants intégrés avant `Open`, ceux en `plugin.` après `LoadPlugins`.

### m5 — Double découverte des extensions dans la CLI : une modification concurrente désactive silencieusement l'extension
- **Fichier** : `src/LammeCAD.Cli/CliCommon.cs:84-95`. Le dossier est lu deux fois (approbation implicite par l'empreinte de la 1re lecture). Si un fichier change entre les deux, l'extension passe `Changed` : avertissement sur stderr mais ni code 5 ni échec ; en CI, des règles attendues ne sont pas évaluées et le code reste 0. **Correction** : traiter `Changed` comme une erreur (code 5) dans la CLI, ou exposer une découverte à lecture unique qui approuve tout.

### m6 — Empreinte d'extension sans délimitation de longueur
- **Fichier** : `src/LammeCAD.Infrastructure/Plugins/PluginLoader.cs:146-155`. Concaténation « nom + saut de ligne + octets » sans longueur ni séparateur final : les jeux {a.json = X + « b.json » + saut + Y} et {a.json = X, b.json = Y} ont la même empreinte. Non exploitable en l'état, car chaque fichier haché est analysé en JSON strict (un fichier ne peut pas contenir deux documents), mais la sûreté repose sur une propriété incidente. Format fixé par la spec § 5.4. **Correction** : insérer la longueur de chaque fichier dans le flux haché (les accords existants repasseront `Changed`, acceptable avant diffusion).

### m7 — Ligne de révision de plus de 256 Mio réécrite **vide** à l'enregistrement
- **Fichier** : `ProjectStore.cs:432-436` puis `RowsOf` `:146-147`. La charge utile n'est pas lue (`payload` vide, `Sha256` vide) et la ligne est réécrite telle quelle, donc vide. Contredit la décision du builder 10 (« ligne illisible conservée telle quelle »). Impact faible (au-delà des limites). **Correction** : documenter, ou recopier la ligne par `INSERT … SELECT` depuis le fichier source.

### m8 — Une révision hors limites bloque l'enregistrement du **document**
- **Fichiers** : `RevisionService.cs:60-64` (seul le total est contrôlé sur le majorant, pas les 256 Mio par révision), `ProjectStore.cs:164-169` (`RowsOf` lève `InvalidDataException`). Un fichier reçu dont le total dépasse 1 Gio, ou une révision dont la charge compressée dépasse 256 Mio, rend `Save` impossible tant que l'utilisateur n'a pas supprimé de révision. **Correction** : contrôler aussi la taille par révision dans `Create` ; à l'enregistrement, message de l'interface invitant explicitement à supprimer des révisions.

### m9 — Métadonnées de révision non recoupées
- **Fichier** : `ProjectStore.cs:442-460`. `entity_count` et `note` (longueur, caractères de contrôle) lus d'un fichier ne sont pas vérifiés : un nombre d'entités faux est affiché, une note de plus de 2 000 caractères est acceptée. `RevisionPayload.Parse` (`RevisionPayload.cs:62-77`) accepte des propriétés racine inconnues (sans effet grâce à l'empreinte). **Correction** : à l'emploi, comparer `entity_count` au contenu décodé (sinon « corrompue ») ; borner la note à la lecture.

---

## Vérifié et trouvé correct

- **`ValidateWhole` / `ReplaceContent`** (`ProjectDocument.cs:114-134`, `:572-603`) : validation complète (nulle, doublon, plusieurs `ProjectInfo`, `ValidateCore` sur l'état cible) **avant** toute écriture ; `Load` partage la routine (aucune règle recopiée). Sonde `folio` : cible invalide (fil sur folio inconnu) lève `InvalidDataException`, `Count` et `Revision` inchangés, la transaction reste utilisable ; restauration avec changement de folio et changement de type sous un même Id : +1 étape, état = cible, index par folio exacts, Undo = S, Redo = R ; `Add` puis `ReplaceContent` dans la même transaction : une étape, état = cible. Cible identique : aucune étape (test existant).
- **`RevisionService.Restore`** : refus si transaction ouverte ou révision corrompue ; résumé = `ChangeSetDiff.Net` du `ChangeSet` validé ; journal des révisions non modifié ; révision forgée (empreinte cohérente, entité invalide) : `InvalidOperationException` en français, document intact (sonde `nre2`).
- **Comparaison** : état contre état (`ProjectDiff.Compare`), révision/révision et révision/courant ; `lammecad diff` fichier/fichier, `--from-revision`/`--to-revision` par nom (casse ignorée) ou GUID ; révision absente ou corrompue : code 3.
- **`RevisionCodec`** : taille compressée bornée à 256 Mio, décompression en flux arrêtée au-delà de 1 Gio et du rapport 200 contrôlé en continu (bombe de 1,1 Gio arrêtée sous 64 Mio alloués, test existant) ; GZip tronqué ou parasite : empreinte fausse, révision corrompue ; JSON strict (clés uniques, profondeur 64, taille par entité, type connu) puis `ValidateWhole` à l'emploi.
- **Schéma v2** : `MigrationV1ToV2` sur copie temporaire (source v1 inchangée, test) ; fichier v2 refusé par un lecteur `targetVersion = 1` (`UnsupportedVersionException`) ; `Save(doc, path)` sans journal recopie les révisions de la destination ; `Save` avec journal réutilise les charges stockées et ne marque document et journal enregistrés qu'après succès ; copie de récupération avec révisions.
- **`OpenReadOnly`** : connexion `Mode=ReadOnly`, `Pooling=false`, `trusted_schema=OFF`, `integrity_check` ; fichier en mode WAL lu sur une copie hors du dossier (sonde `wal` : aucun fichier créé, empreinte inchangée) ; journal chaud à côté du fichier : code 3 (« attempt to write a readonly database »), ni le `.vcad` ni le `-journal` modifiés ; aucune autosauvegarde, aucun verrou créé (le `.lock` est seulement testé). Entité forgée (`Points` nul) : code 3 et non 70 (sonde `nre`).
- **Extensions** : aucun chargement d'assembly ni lancement de processus dans `Plugins/` ; fichiers exécutables listés, jamais ouverts ; noms de fichiers simples sans `..`, confinement `GetFullPath` + préfixe + absence de séparateur, refus des points d'analyse (racine, dossier, fichier) ; tailles vérifiées avant lecture ; identifiants en double (casse ignorée) refusés ; règles et exports construits à partir des mêmes octets que ceux hachés (pas d'écart entre empreinte et contenu). Sept définitions de rapport forgées (nombre hors plage, énumérations invalides, valeur nulle, tableau racine, commentaire final) : extension `Invalid`, CLI code 5, aucune exception non rattrapée (sonde `plugin`).
- **ReDoS** : `NonBacktracking | CultureInvariant`, délai 50 ms, motif de 256 caractères au plus. Mesures sur 100 000 « a » + « ! » : `(a+)+$` 22 ms de compilation + 12 ms ; `((a{100}){100}){100}` et `([a-z]{1,200}){1,200}x` refusés à la compilation (automate de plus de 10 000 nœuds, règle invalide) ; `(.*a){50}`, `[ab]*a[ab]{200}$`, `(?:a|aa){1,250}!` interrompus par le délai et signalés « motif non évalué ». Remarque : le délai est par enregistrement, le temps total croît avec le nombre d'enregistrements (acceptable : extension approuvée par l'utilisateur).
- **Sortie CLI** : C0 (sauf tabulation) et C1 remplacés dans le texte (check, diff, messages d'erreur, chemins, noms de révision) ; JSON échappé ; stdout = résultat seul, diagnostics sur stderr ; UTF-8 sans BOM, fins de ligne LF.
- **`--out`** : extension `.vcad`/`.vlib` refusée ; nom court 8.3 de l'entrée (`PROJET~1.VCA`) refusé (vérifié : `GetFullPath` développe le nom long) ; fichier existant sans `--force` : 4 ; noms réservés, préfixes de périphérique, dossier inexistant : 4 sans création ; liens durs ou symboliques : `File.Move` avec écrasement remplace l'entrée de répertoire, pas la cible. Export xlsx/pdf/csv/json d'un projet contenant des caractères de contrôle : code 0.
- **Codes de sortie** : 0/1 (`--fail-on`, `never`), 2 (option inconnue, valeur manquante ou répétée, combinaison interdite), 3 (absent, tronqué, corrompu, version, révision absente ou corrompue), 4, 5, 6 (symboles, catalogue), 70 sans trace hors `LAMMECAD_DEBUG=1` : conformes, aux écarts m3 et m4 près.

---

## Suites données

Corrections par un agent distinct du relecteur. Build `LammeCAD.slnx -warnaserror` : 0 avertissement, 0 erreur. Tests (un projet à la fois) : Domain 862, Application 327, Infrastructure 159, Cli 50, Rendering 33, UI 110, tous verts.

| Point | Suite | Test de non-régression |
|---|---|---|
| M1 | `ExportCommand.ValidateOut` refuse tout `:` après la lettre de lecteur ; `TableExport.AtomicWrite` refuse un nom contenant `:` et construit le temporaire par `Path.Combine(dossier, nom)` (plus de `ChangeExtension`). | `ReviewP9Tests.M1_*` (cibles `g1.vcad:x.csv`, `G1.VCAD:x.csv`, `g3.vcad:flux`, `r.csv:s`, `g1.vcad::$DATA` avec `--force` : code 4, aucun fichier créé) ; `Workspace.Run` vérifie l'invariant 8 (empreinte, taille, **date**). |
| M2 | `ProjectStore` lit `count(*)`, `sum` et `max(length(payload))` avant toute charge utile : plus de 200 lignes, 256 Mio par ligne ou 1 Gio au total refusent le fichier (`ProjectCorruptedException`) ; la surcharge `Save` sans journal refuse (au lieu d'écraser) une destination hors limites. Budget global de 256 Mio décompressés à l'ouverture (`DecompressionBudgetException` interne) : au-delà, l'empreinte est vérifiée à l'emploi (`StoredRevisionContent.Load`). | `RevisionReviewP9Tests.M2_*` : 5 000 lignes minuscules refusées en moins de 1 s et moins de 64 Mio alloués ; limites par ligne et totale ; budget épuisé puis révision altérée refusée à l'emploi (Load et Restore). |
| M3 | À la lecture, identifiants dédoublonnés comme GUID (casse ignorée ; illisibles comparés tels quels) : la 2e ligne reçoit un identifiant neuf et est marquée corrompue « identifiant en double ». `RowsOf` écrit `RevisionInfo.Id` normalisé (`D`, minuscules). `RevisionLog` refuse les doublons dans son constructeur. | `M3_*` : table sans clé primaire avec doublons exacts, en casse différente et illisibles : ouverture avec avertissement, `Save` et « Enregistrer sous » réussis, suppression d'une seule révision, identifiants minuscules. |
| M4 | Propriétés FsCheck des invariants 4 et 6 ajoutées ; aucun écart d'invariant (voir « Décisions du builder » 17 de la spec : le changement de folio sous un même Id passe uniquement par `ReplaceContent`). | `ReplaceContentPropertyTests` (300 et 200 cas) + cas « autre folio » et « Add puis ReplaceContent dans la même transaction ». |
| m1 | `OpenReadOnly` lit une copie temporaire (sauf journal chaud voisin, lu directement pour signaler l'état) : aucun verrou sur le projet. | `M1_the_read_only_open_reads_a_copy…` : `Save` de l'interface réussi pendant la lecture (crochet `ProjectStore.ReadHook`). |
| m2 | Décision : **neutraliser**. U+061C, U+200E/F, U+202A-202E, U+2066-2069, U+2028/9 et demi-codets isolés remplacés par « � » ; paires de substitution valides conservées. | `M2_bidirectional_formatting_characters…`. |
| m3 | Calculs hors du `try` de `export` ; seul l'appel d'écriture rend 4 (IOException, UnauthorizedAccess) ; une définition de rapport verrouillée rend 3. Une `InvalidOperationException` interne rend maintenant 70. | `M3_an_unreadable_report_definition_exits_3_not_4`. Pas de test dédié du code 70 (nécessite un défaut interne forgé) : couvert par la structure (aucune capture autour des calculs). |
| m4 | Identifiants intégrés validés avant l'ouverture (code 2) ; les `plugin.*` après le chargement des extensions. | `M4_an_unknown_builtin_rule…`. |
| m5 | Extension `Changed` à la 2e découverte : code 5, aucune analyse (découverte substituable `CliCommon.Discover` pour le test). Découverte à lecture unique refusée : changement plus invasif pour un gain nul une fois l'échec explicite. | `M5_a_plugin_modified_between…`. |
| m6 | La longueur de chaque fichier (64 bits) est ajoutée au flux haché ; les approbations existantes passent `Changed` (acceptable avant diffusion) ; spec § 5.4 mise à jour. | `M6_the_plugin_hash_delimits_files…`. |
| m7 | Supprimé par M2 : une charge utile de plus de 256 Mio refuse le fichier à l'ouverture, plus aucune ligne n'est réécrite vide ; `Save` sans journal refuse de remplacer une telle destination. | `M7_a_revision_over_the_per_revision_limit…`. |
| m8 | `RevisionService.Create` contrôle aussi la taille par révision (majorant canonique, 256 Mio ; paramètre de constructeur optionnel `maxRevisionBytes`) ; les messages de `Save` (« supprimez des révisions ») sont inchangés. Le texte d'interface n'a pas été modifié (hors périmètre). | `Create_refuses_a_revision_over_the_per_revision_size_limit…`. |
| m9 | `entity_count` recoupé avec le contenu décodé à l'emploi (sinon `InvalidDataException`, Restore refusé) ; note de plus de 2 000 caractères ou nom avec caractère de contrôle : révision corrompue ; propriété racine inconnue d'une charge utile refusée (`RevisionPayload.Parse`). | `M9_a_falsified_entity_count…`, `M9_unknown_root_properties…`. |
