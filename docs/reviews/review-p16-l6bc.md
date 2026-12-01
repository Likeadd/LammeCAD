# Revue [CRITIQUE] — P16 / L6-b (jetons Volt.*, bascule à chaud) et L6-c (thèmes .vctheme)

Commits relus : `2614f70`, `0cfe167` (L6-b), `5998376` (L6-c). Référentiel : spec 17 (§ 4, 5, 7, 8 L6-b/L6-c, A5, A6, A8, R1-R5), ADR-0013, ADR-0020, CLAUDE.md, revue L6-a (M1).
Relecteur indépendant. Aucun code modifié. Un builder corrige L6-a en parallèle (`AppearanceComposer`, `UiSettings`, `MainViewModel*`, non commité) : le codec et le magasin relus ici ne sont pas touchés par ces corrections.

## Synthèse

| Sévérité | Nombre |
|---|---|
| Bloquant | 0 |
| Majeur | 4 |
| Mineur | 12 |

Tests exécutés (`--no-build`, binaires existants) : Application `ThemeFileCodec|InterfaceTokens` 166/166 ; Infrastructure `ThemeStore` 31/31 ; UI `ThemeHotSwitch|ChromeResources|AppearanceThemeCommands` 54 réussis, **2 ignorés (R4, `ScreenTheory`)**.
Sonde hors dépôt : `C:/Users/ADMINI~1/AppData/Local/Temp/claude/d2b8e1b882f12eac/f9bd36ac-0089-4a83-b95e-372ba3516060/scratchpad/probe6bc/Program.cs` (console liée aux DLL compilées). Les sorties sont citées ci-dessous.

Vérifié conforme : taille bornée avant décodage et lecture bornée (`ReadBounded`), BOM étrangers, UTF-8 invalide, profondeur, clés dupliquées (y compris une clé écrite avec un échappement Unicode), propriétés inconnues, `#RRGGBB` seulement (`#FFFFFFFF` refusé, minuscules acceptées), énumérations en casse exacte, `1e400` refusé, `null` refusé, nom de fichier dérivé (slug, noms réservés → `theme-con`, collisions de slug → `-2`), écriture atomique (temporaire `.tmp` unique, `File.Move` sans écrasement pour `Save`), 201e thème refusé, intégrés non supprimables, import jamais appliqué ni copié tel quel, commandes de thème hors document et hors annulation (test A4), jetons en ressources d'application remplacés à rang constant, plus aucun pinceau local dans `MainWindow`, `SystemThemeWatcher` désabonné (`Dispose`, `OnClosed`).

## Majeurs

### M1 — A5 contournable par un thème importé : le codec n'évalue que le mode du thème (reprise de M1 L6-a)
- `src/LammeCAD.Application/Appearance/ThemeFileCodec.cs:213-224` (`CheckContrast`) : on n'évalue que `theme.Interface.Mode`, ou Light et Dark si le mode est `System`. En contraste élevé, les surcharges sont ignorées, donc toute couleur passe.
- Sonde :
  - `{"interface":{"mode":"HighContrast"},"folio":{"overrides":{"ink":"#FFFFFF","wire":"#FFFFFF"}}}` est **accepté**. Pourtant `ink/paper=1.00` et `wire/paper=1.00` en Light et en Monochrome.
  - `{"interface":{"mode":"Light"},"folio":{"overrides":{"ink":"#000000","wire":"#000000"}}}` est **accepté**. Pourtant `ink/paper=1.07` en Dark.
- Scénario : un utilisateur importe puis applique le thème (`appearance.theme.apply`), puis fait Ctrl+Maj+T (ou Windows passe en sombre en mode système). Le schéma devient invisible, sans aucun message. Les fichiers déposés à la main dans le dossier `themes` sont relus par le même codec et ont donc la même faille.
- Correction : appliquer dans `CheckContrast` la règle multi-mode retenue pour `SetFolioColor` dans la correction de M1 L6-a. Il faut évaluer Light, Dark et Monochrome dès qu'une surcharge s'applique en « suivre l'interface », refuser sous 1,5:1 dans l'un de ces modes et nommer le mode dans le détail. Le filet `FolioSafe` en cours protège le rendu, mais il remplacerait les couleurs du thème sans prévenir. Le refus doit avoir lieu à l'import.
- Tests à ajouter dans `ThemeFileCodecTests` : les deux fichiers ci-dessus doivent être refusés avec la règle `contrast`.

### M2 — États d'interface invisibles en Sombre par défaut, et rendus invisibles par un accent importé
- `InterfaceTokens.cs:62-63` fixe `Selection = p.Highlight` (Sombre : `#3E3E42`, valeur héritée A1). Cette couleur sert de fond de mise en évidence dans `Controls.xaml:267-272` (MenuItem), `:79` (ComboBoxItem), `:30` (Button pressé), `:493/:521/:582` (sélection de liste, liste en grille, arbre), `:793` (DataGridCell). Elle sert aussi de bordure de survol (`:27`, `:52`, `:693`).
- Sonde, Sombre par défaut :
  - sélection/surface = **1,29**, donc la mise en évidence clavier des menus et des listes déroulantes est quasi invisible ;
  - sélection/surfaceAlt = **1,00** : un bouton pressé est identique à un bouton au repos, et au survol sa bordure disparaît au lieu d'apparaître ;
  - sélection/fond = 1,44 : sélection active des listes et de l'arbre ;
  - survol/fond = 1,25 dans tous les modes.
- Avant L6-b, les gabarits Aero2 de WPF dessinaient ces états avec leurs propres couleurs. C'est donc une régression d'accessibilité introduite par les gabarits écrits à la main.
- Accent personnalisé (fichier `.vctheme` ou L6-d) : avec `accent:#FFFFFF` en clair, sélection = `#FFFFFF`, soit 1,14 sur la surface. Toute sélection et toute mise en évidence de menu disparaissent. `ThemeFileCodec` n'applique aucun contrôle à l'accent d'interface (écart reconnu dans PROGRESS). C1 (`InterfaceTokensTests.cs:130-140`) ne vérifie que texte/fond, texte sur accent et focus/fond, jamais un fond d'état contre son support.
- Correction :
  1. Dans `InterfaceTokens.Compose`, dériver `Selection`/`Hover`/`Pressed` pour garantir au moins 3:1 (WCAG 1.4.11) contre `Surface` et `Bg`. Sinon, ajouter un indicateur non chromatique : barre d'accent de 2 px, ou bordure `Volt.Focus` sur l'élément mis en évidence.
  2. Utiliser `Volt.Hover`/`Volt.Pressed` (aujourd'hui non consommés) pour le survol et l'appui des boutons, au lieu de `Selection`.
  3. Pour un accent personnalisé dont le contraste avec la surface est < 3:1, reprendre la sélection de la palette, comme pour `Focus` (`:64`).
  4. Ajouter au C1 FsCheck le critère « fond d'état / support ≥ 3 ».

### M3 — Lignes de signalisation illisibles en Sombre et en contraste élevé (texte clair sur fond pâle), masquées par la liste blanche de l'audit
- `src/LammeCAD.UI/ImportWindow.cs:107` (`#FFD9D9`), `ReportWindows.cs:42-43` (`#FFF0C8`, `#FFC8C8`), `PowerWindow.cs:61` (`#FFE099`). Seul le fond de ligne est posé. Le texte vient désormais de l'application (`Controls.xaml:780`, `DataGridCell.Foreground = Volt.Text`), alors qu'avant L6-b ces fenêtres en code restaient claires avec un texte noir.
- Sonde : texte Sombre `#F1F1F1` sur `#FFD9D9` = **1,15:1** ; contraste élevé = 1,30:1.
- Scénario : import tableur en thème sombre. Les lignes en erreur, précisément celles à lire, sont blanches sur rose.
- `ThemeAudit.cs:28-31` ajoute ces fonds à la liste blanche `SignalColors`, et `IsSignalText` (`:152-161`) n'accepte que du texte noir… sans vérifier que le texte effectif l'est. R1 (`ThemeHotSwitchTests.cs:127`, ImportWindow ouverte) passe donc en Sombre.
- Correction : poser `TextElement.Foreground`/`Control.Foreground = Brushes.Black` dans les mêmes déclencheurs, puisque la paire fond/texte est choisie ensemble. Mieux, ajouter des jetons `Volt.ErrorBg`/`Volt.WarningBg`/`Volt.OnSignal` par mode. Côté audit, signaler une couleur de signalisation dont le texte effectif a un contraste < 4,5:1.

### M4 — Critère R4 (pixels) non satisfait : le défaut réel « menus et barres restés clairs » n'est pas prouvé corrigé
- `ThemeHotSwitchTests.cs:362` et `:418` sont des `ScreenTheory`, ignorés ici : 2 tests ignorés, et selon PROGRESS `RenderTargetBitmap` rend du transparent. Aucune planche `artifacts/ui-shots/appearance/` n'a été produite.
- Même exécuté, R4 resterait plus faible que la spec :
  - tolérances de 0,06 à 0,12 (`:392`, `:445`, `:453`) au lieu de ≤ 0,02 (spec § 7) ;
  - seul le sous-menu est rendu parmi les popups : aucun rendu du menu contextuel, de l'infobulle, de la liste de langue, du débordement, de l'en-tête AvalonDock, du panneau flottant ni de la barre de titre ;
  - R4 isolé (`:364-393`) construit des contrôles neufs : ce n'est pas une bascule.
- Ce qui reste prouvé : R1/R2 (propriétés) et R3/R5. La correction « par construction » est plausible, mais ce n'est pas une preuve.
- Correction : exécuter R4 dans une session interactive, ou sous un bureau virtuel ou un agent de CI avec session, avant de clore L6-b. Ramener la tolérance à 0,02 sur des zones échantillonnées hors texte, et ajouter un rendu pour chaque popup cité en R1. D'ici là, garder « à confirmer à l'écran » dans PARITY/PROGRESS et ne pas marquer F-17 « fait ».

## Mineurs

- **m1 — Police avec `#` ou `,` acceptée (A8, défense en profondeur).** Le `#` est la syntaxe d'emplacement de `FontFamily`. `AppearanceSettings.cs:67-68` et `ThemeFileCodec.cs:169` laissent passer `x#y`, `%5C%5Cserver%5Cshare#X` et `Segoe UI#` (sonde : acceptés). WPF construit `FontFamily("x#y")` sans base, donc aucun chargement n'a été observé, mais rien ne garantit l'avenir. Refuser `#`, `,` et `%`.
- **m2 — Police absente sans avertissement.** La spec § 5 exige un avertissement quand la police est absente de la machine (aucune référence à `Fonts.SystemFontFamilies` dans `src`). WPF retombe en silence sur la police de repli.
- **m3 — Contraste élevé de Windows non prioritaire hors mode « système ».** A6 dit « choisi ou Windows », mais `ThemeSupport.cs:15-18` ne résout le contraste élevé de Windows qu'en mode `System`, et `MainWindow.xaml.cs:223` ne crée l'écoute que dans ce mode. Un utilisateur en Clair (le défaut) qui active le contraste élevé de Windows ne voit aucun changement, même après redémarrage. À trancher avec l'architecte (la ligne 10 de la spec dit « Resolve inchangé »).
- **m4 — Focus et états incomplets dans les gabarits écrits à la main.**
  - `Volt.FocusThickness` n'est consommé que par `Button` (`Controls.xaml:24`). Les autres contrôles gardent le rectangle pointillé de 1 px par défaut, ce qui ne respecte pas A6 (2 px en contraste élevé), et `Button` affiche en plus les deux contours.
  - `TextBox` (`:444`) : focus d'1 px seulement.
  - `DataGridCell` (`:777-797`) : plus aucun indicateur de cellule courante (le déclencheur `IsKeyboardFocusWithin` du gabarit d'origine est perdu), et pas de distinction `IsSelectionActive`.
  - `CheckBox` (`:684-697`) : l'état indéterminé n'est pas dessiné.
  - `ComboBox` : le popup (`:124-129`) ignore `MaxDropDownHeight`, et `ComboBoxItem` n'affiche pas `IsSelected`.
  - Aucun gabarit pour `RadioButton`, `Slider`, `ProgressBar`, `Expander`, `PasswordBox` : aucun n'est utilisé aujourd'hui, mais L6-d en aura besoin.
- **m5 — AvalonDock.**
  - `MainWindow.xaml.cs:209-210` : le noir et blanc prend `Vs2013Light`, avec son accent bleu, et le contraste élevé prend `Vs2013Dark`.
  - Le thème Vs2013 a ses propres styles implicites `MenuItemEx`/`ContextMenuEx`/`AnchorablePaneTitle`/`LayoutDocumentTabItem` (sonde). Les menus d'onglet et d'en-tête d'AvalonDock ignorent donc les jetons, et `ThemeAudit.IsDockInternal` les exempte.
  - Environ 290 Ko sont conservés à chaque changement de `Dock.Theme`, sans borne en mode système si Windows bascule souvent.
  - Ces points sont documentés et reportés à L6-e. Ils doivent rester listés comme ouverts.
- **m6 — `ThemeAudit` et tests R1/R3/R5 plus faibles qu'annoncé** (ce qui n'est donc PAS prouvé) :
  - (a) appartenance à l'ensemble des couleurs, pas au rôle (`ThemeAudit.cs:114`). Un menu resté au `Surface` Clair `#F0F0F0` après une bascule Clair→Noir et blanc passe, car `#F0F0F0` est le `SurfaceAlt` du noir et blanc ;
  - (b) le sous-arbre du canevas est sauté avant l'examen de son `ContextMenu` (`:55`, `:66`). Le menu contextuel réel du canevas n'est jamais audité, et R1 utilise un menu artificiel sur `ToolTray` ;
  - (c) `Shape.Fill`/`Stroke` (icônes, flèches, coches) et `TextElement` dans les documents ne sont pas audités ;
  - (d) les éléments non chargés sont sautés ;
  - (e) R3 appelle `Notify()` directement, donc ni l'abonnement `SystemEvents` ni le filtre `UserPreferenceCategory`/`HighContrast` ne sont testés ;
  - (f) R5 accepte une croissance de 450 Ko par changement de thème AvalonDock.
  Correction : un audit par rôle (élément → clé de jeton attendue, au moins pour Menu/ToolBar/StatusBar/Popup), et une sonde qui lève `UserPreferenceChanged` par réflexion.
- **m7 — Textes de signalisation sous 3:1 en Sombre.** `Firebrick` sur fond sombre = 2,29:1 (`MainWindow.xaml:219`, `AttributesWindow.cs:15`, `FormWindow.cs:19`, `OutputWindows.cs:39/143`, `PlcWizardWindow.cs:17`, `ReportWindows.cs:104`). `DarkOrange` (`MainWindow.xaml:220`, `ImportWindow.cs:35`, `ReportWindows.cs:50`, `PowerWindow.cs:79`) fait environ 2,6:1 sur blanc. Ajouter un jeton `Volt.Error`/`Volt.Warning` par mode.
- **m8 — Noms dans le magasin.**
  - Un fichier déposé à la main dans le dossier `themes` et nommé `Sombre`, `Light`, etc. est listé deux fois (`ThemeNames`). `Find` renvoie l'intégré et `Delete` lève `builtin` : le fichier ne peut être ni appliqué ni supprimé par commande.
  - Deux fichiers déposés dont les noms ne diffèrent que par la casse : `Delete` supprime le premier trouvé.
  - Les comparaisons utilisent `CurrentCultureIgnoreCase` (`ThemeStore.cs:98,104,145,225`) : l'égalité change avec la culture (i turc).
  - Les homoglyphes sont admis (`Сlair` en cyrillique, sonde : valide), ainsi que les empilements de diacritiques (`a` + 5 × U+0301).
  - Correction : comparaisons `OrdinalIgnoreCase` sur une forme NFC, et signalement des noms qui masquent un intégré. Les homoglyphes peuvent être tolérés s'ils sont documentés.
- **m9 — Coût des opérations du magasin.** `Stored()` décode et contrôle le contraste de tous les fichiers (jusqu'à 200 × 64 Kio) à chaque `Find`/`List`/`Delete`, et deux fois par `Save` (`ThemeFiles` + `UniqueName`). L'invite d'`apply`/`export` (`ThemeNames`) refait la liste. Mettre en cache par horodatage du dossier ou ne lire que les noms.
- **m10 — Fenêtres en code : police et échelle partielles.** Les `Window` en code gardent `FontFamily`/`FontSize` système (aucun style implicite ne s'applique aux classes dérivées). Les `TextBlock`/`Label` hérités ignorent donc `Volt.FontFamily`/`FontSize`/`Scale`, alors que boutons et champs les suivent : tailles mélangées à l'échelle 2,0.
- **m11 — `StaHost` partagé** (`tests/LammeCAD.UI.Tests/StaHost.cs`).
  - Un seul thread STA et une `Application` qui ne s'arrête jamais. Les classes hors `[Collection("MainWindow")]` qui appellent `ChromeResources.Apply`, ou lisent `Application.Current.Resources` en plusieurs `Invoke`, peuvent s'entrelacer avec un autre test (`ChromeResources.Current`/`ApplyCount` sont statiques). C'est une source d'instabilité.
  - `Flush()` appelé hors `OnSta` (`ThemeHotSwitchTests.cs:62`, dans `SetMode` avant `OnSta`) crée un `Dispatcher` par thread xUnit.
  - Si un test bloque dans `Invoke`, toute la suite se fige, faute de délai d'attente.
  - Correction : mettre toutes les classes qui touchent aux ressources d'application dans la même collection et ajouter un `Invoke` avec délai d'attente.
- **m12 — Rafraîchissements inutiles du thème système.** `RefreshSystemTheme` (`MainViewModel.cs:190-195`) passe par `ApplyThemeChoice`, qui réaffecte `Options.Theme` à chaque `UserPreferenceChanged/General`, même sans changement de mode. Or cet événement est fréquent (fond d'écran, réglages). À vérifier : la clé de cache de rendu ne doit pas être invalidée. Sinon, ne réaffecter qu'en cas de changement.

## Traité / non traité (correction)

Traité : M1 (`FolioContrast.RefusalsAcrossModes`, partagée par `ThemeFileCodec` et `SetFolioColor`), M2 (jetons `Volt.Highlight`, `HighlightText`, `HoverFill`, `HoverText` : les 11 couleurs A1 et `Selection`/`Hover`/`Pressed` sont inchangés ; C1 étendu aux fonds d'état et à l'accent #FFFFFF), M3 (jetons `Volt.ErrorBg/ErrorText/WarningBg/WarningText`, liste blanche de `ThemeAudit` réduite, texte de cellule suivant la ligne), M4 partiel (tolérances R4 à 0,02, audit par rôle sans écran ; les `ScreenTheory` restent IGNORÉS sans écran, donc R4 pixels toujours non prouvé), m1 (`#`, `,`, `%` refusés), m4 partiel (focus visible sur ToggleButton, CheckBox, éléments de liste/arbre/onglet), m8 partiel (comparaisons `OrdinalIgnoreCase`, un fichier ne masque plus un intégré).
Non traité : m2, m3, m4 (cellule courante DataGrid, état indéterminé, popup ComboBox, gabarits manquants), m5, m6 (b, c, d, e, f), m7, m8 (homoglyphes, NFC), m9, m10, m11, m12 ; M4 : rendu des popups hors sous-menu et planche `artifacts/ui-shots`.
