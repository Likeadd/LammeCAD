# Revue indépendante P26 (format v4, cartouche, macros, BMEcat/dossier, armoire, repli des panneaux)

Relecteur : agent `reviewer` (n'a écrit aucun des lots). Base : `master` @ 4d9d569 (commits 2f8622a, 6839e82, 804bd34, 3e0199f, a2749a5).
Tests ciblés exécutés (`-p:BaseOutputPath=artifacts/_review4/`) : Domain 71/71, Application 77/77, UI 18/18 (PanelCollapse, ArmoireP26Ui,
TitleBlockDesignerCommandsUi), **Infrastructure 47/48 (1 échec)**. Les sondes ont été écrites hors dépôt (copie `git archive` dans le scratchpad) ;
chacune reproduit le défaut décrit et peut être reprise telle quelle comme test de non-régression.

## Bloquant

### B1. Suite de tests rouge sur master
- `tests/LammeCAD.Infrastructure.Tests/TitleBlockDesignerPersistenceTests.cs:24` (`Format_version_is_unchanged_because_no_persisted_member_was_added`)
  affirme `ProjectStore.CurrentVersion == 3` ; le lot armoire (3e0199f) l'a passé à 4. Lots fusionnés sans relancer la suite complète.
- Correction : supprimer ce test ou le remplacer par une assertion utile (le cartouche n'ajoute aucun membre persisté) ; laisser
  `ProjectFormatVersionTests` seul garant de la version.

### B2. Macros : liaison extérieure reportée sur le MAUVAIS symbole, sans avertissement
- `src/LammeCAD.Application/Macros/MacroOccurrenceService.cs:118`, `:192`, `:236-249` : la correspondance ancien -> nouveau symbole est
  (clé d'équipement, `SymbolKey`, **rang géométrique page/Y/X**). Le rang n'est pas une identité : il change dès que la nouvelle version ajoute,
  retire ou déplace un symbole de même type du même équipement, ou si l'utilisateur a déplacé les symboles de l'occurrence. `PinExists` ne
  protège rien (même `SymbolKey`, mêmes broches). Le rapport annonce « liaison(s) reportée(s) » comme un succès.
- Scénario reproduit (sonde) : K1 = bobine + 2 contacts NO (Y = 200 et 300) ; macro v1 posée liée ; borne X9:1 reliée au contact Y = 200 de
  l'occurrence ; v2 = v1 + un 3e contact NO de K1 à Y = 150. `Update(v2)` : `Updated = 1`, « 1 liaison reportée », la borne pointe le
  **nouveau** contact (Y = 150) au lieu du contact rejoué (Y = 200). Plan de bornes et câblage faux en silence.
- Même défaut pour les équipements non repérés (clé d'équipement vide : symboles de même type de plusieurs équipements dans un seul rang) et,
  plus rarement, pour les âmes via `WireKey` (géométrie absolue).
- Correction : clé par symbole enregistrée à la pose dans `MacroOccurrence.Keys` (ex. `S:<index dans le fragment>`) ; à défaut, exiger une
  correspondance non ambiguë : refuser l'occurrence (« sans correspondance ») si un groupe (équipement, type) n'a pas le même nombre de symboles
  avant/après ou si les positions relatives diffèrent de l'ancienne version ; jamais de rang seul.
- Test : `Link_is_not_moved_to_a_new_symbol_of_the_same_type` (scénario ci-dessus : occurrence refusée ou liaison sur le contact rejoué).

## Majeur

### M1. Dossier : « Remplacer » choisi pour une garde détachée supprime ensuite la garde générée retouchée que l'utilisateur accepte de détacher
- `src/LammeCAD.UI/ViewModels/MainViewModel.Dossier.cs:191` puis `:203-205` ; `src/LammeCAD.Application/Dossier/DossierService.cs:57-61`.
  Le choix est fait sur la liste de la 1re question (gardes détachées seules). Après le refus pour folio retouché, la requête repart avec
  `Detach = true` ; `ResolveCover` ne redemande rien, mais `PendingCovers(Detach: true)` inclut alors la garde générée retouchée : `Replace`
  la **supprime avec son contenu**.
- Sonde : dossier généré, texte « Retouche B » sur la garde, garde manuelle « Garde perso » ; Remplacer -> refus -> détacher ->
  pending(2) = « Garde perso, Page de garde » ; « Retouche B » disparaît (annulable, mais contraire à « détacher = garder »).
- Correction : passer des identifiants explicites (ceux montrés à l'utilisateur) au lieu d'un mode global, ou redemander quand la liste change.

### M2. BMEcat : une `PRICE_QUANTITY` minuscule fait échouer TOUT l'import (`OverflowException`)
- `src/LammeCAD.Infrastructure/Articles/BmecatReader.cs:271` (borne basse `> 0` seulement) et `:277` (`amount / baseQty` en `decimal`).
- Sonde : `PRICE_QUANTITY = 0.0000000000000000000000000001`, `PRICE_AMOUNT = 1000000` : `OverflowException` sort de `BmecatReader.Read`, aucun
  article lu. Un seul article hostile bloque le catalogue.
- Corollaire (même ligne) : `PRICE_QUANTITY = 0.001`, montant 5 000 000 -> prix 5e9 > `MaxPrice` -> l'**article entier** est rejeté par
  `ArticleValidator` (sonde), alors que la doc annonce « valeur hors bornes : ignorée avec avertissement ».
- Correction : borne basse raisonnable (ex. 0,0001), division protégée + contrôle `<= MaxPrice`, sinon `_priceBad++` et prix nul (article gardé).

### M3. BMEcat : devise d'en-tête ignorée, prix USD importé comme EUR sans avertissement
- `BmecatReader.cs:274-276` : seule `PRICE_CURRENCY` est lue ; en BMEcat `HEADER/CATALOG/CURRENCY` est la devise par défaut et `PRICE_CURRENCY`
  est facultatif. Avec `Currency = "EUR"` (cas réel : `MainViewModel.CatalogImport.cs:41`) et `<CURRENCY>USD</CURRENCY>` en en-tête, sonde :
  prix 9 accepté, aucun avertissement.
- Correction : lire `CATALOG/CURRENCY` avant les produits et l'utiliser si `PRICE_CURRENCY` est vide ; sans devise connue et cible renseignée :
  avertir ou ignorer le prix.

### M4. BMEcat : prix par unité de commande attribué à la pièce
- `BmecatReader.cs:239` force `ArticleUnit.Piece` (sauf MTR) et `:256-277` ignore `NO_CU_PER_OU` / `CONTENT_UNIT` : `ORDER_UNIT = PK`,
  `NO_CU_PER_OU = 10` -> le prix du paquet devient le prix unitaire (x10 sur la nomenclature chiffrée). `PRICE_FACTOR` (défaut 1) ignoré aussi.
- Correction : prix / `NO_CU_PER_OU` si l'unité de commande diffère de l'unité de contenu (ou prix ignoré + avertissement), x `PRICE_FACTOR`.
- Tests : `Price_of_a_pack_is_divided_by_content_units`, `Price_factor_is_applied`.

### M5. Cartouche : renommer une image pendant que l'éditeur (non modal) est ouvert, puis enregistrer, casse la référence
- `src/LammeCAD.Application/Printing/ProjectImageManager.cs:225-245` met à jour les définitions du projet ; `TitleBlockDesigner` garde son
  gabarit en mémoire et `TitleBlockDesignService.Save` (`:118-138`) l'écrit tel quel. Fenêtre ouverte par `.Show()`
  (`TitleBlockDesignerWindow.cs:201`) avec son propre bouton « Images » (`:266`).
- Sonde : cellule `image.client` enregistrée ; renommage `client` -> `client2` ; déplacement 1 mm ; Save -> `UsedBy` vide : la cellule désigne
  `image.client` (inexistante), le cartouche imprime un cadre vide et `Remove(client2)` devient permis. Idem pour une cellule non enregistrée :
  `Remove` ignore l'éditeur ouvert.
- Correction : à l'enregistrement, signaler toute cellule `image.<nom>` sans image de ce nom ; propager le renommage aux éditeurs ouverts
  (événement du document) ou rendre la gestion d'images modale vis-à-vis de l'éditeur.

## Mineur

- m1. `LayoutCommands.EditEnclosure` (`LayoutCommands.cs:128`) et `EnclosureDraft.Apply` (`LayoutViewModels.cs:60-72`) n'appellent pas
  `SheetLinks.Prune` : passer de 3 à 2 plaques par le formulaire avec `plate.size.3` présent -> refus « indice hors [2, nombre de plaques] »
  incompréhensible. Correction : `Prune` dans `EditEnclosure`. Test : formulaire 3 -> 2 plaques accepté.
- m2. `SheetLinks.Get` (`SheetLinks.cs:21-29`) ne vérifie pas que le point est sur la face : après réduction de la plaque (`SetPlateSize`), un
  point hors plaque alimente encore `WireLengths` sans signalement. Correction : hors face = nul (`DifferentFaces`) ou anomalie au contrôle.
- m3. `DoorDrilling.Characteristic` (`DoorDrilling.cs:79-86`, utilisé par `ThermalEstimate`) prend la première caractéristique du dictionnaire,
  pas l'ordre des `Keys`, et s'arrête sur une valeur illisible : « Pertes = 0,5 W/pôle » + « Puissance dissipée = 1,5 » -> « puissance absente ».
  Correction : parcourir `Keys` dans l'ordre, première valeur lisible.
- m4. `ThermalEstimate.TryParsePower` : « 1,234 » (séparateur de milliers) lu 1,234 W. Faible probabilité.
- m5. `TitleBlockDesigner.AddCell/AddLine/AddFrame` (`TitleBlockDesigner.cs:133-188`) ne refusent pas pendant un glissement (contrairement à
  `Delete`, `EditCell`, `SetSize`) : ajout écrasé au `DragTo` suivant, pile d'annulation incohérente. Correction : garde `_drag != null`.
- m6. `TitleBlockDesignService.Save` après annulation (projet) de la création de la définition : refus définitif « supprimé », le travail ne
  peut plus être enregistré (identifiant figé). Proposer « enregistrer comme nouveau ».
- m7. `.vtb` reste en version 1 alors que les cellules `image.<nom>` sont nouvelles : une version antérieure refuse avec « champ inconnu » au
  lieu de « version plus récente » (pas de perte silencieuse).
- m8. `DuctWires.KeyOf` : la clé « @entité:broche~… » change dès que le fil reçoit un numéro ; rattachement perdu sans signalement ; broches de
  plus de ~40 caractères -> clé > 160, rattachement impossible. Signaler les clés « @ » orphelines au contrôle.
- m9. BMEcat : seul le premier `ARTICLE_PRICE_DETAILS` est lu, sans tenir compte des dates de validité.

## Points vérifiés sans défaut
- Format v4 : `MigrationV3ToV4` vide, v2/v3/v4 ouverts sur copie temporaire, v5 refusé (`UnsupportedVersionException`), `LayoutView.Projection`
  omis à la valeur par défaut, valeur hors énumération ou perçage hors porte = vue invalide. `plate.size.N` hostile = armoire invalide
  (`InvalidEnclosure` au contrôle) ; `link.*`/`thermal.*` illisibles ignorés et bornés.
- `ThermalEstimate` : ΔT = P/(k·A), A = 2(LH+LP+HP) - dessous (- fond en pose murale) recalculé à la main (5,12 m², 10,6534 K ; 3,52 m²,
  15,4959 K) ; k sans défaut ; bandeau « NON CONFORME … À VALIDER » à l'export et au journal ; somme marquée borne inférieure.
- `DoorDrilling.TryParse` : regex bornée (64 car., 50 ms), zéro/négatif/exposant/> 2 000 mm refusés.
- `WireLengths` entre plaques : sans point de liaison = « non calculable », sinon estimé.
- `MacroOccurrenceService` : atomicité correcte (sans correspondance = sous-transaction annulée, occurrence intacte, une étape d'annulation).
- `DockCollapse` : `Materialize` avant chaque `CaptureLayout` (espaces, dernier état, `ApplyLayout`), XML identique à un vrai masquage (test UI),
  état nettoyé si volet partagé, flottant ou disposition remplacée.
