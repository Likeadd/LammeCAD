# Revue indépendante — P18 interface épurée (spec 19)

Périmètre : `git diff 9c815d0 3dbf145` (commits 2e9fbf3, 9b90696, 3dbf145). Relecteur : agent `reviewer` (n'a pas écrit ce code). Aucun fichier source modifié.

Vérifications exécutées :
- `dotnet build LammeCAD.slnx -warnaserror --artifacts-path artifacts/_review` : OK, 0 avertissement.
- `dotnet test --filter "Epure|PresetTests"` : Application 11/11, UI 65 réussis + 1 ignoré.
- Suite UI complète rejouée en habillage épuré (`LAMMECAD_TEST_INTERFACE=epure`) : voir § Résultat en épuré.

Verdict : aucun bloquant au sens « perte de données document / contournement des transactions ». Deux régressions clavier réelles (Échap et Entrée dans le panneau volant) masquées par un test qui ne passe pas par le vrai chemin de routage, une perte silencieuse de la disposition P17 au premier lancement, contraire à la spec § Personnalisation, et une couverture de test de l'habillage par défaut bien plus faible qu'annoncé (I5).

---

## Bloquant

Aucun.

## Important

### I1 — Échap ne ferme pas le panneau volant dès qu'un folio est ouvert, et vide la sélection / annule l'outil à la place
- `src/LammeCAD.UI/Panels/FlyoutPanel.xaml.cs:32` (`KeyDown += OnKeyDown`) et `:65-71` ; `src/LammeCAD.UI/MainWindow.xaml.cs:433` ; `src/LammeCAD.UI/ViewModels/MainViewModel.Commands.cs:143-148`.
- Scénario : projet ouvert (donc `ActiveFolio != null`), clic sur « Bornes » dans le rail, focus sur une tuile ou sur l'arbre des borniers, appui sur Échap. `Window_PreviewKeyDown` (tunnel, s'exécute avant) appelle `HandleToolKey("Escape")`, qui renvoie toujours vrai avec un folio actif, donc `e.Handled = true` : l'événement bouillonnant `KeyDown` n'atteint jamais `FlyoutPanel.OnKeyDown` (abonné sans `handledEventsToo`, et qui teste de toute façon `e.Handled`). Résultat : le panneau reste ouvert et le folio reçoit `ToolKey.Escape` (sélection vidée / outil annulé) alors que l'utilisateur interagit avec le panneau. Exigence spec § 2 « Échap dans le panneau → ferme » non tenue en usage réel ; la doc utilisateur (`prise-en-main.md`) l'affirme.
- Le test `EpureTests.Rail_click_opens_the_flyout...` (`tests/LammeCAD.UI.Tests/Redesign/EpureTests.cs:240-243`) lève directement `Keyboard.KeyDownEvent` sur `win.Flyout` : il saute le `PreviewKeyDown` de la fenêtre et ne prouve rien.
- Correctif : dans `Window_PreviewKeyDown`, avant le registre : si `g == "Escape"`, `_vm.Chrome.IsFlyoutOpen`, `Flyout.IsKeyboardFocusWithin` et la source n'est pas un `TextBox` non vide, alors `_vm.Chrome.Close()`, rendre le focus au canevas actif, `e.Handled = true`, `return`. Test : lever `Keyboard.PreviewKeyDownEvent` puis `KeyDownEvent` depuis une tuile de la vraie fenêtre avec un folio actif et une sélection non vide ; vérifier panneau fermé ET sélection intacte.

### I2 — Entrée sur une ligne du diagnostic n'y navigue plus quand le diagnostic est dans le panneau volant (espace « Contrôle »)
- `src/LammeCAD.UI/MainWindow.xaml.cs:423` : `Diagnostics.IsRowSource(e.OriginalSource)` ne connaît que l'instance ancrée (`Diagnostics`). Le panneau volant crée sa propre instance (`FlyoutPanel.xaml.cs:115`).
- Scénario : épuré, espace « Contrôle », flèches jusqu'à une anomalie, Entrée. La garde P17 échoue, `HandleToolKey("Enter")` marque l'événement traité, et `DiagnosticsPanel.Row_KeyDown` (abonné à `PreviewKeyDown` de la liste, plus bas dans le tunnel, `DiagnosticsPanel.xaml.cs:25,63`) n'est jamais appelé : pas de navigation vers l'anomalie, et Entrée est envoyée à l'outil du folio. Régression d'un raccourci P17 dans la disposition par défaut.
- Correctif : tester aussi `Flyout.DiagnosticsPanelInstance?.IsRowSource(e.OriginalSource) == true` ; plus généralement, ne plus indexer de comportement sur les instances nommées du XAML maintenant que les vues existent en double. Test avec la vraie fenêtre, `PreviewKeyDown` routé depuis une ligne de l'instance volante.

### I3 — Premier lancement : la dernière disposition P17 est écrasée sans retour possible (spec § Personnalisation « sans perte des dispositions enregistrées »)
- `src/LammeCAD.UI/ViewModels/MainViewModel.Presets.cs:74-81` (`StartLayout`, branche `IsFirstRun`) puis `MainViewModel.Files.cs:318-322` (`SaveLastLayout` à la fermeture, `MainWindow.xaml.cs:440`).
- Scénario : utilisateur P17 qui a réarrangé ses panneaux sans enregistrer d'espace nommé (cas courant : la disposition « dernière » est sauvée automatiquement à chaque fermeture). Premier lancement P18 : disposition « Épuré » appliquée ; à la fermeture `last` est réécrit avec la disposition épurée. Basculer en « Classique » applique `schematic.xml`, pas sa disposition : son arrangement est perdu définitivement. Par ailleurs `UiPrefs.Workspace` n'est pas remis à nul : l'interface continue d'annoncer l'ancien espace nommé alors qu'il n'est plus affiché (pré-remplissage de « Enregistrer l'espace », comparaison dans `DeleteWorkspace`).
- Le test `First_launch_is_epure_without_touching_saved_layouts_and_a_saved_choice_is_kept` (`EpureTests.cs:121-133`) ne crée aucune disposition et n'ouvre pas de fenêtre : il ne vérifie pas ce que son nom affirme.
- Correctif : au premier lancement, si `Workspaces.LoadLast()` réussit, l'enregistrer sous un nom non réservé (ex. « Disposition précédente », sans écraser un nom existant) avant d'appliquer « Épuré », et faire restaurer cette disposition par « Classique » quand elle existe ; appeler `SetLastWorkspace(null)`. Test avec la vraie fenêtre : `last` pré-rempli, premier lancement, fermeture, puis vérifier que la disposition d'origine reste chargeable.

### I4 — Préférence hostile ou corrompue : remise à zéro de TOUT `ui.json` (thème, langue, apparence, grille…) persistée dès le démarrage
- `src/LammeCAD.UI/UiSettings.cs:171` (tout `JsonException` donne `new UiSettings()`), `src/LammeCAD.UI/ViewModels/ChromeViewModel.cs:24-27` (`Interface` nul = premier lancement), `:167-180` (`SetMode` puis `SaveUiPrefs`), appelé par `StartLayout` au premier affichage.
- Scénario : `ui.json` contenant un champ P18 de mauvais type (`DockTools` valant `5`, `ShowDock` valant une chaîne, `DockTools` contenant des nombres) : fichier édité à la main, synchronisé, ou écrit par une version future. Le chargement échoue entièrement, réglages par défaut, `IsFirstRun`, et la fenêtre réécrit aussitôt `ui.json` : thème, langue, apparence personnalisée et espace courant sont écrasés sans message. Avant P18 il fallait une action de l'utilisateur pour réécrire le fichier ; P18 ajoute 10 champs typés (surface d'échec plus large) et une écriture automatique au démarrage.
- Correctif : (a) rendre les nouveaux champs tolérants (convertisseur qui ignore une valeur de mauvais type, ou lecture depuis un `JsonElement` comme `AppearanceRaw`) ; (b) si la lecture a échoué alors que le fichier existait, ne pas réécrire au premier lancement (ou copier vers `ui.json.bad`) et journaliser. Test : `ui.json` avec un thème clair et `DockTools` = 5 : le thème clair est conservé et le fichier n'est pas réécrit.

## Mineur

### M1 — Bouton du dock « enfoncé » à tort
- `src/LammeCAD.UI/Panels/ToolDock.xaml.cs:80-85`, `:63`. Le `ToggleButton` bascule `IsChecked` au clic avant d'exécuter la commande ; seul `Registry.Executed` resynchronise. Si la commande lève une exception ou si `Can` devient faux entre-temps (`CommandRegistry.Execute` renvoie faux sans `Executed`), un bouton de commande (ex. `tag.auto`) reste surligné comme outil actif. Correctif : resynchroniser sur `Click` (`Dispatcher.BeginInvoke(SyncActive)`), ou `Button` avec un état « actif » piloté plutôt qu'un `ToggleButton`.

### M2 — Onglets de folios épurés : re-clic sur l'onglet actif le désélectionne ; focus clavier pris au canevas
- `src/LammeCAD.UI/Panels/FolioTabsBar.xaml.cs:72,76`. Re-clic sur l'onglet actif : `IsChecked` passe à faux, `ActiveFolio` inchangé, aucune reconstruction : plus aucune pastille active. `Focusable = true` : après un clic, Espace re-déclenche l'onglet ; les tuiles du panneau volant (`FlyoutPanel.xaml.cs:96`) et les boutons de la surimpression (`FolioHost.xaml`) restent aussi focusables : Espace après la tuile « Nouveau folio » ajoute un second folio. Correctif : forcer `IsChecked = true` sur l'onglet actif après clic et rendre le focus au canevas ; `Focusable=false` pour tuiles/onglets/surimpression comme pour le dock.

### M3 — Options d'interface sans effet en habillage Classique (boutons morts)
- `src/LammeCAD.UI/MainWindow.xaml.cs:222` et `MenuBuilder.MakeInterfaceMenu`. En Classique, `view.statusbar.toggle` coche/décoche sans rien changer (`Status` toujours visible) ; idem dock, carte, mini-barre, libellés du rail. Contraire au principe « pas de bouton mort ». Correctif : `CanExecute = Chrome.IsEpure` pour ces commandes, ou appliquer `ShowStatusBar` aussi en Classique.

### M4 — Informations de la barre d'état perdues en épuré
- `src/LammeCAD.UI/Panels/FolioHost.xaml` (surimpression) vs `Panels/StatusPanel.xaml:13,23-25`. Calque actif, outil courant, nombre d'éléments sélectionnés et échelle ne sont plus visibles par défaut. Le calque actif est le plus gênant (dessin sur le mauvais calque). Correctif : ajouter le calque actif à la surimpression, ou consigner l'écart dans `PROGRESS.md`.

### M5 — `window.space.toggle` change d'habillage avant de valider l'identifiant
- `src/LammeCAD.UI/ViewModels/MainViewModel.Presets.cs:66`. En Classique, exécuter `window.space.toggle` avec un identifiant inconnu (macro, extension, raccourci) applique la disposition « Épuré », remplaçant la disposition courante, puis ne fait rien. Correctif : valider `RailCatalog.Find(id)` (journaliser et sortir) avant `ApplyPreset`.

### M6 — Espaces nommés : l'habillage n'est pas enregistré avec la disposition
- `MainViewModel.Files.cs:257-269`. Un espace enregistré en épuré (tous les panneaux dans `Hidden`) chargé en Classique donne une fenêtre classique sans aucun panneau ; même effet après un plantage entre `SetMode` (écrit immédiatement) et `SaveLastLayout` (écrit à la fermeture). Correctif : mémoriser l'habillage avec l'espace, ou basculer en épuré quand la disposition chargée n'a aucun panneau visible.

### M7 — Abonnements accumulés sur des `PropertyRow` durables
- `src/LammeCAD.UI/Panels/PropertyCard.xaml.cs:150,173`. Les lambdas `row.PropertyChanged += ...` ne sont jamais retirées ; `PropertyRow.Update` conserve l'identité des lignes pour une même cible, donc chaque reconstruction de la carte sur la même cible ajoute des gestionnaires qui retiennent les anciens contrôles. Fuite bornée mais réelle. Correctif : liaisons WPF sur `Error`/`HasErrors`/`Text` au lieu de lambdas, ou désabonnement à `Fields.Items.Clear()`.

### M8 — Champ de la carte : état lecture seule figé
- `PropertyCard.xaml.cs:156`. `IsReadOnly = row.ReadOnly` est lu une fois ; `PropertyRow.Update` peut changer `ReadOnly` (notification émise). Si la cible devient non modifiable, le champ reste éditable : la frappe est ignorée (`_apply` nul) mais reste affichée, sans message. Les règles et la transaction ne sont PAS contournées (tout passe par `PropertyRow._apply`, `Commit`, `Revert`, et `Properties.CommitDraft` avant Ctrl+S/Ctrl+Z — vérifié). Correctif : lier `TextBox.IsReadOnlyProperty` à `PropertyRow.ReadOnly` (OneWay).

### M9 — Coût : parcours complet de l'arbre visuel à chaque notification de `ChromeViewModel`
- `src/LammeCAD.UI/MainWindow.xaml.cs:211,226`. `OnChromeChanged` appelle `ApplyChrome` pour toute propriété (y compris `DockTools`, `CardPinned`, `OpenSpaceId`), qui énumère récursivement tous les descendants visuels du `DockingManager`. Chaque clic sur le rail = un parcours complet + une écriture synchrone de `ui.json` sur le fil UI (`ChromeViewModel.cs:74,219`). Correctif : filtrer sur `IsEpure`/`IsFlyoutOpen`/`ShowStatusBar` ; ne parcourir les volets que sur `IsEpure`.

### M10 — Vues en double
- `FlyoutPanel.xaml.cs:110-130`. Explorateur, bibliothèque et diagnostic existent en deux instances liées au même VM (ancrée + volante), toutes deux abonnées aux événements du VM. Outre I2, `MainWindow.ShowPresetViews` et les accesseurs internes (`ExplorerTabs`, `ResultsTabs`, `LibSearch`…) ne visent que l'instance ancrée. À documenter ; à surveiller pour le coût de rafraîchissement du diagnostic sur gros projets.

### M11 — Thèmes : ombres en noir fixe
- `ContextToolbar.xaml.cs:255`, `PropertyCard.xaml:33`, `ToolDock.xaml:48`. `DropShadowEffect Color="Black"` : seule couleur en dur du lot ; discutable en « contraste élevé » (où les ombres devraient disparaître). Correctif : jeton `Volt.Shadow` ou effet désactivé en contraste élevé.

### M12 — Noms d'espaces P17 devenus réservés
- `LayoutPresets.cs:37`. Un espace utilisateur nommé « Classic » ou « Epure » n'est plus réenregistrable (chargement avec avertissement « legacy »). Impact faible ; à consigner dans `PROGRESS.md`.

### M13 — Tests qui ne prouvent pas ce que leur nom affirme
- `EpureTests.cs:240-243` (Échap, cf. I1) ; `EpureTests.cs:121-133` (« without touching saved layouts » sans disposition ni fenêtre, cf. I3) ; `EpureFloatingTests.cs:390-396` vérifie l'application d'une saisie mais ni l'annulation (un Ctrl+Z doit restaurer « K1 » en une étape), ni le refus d'une valeur invalide par les règles de l'inspecteur, ni Échap (`Revert`). À compléter.

## Résultat en épuré
Rejeu complet de `tests/LammeCAD.UI.Tests` avec `LAMMECAD_TEST_INTERFACE=epure` : **64 échecs / 764 réussis / 7 ignorés** (835). Les mêmes classes en mode par défaut (Classique) : 135/135 vertes (ThemeHotSwitch, Diagnostics, Explorer, Shell, Preset, MainLayout, StatusBarTheme, ReviewL7*).

Échecs en épuré, par famille : `ShellTests.Top_bar_holds_in_two_rows...` (toutes variantes, attendu : la barre épurée n'a qu'une rangée) ; `ThemeHotSwitchTests.R1_no_stale_brush...` (12 couples), `StatusBarThemeTests`, `ThemeTests.C2` (préparation impossible : panneaux ancrés / barre d'état absents, pas d'audit exécuté) ; `ExplorerTests`, `InspectorTests`, `LibraryTests`, `DiagnosticsTests` (dont `Click_and_enter_navigate_from_each_of_the_five_tabs`), `PresetTests`, `ReviewL7cf/L7h`, `WorkspaceLayoutWindowTests`, `FileCommandsUiTests.D7`, `CanvasTests.Context_toolbar...`, `MainLayoutTests.Folio_document_tabs_sit_below_the_canvas`.

### I5 — Le rejeu en épuré annoncé par `Rig.cs` ne fonctionne pas : les scénarios P17 ne sont prouvés qu'en Classique
- `tests/LammeCAD.UI.Tests/Rig.cs:137-140`. Le commentaire affirme que `LAMMECAD_TEST_INTERFACE=epure` « rejoue » les tests P17 en épuré ; en pratique 64 tests échouent, la plupart parce qu'ils supposent les panneaux ancrés, la barre d'état ou les onglets AvalonDock. Conséquence : en habillage par défaut (épuré), l'audit de thème à chaud (popups, panneaux flottants, fenêtres non modales), la navigation clavier du diagnostic (cf. I2), la touche Suppr dans l'explorateur et la virtualisation des listes ne sont couverts par aucun test sur les instances réellement affichées (panneau volant). La spec § Tests attendus (« 4 thèmes lisibles (ThemeAudit) », « 14 scénarios P17 toujours verts ») n'est donc vérifiée que pour la disposition non par défaut.
- Correctif : soit retirer la promesse du commentaire, soit (préférable) ajouter une variante épurée des scénarios critiques qui vise `Flyout.ExplorerPanelInstance` / `DiagnosticsPanelInstance` / `LibraryPanelInstance`, et un `ThemeAudit` à chaud sur la fenêtre épurée avec panneau volant ouvert, carte et dock visibles.

## Points vérifiés sans constat
- Mode test : `MainViewModelOptions.InterfaceMode` n'est renseigné que par `tests/LammeCAD.UI.Tests/Rig.cs:140-143` ; `LAMMECAD_TEST_INTERFACE` n'est lu nulle part dans `src/`. L'option ne sert qu'à défaut de choix enregistré, n'écrit rien et n'accepte que `epure`/`classic` : pas de risque en production.
- Aucune commande supprimée : rangée de domaines et menus classiques accessibles par « ≡ » (`EpureMenu`, Alt/F10 redirigés), Ctrl+K inchangé ; nouvelles commandes au registre avec titres FR/EN (`Strings_Chrome*.resx`) ; toutes les clés `Text.Get`/`local:T` ajoutées existent.
- Carte de propriétés : saisie via `PropertyRow.Draft/Commit/Revert` partagés avec l'inspecteur (mêmes `_apply`, donc mêmes transactions et validations) ; Ctrl+S/Ctrl+Z valident le brouillon via `Registry.Executing` ; touches simples ignorées dans ses champs (`Keyboard.FocusedElement is TextBox`).
- Jetons : tous les `Volt.*` référencés existent ; seules les ombres sont en dur (M11).
- Désabonnements : `TopBarPanel`, `FolioHost`, `PropertyCard`, `ToolDock`, `RailPanel`, `FlyoutPanel`, `FolioTabsBar`, `MainWindow` se désabonnent sur `Unloaded`/fermeture ; aucun minuteur ajouté.
- Mini-barre : recalcul conditionné par une signature (sélection, caméra, révision, outil, glisser/zoom), masquée pendant le zoom molette (`IsZoomPreview`) et le glisser.

---

## Traité / non traité (commit `fix(p18/d)`)

**Traité**
- I1 : Échap dans le panneau volant le ferme avant tout traitement d'outil (`Window_PreviewKeyDown`), focus rendu au canevas ; test par la vraie fenêtre (`EpureReviewTests.Escape_routed_through_the_real_window…`), sélection intacte.
- I2 : la garde « Entrée sur une ligne du diagnostic » connaît aussi l'instance du panneau volant ; test `Enter_on_a_row_of_the_flyout_diagnostics_navigates`.
- I3 : au premier lancement la dernière disposition est enregistrée sous « Disposition précédente » (nom libre), mémorisée (`ClassicLayout`), `Workspace` remis à nul ; « Classique » la restaure, à défaut la disposition P17 par défaut ; tests avec disposition existante et sans.
- I4 : lecture de `ui.json` tolérante champ par champ (`UiSettings.Parse`) ; un fichier non objet ou tronqué donne les valeurs par défaut ; le fichier n'est pas réécrit au démarrage ; test.
- I5 : commentaire de `Rig.cs` corrigé (le rejeu épuré ne rejoue pas les tests classiques) ; tests épurés ciblés : audit de thème à chaud sur les 8 espaces, Suppr dans l'explorateur volant, virtualisation (Recycling) des listes du panneau volant et de la bibliothèque, navigation clavier de la liste des folios.
- M1 (bouton du dock resynchronisé après le clic), M2 (re-clic sur l'onglet actif sans effet, onglets/tuiles/surimpression non focusables), M3 (options d'interface désactivées en Classique), M4 (outil, calque actif, nombre de sélectionnés dans la surimpression), M5 (identifiant validé avant tout changement d'habillage), M7 et M8 (désabonnement des lignes, lecture seule dynamique), M9 (`ApplyChrome` filtré, écriture du rail regroupée 250 ms et vidée à la fermeture), M11 (ombre = ressource `Volt.Shadow`, supprimée en contraste élevé), M13 (annulation de la saisie de la carte en une étape ; retrait des gestionnaires).
- Visuel : filet gris autour de la zone de dessin retiré (`PanelBorderBrush` neutralisé en épuré) ; noms de catégories de la bibliothèque avec infobulle et ellipse.

**Non traité**
- M6 (l'habillage n'est pas enregistré avec un espace nommé), M10 (vues en double ancrées / volantes : documenté, comportement inchangé), M12 (noms « Classic » et « Epure » réservés : conséquence assumée).
- Validation d'une valeur refusée dans la carte (aucun champ essentiel d'un symbole ne refuse de valeur) ; Échap dans un champ de la carte non testé par la fenêtre (le routage tunnel de la fenêtre le consomme sans focus clavier réel).
- 64 tests P17 supposant les panneaux ancrés restent classiques (décision de la revue).
- Captures : la session d'écran est déconnectée (sonde `ScreenTheory`), `epure-1920x1080-{dark,light}.png` sont à régénérer dans une session active ; le test n'écrase désormais plus une capture par un rendu uniforme.
