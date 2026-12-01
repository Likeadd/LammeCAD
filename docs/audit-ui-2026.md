# Audit UI 2026 (phase 1 de la refonte, HEAD c08c50d)

Lecture ciblée du code, sans exécution ni modification. « Existe » signifie « présent dans le code lu », pas « vérifié à l'écran ».

## 1. Cartographie
| Sujet | Constat | Fichiers (`src/`) |
|---|---|---|
| Framework | WPF .NET 8, CommunityToolkit.Mvvm ; `MainViewModel` partiel (plus de 20 fichiers) ; `CommandRegistry` = source unique des menus, barres, raccourcis, palette | `LammeCAD.UI/ViewModels/MainViewModel*.cs`, `LammeCAD.Application/Commands/CommandRegistry.cs` |
| Moteur de dessin | SkiaSharp 2.88, scène indexée (QuadTree), cache raster par folio, rendu testable sans écran | `LammeCAD.Rendering/{SceneRenderer,FolioRasterCache,Camera}.cs`, `LammeCAD.UI/FolioCanvas.cs` |
| Folios | Entités du document ; un `FolioViewModel` et un onglet AvalonDock par folio, en bas, **non fermable** | `ViewModels/FolioViewModel.cs`, `MainWindow.xaml(.cs)` |
| Composants réutilisables | Gabarits à jetons, `FormWindow`, icônes par `MenuBuilder` ; **aucun UserControl** : tous les panneaux sont dans `MainWindow.xaml` | `Themes/Controls.xaml`, `FormWindow.cs`, `MenuBuilder.cs` |
| Bibliothèque de symboles | `.vlib` SQLite construite depuis `assets/symbols` (environ 646 clés) ; catégories à un niveau, texte seul | `Infrastructure/Libraries/SymbolLibraryStore.cs`, `ViewModels/PanelViewModels.cs` |
| Sauvegarde | `.vcad` SQLite schéma v2, écriture atomique, verrou, sauvegarde automatique, copies datées | `Infrastructure/{Persistence,Recovery,Locking}/*` |
| Propriétés | Liste plate par réflexion sur le record | `ViewModels/PanelViewModels.cs` |
| Docking | AvalonDock 4.72, 7 `ContentId`, espaces de travail validés, dernière disposition restaurée | `Workspaces/WorkspaceStore.cs`, `MainWindow.xaml.cs`, `Themes/VoltDockTheme.*` |
| Thèmes | 5 modes, modèle pur, jetons `Volt.*`, `ThemeAudit`, cadre Native/Custom, folio indépendant | `LammeCAD.Application/Appearance/*`, `LammeCAD.UI/Themes/*` |

## 2. Exigences
E = existe, P = partiel, A = absent. Chemins relatifs à `src/LammeCAD.UI` sauf mention.

| Exigence | État | Fichier et écart |
|---|---|---|
| **Règles** : moteur intact, compatibilité projets | E | À préserver (`Rendering`, `Domain`, schéma `.vcad`) |
| **Thème** : palette sombre exacte | A | `Application/Appearance/InterfacePalettes.cs` (#252526, #2D2D30) |
| Vrai thème clair pro | P | idem : gris #F0F0F0, texte noir pur |
| Thème mémorisé | E | `UiSettings.cs` |
| Bordures distinctes | A | `InterfaceTokens.Compose` : `Border` = `TextMuted` |
| Succès / avertissement / erreur | P | Paires erreur et avertissement, pas de succès ; littéraux `#FFF3CD`, `Goldenrod`, `Firebrick`, `DarkOrange`, `Black` dans `MainWindow.xaml` |
| Inter ou police équivalente | P | Inter absente du dépôt ; police de message système (`Themes/ChromeResources.cs`) ; Segoe UI Variable absente du poste (Server 2022) |
| Hiérarchie typographique | A | Une taille unique, 12 |
| Contraste élevé, noir et blanc, fr/en | E | `InterfacePalettes.cs`, `Application/Localization` |
| **A** logo, nom du projet | P | Visibles seulement en cadre personnalisé |
| Sauvegarde, annuler, accès rapides | E | `MenuBuilder.cs` |
| Recherche globale visible, bouton paramètres | A | — |
| Navigation 9 domaines | A | 16 menus, **deux lignes à 1366 px** (`MenuBuilder.MenuNames`) |
| Menus avancés accessibles | E | `MenuBuilder.BuildMenus` |
| Aucun débordement à 1366 px | P | Test B1 sur le cadre seulement (`WindowFrameTests`) |
| **B** vue Projet | A | — |
| Folios, Composants, Bornes, Câbles, Automates | E | `MainWindow.xaml`, `ViewModels/{TaggingViewModels,ElectricalViewModels}.cs` |
| Calques | P | Panneau séparé |
| Développer/réduire | P | Nœud par nœud |
| Recherche | P | Folios seulement |
| Renommer, ajouter, supprimer | P | Boutons, folios seulement |
| Glisser-déposer, menu contextuel | A | — |
| Indicateurs de modification | P | `ProjectDocument.IsDirty` global ; rien par objet |
| Redimensionnable, masquable | P | `CanHide="False"` sauf calques |
| **C** grille adaptative | E | `Rendering/SceneRenderer.DrawGrid` (7 px minimum) |
| Accrochage intelligent | P | `Application/Tools/Snapper.cs` complet ; réglage des genres non exposé |
| Zoom, pan, sélection, prévisualisation, calques, repères, coordonnées | E | `FolioCanvas.cs`, `ViewModels/FolioViewModel.cs`, `Application/Tools` |
| Barre contextuelle par outil | A | Barre de dessin statique |
| Fond indépendant de l'interface | E | `Application/Appearance/FolioPresets.cs`, `AppearanceWindow.cs` |
| Onglets modernes | P | Non fermables, un par folio |
| **D** adapté à la sélection | P | Sélection multiple = en-tête seul |
| Sections repliables, recherche | A | — |
| Modification rapide | E | `PropertyRow` |
| Validation | P | `PropertyRow.Text` **ignore le message d'erreur** ; journal seul |
| Propriétés indisponibles affichées | A | Valeurs imbriquées masquées |
| **E** recherche instantanée | P | Arbre reconstruit à chaque frappe |
| Catégories / sous-catégories | P | Un niveau |
| Vignettes, infos techniques, favoris, historique, glisser-déposer | A | `LibraryViewModel` |
| Aperçu avant insertion | E | `SymbolPreviewCanvas.cs` |
| **F** six onglets | E | `MainWindow.xaml` (`ResultsTabs`), intitulés à aligner |
| Compteurs discrets | P | Dans le texte des en-têtes |
| Clic vers l'objet | P | Double clic ; **Raccordements sans navigation** (`ConnectionTableRow` sans identifiant) |
| Redimensionnable, masquable | P | Non masquable |
| **G** X/Y, accrochage, grille, outil, sélection | E | `MainWindow.xaml` |
| Zoom, échelle, calque courant | A | — |
| **Ergonomie** palette Ctrl+K | P | `tools.command-palette` (Ctrl+Shift+P), commandes seules, modale (`Dialogs.cs`) ; **Ctrl+K libre** |
| Raccourcis cohérents | P | Personnalisables ; `CommandFor` ne privilégie pas la surcharge en cas de conflit ; `PARITY.md` cite l'id inexact `window.palette.open` |
| Peu de modales | P | Nombreuses fenêtres métier |
| Infobulles | E | `MenuBuilder.cs` |
| Panneaux mémorisés, dispositions enregistrables | E | `Workspaces/WorkspaceStore.cs`, `window.workspace.*` |
| Quatre préréglages | A | — |
| **Compatibilité** modèle neutre, adaptateurs | A | `Domain/Exchange` propre au tableur et au DXF |
| DXF / DWG refusé | E | `Application/Exchange/DxfImportService.cs`, `Domain/Exchange/Dxf` |
| XML LammeCAD | A | — |
| Tableur | E | `Application/Exchange/ImportService.cs`, `Infrastructure/Import/TabularReader.cs` |
| Natif | P | `ProjectStore.OpenReadOnly`, sans adaptateur |
| `.seeprj` détecté, rapport commun, assistant, empreinte source | A | Trois aperçus séparés, aucun hash |
| Export SEE absent | E | Aucune commande |
| **Performances** cache de rendu, haute résolution | E | `FolioRasterCache.cs`, `app.manifest` |
| Listes virtualisées | P | Aucun `VirtualizingPanel` explicite ; arbres et `ItemsControl` non virtualisés |
| Gros projets | P | Reconstruction complète des arbres ; aucun critère de fenêtre mesuré |
| **Tests** 14 scénarios | P | Couverts séparément par ViewModel, aucun parcours continu |
