# Revue P18 — L7-h dispositions, mesures, bout en bout (6c5c881)

Relecteur indépendant (non-auteur). Référentiels : `docs/specs/18-refonte-ui-2026.md` § 9-11, `CLAUDE.md`.
Aucun code modifié. Builder en parallèle : pas de build, tests lancés `--no-build` sur les binaires du commit.

## Vérifications exécutées

| Vérification | Résultat |
|---|---|
| Infrastructure `CatalogVersioningTests` (dont B3 FsCheck, 40 graines) | 29/29, 1 min 51 s la classe |
| UI `Redesign.PresetTests`, `EndToEndTests`, `GestureNameTests`, `FolioActivationTests`, `WorkspaceStoreTests` | 53/53, 18 s |
| `PerformanceTests` (Release) | non relancé ; échec connu consigné dans PROGRESS (panneau ~250 ms > 100) |

## Bloquants

Aucun.

## Majeurs

**M1 — Échec d'application d'une disposition : les onglets de folios disparaissent** — `src/LammeCAD.UI/MainWindow.xaml.cs:210-224`.
`Deserialize` annule tous les `LayoutDocument` (callback l. 238) ; seul le chemin nominal appelle `ReattachFolios()`. Dans le `catch`, la
disposition précédente est rechargée par ce même `Deserialize` donc **sans documents**, et `ReattachFolios()` n'est pas appelé.
Scénario : `%APPDATA%\LammeCAD\workspaces\x.layout.xml` = `<LayoutRoot><RootPanel Orientation="Diagonal"/></LayoutRoot>` (passe
`CheckXml` : bien formé, racine attendue) -> commande « charger l'espace x » -> `XmlSerializer` lève -> message d'échec, panneaux rétablis,
plus aucun onglet de folio (I6 : « sans perdre ni panneau ni folio »). Le test D7 (`tests/LammeCAD.UI.Tests/WorkspaceStoreTests.cs:235-248`)
ne contrôle que les panneaux après l'échec. Antérieur à L7-h mais dans le périmètre « restauration » du lot. Déduit du code, non exécuté.
Correction : `ReattachFolios()` après la restauration dans le `catch` ; dans D7, `Docs().Should().Be(folios)` après l'échec, plus un cas
« valide pour `CheckXml` mais refusé par AvalonDock » (enum invalide, `DockWidth="abc"`).

**M2 — Fichiers hors liste, dont un module [CRITIQUE]** — spec § 11 : « Un fichier hors liste = retour à l'architecte ».
Hors liste L7-h : `Infra/Persistence/SqliteFile.cs`, `Infra/Articles/SqliteArticleCatalog.cs` (persistance, [CRITIQUE]),
`T.Infra/CatalogVersioningTests.cs`, `App/Commands/CommandRegistry.cs` et `UI/ViewModels/MainViewModel.Shell.cs` (lot L7-c),
`UI/ViewModels/Support.cs`, `T.UI/Rig.cs`, `docs/PARITY.md`, `docs/PROGRESS.md`, `docs/user/fr/prise-en-main.md` (intégrateur).
Comportement de production des deux fichiers Infra inchangé (voir P1), mais la règle de processus n'est pas respectée.
Correction : validation explicite de l'architecte notée dans PROGRESS, ou sortir l'accélération de B3 dans un lot Infra.

**M3 — `window.panel.<id>` masque un panneau invisible au lieu de le montrer** — `MainWindow.xaml.cs:160-166`.
`IsPanelShown` = « ni masqué ni replié » : un onglet non sélectionné d'un volet partagé compte comme montré. Disposition par défaut :
`history` et `layers` dans le même volet (`MainWindow.xaml:140-145`), Historique sélectionné -> « Panneau Calques » -> `Hide()`. L'utilisateur
voulait le voir et doit relancer la commande. Idem pour tout volet à onglets d'une disposition utilisateur. S14 ne le voit pas (double bascule).
Correction : si montré mais `!IsSelected` (ou volet réduit), `IsSelected = IsActive = true` au lieu de `Hide()` ; test sur history/layers.

**M4 — Correctif « onglet Vérification » partiel** — `src/LammeCAD.UI/ViewModels/MainViewModel.Verification.cs:83`.
Onglets : 0 constats, 1 repères, 2 électrique, 3 raccordements, 4 Vérification (`CheckPanel`), 5 Journal (inchangé depuis P9).
`RunCheck` (`check.project`, y compris le bouton du panneau) appelle toujours `ResultsTabRequested(5)` = Journal, alors que les constats sont
rafraîchis dans l'onglet 4. Inversement, `layout.check` (`MainViewModel.Layout.cs:308`) et les longueurs (`MainViewModel.Daily.cs:211`) écrivent
au Journal mais ouvrent l'onglet 4. Même cause que le défaut corrigé pour la recherche. Noté « À trancher » dans PROGRESS, mais
`A_requested_diagnostic_tab_shows_a_hidden_diagnostics_panel` utilise `check.project` sans contrôler l'onglet.
Correction : constantes nommées (`DiagnosticsTabs.Verification = 4`, `Journal = 5`) pour tous les appelants, et un test par commande.

## Mineurs

- **m1 — `SkipDiskSync` : garde-fou non testé** (`src/LammeCAD.Infrastructure/Persistence/SqliteFile.cs:33-38`). Aucun test ne vérifie
  qu'une connexion de production reste en `synchronous=FULL` (2) sans le drapeau : une régression (défaut inversé, drapeau resté à
  `true`) passerait inaperçue. Ajouter `Connect(...)` -> `PRAGMA synchronous` = 2, et le même contrôle dans un `Task.Run` lancé après
  le `finally` de B3.
- **m2 — `AsyncLocal` hérité par les tâches filles** : une tâche, un minuteur ou un `Task.Run` créés pendant B3 garderaient `true`
  après le `finally` (copie du contexte d'exécution). Sans effet aujourd'hui (B3 synchrone) ; à noter dans le commentaire du champ.
- **m3 — Nom réservé : parcours incohérent** (`MainViewModel.Files.cs:245-253`). « schematic » passe `CheckName`, puis `Save` lève une
  `ArgumentException`, interceptée par `Io` et affichée en **erreur** avec le gabarit `p14.ws.apply.fail` (« échec d'application »).
  Refuser plutôt dès la saisie (`Ui.Warn(layouts.name.preset)`). De plus, `List`, `Load` et `Delete` acceptent un `Schematic.layout.xml`
  déjà présent (version antérieure ou fichier déposé) : il est listé et chargeable, mais ne peut plus être réenregistré. Le masquer
  ou le signaler.
- **m4 — Disposition hostile avec un `ContentId` en double (non vérifié, à tester)** : `Deserialize` affecte le même `UserControl` à
  deux `LayoutAnchorable`. Le placement visuel lèverait à la mise en page, hors du `try`, donc sans restauration. C'est dangereux si
  la disposition est ensuite capturée dans `last.layout.xml` à la fermeture (échec à chaque démarrage). Correction :
  `e.Cancel = true` pour un `ContentId` déjà servi dans le callback, et un test « deux `explorer` visibles ».
- **m5 — Scénarios qui contournent l'UI.** La spec autorise « fenêtre non affichée ou ViewModel », ce n'est donc pas une
  non-conformité.
  - S3 : le survol (`SymbolOver`) passe par le canevas, mais le dépôt appelle `FolioViewModel.DropSymbol` directement : le
    gestionnaire `Drop` (conversion DIP vers monde) n'est pas couvert.
  - S4, S6, S7 : les clics passent par `FolioViewModel.PointerMove/Down/Up`, pas par les événements souris de `FolioCanvas`
    (capture, DPI, accrochage du canevas non exercés).
  - S5 : écrit `PropertyRow.Text`, sans passer par le `TextBox` de l'inspecteur ni par sa liaison.
  - S11 : le pan appelle `PanByPixels`, le glisser bouton du milieu n'est pas couvert ; la molette est réelle.
  - S14 (et S1, S2, S8, S10, S12, S13) : `Registry.Execute`, sans menu ni bouton. C'est faible pour S14, dont le menu « Fenêtre »
    n'est pas parcouru ; acceptable pour les autres.
  - Solides : S6 (W et Échap par la vraie chaîne clavier) ; S9 (chaque raccourci par défaut relu par `Gestures.From`, Ctrl+K depuis
    un champ, Ctrl+PageDown puis Ctrl+PageUp sans pause, soit le cas de la boucle) ; S10 (état exact à chaque pas) ; S12 (disque
    réel) ; S13 (`ThemeAudit` et `ui.json`).
  - Réserve sur `Keys.Press` : c'est un `PreviewKeyDown` synthétique levé par `RaiseEvent`. Ni l'`InputManager`, ni les
    `InputBindings`, ni le traitement propre au `TextBox` ne sont exercés (`Handled` non vérifié pour Ctrl+K depuis `LibSearch`).
- **m6 — Titres de panneaux** : `_panelTitles` est figé à la construction (`TryAdd`) puis réécrit en chaîne statique à chaque
  chargement. Avec un changement de langue à chaud (i18n prévue), les titres resteraient dans l'ancienne langue.
- **m7 — Mesures** : `dotnet test -c Release` est rouge (panneau ~250 ms) ; la netteté à 150/200 % et les animations ne sont pas
  mesurées. C'est consigné dans PROGRESS, conformément à la spec (« jamais neutralisée »).

## Points vérifiés sans défaut

- **P1 [CRITIQUE] `SkipDiskSync` en production** : il n'est pas activable sans réflexion. Le champ est `internal` et
  `InternalsVisibleTo` ne vise que `LammeCAD.Infrastructure.Tests` (`src/LammeCAD.Infrastructure/LammeCAD.Infrastructure.csproj:4`).
  Par défaut il vaut `false` : `ApplyDurability` ne fait rien en production et `synchronous` reste au défaut SQLite (FULL).
  Restent intacts : l'écriture atomique (temporaire puis `File.Move`), `integrity_check` et `trusted_schema=OFF`. La portée
  `AsyncLocal` et `Pooling=false` empêchent toute fuite vers les tests parallèles ou les connexions en pool. Avec
  `synchronous=OFF`, l'atomicité est conservée face à un plantage applicatif, mais pas face à une coupure de courant : acceptable
  dans le seul B3. Le `try/finally` de B3 est correct, car la `Property` est évaluée immédiatement (`bool.ToProperty()` / `Label`),
  pas paresseusement.
- **Ctrl+PageDown** : `Key.Next` et `Key.PageDown` sont la même valeur. `Gestures.From` rend « PageDown » et `CommandRegistry`
  normalise « Next/Prior », donc les anciens profils restent valides (test dédié).
- **Boucle de changement de folio** : une demande d'activation périmée est ignorée ; `ActivateRequested` n'a qu'une source, le
  mutateur `ActiveFolio`. Le test borne à 50 et attend exactement 2 changements.
- **Calques et bibliothèque après une disposition** : les panneaux sont désormais retrouvés par `ContentId`.
- **Préréglages** : 4 XML embarqués, `CheckXml` à chaque lecture, conformes au tableau du § 9 (diagnostic replié ou agrandi,
  onglets). `layout` ouvre `window.layout`. Le document et l'annulation ne sont pas touchés. `IsReservedName` est insensible à la
  casse.

## Traité / non traité

- **M1** : non reproduit. Avec `Orientation="Diagonal"` et `DockWidth="abc"` (acceptés par `CheckXml`), les deux onglets de folios sont
  présents après l'échec, avant tout correctif. `ReattachFolios()` est tout de même appelé dans le `catch`, par précaution ; test de
  non-régression ajouté.
- **M2** : consigné ici seulement (fichiers hors liste L7-h, dont deux de persistance [CRITIQUE]) ; validation de l'architecte à obtenir.
- **M3** : traité. Un onglet à l'arrière-plan est activé, pas masqué.
- **M4** : déjà traité par 452ac4b (vérifié : constantes `VerificationTab = 4`, `JournalTab = 5`, test par commande ; `layout.check` sans test dédié).
- **m1** : traité (`DiskSyncGuardTests`).
- **m3** : traité. Nom réservé refusé par un avertissement à la saisie ; un ancien fichier de ce nom reste chargeable et est signalé.
- **m4** : traité. Un `ContentId` déjà servi est ignoré.
- **Non traités** : m2 (`AsyncLocal` hérité), m5 (scénarios qui contournent l'UI), m6 (titres au changement de langue), m7 (mesures Release).
- **`ProjectDocument.Indexed<T>`** : aucun chemin d'écriture ne laisse un cache périmé (tout passe par `SetRaw` ou `Load`) ; tests ajoutés
  (`IndexedInvalidationTests`).
