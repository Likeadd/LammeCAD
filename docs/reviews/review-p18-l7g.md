# Revue [CRITIQUE] — L7-g adaptateurs, rapport de conversion, assistant, export XML (commit e877518)

Relecteur indépendant (n'a pas écrit le lot). Référentiel : spec 18 § 8, ADR-0021 § 10-11, CLAUDE.md.
Tests ciblés exécutés : `T.Infra ~Import.Adapters` 28/28, `T.Dom ~Exchange.Neutral` 38/38, `T.App ~Exchange.Adapters` 17/17 (verts).
`T.UI/Redesign/ImportAssistantTests` non exécuté (UI en cours d'édition par d'autres builders).
Essais de casse : programme hors dépôt (scratchpad) appelant `XmlDataAdapter.Plan` sur les DLL de test, aucune modification de code.

## Bloquant

### B1 — XML de 15 Mio accepté en 8 s et 2 à 2,7 Gio : la borne « < 5 s, < 300 Mio » ne tient pas
- `src/LammeCAD.Domain/Exchange/Neutral/ExchangePlanner.cs:292-309` (`Crowd`) : chaque segment de moins de 32 cellules écrit une clé par cellule de 10 mm dans `_density`. Rien ne borne le **nombre total de cellules couvertes**. Les bornes portent seulement sur la densité par cellule et sur le « travail », qui ne compte que les extrémités.
- Scénario reproduit : un seul `<wire>` de 499 000 `<point>` en créneaux de 310 mm (31 cellules par segment, toutes distinctes), dans ±990 000 mm. Le fichier fait 14,9 Mio, sous toutes les bornes du lecteur.
  - Mesure : `ok=True`, **8,2 s, 2 090 Mio gérés au pic**.
  - Avec une `<connection>` (calcul de potentiels, `SpatialHash` du moteur) : **7,1 s, 2 704 Mio**.
- Le projet est **accepté**. Une fois créé, il refait le même coût à chaque calcul de potentiels et au rendu. Sur une machine 8 Gio, on risque l'OOM. L'annulation est inopérante : `ExchangePlanner` ne reçoit pas de jeton.
- Le test `Largest_admissible_contents…` passe parce que son fil de 499 000 points avance de 1 mm par segment : environ 1 cellule par segment.
- Correction :
  - (a) Borner le total des cellules couvertes, par exemple `Σ cellules ≤ 4 × MaxItems`. Un dépassement vaut refus « dessin trop étendu ».
  - (b) Ou aligner `Crowd` sur la `SpatialHash` du moteur (niveaux 16^k, au plus 2·32 inscriptions par segment).
  - (c) Borner les coordonnées aux dimensions du folio, avec une marge.
  - Ajouter le créneau de 310 mm aux fichiers hostiles.

## Majeurs

### M1 — L'export écrit sans le dire un fichier dont l'import perdra des placements
- `src/LammeCAD.Infrastructure/Export/XmlExchangeWriter.cs:51-52` : l'auto-vérification ne refuse que sur `!check.IsOk`. Les issues `Missing` et les `Lost` du rapport relu sont ignorées.
- Scénario : un projet contient un symbole dont la clé est absente du catalogue chargé (bibliothèque non installée). L'export réussit et les `Notes` sont vides. À l'import, le placement est « manquant » et ses liens sont perdus. L'aller-retour perd donc des données sans que l'export le signale.
- De plus, les `Notes` (formes, textes, calques, cartouches, révisions non exportés) ne vont que dans le journal (`MainViewModel.Adapters.cs:27`). Aucun avertissement visible n'est affiché.
- Correction :
  - ajouter aux `Notes` le décompte `Missing`, `Converted` et `Lost` de `check.Value.Report` ;
  - afficher un résumé (`Ui.Warn` ou une boîte d'information) dès qu'une note existe.

### M2 — Import natif : des révisions illisibles disparaissent sans ligne au rapport
- `src/LammeCAD.Infrastructure/Import/Adapters/LammeCadNativeAdapter.cs:30-33` ignore `file.Warnings`.
- `ProjectStore` (`ProjectStore.cs:439`, `:529`) met dans `Warnings` « table des révisions illisible » et « révision … corrompue ». Ces révisions ne sont pas dans `Revisions.Entries`, donc aucune ligne `Missing` n'est produite.
- Scénario : un `.vcad` dont la table `revisions` est endommagée. Le rapport ne montre aucune perte, `HasLosses` est faux, et la création se fait sans prise de connaissance.
- Correction : une ligne `Missing` (ou `Error`) par avertissement de `file.Warnings`. Ajouter un test avec une table `revisions` corrompue.

### M3 — Le contrôle de densité ajouté hors spec : approximation fausse dans les deux sens, et non testé en Domain
Avis demandé : **200 objets par case de 10 mm n'est pas trop strict pour un vrai projet**. Une case de 10 mm × 10 mm contient 16 nœuds de grille à 2,5 mm. Mesure : 2 500 folios réalistes (10 barres longues, 40 descentes, 40 symboles par folio, 478 000 éléments) sont acceptés en 3,1 s et 222 Mio. Les défauts sont ailleurs.
- Faux positif (`ExchangePlanner.cs:298`) : un segment long (au moins 32 cellules) incrémente une bande **sur toute la largeur du folio** (clé `(folio,1,y0,0)`). Mesure : 201 fils horizontaux de 400 mm, espacés de 600 mm, sans aucun recouvrement, sur la même ligne de 10 mm, sont refusés avec « plus de 200 objets dans une même zone de 10 mm ». Le message est faux. Le cas reste improbable sur un folio réel.
- Sous-estimation : `Crowd` et `CheckWork` n'appliquent ni la tolérance ni la cellule `max(10, 4·tol)` du moteur (`PotentialEngine.cs:480-488`).
  - Un objet près d'un coin compte dans une seule case du planificateur, mais jusqu'à 4 cellules du moteur.
  - Les **broches** ne sont pas comptées : seule la position d'insertion l'est. Des symboles à nombreuses broches posés dans des cases différentes peuvent empiler leurs broches au même point (boucle O(k²), `PotentialEngine.cs:221`).
  - Le surcoût reste borné, de l'ordre de 10^8, mais l'hypothèse « travail borné à 3 M » est inexacte.
- `MaxNeighbours = 3 000 000` refuse un projet **grand mais clairsemé** avec le message « dessin trop dense ». Le message est trompeur.
- L'export applique la même règle. Un projet LammeCAD valide qui contient des copies empilées par erreur (plus de 200 au même point) ne peut pas être exporté. Le refus est explicite, ce qui est acceptable.
- Aucun test Domain ne couvre `Crowd` ni `CheckWork`. Seul un cas XML (`tooDense`) existe.
- Correction : reprendre l'indexation du moteur (voir B1) pour que la borne mesure le travail réel, broches comprises. Distinguer les messages « trop dense » et « trop grand ». Ajouter des tests Domain aux limites (200 et 201, coin de cellule, bande).

## Mineurs

1. **TOCTOU sur la copie** (`SourceSnapshotFactory.cs:34-44`, `ImportAssistantService.cs:138`). La copie dans `%TEMP%` est relâchée après écriture. `IsUnchanged` re-hache l'**original**, jamais la copie. Un processus du même utilisateur peut modifier la copie entre le hachage et l'aperçu ; l'import porte alors sur un contenu non haché. Correction : garder la copie ouverte en `FileShare.Read` pendant la vie de l'instantané, ou re-hacher la copie avant `Preview`.
2. **Point d'analyse limité au dernier composant** (`SourceSnapshotFactory.cs:76-78`). Un dossier parent jonction ou lien symbolique passe. Il existe aussi une course entre `GetAttributes` et `new FileStream`, qui suit les liens. Le préfixe NT `\??\` n'est pas filtré par `:74`. Je ne l'ai pas vérifié à l'exécution : à tester. Correction : après ouverture, comparer `GetFinalPathNameByHandle` au chemin demandé.
3. **Annulation non testée en cours d'opération** (`ProjectAdaptersTests.cs:128`). Le jeton est déjà annulé, donc le service lève l'exception avant `Take`. La copie, l'analyse et la planification annulées ne sont jamais exercées. Ajouter un jeton annulé pendant `Hash` et pendant `Reader`.
4. **Partie tautologique de l'invariant `SourceCount == Items.Count`** : vrai par construction (`ConversionReport.Of` et `With`). Seule la partie `1 + nf + np + nw + nc` de la propriété FsCheck (`ExchangePlannerTests.cs:187`) a de la valeur. Elle ne génère ni bornier, ni câble, ni âme, ni automate, ni carte, ni voie. Étendre le générateur à toutes les natures.
5. **XSD et lecteur divergent** : le XSD fixe `level maxOccurs=16` et `block maxOccurs=64`, que le lecteur n'applique pas (`XmlDataAdapter.cs:330`, `:351`). Aligner l'un sur l'autre.
6. **Ligne de rapport sans message** : une connexion d'un projet refusé reçoit un message vide (`ExchangePlanner.cs:201`), contrairement aux autres lignes (« non repris : projet refusé en entier »).
7. **Aperçu « projet courant » exécuté sur le thread de l'interface** (`ImportAssistantViewModel.cs:134`). Un gros DXF ou tableur gèle la fenêtre, et le bouton Annuler est inatteignable.
8. **Export de grands projets** : la borne de 500 000 éléments compte chaque `<point>` et `<attr>`. Un projet natif valide (jusqu'à 2 M d'entités) peut donc ne pas être exportable au-delà d'environ 2 500 folios réalistes. Le refus est explicite ; à documenter dans `lammecad-exchange-1.md`.
9. **DXF** (`DxfDwgAdapter.cs:75-79`) : une `ConversionItem` par occurrence ignorée. Un DXF avec des centaines de milliers d'entités non prises en charge produit autant de lignes dans la grille, ce qui coûte en mémoire et en temps d'affichage. Préférer une ligne par nature avec un compteur, ou plafonner l'affichage.
10. **CSV** : `TableExport.Sanitize` couvre `=`, `+`, `-`, `@`, tabulation et CR. Il ne couvre pas le signe égal pleine largeur (U+FF1D) ni une cellule qui commence par un blanc suivi de `=`. Risque faible : les `SourceId` sont tronqués à 64 caractères et les messages commencent par du texte fixe. Pas de régression.

## Points vérifiés conformes
- XML : `DtdProcessing.Prohibit`, `XmlResolver = null`, UTF-8 strict (UTF-16 et UTF-32 refusés), `GuardedStream` (balise ≤ 256 Kio, CDATA borné), profondeur, nombre d'éléments et d'attributs, contrôle de l'annulation tous les 1 024 éléments.
- Plus de 60 fichiers hostiles, plus 10 000 mutations, sans exception non typée. Erreur de `ValidateWhole` convertie en refus.
- `.seeprj` : `RecognizedOnly` par l'extension seule, aucun `Take`, aucun flux (même verrouillé en exclusif), alternatives `dxf` et `spreadsheet`. `.sep` donne `Unknown`. Flux alternatif (deux-points dans le nom) refusé dès `Probe`. Aucun export SEE, aucune prétention de compatibilité dans les textes.
- Document courant : XML et natif donnent toujours un nouveau document. DXF et tableur passent par une transaction (`using tx`) avec `Revision` et `ReferenceEquals` contrôlés. L'empreinte de la source est revérifiée avant `Create`. Un échec ou une annulation laisse le document intact (test `A_failing_application_or_a_cancellation_changes_nothing`).
- Rapport : refus intégral, tout élément sain y est marqué « manquant ». Symbole absent : placement manquant et connexions perdues. Broche inconnue : relation perdue. Géométrie prioritaire. Potentiels fournis marqués `Converted`. Domain sans `System.Xml` (test).
- Aller-retour de la fixture : entités égales hors ids et réseaux de potentiels identiques. Export déterministe et atomique.

## Verdict
**Refusé en l'état** à cause de B1, à corriger avec un test hostile dédié. M1 à M3 sont à corriger avant clôture de L7-g. Les mineurs vont dans `docs/PROGRESS.md` s'ils sont reportés.
