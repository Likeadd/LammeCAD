# ADR-0011 — Vérificateur de projet, révisions, extensions déclaratives et ligne de commande

**Statut** : proposé · **Date** : 2026-11-17 · **Modules** : F-15 (vérifier le projet), F-14 (révisions), F-21 (extensions), CLI · Parties [CRITIQUE] : fichier projet (schéma v2, révisions, ouverture en lecture seule), undo/redo (restauration en une transaction) · Spec : `docs/specs/phase-9-verification-revisions-cli.md`

## Contexte
P3 à P8 ont livré huit contrôleurs indépendants, tous fonctions pures du Domain : `PotentialEngine` (`IssueKind`), repérage/renvois (`TagIssueKind` via `CrossReferences.Issues`), `TerminalNumbering.Check`, `CableCheck.Run`, `PlcAddressing.Check`, `ObsoleteArticleDetector.Detect` + `ChannelLinker.Link`, `PowerBalance.Compute`, `LayoutChecker.Check`. Chacun a son enum, sans gravité commune. `ReportSources.Issues` (rapport « Liste des erreurs ») en agrège déjà six, sans la puissance ni l'implantation. Il n'existe ni instantané nommé du projet, ni comparaison, ni point d'extension, ni exécution sans interface.
Contraintes inchangées : Domain sans dépendance, entités immuables, modifications par `Transaction` uniquement (ADR-0003), écriture atomique des fichiers, entrées externes non fiables, aucun calcul présenté comme conforme (ADR-0008).

## Décisions

### 1. Vérificateur = agrégateur unique, sans nouveau moteur
- `ProjectVerifier` (Domain, `LammeCAD.Domain.Verification`) produit un `VerificationReport` de `Finding` (identifiant de règle stable, gravité `Error|Warning|Info`, module, sujet, entités liées, folio, message). Il **n'implémente aucun contrôle déjà existant** : un adaptateur par contrôleur convertit ses anomalies en `Finding` selon une table de correspondance figée (spec § 3.2). L'identifiant d'une règle d'adaptateur est dérivé mécaniquement : `<module>.<Kind en kebab-case>` (ex. `potential.short-circuit`).
- **Aucun recalcul dupliqué** : le vérificateur lit un `VerificationContext` qui réutilise `ReportContext` (`DeviceModel`, `CrossReferences` paresseux) et accepte des résultats précalculés (`PotentialResult` du `PotentialService`, rapport de puissance, contexte d'implantation). Chaque moteur est évalué **au plus une fois** par exécution.
- `ReportSources.Issues` délègue au vérificateur : il n'existe plus qu'un agrégateur (le rapport « Liste des erreurs » gagne la puissance, l'implantation et les colonnes `rule`/`severity`).
- Les seules règles nouvelles comblent des manques constatés : borne non raccordée, câble sans âme, équipement sans article, même repère entre familles d'objets. Elles réutilisent `PotentialResult`, `DeviceModel` et `ChannelLinker.DeviceArticles` (aucune règle de résolution recopiée).
- Gravité et activation par règle : réglage de projet dans `ProjectInfo.Settings` (clés `check.rule.<id>`), modifié par une transaction (une étape d'annulation). Les constats issus des calculs et de l'implantation gardent leur avertissement (« indicatif ») dans tout rapport.

### 2. Révisions = instantanés d'état, hors historique d'annulation
- Une révision est la **liste complète des entités** à un instant donné. En mémoire, c'est une liste de références vers des entités immuables (création O(n), sans copie profonde). Elle n'est **pas** une entité du document : la créer, la renommer ou la supprimer ne passe pas par l'undo, ne change pas `ProjectDocument.Revision` et ne figure dans aucun `ChangeSet` (comme les écritures du catalogue P6). Elle marque le projet « à enregistrer » via `RevisionLog.IsDirty`.
- **La comparaison de référence est état contre état** (`ProjectDiff.Compare(before, after)`, Domain pur) : ajoutées, supprimées, modifiées (avec la liste des propriétés JSON de premier niveau qui diffèrent). Un changement de type sous un même Id = « supprimée + ajoutée » (même règle que la coalescence ADR-0003). Rejeté comme source : l'historique des `ChangeSet`, qui n'est pas persisté, est vidé par `Load` et tronqué par `UndoLimit`. Le pliage de `ChangeSet` (`ChangeSetDiff.Net`) sert uniquement à résumer l'effet d'une restauration ; il doit être identique à `Compare` (invariant testé).
- **Restauration = une transaction, une étape d'annulation**, via une nouvelle primitive `Transaction.ReplaceContent(target)` de `ProjectDocument` : l'état cible est validé **en entier** avec les règles de `Load` (Id uniques, un seul `ProjectInfo`, références, `ValidateCore`) avant toute écriture, puis les différences sont appliquées et journalisées (`EntityChange`). Rejeté : rejouer `Add/Update/Remove` une à une (l'ordre parent/enfant et les refus de `Remove` rendent impossibles des restaurations dont l'état final est valide). Rejeté : `Load` (efface l'historique, non annulable).
- Persistance : table `revisions` dans le `.vcad` (schéma **v2**, migration v1→v2), charge utile `lammecad-revision/1` = JSON canonique (entités `DomainJson` triées par Id) compressé GZip, empreinte SHA-256 du JSON non compressé. Les révisions sont réécrites avec le projet par l'écriture atomique existante. Une révision illisible ou d'empreinte fausse est **marquée corrompue** (listée, ni comparable ni restaurable) ; le projet s'ouvre quand même.

### 3. Extensions : données déclaratives uniquement, aucun code chargé
- **Décision de confiance** : P9 **ne charge aucune DLL, aucun script, aucun exécutable** d'extension. .NET 8 n'a pas de bac à sable intra-processus (Code Access Security supprimé ; `AssemblyLoadContext` isole des versions, pas des droits) : une DLL chargée a tous les droits de l'utilisateur. Une signature Authenticode atteste une origine, pas une innocuité, et suppose une PKI et une révocation que le projet n'a pas.
- Une extension est un **dossier de données** (`plugin.json` + fichiers référencés) qui ne peut fournir que :
  1. des **règles de vérification déclaratives** `lammecad-rules/1` (champ obligatoire, motif, unicité, plage) portant sur les champs des sources de rapport existantes ;
  2. des **exports tabulaires** = définitions `lammecad-report/1` existantes + choix parmi les écrivains existants (CSV, Excel, PDF, JSON). Aucun nouveau format binaire.
- Les données d'extension sont **non fiables** : JSON strict (clés en double refusées), tailles et profondeur bornées, expressions régulières en `RegexOptions.NonBacktracking` (temps linéaire) avec délai, chemins relatifs confinés au dossier (ni `..`, ni chemin absolu, ni lien symbolique/jonction). Tout autre fichier (`.dll`, `.exe`, `.ps1`…) est ignoré et signalé, jamais ouvert.
- **Approbation explicite par empreinte** : l'interface n'active une extension qu'après accord de l'utilisateur, qui enregistre le SHA-256 de son contenu ; toute modification ultérieure la désactive jusqu'à nouvel accord. La CLI ne lit aucune extension sauf `--plugins <dossier>` explicite.
- Les règles d'extension ont un identifiant préfixé `plugin.<id>.` et ne peuvent ni remplacer ni désactiver une règle intégrée.
- Report explicite : extensions de code (hors processus, IPC, signature) → décision séparée, au plus tôt P11.

### 4. CLI `lammecad` : lecture seule, sortie déterministe
- Nouveau projet `src/LammeCAD.Cli` (exécutable `lammecad`), dépend de Domain, Application, Infrastructure (ni Rendering, ni UI). Commandes `check`, `export`, `diff`. Analyse d'arguments écrite à la main (pas de dépendance `System.CommandLine`, restée en préversion).
- **Aucune commande P9 n'écrit le `.vcad`** : ouverture par `ProjectStore.OpenReadOnly` (connexion SQLite en lecture seule, migrations sur copie temporaire, aucun verrou pris, `PRAGMA integrity_check`). `export` n'écrit que le fichier `--out`, de façon atomique, refuse d'écraser sans `--force` et refuse toute cible `.vcad`/`.vlib`.
- Codes de sortie fixes (spec § 7.3), JSON versionné (`lammecad-check/1`, `lammecad-diff/1`), trié, culture invariante, sans horodatage dans `check` (sortie reproductible octet pour octet). Le texte destiné au terminal est débarrassé des caractères de contrôle (séquences ANSI injectées par un fichier forgé).

## Conséquences
- `ProjectStore.CurrentVersion` passe à 2 : un `.vcad` enregistré par P9 est refusé proprement par P8 (`UnsupportedVersionException`) ; P9 ouvre les fichiers v1 (migration sur copie).
- `ProjectDocument` gagne `Transaction.ReplaceContent` (relu comme module [CRITIQUE]).
- `ReportSources.Issues` change de colonnes et de contenu : les définitions `lammecad-report/1` sur la source `Issues` restent valides (anciens champs conservés).
- `AutosaveManager` enregistre aussi les révisions ; une récupération après plantage ne les perd pas.
- La taille du `.vcad` croît avec les révisions (bornes et suppression manuelle, spec § 4.5).

## Alternatives écartées
- Révisions comme entités du document : elles seraient annulables, apparaîtraient dans leurs propres comparaisons et seraient effacées par leur propre restauration.
- Stockage différentiel (chaînes de `ChangeSet`) : une révision corrompue casserait toutes les suivantes ; le gain de place n'est pas nécessaire (compression).
- DLL signées chargées dans le processus, ou via `AssemblyLoadContext` « isolé » : aucune isolation de droits réelle.
- Moteur de script embarqué (Lua, JavaScript) : surface d'attaque et dépendance sans besoin démontré ; les quatre formes de règles couvrent les demandes connues.
- CLI qui répare, renumérote ou crée une révision dans le fichier : écriture d'un fichier potentiellement ouvert ailleurs ; reporté (point à trancher).
