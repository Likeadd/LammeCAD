# Spec 18 — Refonte UI/UX 2026 (bloc 7, L7)

Statut : spec architecte, 2026-11-25. ADR-0021. Audit : `docs/audit-ui-2026.md`. Réutilise les specs 12 (§ 0 propriété), 16 (DXF, tableur) et 17 (jetons, `ThemeAudit`).
Abréviations : `UI/`, `App/`, `Dom/`, `Infra/` = `src/LammeCAD.{UI,Application,Domain,Infrastructure}/` ; `T.UI/`, `T.App/`, `T.Dom/`, `T.Infra/` = projets de test correspondants.

## 1. Invariants
- **I1** Non modifiés (contrôle `git diff --stat` par lot) : `LammeCAD.Rendering`, `App/Documents`, `App/Tools` (ajout du seul `ContextToolbarCatalog.cs` en L7-f), `Dom/` hors ajouts `Dom/Exchange/Neutral`, schéma `.vcad`. Références PNG de Rendering identiques.
- **I2** Toute édition passe par une commande ou un service existant, donc une `Transaction`. Préférences, favoris, dispositions, onglets ouverts : hors document, sans `ChangeSet`.
- **I3** Un projet antérieur ouvert puis enregistré sans modification garde les mêmes entités.
- **I4** Couleurs : seulement `DynamicResource Volt.*` dans `UI/Panels` et `MainWindow.xaml`, aucun littéral hors `Transparent` ; `ThemeAudit` vide dans les 4 modes effectifs.
- **I5** Texte ≥ 4,5:1 sur Bg, Surface, SurfaceAlt, Field ; états, contours de contrôle, focus ≥ 3:1. Un état n'est jamais porté par la couleur seule.
- **I6** Les `ContentId` `explorer, history, layers, results, properties, library, preview` restent valides ; une disposition antérieure se charge sans perdre ni panneau ni folio, sinon la précédente est rétablie.
- **I7** Toute commande reste accessible par menu et par recherche ; aucun id ni raccourci par défaut existant ne change.
- **I8** Clés fr et en à parité ; aucune clé en double entre dictionnaires.
- **I9** Icônes dessinées ici (grille 16) ; rien de repris d'un autre logiciel.
- **I10** Échange : source jamais modifiée ; aucune entité créée avant validation ; un refus ne laisse rien ; potentiels toujours recalculés.

## 2. Socle (L7-a) — découpage, presque sans changement visuel
```csharp
// UI/ViewModels/MainViewModel.Hooks.cs ; implémentation au plus une fois, dans le fichier du lot ; non implémenté = aucun effet
partial void RegisterShellCommands();        // L7-c
partial void RegisterExplorerCommands();     // L7-d
partial void RegisterInspectorCommands();    // L7-e
partial void RegisterCanvasCommands();       // L7-f
partial void RegisterAdapterCommands();      // L7-g
partial void RegisterLayoutPresetCommands(); // L7-h
// appel : constructeur, après RegisterAppearanceCommands et avant l'import du profil de raccourcis

// UI/UiServices.cs : corps par défaut, les doublures existantes compilent sans changement
void ShowImportAssistant(MainViewModel vm) { }
void ShowGlobalSearch(MainViewModel vm) { }
// UI/UiFactories.cs : posées par le lot propriétaire (initialiseur de module de son fichier) ; nulles = sans effet
public static class UiFactories { public static Action<MainViewModel, Window?>? ImportAssistant, GlobalSearch; }

// App/Commands/DragFormats.cs
public static class DragFormats { public const string SymbolKey = "LammeCAD.SymbolKey", FolioId = "LammeCAD.FolioId"; }
// App/Localization/Text.cs : Strings, puis Strings_{Theme,Shell,Explorer,Inspector,Canvas,Exchange,Layouts} (souligné : jamais lu comme une culture)
```
- `UI/Panels/` : `TopBarPanel, StatusPanel, ExplorerPanel, HistoryPanel, LayersPanel, InspectorPanel, LibraryPanel, PreviewPanel, DiagnosticsPanel, FolioHost` (`.xaml` + `.xaml.cs`). Chaque panneau reçoit le ViewModel par `DataContext`, porte ses gestionnaires, n'accède jamais à `MainWindow`. `MainWindow` conserve cadre, docking, raccourcis, espaces de travail et renvoie en `internal` les contrôles lus par les tests.
- `TagIssueRow` et `ConnectionTableRow` déplacés tels quels vers `UI/ViewModels/DiagnosticRows.cs` (propriété L7-f ensuite) ; `LibraryViewModel` et ses nœuds vers `UI/ViewModels/LibraryViewModel.cs`.
- Littéraux de couleur du bandeau de calcul et de la vérification : jetons Warning/Error existants (**seule** différence visuelle admise).
- Dictionnaires `Themes/Icons.{Shell,Explorer,Inspector,Canvas,Exchange,Layouts}.xaml` et `.resx` de domaine créés vides, fusionnés par `MenuBuilder.LoadIcons` et `Text`.

**Critères** : tests existants verts **sans changer une assertion** (`ResultsTabRequested` garde ses index) ; `MainWindow.xaml` ≤ 130 lignes ; disposition d'une version précédente rechargée ; aucun littéral de couleur ; test « aucun panneau ne référence `MainWindow` » ; test clés en double.

## 3. Thème 2026 (L7-b)
| Jeton | Sombre | Clair | Usage |
|---|---|---|---|
| Bg | #171B23 | #F3F5F8 | fond |
| Surface | #202733 | #FFFFFF | panneaux, menus, barres |
| SurfaceAlt | #273140 | #E9EDF2 | surfaces secondaires |
| Field (nouveau) | #171B23 | #FFFFFF | champs et listes ; `SystemColors.Window` |
| Border | #354153 | #D5DBE3 | séparateur décoratif |
| BorderStrong (nouveau) | #8390A3 | #747F90 | contour de contrôle |
| Text / TextMuted | #EDF2F7 / #A2AEBD | #1B2430 / #566273 | |
| Accent | #389BFA | #1764C0 | Highlight ; texte dessus par `Contrast.BestTextOn` |
| Success (nouveau) | #31B982 | #1B7A53 | |
| Warning (nouveau) | #E9AD49 | #8A5A00 | |
| Error (nouveau) | #E45D65 | #C22F3A | pictogramme, aplat |
| ErrorInk (nouveau) | #EF8087 | #C22F3A | texte d'erreur |

Rapports minimaux calculés (pire fond) : sombre Text 11,66, TextMuted 5,83, Accent 4,52, Success 5,25, Warning 6,59, ErrorInk 5,07, BorderStrong 4,05 ; clair Text 13,31, TextMuted 5,27, Accent 4,93, Success 4,52, Warning 5,04, Error 4,75, BorderStrong 3,45.
- `InterfacePalette` reçoit les champs manquants ; `SystemColors()` : Window = Field. Contraste élevé et noir et blanc : `Field = Window`, `Border = BorderStrong = TextMuted`, rendu inchangé. Paires ErrorBg/Text, WarningBg/Text existantes conservées. `AllColors` et `ThemeAudit` couvrent les nouveaux jetons.
- Typographie (échelle comprise) : `Volt.FontTitle` (+2, demi-gras), `Volt.FontSection` (+1, demi-gras), `Volt.FontSize` (libellés), `Volt.FontValue` (= base, chiffres tabulaires), `Volt.FontSecondary` (max(11, base − 1)). Famille par défaut : `Segoe UI Variable Text, Segoe UI`, constante de `ChromeResources` (la saisie utilisateur refuse toujours la virgule).
- Défauts du modèle : taille 13, coins 4. `ui.json` n'est ni migré ni réécrit.

**Critères** : tests A1 avec ces littéraux ; I5 exhaustif (4 modes, 8 accents, FsCheck accent) ; `ui.json` explicite (12, coins 0, cadre Custom, accent) relu à l'identique ; R1-R5 spec 17 ; A3 (impression, exports) octet pour octet ; palettes contraste élevé et noir et blanc identiques aux littéraux d'avant ; aucun texte effectif < 11 px à l'échelle 1 sauf réglage utilisateur explicite de 10.

## 4. Barre supérieure, état, recherche (L7-c)
- **Ligne 1** (≤ 40 px × échelle) : marque, nom du projet et `*`, enregistrer, annuler, rétablir, accès rapides (ouvrir, imprimer, zoom ajusté), champ de recherche, paramètres (apparence, raccourcis, langue), bouton « Menus » (tous les menus actuels ; Alt et F10 l'ouvrent).
- **Ligne 2** : 9 domaines ; le domaine actif montre ses commandes. `NavigationCatalog` pur (`NavDomain(Id, TitleKey, Menus)`) :

| Domaine | Menus du registre |
|---|---|
| Projet | Fichier, Édition, Affichage, Révisions, Outils, Fenêtre, Aide, et tout menu non listé |
| Schématique | Insertion, Tableaux et circuits |
| Composants | Composants, Catalogue d'articles |
| Bornes-connecteurs | Borniers/Connecteurs |
| Fils-câbles | Fils/Câbles |
| Automates | Automates |
| Implantation | Implantation |
| Rapports | Rapports |
| Vérification | Vérification |

Hors place : bouton « Plus », jamais de troncature. `CanExecute` respecté.
- **État** : X, Y (mm, 2 décimales), zoom %, échelle (1:n de la vue d'implantation, sinon « — »), pas de grille et grille active, accrochage, calque courant, outil, nombre sélectionné, chemin (tronqué en premier). Clic grille/accrochage = `view.grid.toggle` / `view.snap.toggle`.
- **Recherche** `tools.search` (Ctrl+K) : popup non modale. `GlobalSearchService(IReadOnlyList<ISearchSource>)` pur : `Query(string text, int max, CancellationToken) → IReadOnlyList<SearchHit>` ; `SearchHit(Kind, Title, Detail, Score, Target, Enabled)`. Sources : commandes, outils, symboles, folios, composants, vérifications (règles et derniers constats). Casse et diacritiques ignorés, tous les mots requis, préfixe > mot > sous-chaîne, 50 résultats dont 12 par genre ; préfixes `>` `#` `@` `:`. Flèches, Entrée, Échap ; le focus revient au canevas. Commande indisponible : visible, désactivée.
- `CommandRegistry.CommandFor` : surcharges avant défauts, puis ordre d'id.

**Critères** : 1366 × 768, échelles 1/1,5/2, polices 13/18, deux cadres, fr/en : `TransformToAncestor` de chaque élément visible dans la fenêtre, barre ≤ 2 lignes ; chaque id du registre atteignable (I7) ; Ctrl+K absent des autres défauts, fonctionne depuis un `TextBox`, et une surcharge utilisateur de Ctrl+K l'emporte ; Ctrl+Shift+P inchangé ; recherche sur 10 000 composants, 1 000 folios, 700 symboles ≤ 50 ms.

## 5. Explorateur (L7-d)
- `ExplorerNode(Id, Kind, Text, IsModified, Children, Actions)` ; vues Projet (folios par genre, compteurs), Folios, Composants, Bornes, Câbles, Automates, Calques. `Actions` = ids de commandes existantes exécutables sur ce nœud (menu contextuel, F2, Suppr) ; pas de commande = pas d'action affichée.
- Recherche commune gardant les ancêtres, expansion restaurée ensuite ; tout développer, tout réduire ; arbre virtualisé (`Recycling`) ; mise à jour par différence, sélection et expansion conservées.
- Glisser-déposer : folios uniquement. `FolioOrderService.Move(folio, index)` = une transaction de renumérotation unique et continue (mêmes règles que `folio.renumber`), refusée si le document est en lecture seule ou en transaction. Autres nœuds : dépôt refusé.
- `ModificationTracker` (App, pur) : base = entités au dernier enregistrement ; id modifié si l'entité courante ≠ base (égalité de valeur) ; l'annulation efface la marque ; une suppression marque le folio parent ; chargement et `MarkSaved` remettent à zéro ; un changement coûte O(taille du `ChangeSet`).

**Critères** : marque posée, effacée par annulation exacte et par enregistrement ; FsCheck : après toute suite faire/annuler/rétablir, ensemble marqué = différence complète ; 5 000 composants : filtre ≤ 100 ms, ≤ 200 conteneurs réalisés ; déplacement annulé en une étape, numéros uniques ; suppression d'un folio confirmée comme aujourd'hui.

## 6. Inspecteur et bibliothèque (L7-e)
- `InspectorBuilder` → `InspectorSection(Id, Title, Rows)` dans l'ordre Général, Repérage, Électrique, Référence matériel, Connexions, Attributs, Position/dimensions ; descripteurs par type d'entité ; section vide masquée. Propriété non modifiable **affichée** avec motif (calculée, non applicable, calque verrouillé). Deux sections ouvertes par défaut, état mémorisé ; recherche sur libellé et valeur.
- `PropertyRow` implémente `INotifyDataErrorInfo` : saisie invalide = texte conservé, erreur sous le champ, aucun `ChangeSet`. Services existants inchangés (`TaggingService`, transactions). Sélection multiple : propriétés communes, valeur « mixte », une transaction, tout ou rien. Changement de sélection pendant la saisie : appliqué à l'entité d'origine ou abandonné si elle n'existe plus, jamais à la nouvelle.
- `LibraryIndex` (App) : norme > catégorie > sous-catégorie (« / »), recherche asynchrone annulable. Vignettes par `RenderSymbolPreview` dans `SymbolThumbnailCache` (LRU 256, clé = symbole, palette, DPI), seulement pour les éléments visibles, panneau virtualisé. Fiche : nom, clé, norme, catégorie, broches, dimensions.
- `LibraryPrefsStore` : favoris et 30 derniers insérés, `library-prefs.json` ≤ 256 Kio, écriture atomique ; illisible = vide, clés inconnues conservées mais masquées. Glisser = `DragFormats.SymbolKey`.

**Critères** : frappe ≤ 60 ms sur 700 symboles (première réponse) ; ≤ 60 vignettes rendues à l'ouverture ; sections attendues pour symbole, fil, borne, câble, texte, folio ; erreur sans `ChangeSet` ; édition multiple annulée en une étape ; fichier de préférences corrompu sans exception.

## 7. Canevas, onglets, diagnostic (L7-f)
- `ContextToolbarCatalog` (App/Tools, pur) : id d'outil → ids de commandes existantes ; superposée au canevas (`ContextToolbar`), une ligne, jamais de changement de taille du canevas.
- Dépôt de `SymbolKey` : entrée = outil d'insertion existant, survol = `PointerMove` (accrochage existant), dépôt = un `PointerDown/Up`, sortie = outil annulé. Clé inconnue ou lecture seule : `DragDropEffects.None`.
- Onglets `OpenFolios` (en bas) : tous si ≤ 30, sinon actif + 29 premiers ; folio activé = ouvert ; fermer **ne supprime jamais** le folio ; supprimé = onglet retiré ; nouveau folio = ouvert. Glisser un onglet : AvalonDock existant.
- Accrochage : cases grille et objets (`GridEnabled`, `ObjectSnapEnabled`) ; algorithme inchangé. Grille adaptative : existante, inchangée. Fond indépendant : commandes existantes, raccourci vers l'apparence du folio dans la barre contextuelle.
- `DiagnosticsPanel` : Anomalies, Repérage, Câblage, Raccordements, Vérification, Journal (index existants conservés) ; pastille de compteur (0 = masquée) ; clic ou Entrée = navigation ; `ConnectionTableRow` reçoit l'`EntityId` déjà présent dans `ConnectionRow` ; objet absent = message, pas d'exception ; journal ≤ 2 000 lignes ; `VirtualizingPanel.IsVirtualizingWhenGrouping`.

**Critères** : navigation au clic depuis cinq onglets ; dépôt = une étape d'annulation, position accrochée égale à celle de l'outil ; fermeture d'onglet puis enregistrement = mêmes entités ; 500 folios ≤ 30 onglets ; pan = aucun rendu complet (compteur `FolioRasterCache`) ; 10 000 constats ≤ 100 conteneurs ; disposition et `ReattachFolios` ne rouvrent pas les onglets fermés.

## 8. Adaptateurs et assistant (L7-g) [CRITIQUE]
```csharp
// Dom/Exchange/Neutral (pur, records immuables)
public sealed record ExchangeProject(ExInfo Info, ValueList<ExFolio> Folios, ValueList<ExComponent> Components, ValueList<ExPlacement> Placements,
    ValueList<ExWire> Wires, ValueList<ExStrip> Strips, ValueList<ExTerminal> Terminals, ValueList<ExCable> Cables, ValueList<ExCore> Cores,
    ValueList<ExPlc> Plcs, ValueList<ExModule> Modules, ValueList<ExIoPoint> IoPoints, ValueList<ExConnection> Connections);
public enum ItemOutcome { Imported, Converted, Missing, Unrecognized, Error }
public sealed record ConversionItem(ItemOutcome Outcome, string Kind, string SourceId, string Message);
public sealed record LostRelation(string Kind, string SourceId, string Message);
public sealed record ConversionReport(string AdapterId, string Format, string Version, int SourceCount, ValueList<ConversionItem> Items, ValueList<LostRelation> Lost);
public sealed record ExchangePlan(ValueList<Entity> Entities, ConversionReport Report);
public static class ExchangePlanner { public static Result<ExchangePlan, ConversionReport> Plan(ExchangeProject p, ISymbolCatalog symbols, Guid seed); }
// App/Exchange/Adapters
public enum ProbeStatus { Supported, RecognizedOnly, Refused, Unknown }
public sealed record ProbeResult(ProbeStatus Status, string Format, string? Version, string MessageKey, ValueList<string> Alternatives);
public interface IProjectAdapter {
    string Id { get; } ValueList<string> Extensions { get; }
    ProbeResult Probe(string fileName);                       // nom seulement, aucune lecture
    Result<AdapterPreview, ConversionReport> Preview(SourceSnapshot source, AdapterOptions options, CancellationToken cancel); }
public interface ISourceSnapshotFactory { Result<SourceSnapshot, string> Take(string path, long maxBytes, CancellationToken cancel); bool IsUnchanged(SourceSnapshot s); }
public sealed class ImportAssistantService { /* Select → Probe → Preview → Validate → Create ; étape refusée si la précédente manque ou est périmée (Revision) */ }
```
- **Source** : un seul flux `FileMode.Open, FileAccess.Read, FileShare.Read`, SHA-256 pendant la copie vers un dossier temporaire aléatoire, taille contrôlée avant et pendant ; point d'analyse (lien) et flux alternatif refusés ; instantané supprimé à la fin. Nouveau hash avant création, différence = refus. Aucun adaptateur n'ouvre le chemin d'origine (donc pas de `-wal`/`-shm`).
- **SeePrjAdapter** : `.seeprj` (casse ignorée) → `RecognizedOnly`, alternatives `dxf, spreadsheet` ; `Preview` refuse toujours ; **aucun flux ouvert, aucun instantané** (l'assistant s'arrête à `Probe`). Message : format propriétaire non importé, exporter en DXF ou en tableur depuis le logiciel d'origine. `.sep` → `Unknown`. Aucune commande d'export SEE. L'application ne renomme rien.
- **DxfDwgAdapter** : `.dxf` par `DxfImportService` ; `.dwg` → `Refused` (enregistrer en DXF ASCII). Rapport : dessin importé ; une `LostRelation` « connectivité électrique » par import.
- **SpreadsheetAdapter** : `.xlsx`, `.csv` par `ImportService`, profils existants ; rapport traduit de `ImportPlan`.
- **LammeCADNativeAdapter** : `.vcad` par `ProjectStore.OpenReadOnly` sur l'instantané ; version future refusée ; révisions non reprises = une ligne « Missing » chacune ; résultat = nouveau projet sans chemin.
- **XmlDataAdapter** : racine `lammecad-exchange`, espace `urn:lammecad:exchange:1`, `version="1"`, UTF-8, XSD documenté. `XmlReader` en flux, `DtdProcessing.Prohibit`, `XmlResolver = null`, `MaxCharactersFromEntities = 1024`, `MaxCharactersInDocument` = 50 Mi ; 50 Mio, profondeur 16, 500 000 éléments, texte ou attribut 4 096, 10 000 folios. Aucune désérialisation par réflexion. Nœud inconnu du même espace ou d'un autre : `Unrecognized` compté, sous-arbre sauté dans les mêmes bornes.
  Refus intégral : version, id absent/en double/hors `[A-Za-z0-9_.-]{1,64}`, référence orpheline, coordonnée non finie ou > 1e6 mm, fil < 2 points ou non orthogonal, énumération inconnue, racine multiple, document tronqué. Symbole absent du catalogue : composant créé sans placement, placement `Missing`, ses connexions `LostRelation`. Broche inconnue : `LostRelation`, jamais devinée. Potentiels fournis : `Converted` (ignorés, recalculés). Connexion déclarée contredite par la géométrie : la géométrie prime, `LostRelation`.
- **Export XML** LammeCAD : `XmlExchangeWriter` (atomique, déterministe), commande `file.export.xml`.
- **Rapport** : chaque élément source a exactement une issue ; `SourceCount == Items.Count` ; `Lost` compté à part.
- **Création** : XML et natif = nouveau projet, `ProjectDocument.ValidateWhole` avant affectation ; DXF et tableur = nouveau projet ou projet courant, une transaction, `Revision` contrôlée. Échec ou annulation : document courant intact (même référence). Projet modifié : confirmation existante. Projet créé : « modifié », sans chemin.
- **Fenêtre** (`file.import.assistant`) : fichier, format, version, aperçu, options, rapport (CSV, neutralisation des formules), validation ; « Créer » actif seulement sans `Error` et après prise de connaissance des pertes.

**Critères** : ≥ 30 XML hostiles (XXE, expansion, profondeur, NaN, doublons, cycles, UTF-16, troncature) refusés sans exception non typée en < 5 s et < 300 Mio ; aller-retour XML des fixtures = entités du périmètre égales hors ids, réseaux de potentiels identiques ; SHA-256, taille, date d'écriture et contenu du dossier de la source inchangés pour les 5 adaptateurs, après succès, refus et annulation ; `.seeprj` **verrouillé en exclusif** donne la même réponse ; `.seeprj` contenant un DXF ou un XML valide n'est pas importé ; FsCheck sur `SourceCount` ; même graine = même plan ; couche Domain sans `System.Xml`.

## 9. Dispositions, performances, bout en bout (L7-h)
- Préréglages intégrés `schematic, layout, verification, wiring` (XML embarqués, validés par `WorkspaceStore.CheckXml`), commande `window.workspace.preset` (paramètre = id) ; noms réservés, jamais écrasés. Commandes `window.panel.<id>` pour chaque panneau (`CanHide`), panneau masqué conservé par `RememberPanels`.

| Préréglage | Visibles |
|---|---|
| Édition schématique | explorateur, inspecteur, bibliothèque, aperçu, diagnostic replié |
| Implantation armoire | explorateur (Composants), inspecteur, bibliothèque ; ouvre la commande d'implantation existante |
| Vérification | explorateur, diagnostic agrandi (Vérification), inspecteur |
| Câblage | explorateur (Câbles), diagnostic (Raccordements), inspecteur |

- **Mesures** (Release, médiane de 5, 200 folios, 20 000 symboles, 40 000 fils) : fenêtre utilisable ≤ 5 s ; bascule de thème ≤ 300 ms ; folio ≤ 200 ms ; panneau ≤ 100 ms ; mémoire après 50 bascules ± 10 % ; 0 `Redraw` pour un clic de panneau sans effet sur le dessin ; animations ≤ 150 ms, nulles si Windows les désactive ; 100/150/200 % sans flou (pixels du canevas = taille × DPI). Seuils catégorisés `Perf`, hors exécution parallèle ; une mesure dépassée est consignée, jamais neutralisée.
- **14 scénarios** (`EndToEndTests`, `[Fact]` STA, fenêtre non affichée ou ViewModel, sans dépendance à l'écran) : S1 créer un projet ; S2 ajouter un folio ; S3 insérer un symbole (commande et dépôt) ; S4 déplacer/modifier ; S5 propriétés ; S6 conducteur ; S7 connexions (réseau de potentiel attendu) ; S8 repères ; S9 raccourcis (dont Ctrl+K) ; S10 annuler/rétablir (état exact) ; S11 zoom/pan ; S12 sauver/rouvrir (entités égales) ; S13 thème (`ThemeAudit` vide, `ui.json` relu) ; S14 panneaux. Captures `ScreenTheory` en complément : saut compté et nommé ; écran perdu en cours de test = capture uniforme **rejetée** (échec explicite), jamais de PNG faux.

## 10. Porte F1 — cadre de fenêtre (L7-h)
`Custom` devient le défaut d'un réglage absent si : B1 étendu à la nouvelle barre vert à 1366/1400/1920, échelles 1/1,5/2 ; **et** capture réelle (titre, boutons, plein écran) correcte ; **et** Alt+Espace, double clic et bords vérifiés. Sinon `Native` reste le défaut et l'écart est noté dans PROGRESS.

## 11. Lots
Phases : **1** L7-a seul → **2** L7-b ∥ L7-g → **3** L7-c ∥ L7-d → **4** L7-e ∥ L7-f → **5** L7-h seul. Les lots d'une phase n'ont aucun fichier commun. Un fichier hors liste = retour à l'architecte. Dans sa phase, chaque lot possède les tests listés ; un autre test existant cassé par lui seul est traité par lui. PARITY, PROGRESS et l'index utilisateur : intégrateur à la fusion.

| Lot | Fichiers **exacts** | Tests |
|---|---|---|
| **L7-a** socle (Opus) | `UI/MainWindow.xaml`, `.xaml.cs`, `UI/MainWindow.Frame.cs`, `UI/Panels/{TopBarPanel,StatusPanel,ExplorerPanel,HistoryPanel,LayersPanel,InspectorPanel,LibraryPanel,PreviewPanel,DiagnosticsPanel,FolioHost}.xaml(.cs)`, `UI/ViewModels/{MainViewModel,MainViewModel.Hooks,DiagnosticRows,LibraryViewModel,PanelViewModels,TaggingViewModels,ElectricalViewModels}.cs`, `UI/{UiServices,UiFactories,MenuBuilder}.cs`, `UI/Themes/Icons.{Shell,Explorer,Inspector,Canvas,Exchange,Layouts}.xaml`, `App/Commands/DragFormats.cs`, `App/Localization/Text.cs`, `App/Localization/Strings_{Theme,Shell,Explorer,Inspector,Canvas,Exchange,Layouts}{,.en}.resx` | `T.UI/Redesign/SocleTests.cs`, `T.App/Localization/DomainStringsTests.cs` |
| **L7-b** thème (Sonnet) | `App/Appearance/{InterfacePalettes,InterfaceTokens,AppearanceSettings}.cs`, `UI/Themes/{ChromeResources,ThemeAudit,VoltDockTheme}.cs`, `UI/Themes/{Controls,WindowChrome,VoltDockTheme}.xaml`, `App/Localization/Strings_Theme{,.en}.resx` | `T.UI/{ChromeResourcesTests,ChromeStyleTests,ThemeTests,FolioAppearanceTests,AppearanceReviewFixUiTests}.cs`, `T.App/Appearance/*`, `T.UI/Redesign/Theme2026Tests.cs` |
| **L7-g** adaptateurs **[CRITIQUE]** (Opus : modèle, planificateur, XML, source ; Sonnet : fenêtre) | `Dom/Exchange/Neutral/{ExchangeProject,ConversionReport,ExchangePlanner}.cs`, `App/Exchange/Adapters/{IProjectAdapter,ImportAssistantService,SeePrjAdapter}.cs`, `Infra/Import/Adapters/{SourceSnapshotFactory,DxfDwgAdapter,SpreadsheetAdapter,LammeCadNativeAdapter,XmlDataAdapter}.cs`, `Infra/Export/XmlExchangeWriter.cs`, `UI/ImportAssistantWindow.cs`, `UI/ViewModels/{ImportAssistantViewModel,MainViewModel.Adapters}.cs`, `UI/Themes/Icons.Exchange.xaml`, `App/Localization/Strings_Exchange{,.en}.resx`, `docs/formats/lammecad-exchange-1.{md,xsd}` | `T.Dom/Exchange/Neutral/*`, `T.App/Exchange/Adapters/*`, `T.Infra/Import/Adapters/*`, `T.UI/Redesign/ImportAssistantTests.cs` |
| **L7-c** haut, état, Ctrl+K (Sonnet) | `UI/Panels/{TopBarPanel,StatusPanel}.xaml(.cs)`, `UI/{MenuBuilder,GlobalSearchPopup}.cs`, `UI/MainWindow.Frame.cs`, `UI/ViewModels/{GlobalSearchViewModel,StatusViewModel,MainViewModel.Shell,MainViewModel.Commands}.cs`, `App/Commands/CommandRegistry.cs`, `App/Navigation/{NavigationCatalog,GlobalSearchService}.cs`, `UI/Themes/Icons.Shell.xaml`, `App/Localization/Strings_Shell{,.en}.resx`, `docs/user/fr/raccourcis.md` | `T.UI/{MainLayoutTests,StatusBarThemeTests,WindowFrameTests,ThemeHotSwitchTests}.cs`, `T.UI/Redesign/ShellTests.cs`, `T.App/{CommandRegistryTests,GlobalSearchTests}.cs` |
| **L7-d** explorateur (Sonnet ; suivi et ordre relus Opus) | `UI/Panels/{ExplorerPanel,LayersPanel,HistoryPanel}.xaml(.cs)`, `UI/ViewModels/{ExplorerViewModel,MainViewModel.Explorer,LayerViewModels,ElectricalViewModels,TaggingViewModels,HistoryViewModel}.cs`, `App/Navigation/ModificationTracker.cs`, `App/Projects/FolioOrderService.cs`, `UI/Themes/Icons.Explorer.xaml`, `App/Localization/Strings_Explorer{,.en}.resx` | `T.UI/Redesign/ExplorerTests.cs`, `T.App/{ModificationTrackerTests,FolioOrderServiceTests}.cs` |
| **L7-e** inspecteur, bibliothèque (Sonnet) | `UI/Panels/{InspectorPanel,LibraryPanel,PreviewPanel}.xaml(.cs)`, `UI/{SymbolPreviewCanvas,SymbolThumbnailCache}.cs`, `UI/ViewModels/{PanelViewModels,InspectorViewModel,LibraryViewModel,MainViewModel.Inspector}.cs`, `App/Navigation/LibraryIndex.cs`, `Infra/Settings/LibraryPrefsStore.cs`, `UI/Themes/Icons.Inspector.xaml`, `App/Localization/Strings_Inspector{,.en}.resx` | `T.UI/Redesign/{InspectorTests,LibraryTests}.cs`, `T.Infra/Settings/LibraryPrefsStoreTests.cs` |
| **L7-f** canevas, onglets, diagnostic (Sonnet ; onglets relus Opus) | `UI/Panels/{DiagnosticsPanel,FolioHost,ContextToolbar}.xaml(.cs)`, `UI/FolioCanvas.cs`, `UI/MainWindow.xaml`, `.xaml.cs`, `UI/ViewModels/{MainViewModel,FolioViewModel,DiagnosticRows,IssueRow,VerificationViewModels,MainViewModel.Canvas,MainViewModel.Electrical,MainViewModel.Verification}.cs`, `App/Tools/ContextToolbarCatalog.cs`, `UI/Themes/Icons.Canvas.xaml`, `App/Localization/Strings_Canvas{,.en}.resx` | `T.UI/Redesign/{CanvasTests,DiagnosticsTests}.cs`, `T.UI/{WorkspaceStoreTests,ElectricalUiTests,VerificationRevisionUiTests}.cs` |
| **L7-h** dispositions, mesures, bout en bout (Sonnet ; porte F1 Opus) | `UI/MainWindow.xaml`, `.xaml.cs`, `UI/Workspaces/{WorkspaceStore,LayoutPresets}.cs`, `UI/Workspaces/Presets/{schematic,layout,verification,wiring}.xml`, `UI/ViewModels/{MainViewModel.Project,MainViewModel.Presets}.cs`, `UI/LammeCAD.UI.csproj`, `App/Appearance/AppearanceSettings.cs` (F1), `UI/Themes/Icons.Layouts.xaml`, `App/Localization/Strings_Layouts{,.en}.resx` | `T.UI/Redesign/{EndToEndTests,PresetTests,PerformanceTests}.cs` |

Chaque lot : `dotnet build LammeCAD.slnx -warnaserror` à 0 avertissement, tests verts (sauts d'écran nommés), `docs/reviews/review-p18-l7x.md` par un agent qui n'a pas écrit, un commit. Sans test : refusé.

## 12. Décisions retenues
D1 mode par défaut clair (compatibilité). D2 palettes de folio inchangées, le fond CAO reste indépendant. D3 onglets en bas (dispositions et tests). D4 pas d'Inter sans fichier ni licence OFL. D5 grille adaptative déjà conforme. D6 panneaux `layers`, `history`, `preview` conservés ; Calques aussi dans l'explorateur. D7 glisser-déposer d'arbre limité aux folios. D8 XML = nouveau projet, jamais de fusion. D9 aucune dépendance NuGet nouvelle. D10 cadre natif jusqu'à F1. D11 fenêtres métier existantes conservées ; aucune nouvelle modale hors assistant d'import. D12 `.seeprj` non ouvert, même pour un hash ; l'empreinte de non-modification est contrôlée par les tests. D13 gabarits « coins 4, taille 13 » non imposés à un `ui.json` qui les définit.
