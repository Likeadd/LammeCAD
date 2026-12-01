# Spécification phase 9 — vérificateur de projet, révisions, extensions, ligne de commande (F-15, F-14, F-21, CLI)

Décision d'architecture : ADR-0011. Modules **[CRITIQUE]** de la phase : `Transaction.ReplaceContent` (undo/redo), persistance des révisions et schéma v2 (fichier projet), ouverture en lecture seule de la CLI (fichier projet), chargement des extensions (entrées non fiables). Ils sont relus par un `reviewer` qui ne les a pas écrits (`docs/reviews/review-p9-verification-revisions-cli.md`).

Code Domain : `src/LammeCAD.Domain/Verification/`, `src/LammeCAD.Domain/Revisions/`, `src/LammeCAD.Domain/Plugins/`. Application : `src/LammeCAD.Application/Verification/`, `src/LammeCAD.Application/Revisions/`. Infrastructure : `src/LammeCAD.Infrastructure/Persistence/`, `src/LammeCAD.Infrastructure/Plugins/`, `src/LammeCAD.Infrastructure/Export/`. CLI : `src/LammeCAD.Cli/`. Tests : `tests/LammeCAD.Domain.Tests/Verification/`, `tests/LammeCAD.Domain.Tests/Revisions/`, `tests/LammeCAD.Domain.Tests/Plugins/`, `tests/LammeCAD.Application.Tests/{Verification,Revision,ReplaceContent}*Tests.cs`, `tests/LammeCAD.Infrastructure.Tests/{Revision,Plugin,VerificationExport}*Tests.cs`, `tests/LammeCAD.Cli.Tests/`, `tests/LammeCAD.UI.Tests/{Verification,Revision}UiTests.cs`.

Conventions : moteurs Domain = fonctions pures, déterministes, invariantes par permutation de l'entrée. Entrée nulle ou Id en double → `ArgumentException`. Une incohérence du projet est **signalée** (`Finding`), jamais levée. Tri ordinal (`StringComparer.Ordinal`) ; textes au format français dans l'interface, culture invariante dans le JSON.

## 1. Périmètre

**Dans P9** :
1. Vérificateur de projet : agrégation de tous les contrôleurs existants sous un modèle commun (`Finding`), 4 règles nouvelles, gravité et activation par règle (réglage de projet), panneau de résultats avec navigation, rapport exportable (Excel, CSV, PDF, JSON).
2. Révisions : créer, renommer, supprimer un instantané nommé ; comparer révision/révision, révision/état courant ; restaurer une révision en **une** étape d'annulation ; persistance dans le `.vcad` (schéma v2).
3. Extensions déclaratives : règles `lammecad-rules/1` et exports tabulaires `lammecad-report/1`, chargés depuis un dossier, approuvés par empreinte ; **aucun code chargé**.
4. CLI `lammecad check|export|diff` en lecture seule, codes de sortie, sortie texte ou JSON.

**Hors P9** (à noter dans `docs/PROGRESS.md` comme reports) :
- synchronisation cloud, stockage distant, collaboration temps réel, verrouillage multi-utilisateur, fusion (merge) de révisions ou de branches ;
- marketplace, téléchargement, mise à jour automatique ou signature d'extensions ; extensions de **code** (DLL, scripts, exécutables, hors processus) ; nouveaux formats d'export binaires ou graphiques fournis par extension (DXF, PNG) ;
- réparation automatique (`project.repair`, F-23) et corrections automatiques proposées par le vérificateur ; acceptation/masquage individuel d'un constat (« ignorer cette anomalie ») ;
- vérifications normatives nouvelles (distances d'isolement, sélectivité « conforme », IEC 61439, IEC 60204-1) : le vérificateur ne fait que relayer les contrôles indicatifs existants ;
- CLI en écriture (création de révision, renumérotation, réparation), CLI de rendu (PNG/PDF de folios), mode serveur/démon ;
- comparaison graphique superposée de deux révisions sur un folio (P9 livre une comparaison par listes, avec navigation vers l'entité courante) ;
- historique d'annulation persistant entre deux sessions.

**Règle « aucun calcul présenté conforme »** : les constats des modules `power` et `layout` sont des relais d'outils **indicatifs** ; le panneau, chaque export et la sortie CLI (champ `disclaimers`) portent `CalcDisclaimer` et `LayoutReport.Disclaimer` dès qu'un constat de ces modules est présent.

## 2. Modèle commun (Domain, `namespace LammeCAD.Domain.Verification`)

```csharp
public enum Severity { Info = 0, Warning = 1, Error = 2 }
public enum RuleOrigin { BuiltIn, Plugin }

public sealed record RuleDescriptor(string Id, string Module, Severity DefaultSeverity, RuleOrigin Origin, string Title);

/// Constat. Related : autres entités en cause (paire, cible, rail…), triées, sans doublon, sans Subject.
public sealed record Finding(
    string RuleId, Severity Severity, string Module,
    EntityId? Subject, ValueList<EntityId> Related, EntityId? FolioId,
    string Message, string Detail)
{
    /// SHA-256 hex (minuscules) de "RuleId\nSubject(N ou vide)\nDetail" (UTF-8). Stable entre exécutions et machines.
    public string Fingerprint { get; }
}

public sealed record RuleSetting(bool Enabled, Severity? Severity);   // Severity nulle = gravité par défaut

public sealed record VerificationSettings(ValueMap Rules)            // clé = id de règle, valeur "off" | "info" | "warning" | "error"
{
    public const string KeyPrefix = "check.rule.";
    public static VerificationSettings Read(ProjectInfo? info);      // valeur illisible = ignorée + constat check.invalid-setting
    public ProjectInfo Write(ProjectInfo info);                      // ne touche que les clés check.rule.*
}

public sealed record VerificationReport(
    ValueList<Finding> Findings,           // triés : Severity décroissante, Module, RuleId, Subject (N), Detail
    ValueList<RuleDescriptor> Rules,       // règles évaluées (activées)
    ValueList<SkippedRule> Skipped,        // règles non évaluées + raison (ex. « catalogue d'articles absent »)
    ValueList<string> Disclaimers)         // textes d'avertissement requis par les constats présents, sans doublon
{
    public int Count(Severity s);
    public Severity? Worst { get; }
}
public sealed record SkippedRule(string RuleId, string Reason);
```

Invariants du modèle : `RuleId` correspond à `^[a-z0-9]+(\.[a-z0-9-]+)+$` ; un `Finding` sans sujet n'existe que pour les règles de portée projet (`tag.duplicate-folio-number` : sujet = premier folio) — en pratique `Subject` est toujours renseigné pour les règles intégrées (test). `Message` = titre de la règle en français ; `Detail` = détail de l'anomalie d'origine **inchangé**.

## 3. Vérificateur (`ProjectVerifier`)

### 3.1 Contexte et absence de recalcul

```csharp
public sealed class VerificationContext
{
    public VerificationContext(ReportContext report, VerificationSettings settings,
        PowerReport? power = null, LayoutContext? layout = null, IReadOnlyList<IVerificationRule>? extraRules = null);
    public ReportContext Report { get; }          // fournit All, Symbols, Articles, Potentials, Devices, CrossRefs (paresseux)
    public bool HasArticleCatalog { get; }        // faux si ReportContext a été construit sans catalogue (InMemory vide implicite)
    public PowerReport Power { get; }             // fourni, sinon PowerBalance.Compute une seule fois (paresseux)
    public LayoutReport Layout { get; }           // LayoutChecker.Check(layout) une seule fois ; layout construit une fois si absent
}
public interface IVerificationRule { RuleDescriptor Descriptor { get; } IEnumerable<Finding> Evaluate(VerificationContext ctx); }
public static class ProjectVerifier
{
    public static IReadOnlyList<RuleDescriptor> BuiltInRules { get; }
    public static VerificationReport Run(VerificationContext ctx, Func<string, bool>? ruleFilter = null);
}
```

- **Aucun recalcul dupliqué** : chaque moteur (`PotentialEngine`, `DeviceModel.Build`, `CrossReferenceEngine.Build`, `TerminalNumbering.Check`, `CableCheck.Run`, `PlcAddressing.Check`, `ObsoleteArticleDetector.Detect`, `ChannelLinker.Link`, `PowerBalance.Compute`, `LayoutChecker.Check`) est appelé **au plus une fois** par `Run`, et **jamais** si son résultat est fourni. Le potentiel n'est jamais recalculé par le vérificateur : `ReportContext.Potentials` nul ⇒ règles `potential.*`, `terminal.unwired` et celles de `CableCheck` qui en dépendent sont listées dans `Skipped` (« potentiels non calculés »). L'application fournit `PotentialService.Result` ; la CLI calcule les potentiels une fois.
- Le contenu généré (`GeneratedContent`) est exclu comme dans `ReportContext.All`.
- `ruleFilter` (ex. `id => id.StartsWith("tag.")` pour `check.duplicate.tags`) filtre **avant** évaluation : un adaptateur dont aucune règle n'est demandée n'appelle pas son moteur.
- `ReportSources.Issues` (rapport « Liste des erreurs ») devient : `ProjectVerifier.Run(new VerificationContext(ctx, VerificationSettings.Read(ctx.Info)))` (`ReportContext.Info` exposée si absente : `ProjectInfo` de plus petit Id, sélection existante) puis une ligne par `Finding`. Champs conservés : `module`, `kind` (= `RuleId`), `subject`, `detail`, `folio` ; ajoutés : `severity` (« Erreur », « Avertissement », « Information »), `rule`, `fingerprint`. La valeur de `module` devient l'identifiant de module du § 3.2 (`potential`, `tag`…) et son libellé français est rendu par le modèle de rapport.

### 3.2 Adaptateurs (réutilisation des anomalies existantes)

Un adaptateur par source ; identifiant `<module>.<Kind en kebab-case>` (ex. `CableIssueKind.CoreAssignedTwice` → `cable.core-assigned-twice`). Sujet : `Issue.Subject.Entity`, `TagIssue/TerminalIssue/CableIssue/PlcIssue/ArticleIssue/PowerIssue.Subject`, `LayoutIssue.Subject` (+ `Other` dans `Related`). Folio : celui du sujet (`FolioEntity.FolioId`, `Folio.Id`), sinon `Issue.FolioId` pour les potentiels, sinon nul.

| Module | Source | Gravité **Error** | Gravité **Info** | Toutes les autres valeurs |
|---|---|---|---|---|
| `potential` | `PotentialResult.Issues` | `ShortCircuit`, `WireNumberConflict`, `WireNumberDuplicate`, `UnknownSymbol` | — | Warning |
| `tag` | `CrossReferences.Issues` | `DuplicateTag`, `MissingComponent`, `MultipleCoils`, `DuplicateFolioNumber`, `MissingFolio` | — | Warning |
| `terminal` | `TerminalNumbering.Check` | `MissingStrip`, `DuplicateStripTag`, `DuplicateNumber`, `InvalidBridge`, `MissingSymbol`, `ReservedTerminalWired`, `BridgeJoinsPotentials` | `Unnumbered` | Warning |
| `cable` | `CableCheck.Run` | `MissingCable`, `CoreAssignedTwice`, `CoreIndexDuplicate`, `CoreIndexOutOfRange`, `MissingWire`, `DuplicateCableTag`, `ProtectiveColorMisuse`, `ProtectiveCoreMissing` | `CoresMissing` | Warning |
| `plc` | `PlcAddressing.Check` | `MissingPlc`, `MissingModule`, `DuplicatePlcTag`, `DuplicateChannel`, `ModuleOverlap`, `DuplicateAddress`, `TypeMismatch`, `SymbolLinkedTwice` | `Unassigned`, `Unaddressed` | Warning |
| `article` | `ObsoleteArticleDetector.Detect` + `ChannelLinker.Link(...).Issues` | `InvalidArticleRef`, `UnknownArticle` | — | Warning |
| `power` | `PowerReport.Issues` | `MissingBoard`, `InvalidBoard`, `InvalidCircuit`, `DuplicateBoardTag`, `DuplicateCircuitTag`, `SupplyCycle`, `MissingSupplyCircuit`, `MissingLoadRef` | `ProvisionalCurrent` | Warning (indicatif) |
| `layout` | `LayoutReport.Issues` | `MissingEnclosure`, `InvalidEnclosure`, `InvalidItem`, `MissingTarget`, `InvalidTarget`, `DuplicatePlacement`, `DuplicateEnclosureLocation`, `MissingRail` | `Unplaced`, `UnknownSize` | Warning (indicatif) |

- La table est **exhaustive par construction** : un test énumère chaque valeur de chaque enum (`Enum.GetValues`) et vérifie qu'elle a un identifiant et une gravité ; ajouter une valeur à un enum sans l'ajouter ici fait échouer ce test.
- Doublons entre sources : `TagIssueKind.WireNumberConflict/WireNumberDuplicate` et `IssueKind.WireNumberConflict/WireNumberDuplicate` décrivent le même fait. Le vérificateur ne garde que `potential.*` et retire `tag.wire-number-*` de `BuiltInRules` (règles non exposées ; test : un seul constat par conflit).
- Les règles `article.*` sans catalogue d'articles : `Skipped` (« catalogue d'articles absent »), jamais « aucune anomalie ».

### 3.3 Règles nouvelles (`IntegrityRules`, réutilisant les résultats existants)

| Id | Gravité | Définition exacte | Réutilise |
|---|---|---|---|
| `terminal.unwired` | Warning | Borne **non réservée** dont **aucun** niveau n'est raccordé. Un niveau est raccordé si : son `SymbolLink` désigne une broche dont le potentiel (`PotentialResult.OfPin`) contient au moins un fil **ou** au moins une autre broche ; **ou** une `CableCore` (`From`/`To`) désigne ce même lien. Sujet : la borne ; `Detail` : désignation `TerminalNumbering.Designation`. Une borne dont le bornier est absent n'est pas signalée ici (déjà `terminal.missing-strip`). | `PotentialResult`, `TerminalNumbering.Designation` |
| `cable.no-cores` | Warning | Câble sans aucune `CableCore` enfant. Quand il est émis, le constat `cable.cores-missing` du même câble est **supprimé** (un seul constat par câble ; test). | entités `CableCore` |
| `device.no-article` | Warning | Équipement de `DeviceModel` (rôles d'appareil) dont `ChannelLinker.DeviceArticles(device)` est vide **et** dont le composant n'a pas d'`ArticleRef` non blanc. Sujet : le composant s'il existe, sinon le symbole de plus petit Id. Indépendant du catalogue (ne vérifie pas l'existence de la référence : c'est `article.unknown-article`). | `DeviceModel`, `ChannelLinker.DeviceArticles` |
| `tag.duplicate-across-kinds` | Warning | Même repère normalisé porté par des objets de **familles différentes** : équipement (`DeviceModel`), bornier, câble, automate, tableau (`Board`). Normalisation = celle utilisée par la détection `DuplicateTag` de chaque famille (exposer la fonction existante, ne pas la recopier). Un constat par objet concerné ; `Related` = les autres objets ; `Detail` = le repère. Les doublons **dans** une famille restent signalés par leur module (pas de double constat). | comparateurs existants |
| `check.invalid-setting` | Warning | Clé `check.rule.*` de `ProjectInfo.Settings` illisible ou désignant une règle inconnue. Sujet : le `ProjectInfo`. | — |

Correspondance avec la demande : repérage en double = `tag.duplicate-tag`, `terminal.duplicate-strip-tag`, `cable.duplicate-cable-tag`, `plc.duplicate-plc-tag`, `power.duplicate-board-tag`, `tag.duplicate-across-kinds` ; borne sans fil = `terminal.unwired` ; câble sans âme = `cable.no-cores` ; potentiel en court-circuit = `potential.short-circuit` ; équipement sans article = `device.no-article` ; élément d'armoire sans cible = `layout.missing-target`.

### 3.4 Réglages et export

- `VerificationService.SetRule(id, RuleSetting)` (Application) : `Transaction "Réglage de vérification"` mettant à jour `ProjectInfo` (une étape d'annulation). Règle d'extension : réglable de la même façon. Désactiver une règle la place dans `Skipped` (« désactivée »).
- `VerificationJson.Write(VerificationReport, VerificationJsonOptions)` (Domain, `System.Text.Json`, sortie `string`) : format `lammecad-check/1` (§ 7.4). Export Excel/CSV/PDF : `VerificationExport` (Infrastructure) construit une `ExportTable` et réutilise `ReportExport.From` (anti-injection de formules, écriture atomique, bandeaux du § 1 en en-tête de chaque page PDF).

## 4. Révisions

### 4.1 Modèle Domain (`namespace LammeCAD.Domain.Revisions`)

```csharp
public enum DiffKind { Added, Removed, Modified }
public sealed record EntityDiff(DiffKind Kind, EntityId Id, string EntityType, Entity? Before, Entity? After,
    ValueList<string> ChangedProperties, bool Generated);   // ChangedProperties : noms JSON de 1er niveau, ordinal ; vide sauf Modified
public sealed record ProjectDiffReport(ValueList<EntityDiff> Entries)   // tri : Kind, EntityType, Id (N)
{
    public bool IsEmpty { get; }
    public IReadOnlyDictionary<(string EntityType, DiffKind Kind), int> Counts { get; }
}
public static class ProjectDiff
{
    public static ProjectDiffReport Compare(IEnumerable<Entity> before, IEnumerable<Entity> after);
    public static ProjectDiffReport FromPairs(IEnumerable<(EntityId Id, Entity? Before, Entity? After)> pairs);
}
```

- Égalité d'entité = égalité structurelle du `record` (`ValueList`/`ValueMap`). `ChangedProperties` est calculé en comparant, propriété par propriété, les `JsonElement` de `DomainJson.Serialize` (texte brut canonique) ; **invariant** : `Equals(a, b)` ⇔ aucune propriété différente.
- Même Id, types différents ⇒ deux entrées (`Removed` puis `Added`).
- `Generated` = `GeneratedContent.IsGenerated(after ?? before)` (l'interface peut replier les folios générés).
- Désignation lisible d'une entrée : `ReportSources.Describe` (rendu `public` pour ce besoin, sans changement de comportement).

### 4.2 Primitive de restauration [CRITIQUE] (`ProjectDocument`)

```csharp
public sealed class Transaction
{
    /// Remplace tout le contenu du document par target, dans cette transaction.
    public void ReplaceContent(IReadOnlyCollection<Entity> target);
}
```

1. `Check()` comme les autres opérations (transaction la plus interne, non terminée).
2. Validation **complète** de `target` par la même routine que `Load` (entité nulle, Id en double, plusieurs `ProjectInfo`, `ValidateCore` de chaque entité sur l'état cible). Échec ⇒ `InvalidDataException` nommant l'entité fautive, **aucune** écriture dans le document ni dans la transaction. La routine est factorisée (`ValidateWhole`) et partagée avec `Load` : aucune règle d'intégrité n'est recopiée.
3. Application : pour chaque Id présent avant et absent de la cible → `EntityChange(id, before, null)` ; présent dans les deux et différent → `(id, before, after)` si même type, sinon `(id, before, null)` puis `(id, null, after)` ; absent avant → `(id, null, after)`. Ordre d'émission : suppressions, mises à jour, insertions, chacune triée par Id. Index internes (`_byFolio`, `_byComponent`) mis à jour par `SetRaw`.
4. Cible identique à l'état courant ⇒ aucun changement ; le `Commit` d'un `ChangeSet` vide n'empile rien (ADR-0003).
5. `Rollback` restaure exactement l'état précédent (mêmes mécanismes que les autres opérations).

### 4.3 Application (`namespace LammeCAD.Application.Revisions`)

```csharp
public sealed record RevisionInfo(Guid Id, string Name, string Note, DateTimeOffset CreatedUtc, string Author,
    int EntityCount, string ContentSha256, bool Corrupted, string? CorruptionReason);
public interface IRevisionContent { IReadOnlyList<Entity> Load(); }   // lève InvalidDataException si illisible
public sealed record RevisionEntry(RevisionInfo Info, IRevisionContent Content);

public sealed class RevisionLog            // ordre = CreatedUtc puis Id ; non annulable
{
    public IReadOnlyList<RevisionEntry> Entries { get; }
    public bool IsDirty { get; }           // vrai après Create/Rename/Delete, remis à faux par MarkSaved()
    public event EventHandler? Changed;
}
public sealed class RevisionService
{
    public RevisionService(ProjectDocument doc, RevisionLog log, IClock clock, Func<string> author);
    public RevisionEntry Create(string name, string note);          // refus : transaction ouverte, nom invalide ou déjà pris, limite atteinte
    public void Rename(Guid id, string name, string note);
    public void Delete(Guid id);
    public ProjectDiffReport Compare(Guid from, Guid? to);           // to nul = état courant
    public ProjectDiffReport Restore(Guid id);                       // une transaction "Restaurer la révision « nom »" ; rend le résumé du ChangeSet
}
public static class ChangeSetDiff { public static ProjectDiffReport Net(IEnumerable<ChangeSet> changeSets); }  // premier Before, dernier After par Id
```

- Nom : `Trim()`, 1 à 100 caractères, sans caractère de contrôle, unique sans tenir compte de la casse (`StringComparer.OrdinalIgnoreCase`). Note ≤ 2 000 caractères. Auteur : réglage utilisateur, vide par défaut (aucune donnée personnelle collectée automatiquement : ni nom de session Windows, ni machine).
- `Create` : contenu = `doc.Entities.ToList()` (références d'entités immuables) ; `ContentSha256` calculé sur la charge utile canonique (`RevisionPayload.Canonical`, § 4.4) pour que l'empreinte soit identique avant et après enregistrement.
- `Restore` : refusé si la révision est corrompue ou si une transaction est ouverte ; charge le contenu, `Begin` → `ReplaceContent` → `Commit`. Rend `ChangeSetDiff.Net([changeSet])` (égal à `ProjectDiff.Compare(avant, révision)` : invariant 4). Le journal des révisions n'est pas modifié. Restaurer une révision vers un état identique ne crée pas d'étape d'annulation.
- Limites : 200 révisions par projet, charge utile compressée ≤ 256 Mio par révision, total des révisions ≤ 1 Gio ; au-delà, `Create` est refusé avec un message français invitant à supprimer des révisions.

### 4.4 Format `lammecad-revision/1` [CRITIQUE] (Infrastructure, `Persistence/RevisionCodec.cs`)

- Canonique (Domain, `RevisionPayload.Canonical(IEnumerable<Entity>) → byte[]`) : UTF-8 sans BOM de `{"format":"lammecad-revision/1","entities":[ ... ]}`, chaque entité sérialisée par `DomainJson.Serialize`, triées par `Id.Value` (ordre de `Guid.CompareTo`). Empreinte = SHA-256 de ces octets, hex minuscules.
- Stockage : GZip (`System.IO.Compression`, niveau `Optimal`) des octets canoniques.
- Décodage (non fiable) : taille compressée ≤ 256 Mio ; décompression **en flux** arrêtée au-delà de 1 Gio ou d'un rapport décompressé/compressé > 200 (bombe de décompression) ; JSON strict (`ArticleJson.CheckUniqueKeys`, profondeur ≤ 64) ; chaque entité ≤ `ProjectStore.MaxEntityJsonBytes` ; `format` exact ; empreinte recalculée = empreinte stockée ; contenu validé comme un `Load` (staged, sans toucher au document). Tout échec ⇒ la révision est `Corrupted = true` avec la raison ; l'ouverture du projet continue.

### 4.5 Schéma v2 [CRITIQUE] (`ProjectStore`)

- `CurrentVersion = 2`. `MigrationV1ToV2` : `CREATE TABLE revisions(id TEXT PRIMARY KEY, name TEXT NOT NULL, note TEXT NOT NULL, created_utc TEXT NOT NULL, author TEXT NOT NULL, entity_count INTEGER NOT NULL, content_sha256 TEXT NOT NULL, payload BLOB NOT NULL)`. Exécutée sur la copie temporaire comme les migrations existantes ; le fichier source n'est jamais migré en place.
- API :
  ```csharp
  public sealed record ProjectFile(ProjectDocument Document, RevisionLog Revisions, IReadOnlyList<string> Warnings);
  public static ProjectFile OpenProject(string path);                   // remplace Open dans l'UI
  public static ProjectFile OpenReadOnly(string path);                  // CLI : connexion en lecture seule, aucun verrou, aucun -wal/-shm créé à côté du fichier
  public static void Save(ProjectDocument doc, RevisionLog revisions, string path, Action<string>? onTempWritten = null);
  ```
  `Open(path)` et `Save(doc, path)` existants sont conservés : `Save(doc, path)` **recopie** la table `revisions` du fichier de destination existant s'il est lisible (sinon aucune révision) ; il ne perd donc jamais de révision silencieusement. `Save` avec journal : écrit toutes les entrées (charges utiles stockées réutilisées telles quelles pour les révisions non modifiées) puis `MarkSaved()` du journal.
- `created_utc` : ISO 8601 `O` en UTC. Lecture d'une date illisible ⇒ révision corrompue.
- `AutosaveManager.Write(doc, revisions, projectPath)` : nouvelle surcharge, utilisée par l'interface.
- Un `.vcad` v2 ouvert par une version P8 : `UnsupportedVersionException` (test avec un lecteur configuré `targetVersion = 1`).

### 4.6 Format `lammecad-diff/1`
JSON : `format`, `from` (`{ "kind": "file"|"revision"|"current", "path"?, "revisionId"?, "revisionName"?, "contentSha256" }`), `to` (idem), `summary` (`added`, `removed`, `modified`, `byType` trié), `entries` (`kind`, `id` (N), `type`, `designation`, `folio`, `changedProperties`, `generated`). Les valeurs des entités ne sont **pas** incluses par défaut (`--with-values` les ajoute en JSON `DomainJson`).

## 5. Extensions déclaratives

### 5.1 Dossier et manifeste
- Emplacement utilisateur : `%LOCALAPPDATA%\LammeCAD\plugins\<id>\`. Aucun autre emplacement n'est parcouru par l'interface ; aucune extension n'est fournie par défaut.
- `plugin.json` (≤ 64 Kio, JSON strict, profondeur ≤ 16) :
  ```json
  { "format": "lammecad-plugin/1", "id": "demo.rules", "name": "…", "version": "1.0.0", "description": "…",
    "rules": ["rules.json"], "exports": [ { "id": "io-list-csv", "title": "…", "report": "io.report.json", "formats": ["csv", "xlsx", "pdf", "json"] } ] }
  ```
  `id` : `^[a-z0-9]+(\.[a-z0-9-]+)+$`, ≤ 64 caractères, égal au nom du dossier. Chemins : relatifs, simples noms de fichier (`^[A-Za-z0-9._-]{1,64}\.json$`), résolus puis vérifiés **dans** le dossier (`Path.GetFullPath` + préfixe), refus si le fichier ou le dossier est un point d'analyse (`FileAttributes.ReparsePoint`). Fichier de règles ≤ 1 Mio, définition de rapport ≤ 256 Kio, ≤ 32 fichiers référencés.
- Tout autre fichier présent dans le dossier est **ignoré** et listé dans le diagnostic ; les extensions `.dll`, `.exe`, `.ps1`, `.bat`, `.cmd`, `.js`, `.vbs`, `.msi` produisent l'avertissement « fichier exécutable ignoré : LammeCAD ne charge aucun code d'extension ». Aucun de ces fichiers n'est ouvert.

### 5.2 Règles `lammecad-rules/1` (Domain, `Plugins/RuleSet.cs`)
```json
{ "format": "lammecad-rules/1", "rules": [
  { "id": "tag-pattern", "title": "…", "severity": "warning", "source": "Components", "field": "tag",
    "check": { "kind": "pattern", "pattern": "^[A-Z]{1,3}[0-9]+$" } },
  { "id": "terminal-article", "title": "…", "severity": "info", "source": "Terminals", "field": "article", "check": { "kind": "required" } },
  { "id": "unique-address", "source": "Io", "field": "address", "check": { "kind": "unique" } },
  { "id": "section-range", "source": "Cables", "field": "section", "check": { "kind": "range", "min": 0.5, "max": 240 } } ] }
```
- `source` : une valeur de `ReportSource` sauf `Issues` et `Bom` ; `field` : un champ existant de cette source (liste fixée par `ReportFields`). Évaluation sur `ReportSources.Collect(ctx, source)` déjà calculé par le contexte (une collecte par source et par exécution, partagée entre règles).
- `required` : valeur absente ou blanche ⇒ constat. `pattern` : ≤ 256 caractères, compilé avec `RegexOptions.NonBacktracking | CultureInvariant`, délai 50 ms par évaluation ; motif refusé à la compilation ⇒ règle invalide. `unique` : valeurs non blanches identiques (ordinal après `Trim`) ⇒ un constat par enregistrement. `range` : valeur numérique hors `[min, max]` (bornes finies, `min ≤ max`) ou non numérique ⇒ constat.
- Sujet = première entité de l'enregistrement (`ReportRecord` `With`), `Related` = les suivantes. Id final : `plugin.<pluginId>.<id>`. ≤ 500 règles par extension. Gravité ∈ {`info`, `warning`, `error`}.
- Une règle invalide rend **toute l'extension** invalide (message nommant la règle) : pas de chargement partiel.

### 5.3 Exports d'extension
`report` = définition `lammecad-report/1` lue par le lecteur existant (`ReportDefinitionStore`, mêmes limites). Exécution = `ReportEngine.Run` puis écrivain existant choisi parmi `formats`. Aucune autre transformation.

### 5.4 Chargement et confiance (Infrastructure, `Plugins/PluginLoader.cs`)
```csharp
public sealed record PluginDiagnostic(string Path, Severity Severity, string Message);
public sealed record LoadedPlugin(string Id, string Name, string Version, string ContentSha256, RuleSet Rules,
    IReadOnlyList<PluginExport> Exports, PluginState State);   // State : Approved | PendingApproval | Changed | Invalid
public static class PluginLoader
{
    public static (IReadOnlyList<LoadedPlugin> Plugins, IReadOnlyList<PluginDiagnostic> Diagnostics)
        Discover(string root, IReadOnlyDictionary<string, string> approvedHashes);
}
```
- `ContentSha256` : SHA-256 de la concaténation, dans l'ordre ordinal des noms, de `nom\n`, de la longueur du fichier (entier 64 bits petit-boutiste) puis des octets de `plugin.json` et de chaque fichier référencé (la longueur délimite chaque fichier : revue P9 m6).
- Seules les extensions `Approved` (empreinte égale à celle enregistrée dans `AppSettings.ApprovedPlugins`) fournissent des règles et des exports. `Changed` = approuvée puis modifiée : désactivée, l'interface redemande l'accord en affichant l'ancienne et la nouvelle empreinte.
- Aucune extension ne peut lire ou écrire de fichier, accéder au réseau, ni modifier le document : leurs règles rendent des `Finding`, leurs exports passent par l'écrivain existant vers un chemin choisi par l'utilisateur.

## 6. Application et interface

Commandes (registre, menu « Vérification » ; ids existants de `docs/PARITY.md` réutilisés) :

| Id | Effet | Undo |
|---|---|---|
| `check.project` | exécute toutes les règles activées, ouvre le panneau « Vérification » | aucun changement |
| `check.duplicate.tags` | n'exécute que les règles `tag.*`, `*.duplicate-*-tag`, `tag.duplicate-across-kinds` | aucun |
| `check.export` | exporte le dernier rapport (xlsx, csv, pdf, json) ; rapport périmé (révision du document changée) ⇒ recalcul avant export | aucun |
| `check.settings` | fenêtre d'activation/gravité par règle | une étape par validation |
| `project.revision.create` | nom + note | hors historique (marque le projet à enregistrer) |
| `project.revision.list` | fenêtre : liste, comparer, restaurer, renommer, supprimer | — |
| `project.revision.compare` | deux révisions ou révision/état courant ; liste filtrable, double-clic = « Aller à » sur l'entité courante (absente ⇒ message) | aucun |
| `project.revision.restore` | aperçu (`Compare(courant, révision)`) puis confirmation | **une** étape |
| `project.revision.delete` | confirmation (« action non annulable ») | hors historique |
| `env.plugins.manage` | liste des extensions, état, diagnostics, approuver/retirer l'accord | — |

- Le panneau « Vérification » : regroupement par gravité puis module, compteurs, filtre texte, double-clic = navigation existante (`NavigationService`/« Aller à »), bandeaux d'avertissement du § 1, indication « résultat périmé » dès que `ProjectDocument.Revision` change.
- L'indicateur « modifié » de la fenêtre = `doc.IsDirty || revisions.IsDirty` ; la fermeture demande l'enregistrement dans les deux cas.

## 7. CLI `lammecad`

### 7.1 Synopsis
```
lammecad check  <fichier.vcad> [--format text|json] [--fail-on error|warning|info|never] [--rules <id,...>]
                              [--symbols <dossier>] [--catalog <fichier.vlib>] [--plugins <dossier>]
lammecad export <fichier.vcad> --report <id|fichier.json> --out <chemin> [--format csv|xlsx|pdf|json] [--force]
                              [--symbols <dossier>] [--catalog <fichier.vlib>] [--plugins <dossier>]
lammecad export <fichier.vcad> --check --out <chemin> [--format csv|xlsx|pdf|json] [--force] [...]
lammecad diff   <a.vcad> [<b.vcad>] [--from-revision <nom|id>] [--to-revision <nom|id>] [--format text|json] [--with-values]
lammecad --version | --help | <commande> --help
```
- `diff a.vcad` seul = état courant de `a` contre sa dernière révision ; `diff a.vcad b.vcad` = courant de `a` contre courant de `b` ; `--from-revision`/`--to-revision` sélectionnent des révisions du **premier** fichier. Révision corrompue ⇒ code 3.
- `--symbols` par défaut : `assets/symbols` livré à côté de l'exécutable. `--catalog` absent ⇒ règles `article.*` dans `skipped`.
- Format de sortie par défaut `text` ; format de `export` déduit de l'extension de `--out` si absent.

### 7.2 Lecture seule et sécurité
- Le fichier d'entrée est ouvert par `ProjectStore.OpenReadOnly` ; **aucune** commande n'écrit le `.vcad`, son dossier (`-journal`, `-wal`, `-shm`, verrou) ni les réglages utilisateur. Un verrou d'édition présent (projet ouvert dans l'interface) ⇒ avertissement sur stderr, l'analyse porte sur la dernière version enregistrée.
- `--out` : refus si l'extension est `.vcad` ou `.vlib`, si le chemin désigne l'entrée, un périphérique (`\\.\`, `\\?\`, noms réservés `CON`, `NUL`, `COM1`…), ou un fichier existant sans `--force` ; écriture atomique (fichier temporaire du même dossier puis remplacement).
- Sortie texte : tout caractère de contrôle (U+0000–U+001F sauf tabulation, U+007F–U+009F) d'une valeur issue du fichier est remplacé par `�` ; la sortie JSON l'échappe (`\uXXXX`).
- Limites appliquées au fichier non fiable : celles de `ProjectStore` (taille, `integrity_check`, JSON par entité), plus 2 000 000 d'entités au plus ; dépassement ⇒ code 3.

### 7.3 Codes de sortie

| Code | Signification |
|---|---|
| 0 | succès ; `check` : aucun constat de gravité ≥ `--fail-on` ; `diff` : aucune différence |
| 1 | `check` : au moins un constat de gravité ≥ `--fail-on` (défaut `error`) ; `diff` : différences trouvées |
| 2 | usage invalide (option inconnue, argument manquant, combinaison interdite) ; message et aide courte sur stderr |
| 3 | fichier d'entrée illisible, corrompu, de version non prise en charge, trop grand, ou révision demandée absente/corrompue |
| 4 | écriture de `--out` impossible ou refusée (existe sans `--force`, cible interdite) |
| 5 | extension invalide ou non lisible passée par `--plugins` (aucune analyse effectuée) |
| 6 | environnement incomplet (bibliothèque de symboles ou catalogue indiqué introuvable/illisible) |
| 70 | erreur interne inattendue (message sur stderr, sans trace de pile sauf `LAMMECAD_DEBUG=1`) |

`--fail-on never` : `check` rend 0 dès que l'analyse a abouti. stdout ne contient que le résultat ; tout diagnostic va sur stderr.

### 7.4 Format `lammecad-check/1`
```json
{ "format": "lammecad-check/1", "input": { "path": "…", "contentSha256": "…", "schemaVersion": 2 },
  "summary": { "error": 2, "warning": 5, "info": 1, "worst": "error" },
  "disclaimers": ["…"],
  "rules": [ { "id": "potential.short-circuit", "module": "potential", "severity": "error", "origin": "builtIn" } ],
  "skipped": [ { "id": "article.unknown-article", "reason": "catalogue d'articles absent" } ],
  "findings": [ { "rule": "…", "severity": "error", "module": "…", "subject": "<id N>", "subjectText": "K1",
                  "related": ["…"], "folio": 3, "message": "…", "detail": "…", "fingerprint": "…" } ] }
```
Sérialisation : UTF-8 sans BOM, fin de ligne `\n`, indentation 2, ordre des propriétés fixe, nombres en culture invariante, aucune date ni durée ni numéro de version de l'outil (la version est sur `--version`). `input.path` = chemin tel que passé en argument. `contentSha256` = empreinte canonique du contenu (`RevisionPayload`), indépendante du fichier SQLite.

## 8. Invariants (testés)
1. **Réutilisation** : pour chaque module, l'ensemble des `(RuleId, Subject, Detail)` produits par l'adaptateur est égal à l'image du résultat du contrôleur d'origine par la table § 3.2 (aux suppressions documentées près : `tag.wire-number-*`, `cable.cores-missing` remplacé par `cable.no-cores`).
2. **Pas de recalcul** : un `PotentialResult` fourni contenant une anomalie fabriquée (absente du projet) se retrouve dans le rapport ; avec `Potentials = null`, aucune règle dépendante n'est évaluée (`Skipped`) ; un compteur injecté dans un `ISymbolCatalog` de test montre que `DeviceModel` n'est construit qu'une fois par `Run`.
3. **Déterminisme** : `ProjectVerifier.Run`, `ProjectDiff.Compare`, `RevisionPayload.Canonical` et la sortie `lammecad-check/1` sont identiques (octet pour octet pour les sorties texte/binaire) pour toute permutation de l'entrée (FsCheck).
4. **Restauration** : pour tout état S et toute révision R (FsCheck sur séquences aléatoires d'opérations P3–P8 entre R et S) : `Restore(R)` ⇒ ensemble des entités = R ; `UndoHistory.Count` +1 exactement ; `Undo` ⇒ ensemble = S ; `Redo` ⇒ R ; le résumé rendu = `ProjectDiff.Compare(S, R)` = `ChangeSetDiff.Net([cs])`.
5. **Diff** : `Compare(A, A)` vide ; `Compare(A, B)` et `Compare(B, A)` symétriques (Added ↔ Removed, mêmes `ChangedProperties`) ; appliquer `Compare(A, B)` à A donne B.
6. **ReplaceContent atomique** : une cible invalide (Id en double, référence pendante, deux `ProjectInfo`, valeur non finie) lève `InvalidDataException` et laisse document, `Revision`, piles undo/redo et `ChangeSet` en cours inchangés.
7. **Aller-retour** : `Save` puis `OpenProject` rend les mêmes révisions (métadonnées, empreinte, contenu égal) ; `Save(doc, path)` sans journal conserve les révisions du fichier de destination.
8. **Lecture seule** : après chaque commande CLI (succès ou échec), SHA-256, taille et date de modification du `.vcad` inchangés, et aucun fichier nouveau dans son dossier.
9. **Extensions** : aucune assembly nouvelle chargée (`AppDomain.CurrentDomain.GetAssemblies()` avant/après `Discover` sur un dossier contenant des `.dll`) ; une extension modifiée d'un octet passe à `Changed` et ne fournit plus de règle.

## 9. Critères d'acceptation (mesurables)
- **Doré G1 — vérificateur** : projet construit en code (`VerificationFixtures.G1`, Id fixes `0x0000000n`) contenant exactement : deux composants `K1` (contacteurs, articles `DEMO-`) ; une borne `X1:3` non réservée sans raccordement ; un câble `W1` (`CoreCount` 3) sans âme ; deux broches de source « L1 » et « N » reliées par un fil ; un composant `Q1` sans article ; un `LayoutItem` dont la cible a été supprimée ; un bornier `K1` (repère identique à un équipement). Résultat attendu, **liste complète et triée** figée dans le test (et recopiée dans « Décisions du builder ») : au minimum `tag.duplicate-tag` × 2 (Error), `potential.short-circuit` (Error), `layout.missing-target` (Error), `terminal.unwired` (Warning), `cable.no-cores` (Warning, sans `cable.cores-missing`), `device.no-article` (Warning, sujet Q1), `tag.duplicate-across-kinds` (Warning, K1 bornier et K1 équipement). Tout autre constat présent doit être justifié dans le test par une ligne de commentaire.
- **Doré G2 — équivalence** : invariant 1 vérifié sur les projets d'acceptation existants de P3, P4, P5, P7 et P8 (mêmes fabriques de test) ; `ReportSources.Issues` sur G1 rend une ligne par constat, colonnes `rule` et `severity` renseignées.
- **Doré G3 — comparaison** : projet de 3 folios, révision « R1 », puis : ajout d'un symbole, suppression d'un fil, renommage `K1` → `K2` d'un composant. `Compare(R1, courant)` = exactement 1 `Added` (SymbolInstance), 1 `Removed` (Wire), 1 `Modified` (Component, `ChangedProperties = ["Tag"]`) ; JSON `lammecad-diff/1` égal à un fichier de référence versionné.
- **Doré G4 — restauration à travers les compositions** : R1 contient un bornier et ses 10 bornes ; l'état courant a supprimé ce bornier (`RemoveCascade`) et ajouté un câble avec 3 âmes et une armoire avec 2 éléments. `Restore(R1)` réussit en **une** transaction (alors que rejouer `Remove` du câble avant ses âmes serait refusé) ; `Undo`/`Redo` exacts.
- **Doré G5 — CLI** : `lammecad check g1.vcad --format json` ⇒ code 1, stdout égal octet pour octet à `tests/LammeCAD.Cli.Tests/references/g1-check.json` ; `--fail-on never` ⇒ 0 ; `lammecad diff g3.vcad --from-revision R1 --format json` ⇒ code 1, sortie = référence G3 ; `lammecad export g1.vcad --check --out r.xlsx` ⇒ 0, fichier valide ; une deuxième fois sans `--force` ⇒ 4 ; fichier tronqué ⇒ 3 ; option inconnue ⇒ 2 ; invariant 8 sur chacun de ces cas.
- **Doré G6 — extensions** : extension de test (`tests/LammeCAD.Infrastructure.Tests/plugins/demo.rules/`) avec les 4 formes de règles ⇒ constats exacts sur G1. Refus testés, chacun avec son message : clé en double, chemin `..\x.json`, chemin absolu, jonction, fichier de règles de 1 Mio + 1 octet, motif invalide, `source = Issues`, champ inconnu, id de dossier différent. Motif `(a+)+$` sur 100 000 « a » + « ! » : évaluation < 100 ms (NonBacktracking). Un `evil.dll` dans le dossier : diagnostic « fichier exécutable ignoré », invariant 9.
- **Fichier** : migration v1 → v2 d'un `.vcad` P8 de test (fichier source inchangé) ; révision dont la charge utile est altérée d'un octet ⇒ `Corrupted`, projet ouvert, avertissement ; bombe GZip (1 Mio compressé → > 1 Gio) arrêtée sans dépasser 64 Mio d'allocation supplémentaire mesurée (`GC.GetTotalAllocatedBytes`) ; lecteur `targetVersion = 1` sur un fichier v2 ⇒ `UnsupportedVersionException`.
- **Performance** (médiane de 5, Debug, collection non parallèle) sur le projet de charge existant (5 000 symboles, 20 000 segments) : `ProjectVerifier.Run` avec potentiels fournis < 2 s ; `ProjectDiff.Compare` de 50 000 entités avec 1 000 modifications < 1 s ; `RevisionService.Create` < 200 ms ; `RevisionCodec` encode + décode < 3 s ; `lammecad check` de bout en bout < 10 s.
- **Application/UI** : scénario automatisé « vérifier → double-clic sur un constat (navigation) → corriger → constat disparu → créer la révision R1 → modifier → comparer → restaurer (une étape) → annuler → enregistrer → rouvrir (R1 présente) ». Les 10 commandes du § 6 figurent dans le registre et passent `CommandRegistryTests`. `docs/PARITY.md` (`check.project`, `check.duplicate.tags`, `env.plugins.manage` + nouvelles lignes `project.revision.*`, section CLI) mis à jour avec le nom du test.
- `dotnet build LammeCAD.sln -warnaserror` sans avertissement ; couverture Domain (Verification, Revisions, Plugins) > 90 %, Application (Verification, Revisions) > 80 % — mesurée si un collecteur est ajouté, sinon écart noté dans `docs/PROGRESS.md` comme en P8.

## 10. Risques et parades

| Risque | Parade | Test |
|---|---|---|
| `.vcad` forgé : SQL (déclencheurs, vues), JSON géant, Id en double, références pendantes | lecture seule, seules des requêtes `SELECT` sur `entities`/`revisions`, `integrity_check`, limites existantes, validation `Load` | fichiers forgés de P0 rejoués en CLI |
| Révision forgée : bombe de décompression, JSON profond, empreinte falsifiée | flux borné, ratio, JSON strict, empreinte, validation staged ; révision corrompue isolée | § 9 Fichier |
| Chargement de DLL / exécution de code via « extension » | aucun chargement de code (ADR-0011 § 3) ; fichiers exécutables ignorés et signalés | invariant 9 |
| Déni de service par expression régulière d'extension | `NonBacktracking` + délai + longueur ≤ 256 | G6 |
| Traversée de chemin / liens symboliques dans une extension | noms de fichiers simples, confinement, refus des points d'analyse | G6 |
| Injection dans le terminal (séquences ANSI) ou dans le tableur | nettoyage § 7.2, anti-injection de formules existante | test CLI dédié |
| Écrasement d'un projet par `export` | refus `.vcad`/`.vlib`/entrée, `--force`, écriture atomique | G5 |
| Perte de révisions par une ancienne surcharge `Save` ou par l'autosave | `Save(doc, path)` recopie la table ; autosave avec journal | invariant 7 |
| Restauration partielle laissant un état incohérent | validation complète avant écriture, transaction unique | invariant 6 |
| Croissance du `.vcad` | compression, limites § 4.3, suppression manuelle | test des limites |
| Faux sentiment de conformité | bandeaux § 1, gravités documentées, aucun libellé « conforme » | test de présence des bandeaux |

## 11. Découpage pour le builder (un fichier = un agent à la fois)

| # | Couche | Fichiers attendus | Tests attendus | Dépend de |
|---|---|---|---|---|
| T1 | Domain | `Domain/Verification/Finding.cs` (`Severity`, `RuleDescriptor`, `Finding`, `VerificationReport`, `SkippedRule`, `VerificationSettings`) | `Domain.Tests/Verification/FindingTests.cs` (empreinte, tri, réglages) | — |
| T2 | Domain | `Domain/Verification/VerificationContext.cs`, `Domain/Verification/BuiltInAdapters.cs` (table § 3.2), `Domain/Verification/ProjectVerifier.cs` | `Domain.Tests/Verification/AdapterTests.cs` (exhaustivité des enums, invariant 1, G2), `ProjectVerifierTests.cs` (invariants 2, 3, perf) | T1 |
| T3 | Domain | `Domain/Verification/IntegrityRules.cs` ; exposition des normalisations de repère existantes (`Tagging/Devices.cs`, `Terminals/TerminalNumbering.cs`, `Cables/CableCheck.cs`, `Plc/PlcAddressing.cs`, `Power/PowerBalance.cs`) sans changement de comportement | `Domain.Tests/Verification/IntegrityRulesTests.cs` (G1, cas limites § 12) | T2 |
| T4 | Domain | `Domain/Reports/ReportSources.cs` (`Issues` délègue, `Describe` public), `Domain/Reports/ReportTemplates.cs` (colonnes `severity`, `rule`), `Domain/Verification/VerificationJson.cs` | `Domain.Tests/Reports/IssuesReportTests.cs`, `Domain.Tests/Verification/VerificationJsonTests.cs` | T3 |
| T5 | Domain | `Domain/Revisions/ProjectDiff.cs`, `Domain/Revisions/RevisionPayload.cs` (canonique + empreinte), `Domain/Revisions/DiffJson.cs` | `Domain.Tests/Revisions/ProjectDiffTests.cs` (invariants 3, 5, G3 partie Domain, perf) | — |
| T6 [CRITIQUE] | Application | `Application/Documents/ProjectDocument.cs` (`ValidateWhole` partagé avec `Load`, `Transaction.ReplaceContent`) | `Application.Tests/ReplaceContentTests.cs` (invariant 6, FsCheck undo/redo, G4) | — |
| T7 [CRITIQUE] | Application | `Application/Revisions/RevisionLog.cs`, `RevisionService.cs`, `ChangeSetDiff.cs`, `IClock` (si absent) | `Application.Tests/RevisionServiceTests.cs` (invariant 4, limites, noms, G3, G4) | T5, T6 |
| T8 | Application | `Application/Verification/VerificationService.cs`, `Application/Verification/VerificationCommands.cs`, `Application/Revisions/RevisionCommands.cs` | `Application.Tests/VerificationServiceTests.cs` (réglages = une étape, filtre `check.duplicate.tags`, résultat périmé) | T4, T7 |
| T9 | Domain | `Domain/Plugins/PluginManifest.cs`, `Domain/Plugins/RuleSet.cs` (modèle, validation, évaluateur `IVerificationRule`) | `Domain.Tests/Plugins/RuleSetTests.cs` (4 formes, refus, NonBacktracking) | T2 |
| T10 [CRITIQUE] | Infrastructure | `Infrastructure/Plugins/PluginLoader.cs`, `Infrastructure/Settings/AppSettings.cs` (`ApprovedPlugins`) | `Infrastructure.Tests/PluginLoaderTests.cs` (G6, invariant 9) | T9 |
| T11 [CRITIQUE] | Infrastructure | `Infrastructure/Persistence/ProjectStore.cs` (v2, `MigrationV1ToV2`, `OpenProject`, `OpenReadOnly`, `Save` avec journal, recopie), `Infrastructure/Persistence/RevisionCodec.cs`, `Infrastructure/Recovery/AutosaveManager.cs` | `Infrastructure.Tests/RevisionPersistenceTests.cs` (invariant 7, § 9 Fichier, ouverture v1, refus v2 par lecteur v1) | T7 |
| T12 | Infrastructure | `Infrastructure/Export/VerificationExport.cs`, `Infrastructure/Export/DiffExport.cs` | `Infrastructure.Tests/VerificationExportTests.cs` (xlsx/csv/pdf/json, bandeaux, anti-injection) | T4, T5 |
| T13 [CRITIQUE pour 7.2] | CLI | `src/LammeCAD.Cli/LammeCAD.Cli.csproj` (`AssemblyName` `lammecad`, net8.0, `RollForward=LatestMajor`, copie de `assets/symbols`), `Program.cs`, `CliApp.cs` (`int Run(string[] args, TextWriter stdout, TextWriter stderr, CliEnvironment env)`), `CliArguments.cs`, `CheckCommand.cs`, `ExportCommand.cs`, `DiffCommand.cs`, `CliText.cs` (nettoyage), `LammeCAD.slnx` | `tests/LammeCAD.Cli.Tests/` : `CheckCommandTests.cs`, `ExportCommandTests.cs`, `DiffCommandTests.cs`, `ArgumentsTests.cs`, `ReadOnlyTests.cs` (invariant 8), `ProcessSmokeTest.cs` (un lancement réel du binaire), `references/*.json` | T4, T5, T10, T11, T12 |
| T14 | UI | `UI/ViewModels/MainViewModel.Verification.cs`, `UI/ViewModels/VerificationViewModels.cs`, `UI/ViewModels/RevisionViewModels.cs`, `UI/ViewModels/PluginViewModels.cs`, `UI/RevisionWindow.cs`, `UI/PluginWindow.cs`, panneau « Vérification » (ancré, `MainWindow.xaml.cs`) | `UI.Tests/VerificationUiTests.cs`, `UI.Tests/RevisionUiTests.cs` (scénario d'acceptation) | T8, T10, T11, T12 |
| T15 | Docs | `docs/PARITY.md`, `docs/PROGRESS.md` (P9, écarts, reports § 1), `docs/cli.md` (guide utilisateur en français : synopsis, codes de sortie, formats JSON, exemples d'intégration continue) | — | T14 |

Relectures : T6, T7, T10, T11, T13 (§ 7.2) par un `reviewer` qui n'a pas écrit le code. Ordre conseillé : T1, T5, T6 en parallèle ; puis T2, T7, T9 ; puis T3, T10, T11 ; puis T4 ; puis T8, T12 ; puis T13, T14 ; puis T15.

## 12. Cas limites à couvrir
- Projet vide (un `ProjectInfo`, un folio) : 0 constat d'erreur ; `lammecad check` ⇒ 0.
- Borne réservée non raccordée : aucun `terminal.unwired` ; borne réservée raccordée : `terminal.reserved-terminal-wired` seul.
- Borne dont seul un niveau sur trois est raccordé : non signalée. Borne raccordée uniquement par une âme de câble : non signalée.
- Équipement dont seul un symbole porte l'article (attribut `article`) : non signalé par `device.no-article`.
- Repère identique avec casse ou espaces différents : comportement identique à la détection de doublons de la famille concernée.
- `ProjectInfo.Settings` avec `check.rule.inconnue = "error"` et `check.rule.potential.short-circuit = "rouge"` : deux `check.invalid-setting`, gravité par défaut conservée.
- Restaurer une révision prise avant l'ajout d'un `ProjectInfo.Settings` de vérification : les réglages reviennent à leur état de la révision (ils font partie du contenu).
- Révision créée pendant une transaction ouverte : refusée. Restauration pendant un outil en cours (aperçu de fil) : l'outil est annulé avant.
- Deux révisions de même nom à la casse près : refusé. Renommer vers son propre nom : accepté.
- Révision contenant un symbole absent de la bibliothèque courante : restaurable ; `potential.unknown-symbol` signalé ensuite.
- Révision prise avec un type d'entité inconnu de la version courante (fichier d'une version future) : révision `Corrupted` (« type d'entité inconnu »), projet ouvert.
- `diff` de deux fichiers dont les `ProjectInfo` ont des Id différents : `Removed` + `Added` du `ProjectInfo`, sans erreur.
- `lammecad check` sur un fichier verrouillé par l'interface ; sur un fichier en lecture seule NTFS ; sur un chemin UNC ; sur un nom contenant des espaces et des caractères accentués.
- `--out` dans un dossier inexistant (code 4, aucun dossier créé) ; `--out` = chemin de l'entrée sous une autre casse (refusé).
- Extension sans règles ni exports : chargée, diagnostic d'information. Deux dossiers déclarant le même `id` : les deux refusés.
- Approbation d'une extension, puis suppression de son dossier : l'accord reste en réglage mais rien n'est chargé ; la fenêtre propose de l'oublier.

## 13. Points à trancher par l'utilisateur
1. **Extensions de code** : confirmer qu'aucune DLL n'est chargée en P9 (recommandé). Une extension de code future serait hors processus, signée, avec permissions déclarées : décision et ADR séparés.
2. **CLI en écriture** : faut-il une commande `lammecad revision create` (écriture atomique sous verrou) dès P9 pour l'intégration continue ? Par défaut : non.
3. **Gravités par défaut** du § 3.2 et des règles nouvelles (`device.no-article` en Warning peut être bruyant en début d'étude ; Info possible).
4. **Limites des révisions** (200 par projet, 1 Gio au total) et inclusion du contenu généré dans les révisions (par défaut : inclus, pour une restauration exacte).
5. **Classement PARITY** : révisions et CLI rangées sous F-14 (Fichier) faute de module dédié ; ou création d'un module F-24.
6. **Auteur d'une révision** : champ saisi par l'utilisateur (défaut vide) ; ne jamais lire l'identité Windows sans accord.

## Décisions du builder

Décisions utilisateur appliquées : aucune DLL ni script chargé ; CLI en lecture seule (pas de `revision create`) ; limites 200 révisions / 1 Gio ; pas de champ auteur (colonne `author` conservée, toujours vide, aucune identité lue) ; `device.no-article` en **Information** (spec : Warning).

1. **API publique du contexte** : `ReportContext` étant `internal`, `VerificationContext` a un constructeur public sur `(entités, symboles, articles?, potentiels?, réglages?, bilan?, implantation?, règles d'extension?)` (et un constructeur interne sur `ReportContext`). `Describe`/`FolioNumber` exposés sur le contexte ; `ReportSources.Describe` reste interne (`EntityDescriber` public pour les comparaisons). `InternalsVisibleTo` Domain.Tests ajouté.
2. **Un seul `DeviceModel` par exécution** : surcharges internes `CrossReferenceEngine.Build(..., DeviceModel?)`, `ChannelLinker.Link(DeviceModel, …)`, `LayoutContext.FromReport`, et `ReportContext.CrossRefs` réutilise `Devices` (comportement inchangé).
3. **G1 figé** (potentiels fournis, catalogue d'articles de test) : Error `layout.missing-target` #16, `potential.short-circuit` #9, `tag.duplicate-tag` #3 et #4 ; Warning `cable.no-cores` #14 (sans `cable.cores-missing`), `tag.duplicate-across-kinds` #3, #4, #13 (K1 bornier + 2 équipements), `terminal.unwired` #12 ; Info `device.no-article` #5 (Q1) et #9 (symbole source, équipement sans article : constat justifié).
4. **Règles de borne** : `TerminalNumbering.Check` n'émet ni `reserved-terminal-wired` ni les anomalies issues de `ConnectionLists` (`missing-symbol`, `bridge-joins-potentials`, …) ; `ConnectionLists` recalcule des potentiels et n'est pas appelé. `terminal.reserved-terminal-wired` est donc évaluée par la règle d'intégrité (même définition de « niveau raccordé » que `terminal.unwired`) ; les autres valeurs d'enum de ces sources restent réglables mais ne sont pas relayées.
5. **« Niveau raccordé »** : le potentiel de la broche contient une entité autre que le symbole lui-même (fil ou broche d'un autre symbole), ou une âme désigne le même `SymbolLink`.
6. **`tag.duplicate-across-kinds`** : repères normalisés par `Trim()` puis comparaison ordinale (identique aux détections de chaque famille, casse significative) ; `Related` = objets des **autres** familles seulement.
7. **Contenu généré** : les anomalies de potentiel dont le sujet est une entité générée sont écartées ; un sujet absent du projet est conservé (résultat fourni = vérité).
8. **Règles d'extension** : module `plugin` ; valeurs vides ignorées par `pattern`, `unique`, `range` (seule `required` les signale) ; `field` limité aux champs fixés de `ReportFields` (pas `attr.*`) ; propriétés inconnues refusées (manifeste, règle, contrôle) ; dossier d'extension : sous-dossiers et autres fichiers ignorés et listés.
9. **CLI** : `--plugins` vaut approbation pour l'appel ; `--rules` n'accepte que des identifiants connus (sinon code 2) ; ordre des contrôles : usage, ouverture du projet (3), symboles/catalogue (6), extensions (5) ; export de rapport : modèles prédéfinis ou fichier (pas d'export d'extension en CLI) ; fichier `.lock` présent : avertissement stderr.
10. **Révisions** : au chargement, seules la décompression bornée et l'empreinte sont vérifiées ; le JSON est analysé et validé (`ValidateWhole`) à l'emploi (`Load` lève `InvalidDataException`, message français du service). Une ligne de révision illisible est conservée telle quelle à l'enregistrement (revue P9 : le nombre de lignes, la taille par charge utile et le volume total sont refusés dès la lecture, avant toute décompression ; identifiants en double rendus uniques et la 2e ligne marquée corrompue ; empreinte et nombre d'entités recoupés à l'emploi ; vérification d'empreinte à l'ouverture limitée à un budget global de 256 Mio décompressés, au-delà elle est reportée à l'emploi). Les limites de taille sont vérifiées à la création sur un **majorant** (taille canonique), et exactement à l'enregistrement (256 Mio par révision compressée, 1 Gio au total). `RevisionInfo.StoredBytes` (champ ajouté, valeur par défaut 0) porte ce volume.
11. **Décompression** : le rapport 200 est contrôlé en continu (marge de 256 Kio) pour arrêter une bombe après quelques Mo ; la troncature d'un GZip est détectée par l'empreinte.
12. **Ouverture seule** : `OpenReadOnly` lit directement (connexion `ReadOnly`) ; un fichier déclarant le mode WAL est lu sur une copie temporaire hors de son dossier ; hors journal chaud, la CLI lit toujours une copie temporaire (aucun verrou sur le projet : l'interface peut l'enregistrer pendant l'analyse) ; 2 000 000 entités au plus ; `ProjectFile.SchemaVersion` = version sur disque.
13. **Rapport « Liste des erreurs »** : colonne `module` = identifiant (`potential`…), libellés français non rendus par le modèle ; colonnes `severity`, `rule` ajoutées au modèle (en fin), `fingerprint` disponible comme champ.
14. **Interface** : panneau = onglet « Vérification » du panneau Résultats ; fenêtre de réglages = `EditForm` générique ; `project.revision.compare`/`restore`/`delete` sans paramètre utilisent la révision choisie dans la fenêtre des révisions, sinon l'ouvrent ; `Aller à` sur un objet logique non dessiné sélectionne l'objet dans les arbres.
15. **Tests existants adaptés** (conséquence de la spec) : `CurrentVersion` = 2, migrations synthétiques décalées en v2→v3, `ReportEngineTests` (identifiants de règle).
16. **Non vérifié** : affichage réel des fenêtres/onglet WPF ; couverture de code ; performances en Release ; `Save` + `AutosaveManager` avec plusieurs centaines de Mio de révisions ; invariant 1 sur les fabriques privées des tests P3-P7 (couvert par G1 enrichi et le projet d'implantation G2).
17. **Revue P9, écarts d'invariants** : l'invariant 4 est testé en FsCheck (`ReplaceContentPropertyTests`, séquences Add/Update/Remove/RemoveCascade/déplacement de folio avant et après R) ; l'invariant 6 aussi (cinq classes de cibles invalides, transaction en cours, piles). Un changement de folio sous un même Id n'est pas possible par `Update` (refusé par le document) : il n'est atteint que par `ReplaceContent`, qui l'accepte ; les propriétés l'exercent par `ReplaceContent`. Aucun invariant n'est abandonné.
18. **`--out`** : tout `:` après la lettre de lecteur est refusé (flux NTFS secondaire) ; `TableExport.AtomicWrite` refuse un nom de fichier contenant `:` et construit le temporaire dans le dossier de la cible.
19. **Sortie texte CLI** : outre les contrôles C0/C1, sont remplacés U+061C, U+200E/F, U+202A-202E, U+2066-2069, U+2028/9 et les demi-codets isolés (usurpation visuelle « Trojan Source »).
