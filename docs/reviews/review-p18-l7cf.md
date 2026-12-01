# Revue P18 — L7-c / L7-d / L7-e / L7-f + correctifs L7-g (7d8fa2b)

Relecteur indépendant (non-auteur). Commits : 72ae237 (barre, Ctrl+K), 7751e43 (explorateur, suivi, ordre des folios),
ccd954c (diagnostic, onglets, dépôt), 7d8fa2b (correctifs d'import, extraction `SpatialCells`), 4690eb7 (inspecteur, bibliothèque).
Référentiels : `docs/specs/18-refonte-ui-2026.md`, ADR-0021, `CLAUDE.md`.

## Vérifications exécutées

| Vérification | Résultat |
|---|---|
| `dotnet build LammeCAD.slnx -warnaserror` | OK, 0 avertissement |
| Domain, filtre `Potential` / `Spatial` | 80/80 |
| Domain, filtre `Exchange` (ExchangePlanner, etc.) | 283/283 |
| Application : FolioOrder, ModificationTracker (dont FsCheck), GlobalSearch, CommandRegistry, LibraryPrefs | 42/42 |
| UI : `Redesign` (Shell, Explorer, Inspector, Library, Canvas, Diagnostics…) | 125/125 |
| Différentiel ancien/nouveau hachage spatial (programme hors dépôt, 400 000 boîtes aléatoires, tolérances 0,01 à 102 mm, coordonnées jusqu'à ±1e9, segments dégénérés et quasi orthogonaux ; `Locate` + `KeyAt` sur 16 couches) | **6 800 000 comparaisons, 0 écart** |

## PRIORITÉ 1 [CRITIQUE] — `SpatialCells` extrait de `PotentialEngine` (7d8fa2b) : comportement STRICTEMENT identique

Preuve par comparaison du code (`git show 7d8fa2b -- src/LammeCAD.Domain/Potentials/PotentialEngine.cs`), seuls ces passages changent :

1. **Taille de cellule** : `_size = Math.Max(10, 4 * tol)` devient `SpatialCells.SizeOf(tol)`, qui renvoie la même expression.
2. **Inscription** (`AddBox`) : le corps (boîte gonflée de `tol`, choix `vertical = y1 - y0 > x1 - x0`, boucle de niveaux
   `while (Cell(u1, along) - Cell(u0, along) >= MaxAlong)` avec `Math.ScaleB(along, 4)`, retour à la couche 0 isotrope,
   `layer = 2·level + vertical`) est déplacé mot pour mot dans `SpatialCells.Locate`. Le résultat est un
   `Span(Layer, Cell(v0,size), Cell(v1,size), Cell(u0,along), Cell(u1,along))`. L'ancien code évaluait les mêmes quatre `Cell(...)`
   dans l'initialisation des boucles. La seule différence : `Cell(u0, along)` / `Cell(u1, along)` étaient recalculés à chaque tour de `v`.
   Ce sont des fonctions pures, donc les valeurs sont identiques.
3. **Ordre** : la boucle reste `v` à l'extérieur, `u` à l'intérieur, et la clé `Key(layer, v, u)` ne change pas. L'ordre d'insertion dans
   `_entries` (liste chaînée en tête), donc l'ordre d'énumération de `Query`, est inchangé. Le déterminisme du moteur est conservé.
4. **Requête** (`Query`) : le calcul de la clé d'une couche est déplacé mot pour mot dans `SpatialCells.KeyAt`, avec le même parcours
   des 64 bits de `_layers`.
5. **Constantes et arrondi** : `MaxAlong = 32` et `LevelShift = 4` restent identiques, et `Cell = (long)Math.Floor(v / size)` aussi.
   C#/.NET n'applique pas de contraction FMA implicite sur les doubles, donc déplacer une expression ne change pas les bits obtenus.
6. **Hors hachage** : aucun autre passage de `PotentialEngine.cs` n'est modifié (tolérances, union-find, numérotation).

Le différentiel à l'exécution (6,8 M comparaisons, 0 écart) confirme cette lecture. **Verdict : moteur de potentiels inchangé, rien de bloquant.**
Remarque : `Span.Count` sert seulement à `ExchangePlanner`. Il est borné : en couche 0, au plus 33×33 cellules ; au-delà, la largeur
en travers reste inférieure à la longueur. Aucun débordement possible.

## Bloquants

Aucun.

## Majeurs

### M1 — Explorateur reconstruit en entier, deux fois par validation (performances)
`src/LammeCAD.UI/ViewModels/ExplorerViewModel.cs:226-227, 233-240, 244-286`
`OnDocChanged` appelle `Rebuild()`. `CrossReferenceService.Updated`, déclenché 150 ms plus tard par anti-rebond
(`CrossReferenceService.cs:63-69`), appelle `Rebuild()` une seconde fois. Chaque `Rebuild` coûte O(N) :
- les sept branches sont recréées ;
- `LayerTable.Build(doc.Entities)` relit toutes les entités ;
- `ApplySearch` fait un `Children.Sync` sur chaque nœud, via `ShowAll`, même sans recherche active ;
- `SyncSelection` parcourt les folios.

Scénario : projet de la mesure spec § 9 (200 folios, 20 000 symboles, 40 000 fils), chaque clic de l'outil fil (une transaction).
On obtient deux passes O(60 000) sur le thread d'interface par clic, même avec l'explorateur masqué. Le `ModificationTracker` est bien
en O(ChangeSet), mais son bénéfice disparaît dans la reconstruction.
Correction proposée :
- ne pas reconstruire sur `Changed` les vues qui dépendent des renvois (Composants, Bornes, Câbles, Automates) ; laisser `Updated` s'en charger ;
- sur `Changed`, ne mettre à jour que les marques (`IsModified`) des nœuds dont l'identifiant figure dans le `ChangeSet` ;
- différer `Rebuild` tant que le panneau n'est pas visible ;
- ajouter un test `Perf` : une validation sur 20 000 symboles doit tenir sous un seuil.

### M2 — Ouvrir le menu contextuel modifie la sélection du dessin et le folio actif, même si l'on annule
`src/LammeCAD.UI/ViewModels/ExplorerViewModel.cs:451-463, 474` (et `LayersPanel.xaml.cs`, `List_ContextMenuOpening`)
`Menu(node)` appelle `Prepare(node)` dès l'ouverture du menu. Pour un nœud Device/Symbol, `ActiveFolio` change et
`folio.Selection.Set(new[]{id})` est appelé. Pour un nœud Folio, le folio change. Pour un calque, `Layers.Selected` change.
Scénario : 40 symboles sont sélectionnés sur F1. L'utilisateur fait un clic droit sur un nœud de symbole de F7 dans l'explorateur, puis Échap.
F7 devient actif, la sélection de F1 (40 objets) est perdue et la sélection courante contient un symbole de F7. Un Suppr suivant dans
le canevas supprime alors un objet que l'utilisateur n'avait jamais choisi. L'action est annulable, mais rien ne la signale.
Correction proposée : à l'ouverture, calculer `CanExecute` sans effet de bord, par exemple avec un contexte simulé ou un paramètre
`EntityId` pour les commandes qui l'acceptent (`terminal.strip.delete`, `cable.delete`, `plc.delete` le font déjà). N'appeler `Prepare`
que dans `Run`, au clic sur l'entrée.

## Mineurs

- **m1 — Ordre des folios : pas de garde « lecture seule »** (`ExplorerViewModel.cs:513`). La spec § 5 exige un refus en lecture seule.
  `new FolioOrderService(_main.Doc)` est appelé sans `isReadOnly`. Aucun mode lecture seule n'existe aujourd'hui côté document, donc il n'y a
  pas de défaut observable. Il faut toutefois brancher le délégué dès qu'un tel mode sera introduit, ou consigner le report dans `PROGRESS.md`.
- **m2 — Suivi : déplacement d'une entité vers un autre folio** (`ModificationTracker.cs:48`). Seul le folio d'arrivée est marqué
  « contenu modifié ». Le folio de départ, qui a perdu l'entité, ne l'est pas. Scénario : on change `FolioId` d'un symbole de F1 vers F2 :
  F1 apparaît intact dans l'explorateur. Correction proposée : quand `saved.FolioId != change.After.FolioId`, inscrire aussi l'identifiant
  dans `_touchedByFolio[saved.FolioId]`.
- **m3 — Barre d'état : `LayerText` relit toutes les entités** (`StatusViewModel.cs:55, 105`). `Refresh()` notifie `string.Empty` à chaque
  `Title`, `SelectionText`, `SnapStatusText` et `Registry.Executed`, ce qui exécute `LayerTable.Build(_main.Doc.Entities)` (O(N)) à chaque
  clic de sélection. Le calque courant devrait être lu directement ou mis en cache par révision.
- **m4 — Dépôt de symbole : l'outil en cours est remplacé puis perdu** (`FolioViewModel.cs:122-125, 149-153`). Il suffit qu'un glisser depuis
  la bibliothèque survole le canevas pour que `SetTool(new InsertSymbolTool)` remplace l'outil courant. C'est le cas, par exemple, d'une
  polyligne à moitié tracée, dont les points sont perdus. En sortie de canevas, `ReturnToSelect` ne restaure pas l'outil précédent.
  Correction proposée : mémoriser l'outil précédent dans `BeginSymbolDrag` et le restaurer dans `CancelSymbolDrag`.
- **m5 — Inspecteur : un brouillon reste non validé pendant Ctrl+S**. `MainWindow.xaml.cs:281` laisse passer Ctrl+S depuis un `TextBox`.
  `PropertiesViewModel.CommitPending` (`PanelViewModels.cs:218`) ne s'exécute qu'au changement de cible. Le fichier est donc enregistré sans
  la valeur saisie, alors que le champ l'affiche toujours ; elle n'est appliquée qu'à la perte du focus, et le document repasse en « modifié ».
  Ctrl+Z dans les mêmes conditions laisse le brouillon en attente, puis le valide après l'annulation, ce qui vide la pile de rétablissement.
  Correction proposée : valider les brouillons avant `file.save`, `edit.undo` et `edit.redo`, par exemple par un crochet `Executing`
  dans `CommandRegistry`.
- **m6 — Historique : « enregistré » reste affiché après une annulation sous le point d'enregistrement** (`HistoryViewModel.cs:31`).
  Scénario : A et B sont enregistrés, puis on annule B. A reste marqué « enregistré » alors que l'état courant diffère de l'état enregistré.
  Le libellé décrit l'appartenance au dernier enregistrement, pas l'égalité d'état. Préciser la formulation ou marquer la ligne de sommet.
- **m7 — Diagnostic : n'importe quel clic gauche navigue** (`DiagnosticsPanel.xaml.cs:21, 56`). `PreviewMouseUp` navigue aussi sur Ctrl+clic
  et Maj+clic de multisélection, et sur un clic destiné seulement à donner le focus à la liste. Le folio actif et la sélection du dessin
  changent à chaque fois. Il faudrait ignorer les clics avec modificateurs.
- **m8 — Bibliothèque : écriture disque synchrone pendant `doc.Changed`** (`MainViewModel.Inspector.cs:52`, puis `LibraryViewModel.Persist`).
  Chaque insertion écrit le fichier de préférences de façon atomique et synchrone, sur le thread d'interface, pendant la notification
  du document. Les erreurs d'E/S sont bien interceptées, mais il vaudrait mieux différer l'écriture (anti-rebond ou fermeture).
- **m9 — Suppr sans action sur un nœud est avalé** (`ExplorerPanel.xaml.cs`, `NodeKey`). Sur un nœud Device, Terminal, Core, FolioGroup
  ou IoPoint, Suppr ne fait plus rien. Avant la refonte, Suppr avec le focus dans l'arbre supprimait la sélection du dessin. Le changement
  est voulu, documenté dans le code et plus sûr ; à mentionner dans `docs/user/fr/raccourcis.md`.

## Points vérifiés sans défaut

- **Transactions** : `FolioOrderService` (une transaction, refus en transaction ouverte, mêmes règles que `folio.renumber`) ; `EditMany`
  (une transaction, annulation complète par `using` en cas d'échec de `Parse` ou de validation) ; aspects fonction et localisation multiples
  (transactions imbriquées sous une transaction englobante) ; dépôt de symbole (un clic de l'outil, une étape d'annulation). Onglets, favoris,
  historique de bibliothèque, accrochage aux objets et journal restent hors document (I2 respecté).
- **Suppressions** : `folio.delete`, `terminal.strip.delete`, `cable.delete` et `plc.delete` gardent leur confirmation. Fermer un onglet ne
  supprime jamais le folio. Supprimer le dernier onglet ouvert rouvre le premier folio (`MainViewModel.cs:366`). Annuler la suppression d'un
  folio rouvre son onglet.
- **Inspecteur** : changement de cible pendant la saisie appliqué à l'entité d'origine (délégués par identifiant, garde
  `ReferenceEquals(doc, _main.Doc)`) ; calque verrouillé en lecture seule en multisélection ; `Tag`, `Number` et `Position` exclus
  de l'édition multiple.
- **Abonnements** : `ProjectExplorerViewModel.Attach` et `WatchInsertions` se désabonnent de l'ancien document. `StatusViewModel` change bien
  de folio. `TopBarPanel` et `ContextToolbar` se désabonnent sur `Unloaded`. `DiagnosticsPanel` ne s'abonne qu'une fois (`_bound`).
- **Raccourcis** : aucun doublon de raccourci par défaut ; Ctrl+K est unique ; la priorité de la surcharge utilisateur est correcte.
  F2, Suppr et Entrée ne sont interceptés que si la source est un `TreeViewItem`/`ListBoxItem` d'`ExplorerPanel` ou un `ListViewItem`
  de `LayersPanel`. Le canevas garde Suppr. Les outils de dessin retirés de la barre restent accessibles par le domaine « Schématique »
  (menu Insertion) et par le bouton « Menus » (Alt seul, F10).

## Suites données — Traité / non traité

**Traité**
- M2 : `Menu` calcule l'état des entrées sans rien modifier ; le nœud n'est mis en contexte qu'au clic sur une entrée. Le clic droit ne donne plus ni focus ni sélection (explorateur et calques) : après Échap, Suppr vise ce qu'il visait avant.
- M1 : composants reconstruits au recalcul des renvois, les autres vues sur `Changed` ; reconstruction différée quand le panneau est masqué (rattrapée à l'affichage ou à la première lecture) ; table des calques construite une fois par révision.
- m2 (folio de départ), m3 (cache de `LayerTable`), m4 (outil conservé au survol), m5 (`CommandRegistry.Executing` avant enregistrer, annuler, rétablir), m6 (« Incluse à l'enregistrement »), m7 (Ctrl/Maj + clic).
- Hors revue : `check.project` et `check.duplicate.tags` ouvrent « Vérification » (index 4) ; `layout.check` et `wire.length.calc`, qui n'écrivent que dans le journal, ouvrent « Journal » (index 5). Les deux index étaient inversés.
- Hors revue : l'état des commandes lit des listes par type mémorisées (`ProjectDocument.Indexed<T>`, invalidées à chaque écriture du type) : total des `CanExecute` du jeu de mesure ramené d'environ 110–130 ms à 0,25 ms.

**Non traité**
- m1 : aucun mode lecture seule n'existe côté document, rien à brancher sur `FolioOrderService` ; à faire quand le mode sera introduit.
- m8 : écriture des préférences de bibliothèque toujours synchrone.
- m9 : `docs/user/fr/raccourcis.md` est généré depuis le registre ; la note sur Suppr dans l'explorateur n'est pas ajoutée.
- M1 : pas de test `Perf` d'une validation sur 20 000 symboles ; les tests comptent les reconstructions.
- Mesure « afficher / masquer un panneau » (Release) : 331 ms avant, environ 151 ms après, **toujours au-dessus du seuil de 100 ms** (seuil inchangé). Le reste est dans le réaffichage d'un panneau ancré (mise en page jusqu'à `Loaded` ≈ 110–140 ms, puis ≈ 60 ms), du même ordre pour les panneaux bibliothèque, aperçu, historique et explorateur ; le masquage prend environ 20 à 80 ms. Cause précise dans AvalonDock / WPF non établie.
