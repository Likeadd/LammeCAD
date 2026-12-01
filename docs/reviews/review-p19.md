# Revue P19 : symboles IEC et rendu, base d'articles, paramètres et raccourcis

Périmètre : `git diff b72ece7 6299048` (commits 9b0395a, ef05161, 6299048). Relecteur indépendant ; aucun fichier source n'a été modifié.

## Vérifications faites

- Compilation : `dotnet build LammeCAD.slnx -warnaserror --artifacts-path artifacts/_rev19` réussit, 0 avertissement. `tests/LammeCAD.Infrastructure.Tests` compile, `ArticleDatabaseTests.cs` compris.
- Tests :
  - Domain : 1597/1597.
  - Application : 1031/1031.
  - Rendering : 85/85.
  - UI ciblés (KeysAndSettings, SettingsWindow, ArticleDatabaseUi, Theme) : 171 réussis, 3 ignorés.
  - Infrastructure : 441 tests, 1 échec au premier passage, 0 aux deux suivants (test instable, voir M8).
- Une sonde hors dépôt (console qui référence les DLL compilées) reproduit tous les scénarios I1 à I4.
- Broches : un script compare chaque symbole entre b72ece7 et 6299048.
  - Aucun `connectionPoints` modifié.
  - Aucune clé ajoutée ni retirée.
  - Aucun champ hors `primitives` modifié.
  - Chaque broche reste au bout d'un trait.
  - `PinsBefore` est conforme à l'historique git.
- g5.dxf : seuls changent les hauteurs de texte (facteur DXF 0,716 inchangé), la position du repère K1 (désormais centré verticalement) et la couleur du numéro de borne (9 → 7). Ces écarts sont cohérents avec `DrawPlacement` ; ce n'est pas une régression.

## Bloquant

Aucun.

## Important

### I1 [CRITIQUE] Migration .vlib : une instance ouverte avant une montée de version rétrograde le schéma et écrit dans un fichier plus récent
`src/LammeCAD.Infrastructure/Articles/SqliteArticleCatalog.cs:279` (et 102-104).

Le refus d'un fichier « plus récent » n'a lieu qu'au moment de `Open`. `Commit` ne relit pas `meta.schema` dans sa transaction `BEGIN IMMEDIATE`.

Scénario (reproduit) :
1. Une instance A en schéma 2 ouvre un fichier historique (`FileSchema = 1`).
2. Une version future, en schéma 3, passe la méta du même fichier à 3.
3. A fait un `Upsert` : la méta revient à « 2 », et A écrit des articles v2 dans un fichier v3.

Variante : A est ouverte en schéma 2 et le fichier passe ensuite en 3. A écrit alors sans aucun refus, et la méta reste à 3.

Correctif :
- Dans `InTransaction`, relire la méta avec la même analyse qu'à l'ouverture.
- Si elle est supérieure à `CurrentSchema`, lever une exception et ne rien écrire.
- N'écrire la méta que si la valeur relue est inférieure à `CurrentSchema`.
- Ajouter un test : ouvrir, modifier la méta depuis une autre connexion, tenter une écriture, puis vérifier le refus et que la méta est inchangée.

### I2 [CRITIQUE] Une méta `schema` illisible est traitée comme « historique », puis écrasée par 2
`SqliteArticleCatalog.cs:102`.

`int.TryParse(..., NumberStyles.None)` échoue sur « 3.0 », « 3 » précédé d'une espace, « 99999999999 », « -5 », « abc » et sur un BLOB `x'33'`. Dans tous ces cas, le schéma retenu est 1 : le fichier s'ouvre, et la première écriture inscrit « 2 ». Les six cas sont reproduits.

Correctif : une méta absente vaut 1. Une méta présente mais non analysable, ou qui n'est pas du texte, lève `ProjectCorruptedException` (ou, au minimum, ouvre le fichier en lecture seule).

### I3 Import de profil : une entrée refusée libère quand même son raccourci, ce qui crée un doublon
`src/LammeCAD.Application/Commands/CommandRegistry.cs:129-142`.

`imported` contient toutes les commandes connues citées dans le profil, y compris celles dont la valeur est refusée (non textuelle, réservée, mal formée ou en conflit). Leur raccourci actuel n'entre donc pas dans `taken`, alors que ces commandes le gardent.

Profils reproduits :
- `{"edit.copy":42,"edit.delete":"Ctrl+C"}`
- `{"edit.copy":"Ctrl+S","edit.delete":"Ctrl+C"}`
- `{"edit.copy":"Escape","edit.delete":"Ctrl+C"}`

Dans les trois cas, l'import est accepté :
- `edit.copy` garde Ctrl+C ;
- `edit.delete` reçoit aussi Ctrl+C ;
- `CommandFor("Ctrl+C")` renvoie `edit.delete`, donc Ctrl+C supprime la sélection ;
- le bilan ne signale aucun conflit.

Correctif, en deux passes :
1. Valider chaque entrée.
2. Construire `taken` avec les commandes non importées et les entrées refusées (avec leur raccourci actuel), puis appliquer.

Ajouter un test sur ces trois profils.

### I4 Import de profil ou de paramètres : Ctrl+C, V, X, Z et S réaffectables sans garde-fou
`src/LammeCAD.Application/Commands/ShortcutRules.cs:67`.

Seuls Alt+F4 et Échap sont réservés. Les profils `{"edit.copy":"","edit.delete":"Ctrl+C"}` et `{"edit.paste":"","file.exit":"Ctrl+V"}` sont appliqués sans avertissement (reproduit).

Correctif, au choix :
- (a) à l'import, réserver ces raccourcis universels à leur commande d'origine ;
- (b) afficher la liste des commandes destructrices touchées et demander confirmation.

Cela couvre aussi `SettingsViewModel.Import`, qui délègue à `ImportProfile`.

### I5 Entrée dans une liste ou un arbre relance la dernière commande, contrairement à ce qu'affirme PROGRESS
`src/LammeCAD.UI/ViewModels/MainViewModel.Keys.cs:136`.

Cause : `IsBare("Enter")` renvoie faux, donc depuis `ItemList` la touche Entrée est transmise à `edit.repeat`.

Effet : avec l'outil de sélection actif, aucune sélection et une commande répétable déjà exécutée, Entrée dans l'arbre du projet ou dans une liste du dock relance cette commande. La touche est consommée et l'activation de l'élément est perdue. `docs/PROGRESS.md` affirme pourtant le contraire.

Le test `Bare_keys_are_left_to_lists_and_trees_for_navigation("Enter")` (`tests/LammeCAD.UI.Tests/KeysAndSettingsTests.cs:169`) ne détecte rien, car aucune commande n'y est répétable à ce moment-là.

Correctif :
- hors du canevas, ne pas transmettre Entrée ni Espace au registre ;
- dans le test, appuyer sur W puis Échap avant Entrée.

### I6 La répétition repose sur une liste noire : des commandes destructrices ou persistantes restent répétables
`MainViewModel.Keys.cs:30` et `:76-81`.

Commandes non exclues, entre autres :
- suppressions : `folio.delete`, `layer.delete`, `cable.delete`, `plc.delete`, `terminal.strip.delete`, `power.board.delete`, `power.circuit.delete`, `layout.panel.delete`, `layout.item.delete`, `titleblock.delete`, `plc.module.remove` ;
- catalogue : `catalog.delete`, `catalog.duplicate`, `catalog.rollback`, `catalog.import*` ;
- traitements globaux : `tag.auto`, `folio.renumber`, `library.update`.

Ces commandes sont rejouées sans leur paramètre d'origine :
- Après `catalog.delete` lancée depuis la fenêtre Catalogue, Entrée sur le canevas exécute `DeleteArticle(null)` sur l'article sélectionné dans le panneau, qui peut ne pas être le même. Une confirmation s'affiche, mais l'écriture dans le `.vlib` ne s'annule pas avec Ctrl+Z.
- `catalog.duplicate` crée une nouvelle copie à chaque Entrée, sans rien signaler.

Correctif :
- remplacer la liste noire par une liste blanche (`draw.*`, `symbol.*` et les commandes d'édition annulables) ou par un drapeau `Repeatable` dans `CommandDef` ;
- ne mémoriser que les exécutions sans paramètre.

### I7 Import de paramètres : `files.defaultdir` accepte un chemin UNC, d'où une connexion SMB sortante à chaque démarrage
`src/LammeCAD.UI/ViewModels/SettingsViewModel.cs:63` et `src/LammeCAD.UI/ViewModels/MainViewModel.Settings.cs:101`.

`Path.IsPathRooted` renvoie vrai pour un chemin réseau (`\hôte\partage`). Un fichier de paramètres importé qui pointe vers un hôte tiers est donc accepté. `ValidDirectory` appelle ensuite `Directory.Exists` à chaque démarrage, ce qui déclenche une authentification SMB/NTLM vers cet hôte et lui transmet le condensat NTLM. Le chemin `C:dossier` (relatif au lecteur) est accepté lui aussi.

Correctif :
- exiger `Path.IsPathFullyQualified` ;
- refuser à l'import les chemins UNC et les préfixes de chemins longs ;
- ne jamais sonder un chemin réseau importé.

### I8 Données client dans le dépôt : le test contient en clair le nom du client et des identifiants de projet
`tests/LammeCAD.Infrastructure.Tests/ArticleDatabaseTests.cs:41`.

Pour vérifier que `materiel-utilisateur.json` ne contient pas de données client, le test inscrit en clair le nom de la société et des codes et intitulés de projet de la nomenclature d'origine. Le JSON lui-même est propre (vérifié : ni repère, ni folio, ni quantité, ni prix, ni nom de projet).

Correctif :
- comparer des condensats SHA-256, ou lire la liste depuis un fichier hors dépôt ;
- purger ces termes de l'historique avant toute diffusion.

## Mineur

- **M1** `CommandRegistry.cs:156` `LoadOverrides` ne contrôle ni les touches réservées ni les conflits. Un `settings.json` modifié à la main peut associer Ctrl+C à `file.exit` (reproduit). Le fichier étant local, le risque est faible.
- **M2** `ShortcutRules.cs:14` : `Oem1` et `OemSemicolon` (de même `Oem2`/`OemQuestion`, etc.) désignent la même touche WPF mais sont normalisés différemment. Le profil `{"edit.delete":"Oem1","edit.copy":"OemSemicolon"}` est accepté sans conflit (reproduit), et l'une des deux formes ne correspond jamais à `Gestures.From`.
- **M3** `CommandRegistry.Normalize` ignore les alias `Return`, `Esc`, `Del` et `Control` que `ShortcutRules` accepte. `SetShortcut` (API publique) reste donc incohérent. Normaliser via `ShortcutRules.TryParse`.
- **M4** Les touches d'outil R et M (`HandleToolKey`) échappent à la détection de conflits : affecter R à une commande supprime la rotation pendant la pose.
- **M5** `MainViewModel.Tagging.cs:24` : `tag.auto` (repérage de tout le projet) est lancé par la touche nue N, sans confirmation, et reste répétable. Une frappe accidentelle suffit, même si l'action est annulable. Proposer Maj+N ou une confirmation.
- **M6** `SettingsViewModel.Import` ne vérifie ni `format` ni `version`.
- **M7** `ArticleCopies.cs:20` : la troncature peut couper une paire de substitution ou laisser une espace finale ; `Upsert` lève alors une exception.
- **M8** Un test Infrastructure est instable : 1 échec sur 441 au premier passage, puis deux passages verts, avec des binaires identiques. Le nom du test n'a pas été relevé ; à identifier avec `--logger trx` sur plusieurs passages.
- **M9** Base de départ : si deux instances démarrent sans `articles.vlib`, chacune construit le fichier, et la seconde peut écraser une modification de la première (fenêtre très courte). Utiliser `FileMode.CreateNew` ou un verrou nommé.
- **M10** Les boîtes de `iec.prot.breaker_motor3p` (x min = −21) et de `iec.sens.solenoid_valve_2_2` (x max = 14) s'élargissent : le repère s'éloigne du symbole et peut toucher un voisin. À vérifier sur un folio dense.
- **M11** `SceneRenderer.XrefMargin = 45` : un renvoi au libellé d'emplacement long peut être coupé par le culling.
- **M12** `tests/LammeCAD.UI.Tests/ThemeTests.cs` est modifié dans l'arbre de travail hors commit (autre agent), et ce changement a été pris dans la compilation de la revue.

## Tests qui ne prouvent pas ce qu'ils annoncent

- `Bare_keys_are_left_to_lists_and_trees_for_navigation("Enter")` : voir I5.
- `Legacy_file_without_schema_opens_then_migrates…` : ne couvre ni la concurrence (I1) ni une méta illisible (I2).
- `Import_applies_valid_entries_and_reports_unknown_invalid_and_conflicting_ones` : ne couvre pas le cas d'une entrée refusée dont le raccourci est repris par une autre (I3).
- `Focus_classification…` : teste le conteneur et non l'élément qui a réellement le focus (`DataGridCell` en édition, `TextBox` interne d'une `ComboBox`).

## Points vérifiés sans remarque

- Atomicité de la migration : la méta, les articles, la version et l'historique sont écrits dans une seule transaction. La copie `.bak` est faite avant toute écriture multiple. Un fichier corrompu lève `ProjectCorruptedException`.
- Champs de saisie : seuls les raccourcis Ctrl y sont actifs, sauf Ctrl+A/C/V/X/Y/Z et Ctrl+1 à 9. Cela couvre la `ComboBox` éditable, la cellule de `DataGrid` en édition et la carte de propriétés. Ctrl+K et la recherche rapide s'ouvrent dans des fenêtres ou popups séparés.
- Pendant un outil, Entrée et Échap sont transmis à l'outil.
- L'écran et le papier partagent `DrawPlacement`. La comparaison pixel à pixel tolère 0,5 % d'écart (thème clair).
- Base de départ : 41 références, sans prix, fournisseur, repère, folio ni quantité. Le fabricant reste vide quand il est absent du texte d'origine. Les caractéristiques déduites sont marquées « À VALIDER ». Aucune donnée inventée relevée.

## Traité / non traité (fix(p19/e))

### Traité

- **I1 [CRITIQUE]** `SqliteArticleCatalog.Commit` relit `meta.schema` dans sa transaction `BEGIN IMMEDIATE`, avec la même analyse qu'à l'ouverture.
  - Schéma plus récent ou méta illisible : l'écriture est refusée (`ProjectCorruptedException`, rien n'est écrit), et la base passe en lecture seule (`ReadOnlyReason`).
  - La méta n'est écrite que si la valeur relue est inférieure au schéma courant : il n'y a jamais de rétrogradation.
  - Tests :
    - le scénario du relecteur et sa variante ;
    - deux instances sur un fichier historique ;
    - une méta rendue illisible après l'ouverture.
- **I2 [CRITIQUE]** `ParseSchema` :
  - méta absente = 1 ;
  - méta acceptée : un texte de 1 à 9 chiffres ASCII, supérieur ou égal à 1 ;
  - tout le reste est illisible : la base s'ouvre en lecture seule avec un message affiché (`SetArticleCatalog`), et la méta n'est jamais écrasée.
  - Tests sur les cas `3.0`, ` 3`, `99999999999`, `-5`, `abc`, BLOB `x'33'`, vide, `0`, `+3`.
- **I3** `ImportProfile` en deux passes. Une entrée refusée garde son raccourci, qui reste « pris ». Les conflits sont résolus par point fixe : un candidat en conflit garde son raccourci actuel.
  - Le bilan liste les refusés (`Refused` = inconnus, invalides, protégés) et les conflits. L'éditeur et la fenêtre Paramètres affichent ces listes.
  - Tests : les trois profils du relecteur, plus un retrait, une chaîne de conflits, et une entrée non textuelle sur une touche non protégée.
- **I4** Raccourcis protégés (`ShortcutRules.Protected`) : Ctrl+C, V, X, Z, Y, S, A, Échap et Alt+F4, chacun lié à sa commande d'origine.
  - Un import ne peut ni les donner à une autre commande ni les retirer à la leur ; cela vaut aussi pour `SettingsViewModel.Import`.
  - Dans l'éditeur, le nouvel état `Protected` affiche une demande de confirmation explicite (barre « Remplacer / Annuler »).
- **I5** Entrée dans une liste ou un arbre est laissée au contrôle (correctif fix(p19/d)). Le test `Bare_keys_are_left_to_lists_and_trees_for_navigation` rend d'abord une commande répétable (W puis Échap). Les tests isolés échouent sans le correctif (vérifié). Espace était déjà une touche nue.
- **I6** « Répéter » passe d'une liste noire à une liste blanche (`MainViewModel.IsRepeatable`) : outils `draw.*` sauf la sélection, `symbol.insert`, `symbol.last`, `symbol.recent.*` et `edit.duplicate`.
- **I7** Pour `files.defaultdir`, `LocalPaths.IsLocalAbsolute` exige un lecteur local suivi d'une barre et `Path.IsPathFullyQualified`, sans `:` après le lecteur.
  - Refusés : UNC `\\…` et `//…`, `\\.\`, `\\?\`, `C:dossier`, `\dossier`.
  - `Directory.Exists` n'est jamais appelé sur une valeur refusée, ni à l'import ni au démarrage.
- **I8** `ArticleDatabaseTests` compare des condensats SHA-256 des mots normalisés (majuscules, sans accents) au lieu des termes en clair. Un grep insensible à la casse sur l'arbre suivi ne trouve plus aucun de ces termes. L'historique Git n'est pas réécrit : il faut le purger avant toute diffusion.
- **M2 / M3** `CommandRegistry.Normalize` traite comme une même touche :
  - Oem1 à Oem7 et Oem102 avec leurs noms explicites ;
  - Return/Enter, Esc/Escape, Del/Delete, Backspace/Back, Control/Ctrl.
- **M4** R et M ont un titulaire implicite (`edit.rotate`, `edit.mirror`) dans le contrôle de conflit, à l'import comme dans l'éditeur.
- **M5** N (« Repérer tout le projet », sans renumérotation) demande confirmation si plus de 10 repères existants changeraient (`RetagConfirmThreshold`). La commande n'est plus répétable par Entrée.
- **M6** L'en-tête d'un fichier de paramètres reste facultatif, mais s'il est présent il doit valoir `format` = `lammecad-settings` et `version` = 1 (entier) ; sinon le fichier est refusé en entier.
- **M7** La troncature d'`ArticleCopies` ne coupe plus de paire de substitution et retire les espaces avant le suffixe.
- **M9** La base de départ est construite à côté, puis déplacée sans écrasement : le premier lancement qui finit est gardé, l'autre ouvre ce fichier.
- **M12** `ThemeTests.cs` est commité dans fix(p19/d), avec un chemin des références indépendant de `--artifacts-path`.
- Ajout : Échap dans un champ de recherche non vide du panneau volant efface le texte ; un second Échap ferme le panneau.

### Non traité

- **M1** `LoadOverrides` ne contrôle toujours ni les réservés ni les conflits. Il ne lit que le fichier local de l'utilisateur ; contrôler à la relecture pourrait faire perdre en silence un choix déjà fait.
- **M8** Test Infrastructure instable : il n'est pas identifié. Pendant la suite complète, `ThemeFileCodecTests.Ten_thousand_byte_mutations…` (Application, seuil de 200 ms) a échoué une fois sous charge, puis est passé seul ; c'est sans doute un autre test du même type.
- **M10 / M11** Boîtes élargies de `breaker_motor3p` et `solenoid_valve_2_2`, et marge de rognage des renvois : il faut d'abord les vérifier sur un folio dense (rendu), hors du périmètre de ces corrections.
- La remarque sur `Focus_classification…`, qui teste le conteneur et non l'élément focalisé, n'est pas traitée.
