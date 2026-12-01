# Revue indépendante P26b : macros, identité des occurrences [CRITIQUE]

Relecteur : agent `reviewer` (n'a pas écrit le lot). Objet : merge 3b54507 (« macros : identité des occurrences »), commit 92de27e.
Fichiers : `src/LammeCAD.Application/Macros/MacroOccurrenceService.cs`, `MacroService.cs`, `Strings_Macros*.resx`,
`tests/LammeCAD.Application.Tests/MacroIdentityUpdateTests.cs`, `ReviewP26FixTests.cs` (les fichiers source sont inchangés entre 3b54507 et HEAD : numéros de ligne valables sur HEAD).

Tests exécutés (`-p:BaseOutputPath=artifacts/_rev/`) : `LammeCAD.Application.Tests` filtre `Macro|ReviewP26` : 68/68 verts.
Sondes écrites hors dépôt (copie du projet de test dans le scratchpad, mêmes `MacroEnv`/symboles réels) ; base de comparaison des performances :
`git archive a6f8130` (premier parent du merge). Chaque sonde ci-dessous reproduit le défaut et peut servir de test de non-régression.

Vérifié sans défaut : undo/redo en une étape (y compris déplacement + retenue de câblage) ; aller-retour `IdentityKey`/`TryParseIdentityKey` en culture
fr-FR (format « R » invariant, 0,1 + 0,2 restitué exactement) ; NaN/Infinity, `0x10`, `1_0`, chiffres arabes, 3 coordonnées, `@` vide, GUID entre accolades
refusés ; longueur maximale d'une clé ≈ 67 car. (< `MaxKeyLength` 256) ; `keys.Count + identity.Count <= MaxKeys` respecté (Check ne refuse jamais une
occurrence écrite) ; lecteur v4 antérieur : les clés « E: » ne sont lues que comme `KeepTags` jamais consultés (seules les clés D:/S:/C: sont cherchées) → ignorées sans effet ;
pas de cumul du décalage sur mises à jour successives quand la nouvelle version vient des sources (position de pose réécrite = position rejouée avant décalage).

## Bloquant

### B1. Numéro de fil (verrouillé) donné à DEUX fils différents
- `src/LammeCAD.Application/Macros/MacroOccurrenceService.cs:179-185` remplit à la fois `keepNumbers` (par tracé) et `keepNumbersByItem` (par identité)
  pour le même ancien fil ; `src/LammeCAD.Application/Macros/MacroService.cs:449-456` applique l'un OU l'autre à chaque nouveau fil, sans marquer le numéro comme consommé.
- Scénario (sonde `Wire_number_can_be_given_to_two_wires`) : occurrence posée, son fil interne renuméroté « 7 » verrouillé. Dans la source, le fil garde son
  identifiant mais est retracé (100,260)-(100,290), et un nouveau fil est tracé à l'ancien emplacement (100,210)-(100,250). Mise à jour : le fil retracé
  reçoit « 7 » par identité, le nouveau fil reçoit aussi « 7 » par tracé → deux fils de potentiels différents portent le numéro verrouillé « 7 ». Aucun avertissement.
  Avant ce lot, un seul fil (par tracé) recevait le numéro. Régression sur le repérage (module [CRITIQUE]) ; erreur de câblage possible en armoire.
- Correction : ne mettre dans `keepNumbers` que les fils dont `match[w.Id].Kind != MatchKind.Item` ; dans `InsertCore`, tenir un ensemble des numéros déjà
  attribués par identité et ignorer le repli par tracé pour ces numéros. Test : la sonde ci-dessus (`Count(Number == "7") == 1`).

## Majeurs

### M1. Occurrence source d'une nouvelle version : déplacement manuel appliqué deux fois
- `src/LammeCAD.Application/Macros/MacroOccurrenceService.cs:301-308` (décalage = position actuelle − position de pose) combiné au chaînage `Canon` (`:127-135`).
- Scénario (sonde `Version_made_from_the_moved_occurrence_itself`, flux UI « Remplacer la macro par la sélection », `MainViewModel.Macros.cs:451`) :
  occurrence posée à +200, contact A déplacé de −10 en Y, nouvelle version créée à partir du contenu de CETTE occurrence. La nouvelle version contient déjà A à −10 ;
  la mise à jour applique encore −10 → écart A-B 120 au lieu de 110. Le rapport annonce « 1 symbole déplacé conservé ».
  Hors périmètre du lot mais constaté dans la même sonde : toute l'occurrence saute de +200 (rejouée avec `occ.Offset` alors que la version a été prise
  aux coordonnées déjà décalées) ; défaut P24 préexistant, à traiter ensemble.
- Correction : si l'élément de la nouvelle version provient d'une entité posée (`origin` contient `item.Id`) et que cette entité a une position de pose,
  soustraire le décalage déjà intégré (position de l'élément − pose de l'entité source) avant d'appliquer le décalage local ; à défaut, ne pas reprendre
  le déplacement (note `moved.lost`). Pour le saut de l'occurrence : quand la version est issue de l'occurrence elle-même, rejouer avec un décalage calculé
  sur les éléments appariés non déplacés (ou nul), pas avec `occ.Offset`.

### M2. Régression : macro composite faite de deux occurrences d'une même macro = toutes ses liaisons refusées « ambiguës »
- `src/LammeCAD.Application/Macros/MacroOccurrenceService.cs:127-142` : `Canon` suit la chaîne `origin` jusqu'au bout et à travers les macros. Les deux
  symboles de la macro « duo » (éléments distincts e et e2) ont pour origine le même élément de la macro « un » → même identité canonique → `Ambiguous`.
- Scénario (sondes `Composite_macro_built_from_two_occurrences_of_one_macro` / `Composite_without_identity_keys`) : macro « un » posée deux fois, macro « duo »
  créée depuis ces deux occurrences et posée, une borne liée à un contact du duo, nouvelle version de « duo » (+ un texte). Avec les clés E : 0 mise à jour,
  motif `p26b.update.reason.ambiguous`. Mêmes données sans clés E (règles B2) : mise à jour acceptée. Cas courant (schéma type assemblé à partir de macros élémentaires).
- Correction : résoudre d'abord sans chaînage (identifiant d'élément de la pose = identifiant d'élément de la nouvelle version) ; ne chaîner qu'en
  second recours, d'un seul pas, et seulement via des occurrences de la MÊME macro (même nom) ; une identité canonique partagée par plusieurs éléments
  distincts de l'ancienne version doit être départagée par l'identifiant direct avant de conclure à l'ambiguïté. Ajouter la sonde en test.

### M3. Performances : index de scène complet reconstruit pour chaque occurrence ayant un symbole déplacé
- `src/LammeCAD.Application/Macros/MacroOccurrenceService.cs:314` (`new SceneIndex(_doc, _catalog)` → `Rebuild()` de TOUS les folios) et `:327`
  (`_doc.EntitiesOf(folio)` pour construire `exclude`).
- Mesure (sonde `Perf`, Debug, 40 occurrences d'une macro de 150 symboles + 150 fils, 20 000 symboles sur un autre folio) :
  base a6f8130 : 31,4 s sans déplacement / 29,5 s avec un symbole déplacé par occurrence ; ce lot : 34,1 s / **81,6 s** (+52 s, ≈ 1,3 s par occurrence).
  La base elle-même est lente (≈ 0,75 s par occurrence, `ValidateWhole` + `DeviceModel.Build` sur tout le document) : préexistant, à suivre.
- Correction : la retenue de câblage ne concerne que les fils de la nouvelle occurrence ; les chercher directement dans `replayed.OfType<Wire>()` du folio
  (requête linéaire sur quelques fils) ou construire un index restreint à ces fils, au lieu d'un `SceneIndex` global ; a minima un seul index par `Update`.

### M4. Occurrence déplacée en bloc : symboles conservés, textes et formes ramenés à la pose
- `src/LammeCAD.Application/Macros/MacroService.cs:460-463` : la position de pose n'est enregistrée que pour les symboles ; `MacroOccurrenceService.cs:301-335`
  ne décale que les symboles.
- Scénario (sonde `Whole_occurrence_moved`) : occurrence (contact + libellé) déplacée en bloc de +50 en X. Après mise à jour, le contact est à X = 350,
  son libellé et le nouveau texte de la version à X = 300 : le schéma est éclaté, le rapport ne signale que « 1 symbole déplacé conservé ».
  Avant ce lot, tout revenait ensemble à la pose (cohérent, raccordements extérieurs signalés perdus).
- Correction : si tous les symboles identifiés ont le même décalage (à la tolérance près), le traiter comme un déplacement de l'occurrence (rejouer avec
  `Offset + d`, mettre à jour `occ.Offset`) ; sinon enregistrer aussi la pose des textes/formes et les décaler, ou signaler explicitement les entités non suivies.

## Mineurs

### m1. Clés « E: » non validées par `MacroOccurrence.Check` (fichier modifié ou corrompu)
- `src/LammeCAD.Domain/Entities/MacroOccurrence.cs:52-54` ne contrôle que longueur, caractères de contrôle et GUID de la valeur ;
  `MacroOccurrenceService.cs:72-80` construit `origin` sur toutes les occurrences avec `TryAdd` (premier gagnant, ordre d'énumération).
- Scénarios : (a) sonde `Hostile_posed_position` : clé `E:<id>@1e308,-1e308` acceptée → après mise à jour le symbole est posé en (−1e308 ; 1e308), document
  accepté et enregistrable (seule la finitude est vérifiée) ; (b) une clé E d'une occurrence qui vise une entité d'une AUTRE occurrence empoisonne `origin`
  (premier gagnant) et peut faire reporter une liaison sur un autre symbole de même type. Pas d'escalade par rapport à un fichier forgé qui modifierait
  directement les liaisons, mais incohérent avec le contrôle de `Offset` (≤ 1e6).
- Correction : dans `Check`, si la clé commence par « E: », exiger `TryParseIdentityKey` vrai, |x| et |y| ≤ 1e6 et valeur présente dans `Content` ; à la
  lecture, ne retenir dans `origin`/`posed` que des entités du `Content` de l'occurrence, et ignorer une entité revendiquée par deux occurrences ;
  borner le décalage local aux dimensions du folio.

### m2. Analyse des coordonnées trop permissive
- `src/LammeCAD.Application/Macros/MacroService.cs:548-549` (`NumberStyles.Float`) : « @ 1 , 2 » et « @1,2 » suivi du caractère NUL sont acceptés (blancs et NUL
  de fin tolérés par .NET), GUID en majuscules accepté. Sans effet aujourd'hui (Check refuse les caractères de contrôle, écriture toujours en « R ») ; format non canonique.
- Correction : styles `AllowLeadingSign`, `AllowDecimalPoint`, `AllowExponent` seulement, et exiger `IdentityKey(item, posed) == key` (forme canonique).

### m3. Message trompeur quand l'identité ne fait pas foi
- `MacroOccurrenceService.cs:303-309` : sans identité commune (`authoritative` faux, macro refaite sans lien), tout symbole déplacé compte dans
  `p26b.update.moved.lost` dont le texte dit « symbole retiré de la nouvelle version ou identité ambiguë ».
- Correction : motif distinct « nouvelle version sans identité commune : déplacements manuels non repris ».

### m4. L'identité fait foi dès le premier élément commun : refus là où la règle B2 aurait suffi
- `MacroOccurrenceService.cs:136-139` : dès qu'un élément est commun, un élément sans correspondance devient `Absent` et refuse l'occurrence s'il est lié,
  même si la règle positionnelle B2 l'apparierait sans ambiguïté (ex. contact supprimé puis redessiné au même endroit dans la source). Sûr, mais le motif
  « sans correspondance » ne dit pas quoi faire.
- Correction : pour `Absent`, tenter la règle B2 stricte (même position, même effectif) avant de refuser, ou préciser le motif (« élément redessiné dans la source »).

### m5. Grosse macro : identité abandonnée en bloc sans avertissement
- `src/LammeCAD.Application/Macros/MacroService.cs:464` : au-delà de `MaxKeys` (4 096) les clés E sont omises en silence alors que `MaxContent` vaut 12 000 ;
  l'occurrence retombe sur les règles B2 sans que l'utilisateur le sache.
- Correction : avertissement à la pose (« identité non mémorisée : macro trop grande ») ; ou ne mémoriser que les symboles et fils pouvant porter une liaison.

### m6. Retenue de câblage sur une broche partagée (lecture de code, non reproduit)
- `MacroOccurrenceService.cs:317-328` : les broches « avant » du symbole déplacé servent de points d'accroche ; si une broche coïncide avec celle d'un symbole
  voisin non déplacé (contact broche à broche dans la macro), l'extrémité du fil interne commun est entraînée et quitte le voisin.
- Correction : exclure de `pins` les points qui sont aussi une broche d'un symbole non déplacé de l'occurrence, et compter ces cas dans `moved.cut`.

### m7. Couverture de tests
- Aucun test du chaînage `Canon` via une version refaite depuis une occurrence (seul le cas ambigu l'exerce), ni de macro composite, ni de numéro de fil
  double, ni d'occurrence tournée/miroir ou multi-folio avec déplacement, ni de `Check` sur clés E hostiles, ni de mesure de performance.
- Correction : reprendre les sondes de cette revue (B1, M1, M2, M4, m1) et ajouter un cas tourné (quarts de tour = 1, miroir) avec symbole déplacé et borne liée.

## Hors périmètre constaté
- Saut de l'occurrence source de +`Offset` à la mise à jour (P24, voir M1).
- Coût de base d'une mise à jour ≈ 0,75 s par occurrence sur un projet de 30 000 entités (Debug), indépendamment de ce lot (voir M3).

## Contre-relecture (corrections 0dea195, merge 388d87e)

Relecteur : agent `reviewer` (n'a pas écrit les corrections). Build `-warnaserror -p:BaseOutputPath=artifacts/_rev/` vert ; tests Domain 1889/1889,
Application 1342/1342 (dont 76 Macro/ReviewP26), Infrastructure 558/559 (1 ignoré). Sondes rejouées hors dépôt (copie dans le scratchpad, `RevAttack*.cs`).

### Points de la revue
| Point | Verdict | Preuve |
|---|---|---|
| B1 | Corrigé pour le scénario rapporté, **mais régression introduite** (voir M-CR1) | sonde `Wire_number_can_be_given_to_two_wires` verte |
| M1 | Corrigé, y compris le saut de l'occurrence source ; stable sur deux mises à jour successives | `Version_made_from_the_moved_occurrence_itself`, `M1_absolute_positions_after_self_version` vertes |
| M2 | Corrigé (chaînage d'un pas, même macro seulement) | `Composite_macro_built_from_two_occurrences_of_one_macro` : 1 mise à jour |
| M3 | Corrigé : 40 occurrences × 150 symboles + 20 000 symboles ailleurs, un symbole déplacé par occurrence : **81,6 s → 30,2 s** (sans déplacement 32,9 s ; = base a6f8130) | sonde `Perf` (Debug) |
| M4 | Corrigé pour le déplacement en bloc réel, **mais régression introduite** (voir M-CR2) | `Whole_occurrence_moved` : contact et libellé ensemble, `Offset` mis à jour |
| m1 | Corrigé (clé hostile refusée à l'écriture) ; voir m-CR3 pour la lecture | `Hostile_posed_position` : transaction refusée |
| m2, m3, m5 | Corrigés (forme canonique exigée, motif `moved.noidentity`, avertissement `p26b.insert.noidentity`) | lecture + `Hostile_keys` |
| m4 | Corrigé : élément `Absent` → règle B2 stricte (même effectif et même position) | lecture `MacroOccurrenceService.cs:344-346` |
| m6 | Corrigé : broche partagée avec un symbole non déplacé exclue, fil compté `moved.cut` | lecture `MacroOccurrenceService.cs:390-409` |
| m7 | Partiel : B1, M1, M2, M4, m1 couverts ; toujours aucun cas tourné/miroir avec symbole déplacé, ni de mesure de performance | — |
| Undo | Une étape, état exact restauré, redo exact, seconde mise à jour = « à jour » (pas de dérive) | `Undo_redo_after_whole_move_update` |

### Majeurs

#### M-CR1. Numéro de fil conservé retiré au 2e fil d'un même potentiel (régression du correctif B1)
- `src/LammeCAD.Application/Macros/MacroService.cs:455-466` : l'ensemble `given` interdit de redonner un même NUMÉRO à deux fils. Or plusieurs fils d'un
  même potentiel portent normalement le même numéro.
- Scénario (sondes `B1_same_potential_two_wires_same_number` / `B1_same_potential_without_identity`) : occurrence avec deux fils raccordés (même
  potentiel), tous deux « 7 » verrouillé ; nouvelle version (+ un texte) ; après mise à jour : `{"7", null}`. Aucun avertissement (`p24.update.wirenumbers`
  ne compte que les numéros absents de TOUS les nouveaux fils). Touche aussi les occurrences sans clés E (fichiers antérieurs à P26b), qui gardaient les deux
  numéros avant ce correctif. Repérage [CRITIQUE] : numéro verrouillé perdu en silence.
- Correction : supprimer `given`. B1 est déjà réglé par `MacroOccurrenceService.cs:255-258` (un ancien fil apparié par identité ne va jamais dans
  `keepNumbers` par tracé). Si un garde-fou est voulu, dédoublonner par ANCIEN fil source, pas par valeur de numéro. Ajouter les deux sondes en test.

#### M-CR2. Occurrence d'un seul symbole (ou tous ses symboles déplacés d'autant) : traitée comme déplacée en bloc, raccordements extérieurs coupés
- `src/LammeCAD.Application/Macros/MacroOccurrenceService.cs:218-225` : « même décalage pour tous les symboles identifiés » suffit à conclure au
  déplacement en bloc. Avec un seul symbole, c'est toujours vrai dès qu'il a bougé ; fils et textes, eux, n'ont pas bougé.
- Scénario (sonde `M4_single_symbol_moved_keeps_external_connection`) : macro = 1 contact + 1 fil interne ; à la pose, un fil extérieur est raccordé à
  l'extrémité libre du fil interne ; l'utilisateur déplace le contact de −10 en Y (fil étiré). Mise à jour : tout est rejoué à −10, l'extrémité du fil interne
  quitte le fil extérieur → « 1 raccordement extérieur perdu » (potentiel modifié). Avant le correctif : symbole seul décalé, fil interne étiré, raccordement
  conservé. Même effet avec deux symboles déplacés ensemble (`M4_all_symbols_moved_same_but_wire_stretched_to_fixed_point` : fil en 240 au lieu de 250).
  Signalé au rapport, mais cas courant (macro « départ moteur » à un seul symbole).
- Correction : n'adopter le mode « en bloc » que si les raccordements extérieurs (`touching`) sont tous des broches des symboles déplacés (ou s'il n'y en
  a pas) ET que les fils internes ont suivi (extrémités libres actuelles = tracé rejoué + d) ; sinon décalage symbole par symbole (chemin existant).
  Variante : avec un seul symbole identifié, ne jamais conclure au bloc.

### Mineurs

#### m-CR3. `Check` plus strict appliqué à la LECTURE : un fichier écrit par 92de27e peut devenir inouvrable
- `src/LammeCAD.Domain/Entities/MacroOccurrence.cs:53-62`, appelé par `ProjectDocument.ValidateCore` (`ProjectDocument.cs:497`) sous `ValidateWhole` →
  refus du projet ENTIER (`Load`, révisions, modèles).
- Scénario (sonde `m1_old_file_with_out_of_bounds_posed_key_still_opens`) : 92de27e écrivait la position de pose de tout symbole fini ; un symbole posé
  au-delà de ±1e6 mm (position de symbole seulement contrôlée finie, `ProjectDocument.cs:421`) donne une clé `E:…@1500000,200` → aujourd'hui
  « occurrence : clé d'identité invalide », projet illisible. Vérifié sans défaut : forme canonique (même écrivain « R »), entité supprimée à la main
  (`Content` garde l'identifiant : `m1_key_pointing_to_deleted_entity_still_opens` vert). Population touchée quasi nulle (build intermédiaire, coordonnées
  > 1 km), mais contraire à la règle « un fichier v4 valide reste lisible », et les clés E ne sont qu'indicatives (ignorées sans risque).
- Correction : à la lecture (`whole`), ignorer/retirer les clés « E: » invalides au lieu de refuser l'occurrence (le service les ignore déjà) ; garder le
  contrôle strict à l'écriture. Test : chargement d'un fichier avec clé hors bornes → ouvert, clé écartée.

#### m-CR4. Couverture (suite de m7)
- Pas de test d'occurrence tournée/miroir avec symbole déplacé et borne liée, ni de la note `p26b.update.frame` ; sondes M-CR1, M-CR2, m-CR3 à intégrer.

### Conclusion
Aucun bloquant. **Deux majeurs restent** (M-CR1, M-CR2), tous deux introduits par les corrections B1 et M4 ; à corriger avant de clore le lot.

## Relecture finale (91366a5 + 4b1c98d, merges 86674aa et fd0b056)

Relecteur : agent `reviewer`. Build `-warnaserror -p:BaseOutputPath=artifacts/_rev/` vert. Sondes `rt2/RevAttack*.cs` rejouées : 14/15 vertes ;
la seule rouge, `Hostile_posed_position`, l'est par conception (écriture de la clé hostile refusée par la transaction).
Tests : Application 1363/1363 ; Domain 1920/1921 (échec hors macros, voir plus bas) ; Infrastructure 560/561 (1 ignoré).

| Point | Verdict | Preuve |
|---|---|---|
| M-CR1 | Corrigé : `given` supprimé (`MacroService.cs:449-467`) ; un ancien fil ne transmet son numéro qu'une fois par construction (`MacroOccurrenceService.cs`, fils appariés exclus du tracé) | `B1_same_potential_*` (avec et sans clés E) : `{"7","7"}` ; B1 d'origine toujours vert |
| M-CR2 | Corrigé : bloc seulement si TOUS les symboles ont le même décalage ET tous les fils, appariés par identité, sont au tracé rejoué + ce décalage (`Followed`) | `M4_single_symbol_moved_*` : raccordement conservé ; `M4_all_symbols_moved_same_*` : fil (300,200)-(300,250) = far ; `Whole_occurrence_moved` et undo/redo inchangés |
| m-CR3 | Corrigé : `Check(strictIdentity: !whole)` ; clés E invalides écartées par `ProjectDocument.Load`, `ProjectStore` (avertissement `p26b.read.identitydropped`), `RevisionService.Restore/PreviewRestore` (`LastRestoreWarnings`, journalisé par l'interface) | `m1_old_file_with_out_of_bounds_posed_key_still_opens` : ouvert |
| m-CR4 | Couvert par les tests ajoutés à `MacroIdentityUpdateTests.cs` et `MacroOccurrencePersistenceTests.cs` | — |

Recherche de régressions :
- Tous les chemins qui remplissent un document passent par `Load` (fichier, modèles, assistant d'import, aperçu DXF) ou par `Restore` (seul appelant de
  `ReplaceContent`) : aucune clé invalide ne peut entrer dans un document, donc aucune occurrence rendue non modifiable (renommage de macro = contrôle strict).
- `ValidateWhole` devient tolérant pour les clés E (lecture) : sans risque, la mise à jour ignore déjà les clés illisibles ou hors bornes (`Context`).
- `Followed` : une nouvelle version qui retrace un fil fait retomber sur le décalage symbole par symbole (textes ramenés à la pose, comme avant P26b) : conservateur, accepté.
- Coût négligeable (une passe sur les fils de l'occurrence) ; undo/redo d'une étape exact (sonde `Undo_redo_after_whole_move_update`).

Mineurs restants :
- m-F1. Clés écartées sans avertissement sur les chemins autres que fichier et révision (modèle de projet, import) : `ProjectDocument.cs:145` (`out _`).
  Sans conséquence fonctionnelle (repli sur les règles par position) ; avertir si l'on veut la traçabilité.
- m-F2. Aucun test d'occurrence tournée ou en miroir avec symbole déplacé et borne liée (reste de m7).

Hors périmètre constaté : `LammeCAD.Domain.Tests` `AdapterTests.Every_enum_value_has_an_identifier_a_severity_and_a_french_title` rouge :
`LayoutIssueKind.DoorOverlap` (lot armoire H, f50330e) sans titre français dans `BuiltInAdapters`.

### Conclusion
**Plus aucun bloquant ni majeur sur le module macros.** Deux mineurs (m-F1, m-F2).
