# Revue indépendante P16 — L6-d (fenêtre Apparence) et L6-e (refonte du chrome)

Commits relus : 46d874c, b2ac4fc, 7422556 (L6-d) ; 1688e68, df11947, af2dc6d, fbbfc7b, 624bd75, 8a5ee9f, f4c02db (L6-e).
Références : spec 17 (§ L6-d, § L6-e, D8), ADR-0020 § 7-8, spec 12 § 0, CLAUDE.md.
Périmètre : chrome L6-e et logique Annuler/aperçu de L6-d. `AppearanceWindow.cs`, `AppearanceViewModel.cs`, `MainViewModel.Appearance.cs` et `MenuBuilder.cs` sont en cours d'édition par un builder : relus dans l'état de HEAD (f4c02db).

Méthode : lecture du code, tests ciblés (`WindowFrameTests`, `ChromeStyleTests`, `IconSetTests`, `AppearanceViewModelTests`, `ThemeHotSwitchTests` : 134 réussis, 2 ignorés, `--no-build`), puis sonde hors dépôt (projet jetable dans le dossier temporaire de session, lié aux binaires de test du 24/11 18:21) : vraie `MainWindow` en `WindowStyle` et `ResizeMode` de production, cadre `Custom`, mesures de mise en page. Aucun fichier du dépôt modifié hormis ce rapport.

Bilan : **1 bloquant, 5 majeurs, 11 mineurs.** Le cadre natif (par défaut) n'est pas concerné par B1 ni M1. La logique Annuler/aperçu de L6-d est correcte (vérifiée, y compris l'aperçu du cadre suivi d'Annuler).

---

## Bloquant

### B1 — Cadre personnalisé : le menu intégré pousse Réduire/Agrandir/Fermer hors de la fenêtre et supprime la zone de glisser
`src/LammeCAD.UI/MainWindow.xaml:19-41` (colonnes `Auto | Auto | * | Auto`, menu en colonne 1 `Auto`).
La colonne `Auto` mesure le `Menu` en largeur infinie : ses 16 menus de premier niveau (`MenuBuilder.MenuNames`) tiennent sur **une seule ligne**. Le `WrapPanel` ne revient plus à la ligne, contrairement au cadre natif. Mesuré avec la sonde (cadre `Custom`, 100 % DPI) :

| Fenêtre | Échelle / police | Largeur du menu | Bouton Fermer (x) | Largeur du titre |
|---|---|---|---|---|
| 1400 (taille par défaut de `MainWindow`) | 1,0 / 12 | 1425 | **1552-1598 (hors fenêtre)** | 9 px |
| 1366 (fenêtre des tests) | 1,0 / 12 | 1425 | **hors fenêtre** | ~0 |
| 1920 | 1,0 / 12 | 1425 | 1873-1919 (visible) | 145 px |
| 1920 | 1,5 / 12 | 1916 | **2043 (hors fenêtre)** | 13 px |
| 1920 | 2,0 / 18 | 3390 | **3517 (hors fenêtre)** | 26 px |
| 1366 | 1,0 / 18 | 1916 | **2043 (hors fenêtre)** | 13 px |

Scénario : l'utilisateur active « Cadre LammeCAD » sur un portable 1366 × 768, ou à la taille par défaut (1400). Résultat :
- plus de boutons Réduire, Agrandir et Fermer ;
- le titre (nom du projet et `*` de modification) disparaît ;
- le menu occupe toute la largeur de la légende, donc **plus aucune zone de glisser** : la fenêtre ne se déplace plus à la souris et le double clic pour agrandir ne marche plus.

Il ne reste que le clavier (Alt+Espace, Alt+F4, Win+flèches) ou le retour au cadre natif par Affichage > Apparence. À l'échelle 1,5 ou plus, le problème touche aussi le 1920.
Les tests passent malgré tout. `WindowFrameTests` ne vérifie que des propriétés (`Visibility`, `IsHitTestVisibleInChrome`, `Click` levé par `RaiseEvent`), jamais la position ni la taille des boutons, alors que la fenêtre de test (1366) est déjà dans le cas en échec.

Correction proposée :
1. Réserver d'abord la place des boutons (colonne 3) et une zone de glisser minimale (par exemple `MinWidth` de 120 à 160 sur la colonne du titre), puis donner le reste au menu. Deux options : menu en colonne `*` avec débordement (chevron qui ouvre les menus restants), ou retour automatique du menu sous la barre de titre dès que `Menu.DesiredSize.Width` dépasse la place libre.
2. Test pour 1366 / 1400 / 1920, échelles 1,0 / 1,5 / 2,0 et polices 12 / 18 : la position du bouton Fermer (`CloseButton.TransformToAncestor(win)`) plus sa largeur ne dépasse pas `win.ActualWidth`, il reste au moins N px de légende libre, et `TitleText.ActualWidth` > 0.

Tant que B1 n'est pas corrigé, **ne pas passer le défaut à `Custom`** (ADR-0020 § 8).

---

## Majeurs

### M1 — Plein écran : la compensation vaut la moitié du débordement réel (4 px au lieu de 8)
`src/LammeCAD.UI/MainWindow.Frame.cs:28,63,89`.
`MaximizedInset` utilise `SystemParameters.WindowResizeBorderThickness`, qui ne contient que SM_CXSIZEFRAME (4 DIP ici). Or une fenêtre `WindowChrome` agrandie déborde de SM_CXSIZEFRAME **+ SM_CXPADDEDBORDER**. Mesure (fenêtre de production agrandie, zone de travail 1920 × 1040) : `ActualWidth × ActualHeight` = **1936 × 1056**, soit 8 px par côté, pour une marge appliquée de 4 px. Résultat : **4 px rognés sur chaque bord** (haut de la barre de titre, 4 px du bouton Fermer, bas de la barre d'état, bord gauche de l'Explorateur).
La valeur vient en plus du DPI système (`SystemParameters`), alors que l'application est PerMonitorV2 (`app.manifest:9`). Sur un second écran à 150 % ou 200 %, la marge ne correspond pas au cadre de cet écran (voir m1).
Test tautologique : `Maximize_and_restore_swap_the_glyph...` vérifie `FrameRoot.Margin == SystemParameters.WindowResizeBorderThickness`, c'est-à-dire la formule elle-même, pas l'absence de débordement.
Correction proposée : calculer le débordement réel à `StateChanged` et à `DpiChanged`, soit en comparant `GetWindowRect` à la zone de travail de l'écran (`MonitorFromWindow`/`GetMonitorInfo().rcWork`, converti par `VisualTreeHelper.GetDpi(this)`), soit avec `GetSystemMetricsForDpi(SM_CXSIZEFRAME) + GetSystemMetricsForDpi(SM_CXPADDEDBORDER)` au DPI de la fenêtre. Test : fenêtre agrandie, `FrameRoot` entièrement dans la zone de travail de l'écran.

### M2 — Case à cocher et bouton radio désactivés mais cochés : la coche est invisible
`src/LammeCAD.UI/Themes/Controls.xaml:965-988` (CheckBox), `:1008-1024` (RadioButton).
Le déclencheur `IsEnabled=False`, placé en dernier, remet le fond de la case à `Volt.Surface`. La coche, le tiret (indéterminé) et le point gardent `Volt.HighlightText`. Contraste coche/fond mesuré : Clair **1,14:1**, Sombre **1,53:1**, Noir et blanc **1,00:1**, Contraste élevé **1,00:1**. Une option désactivée mais cochée (par exemple verrouillée et active) apparaît donc **décochée** dans tous les modes. Aucun test ne combine ces deux états : `ChromeStyleTests` ne vérifie que la présence des noms de déclencheurs.
Correction : un `MultiTrigger` (IsEnabled=False et IsChecked=True, puis IsChecked=null) qui passe `Mark`/`Dash`/`Dot` en `Volt.Disabled` sur `Volt.Surface`, ou qui garde un fond `Volt.Disabled` avec la marque en `Volt.Surface`. Test : contraste ≥ 3:1 entre la marque et son fond effectif, pour chaque combinaison d'états.

### M3 — Boutons de la barre de titre focalisables : Espace ou Entrée relance Réduire/Agrandir, contour de focus après un clic souris
`src/LammeCAD.UI/Themes/WindowChrome.xaml:9-10,30` ; le test `WindowFrameTests.cs:188` impose ce comportement (`Focusable` vrai).
Avec `Focusable=True`, un clic souris sur Agrandir donne le focus clavier au bouton (`ButtonBase` appelle `Focus()`), et le déclencheur `IsKeyboardFocused` affiche le contour alors que l'action venait de la souris. Deux scénarios :
- clic sur Agrandir, puis Espace ou Entrée (validation, outil) : si `Window_PreviewKeyDown` ne consomme pas la touche, la fenêtre se restaure ;
- clic sur Réduire, restauration depuis la barre des tâches : le focus est resté sur Réduire, et Espace réduit de nouveau.

Le canevas perd aussi le focus à chaque clic sur ces boutons.
Correction : `Focusable=False`, comme les boutons de légende natifs (le clavier passe par Alt+Espace, ce que le code indique déjà), et adapter le test.

### M4 — Survol, appui et sélection ont la même couleur dans les 4 modes intégrés
`src/LammeCAD.Application/Appearance/InterfaceTokens.cs:97-99`, utilisé partout dans `Controls.xaml` (par exemple `:735-745`, `:43-52`).
L'échelle de mélange de `HoverFill` ne contient aucun palier à la fois ≥ 3:1 contre les trois fonds et compatible avec un texte ≥ 4,5:1 : elle retombe sur `highlight`. Mesuré : `HoverFill == Highlight` en Clair (#0063B1), Sombre (#3794FF), Noir et blanc (#000000) et Contraste élevé (#00FFFF).
Conséquences :
- survoler une ligne non sélectionnée (folios, historique, calques, arbres, résultats) la fait paraître **sélectionnée** ;
- sur les boutons, survol et appui sont identiques, ce qui contredit « gabarits à états complets ».

`ChromeStyleTests:255` vérifie le contraste de chaque état contre les fonds, jamais que les états se distinguent entre eux.
Correction : distinguer le survol autrement que par le remplissage (contour 1 px `Volt.Highlight`, ou fond `Hover` léger plus barre latérale), ou bien imposer `HoverFill != Highlight` (écart ≥ 1,3:1) dans le compositeur. Test associé : `Contrast.Ratio(HoverFill, Highlight) >= 1.3`, ou indicateur de forme distinct.

### M5 — Les tests du cadre ne tournent pas dans la configuration de production
`tests/LammeCAD.UI.Tests/ThemeHotSwitchTests.cs:46` (`WindowStyle.None`, `ResizeMode.NoResize`), fixture reprise par tous les `WindowFrameTests`.
Avec `WindowChrome` sur une fenêtre `None/NoResize`, il n'y a pas de bords redimensionnables, le plein écran se comporte autrement (débordement, barre des tâches) et le menu système n'est pas le même. Les affirmations « bords », « plein écran sans débordement » et « Alt+Espace » ne reposent donc sur aucune exécution représentative. En outre :
- `Minimize_and_close...` passe par `RaiseEvent(ClickEvent)`, sans tester l'atteinte à la souris ni la position ;
- `Caption_height_follows...` et `Custom_frame_installs...` relisent des propriétés posées par le code lui-même (tests tautologiques).

Correction : une fixture `ShowProduction()` (style et redimensionnement par défaut, `ShowActivated=false`) pour les tests de cadre, avec les assertions de géométrie de B1 et M1.

---

## Mineurs

- **m1** `MainWindow.Frame.cs:63` : `ResizeBorderThickness` est figé à la création du `WindowChrome` (DPI système) et rien ne réagit à `DpiChanged`. Si la fenêtre passe d'un écran à 100 % à un écran à 200 %, la bande de redimensionnement et la marge restent fausses. Recalculer dans `OnDpiChanged`.
- **m2** `MainWindow.xaml:31` : la bande de redimensionnement (4 px) est à l'intérieur de la zone cliente.
  - En haut, les boutons (`IsHitTestVisibleInChrome`, pleine hauteur) bloquent le redimensionnement par le bord supérieur sur 138 px, et par le coin en haut à droite.
  - À droite, la bande recouvre la moitié des barres de défilement fines (8 px) du panneau de droite.

  Le cadre natif, lui, garde des bords invisibles hors de la zone cliente. Proposer `Margin="0,1,0,0"` sur le conteneur des boutons, et vérifier ce bord à l'œil.
- **m3** `MainWindow.Frame.cs:37` : `AutomationProperties.Name` est posé sur un `Border` (`TitleBar`), qui n'a pas d'`AutomationPeer` : le nom n'est jamais exposé à UIA. Le test `:184` ne lit que la propriété. Poser le nom sur un élément exposé, ou le retirer.
- **m4** `MainWindow.xaml:32-40` : pas d'infobulle Réduire / Agrandir / Restaurer / Fermer, alors que le cadre natif en affiche.
- **m5** `MainWindow.xaml:25` : l'icône de marque est `IsHitTestVisible=False`, donc traitée comme légende. Un clic n'ouvre pas le menu système et un double clic agrandit (le natif ferme). Faire de l'icône une zone de menu système (clic : `SystemCommands.ShowSystemMenu`).
- **m6** `Controls.xaml:963,1006,785-790` : la case (14 px), le bouton radio (14 px) et le triangle d'arbre (16 px) ont une taille fixe et ne suivent pas `Volt.Scale`. À l'échelle 2,0 avec la police 18, la case fait 14 px à côté d'un texte de 36 px et devient difficile à viser.
- **m7** `Controls.xaml:48,97,140` (et `WindowChrome.xaml:30`) : le contour de focus dépend de `IsKeyboardFocused`, donc il apparaît **aussi après un clic souris** sur tout bouton ou bouton bascule hors barre d'outils. Passer par `FocusVisualStyle` (qui ne s'affiche qu'au clavier) ou par une propriété attachée « focus obtenu au clavier ».
- **m8** Spec 17 § L6-e : « `WindowChrome.xaml` partagé aussi par `FormWindow` et les fenêtres non modales » n'est pas fait. Les dialogues gardent le cadre natif (cohérent avec D8), mais l'écart ne figure pas dans `docs/PROGRESS.md`.
- **m9** `MainViewModel.cs:209` : « Sans titre » est codé en dur en français. Le défaut existait avant, mais il s'affiche maintenant dans la barre de titre dessinée (i18n en/de/es).
- **m10** `MainWindow.Frame.cs:45` : `BeginInvoke(ApplyFrame)` peut s'exécuter après `OnClosed` (changement de contraste élevé pendant la fermeture). Sans effet visible ; ajouter une garde (fenêtre chargée ou fermée).
- **m11** L6-d, `AppearanceViewModel.cs:254-257` : Enregistrer, Importer et **Supprimer** un thème modifient tout de suite le disque et Annuler ne les défait pas, alors que la fenêtre annonce « Annuler restaure exactement l'état d'avant ». Le préciser dans l'interface (« Supprimer est définitif ») ou différer ces actions jusqu'à OK.

## Points vérifiés sans défaut
- **Annuler/aperçu (L6-d)** :
  - `Snapshot` est pris à l'ouverture ;
  - `PreviewAppearance` n'écrit jamais `ui.json`, et `CommitAppearance` n'écrit que si la valeur a changé ;
  - Annuler, Échap et la croix passent tous par `Closing` puis `Cancel` (idempotent, sans effet après OK) ;
  - sonde : aperçu de `WindowFrame=Custom` puis fermeture, le cadre natif revient et `Appearance` est égale à l'instantané (échelles 1,0 et 2,0) ;
  - le pied OK/Annuler reste visible à l'échelle 2,0 avec la police 18 (fenêtre 900 × 680).
- **Fermeture par le bouton Fermer** : `Close()` puis `OnClosing` puis `ConfirmDiscard`, le même chemin que Quitter (`ExitRequested += Close`).
- **Atteinte à la souris** : un clic sur un en-tête de menu dans la barre de titre tombe sur un élément `IsHitTestVisibleInChrome=True` (propriété héritée). Le titre et la marque tombent sur la légende (`False`).
- **Bascule Native → Custom → Native en plein écran** : l'état `Maximized` est conservé, le menu est réinséré à son rang, et le HWND n'est pas recréé (`WindowStyle`/`AllowsTransparency` inchangés).
- **Fuite** : `Dock.Theme` est affecté une seule fois, le nombre de dictionnaires fusionnés reste constant, et 50 bascules restent sous la limite de 10 % (tests).
- **`StaticResource`** : aucun ne vise un jeton de couleur (`ChromeStyleTests:182`). Ceux qui restent visent des styles (`Volt.CaptionButton`, `Volt.TitleText`, `BasedOn`) fusionnés une fois avant `InitializeComponent` : c'est correct.

## Non prouvé faute d'écran
- **Rendu** : barre de titre, bords, ombre (absente, `GlassFrameThickness` 0) et coins sous Windows 11.
- **Gestes du cadre** : glisser, double clic, Aero Snap (Win+flèches, glisser vers un bord), menu système (clic droit sur la légende, Alt+Espace).
- **Barre des tâches** : restauration depuis la barre des tâches et animation de réduction.
- **Plein écran** : sur un second écran placé à gauche ou en haut (coordonnées négatives), à 125/150/200 %, et avec une barre des tâches masquée automatiquement (cas connu avec `WindowChrome` : la fenêtre agrandie la recouvre).
- **Contraste élevé Windows** activé à chaud.
- **Distinction visuelle des états** (M4).
- **Icônes** : lisibilité en 20/24 px et en style plein.
- **Thème AvalonDock** : onglets, titres, cibles d'ancrage, fenêtres flottantes.
- **Lecture par le Narrateur.**

Les géométries de B1 et M1 ont été **mesurées** (sonde WPF réelle, sans pixel), pas vues.

## Checklist visuelle (à faire à l'œil)
1. Cadre LammeCAD activé, fenêtre de 1366 puis 1400 px, échelle 1,0 puis 1,5 : les boutons Fermer et Agrandir et une zone de glisser libre sont-ils visibles (B1) ?
2. Agrandir (par le bouton puis par double clic) sur l'écran principal, puis sur un écran secondaire à 150 % placé à gauche : rien n'est rogné sur les bords, la barre des tâches reste visible, la restauration depuis la barre des tâches fonctionne (M1, m1) ?
3. Redimensionner par les 4 bords et les 4 coins (y compris en haut à droite, au-dessus de Fermer), puis Alt+Espace et clic droit sur le titre : le menu système est-il complet (m2) ?
4. Clic sur Agrandir puis Espace : la fenêtre ne doit pas se restaurer (M3). Survol d'une ligne de liste non sélectionnée : se distingue-t-il de la sélection (M4) ?
5. Contraste élevé Windows activé à chaud avec le cadre LammeCAD : le cadre natif revient aussitôt, le menu repasse sous la barre de titre, les cases désactivées et cochées sont lisibles (M2) ?

---

## Traité / non traité (correctif « fix(p16): corrige les défauts de la revue L6-d/L6-e »)

Chaque test a été vu en échec avant la correction ; les tests de cadre tournent désormais en configuration de production (`ThemeHotSwitchTests.ShowProduction` : `WindowStyle` et `ResizeMode` par défaut).
- **B1 traité** : `MainWindow.PlaceMenu` garde le menu dans la barre de titre seulement s'il tient avec l'icône, 140 px de glisser et les trois boutons ; sinon il reste sous la barre (retour à la ligne comme en natif). Test : largeurs 1366 / 1400 / 1920, échelles 1,0 / 1,5 / 2,0 (Fermer entièrement dans la fenêtre, titre > 0, menu dans la fenêtre) + aller-retour large/étroit. Défaut du cadre toujours `Native`.
- **M1 traité** : marge = `FrameOverflow` (SM_CXSIZEFRAME + SM_CXPADDEDBORDER au DPI de la fenêtre, 8 px mesuré à 100 %), recalculée à `StateChanged` et `DpiChanged` (m1 traité aussi). Test : contenu agrandi = zone de travail.
- **M2 traité** : `MultiTrigger` désactivé + coché / indéterminé (CheckBox, RadioButton) : fond `Volt.Disabled`, marque `Volt.Surface` ; test de contraste ≥ 3:1 sur les 4 modes.
- **M3 traité** : `Focusable=False` sur les boutons de barre de titre (accès clavier : menu système, Alt+Espace).
- **M4 traité** : `InterfaceTokens` impose `HoverFill` / `Highlight` ≥ 1,3:1 et texte ≥ 4,5:1 (test sur les 4 modes et les variantes d'accent).
- **M5 traité** : tests du cadre en production ; assertions de géométrie ajoutées (B1, M1). `Maximize_and_restore` ne compare plus la formule à elle-même.
- **Mineurs traités** : m1 (DPI), m3 (nom UIA retiré du `Border`, noms portés par les boutons), m4 (infobulles), m10 (garde `_closed`).
- **Mineurs non traités** : m2 (bande de redimensionnement, à juger à l'œil), m5 (icône = menu système), m6 (tailles fixes des cases : jeton d'échelle à créer), m7 (contour de focus après clic : `FocusVisualStyle`, touche tous les gabarits), m8 (écart à la spec L6-e, à noter dans PROGRESS lors de la clôture de L6-e), m9 (i18n « Sans titre »), m11 (Annuler / thèmes sur disque : décision de conception).
- **Non vu à l'écran** : tout le rendu (géométries mesurées par WPF réel, aucun pixel).
