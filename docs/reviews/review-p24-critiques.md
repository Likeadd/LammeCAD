# Revue indépendante — lots P24 critiques (master 26bfdd3)

Périmètre : 2ba3316 (format v3), 5d14cbf (armoire multi-plaques, DuctFill), 99d4bef (folios), 284c562 (macros liées, contacts successifs).
Tests exécutés (`-p:BaseOutputPath=artifacts/_review3/`) : Infrastructure 511/512 (1 ignoré), Application 1248/1248, Domain 1780/1780
(1 échec au premier passage, non reproduit au second : test instable non identifié).

## Bloquant
Aucun.

## Majeur

### M1 — Mise à jour d'occurrence : implantation d'un bornier (ou automate) de la macro détachée en silence
`src/LammeCAD.Application/Macros/MacroOccurrenceService.cs` l.129 et l.157-159.
Seules les `LayoutItem` dont la cible est un `Component` de l'occurrence sont reciblées (`oldKeyOf` ne contient que des composants).
Un bornier créé par la macro est dans `Content`, il est supprimé (l.143) puis recréé avec un nouvel identifiant (`stripMap`) ;
la `LayoutItem` (Kind = TerminalStrip) qui le ciblait garde l'ancien identifiant. `ValidateCore(LayoutItem)` ne contrôle que l'armoire
parente : aucune erreur, aucun avertissement dans le rapport.
Scénario : macro avec bornier -X1 → pose liée → placer -X1 sur la plaque → modifier la macro → Mettre à jour → l'élément d'implantation
pointe vers une entité morte (perdu de la nomenclature et du contrôle d'implantation).
Test : `Update_RetargetsLayoutItemOfOccurrenceStrip` (Target de l'élément == `outcome.Keys["S:X1#1"]`).
Correction : remplir `oldKeyOf` aussi pour les clés `S:`/`C:` (et toute entité logique ciblable), recibler via `outcome.Keys`, sinon ajouter
une note « implantation détachée ».

### M2 — Numéros de contacts successifs : doublon après suppression d'un contact
`src/LammeCAD.Application/Tagging/ContactFromCoilService.cs` (`NextPinLabels`) : `rank = nombre d'autres contacts auxiliaires + 1`
(idem `poles` = somme des pôles). Le rang ne tient pas compte des libellés déjà portés.
Scénario : KM1 avec contacts 13-14, 23-24, 33-34 ; supprimer 23-24 ; ajouter un contact → rang 3 → 33-34 en double (deux contacts
de même numéro sur le même appareil : erreur de câblage possible).
Test : `NextPinLabels_AfterDeletingMiddleContact_DoesNotDuplicate`.
Correction : prendre le plus petit rang (ou le plus grand + 1) non utilisé parmi les libellés effectifs (`PinLabelOverrides.LabelOf`) des autres
contacts ; même logique pour les pôles de puissance.

## Mineur

### m1 — Affirmation normative sur la numérotation des contacts
`ContactFromCoilService.NextPinLabels` (doc : « IEC 60445 / EN 50005 », « libellés de la définition déjà conformes ») et
`src/LammeCAD.Domain/Symbols/PinLabelOverrides.cs` l.9 (« selon IEC 60445 / EN 50005 »). Règle CLAUDE.md : aucune conformité affirmée sans test doré.
Correction : « convention usuelle (chiffre de rang + chiffre de fonction), à vérifier » ; signaler aussi dans l'interface si le texte y est repris.

### m2 — Rang ≥ 10 produit « 103-104 »
`NextPinLabels` : au-delà de 9 contacts auxiliaires le chiffre de rang a deux chiffres (ambigu avec la convention à un chiffre). Refuser ou avertir.
Test : 10 contacts existants → résultat vide ou avertissement.

### m3 — Format v3 : membres ajoutés après la montée de version
Le passage en v3 (2ba3316) précède l'ajout de `MacroOccurrence` (284c562) et de `ExtraPlates/ExtraDoors/SheetOffset` (5d14cbf).
`DomainJson` n'utilise pas `UnmappedMemberHandling.Disallow` : un exécutable construit entre 2ba3316 et 5d14cbf lit un fichier v3 récent sans
erreur et **efface** plaques/portes/indices de plaque au réenregistrement (le cas que la remarque de `ProjectStore` dit vouloir empêcher).
Sans conséquence si aucune de ces versions n'a été diffusée ; sinon passer en v4. Dans tous les cas, compléter la liste de la remarque
`MigrationV2ToV3` et noter dans `docs/PROGRESS.md` la règle « tout membre ajouté = nouvelle version ».
Test : fichier avec `ExtraPlates` relu par une lecture qui interdit les membres inconnus → doit échouer avec la version précédente.

### m4 — Invariant plaque/porte non vérifié au niveau document
`LayoutCommands.SetSheetCount` refuse de retirer une plaque occupée, mais `ValidateCore(LayoutItem/LayoutView/LayoutDimension)` ne compare
`Sheet` qu'à 16, pas à `Enclosure.SheetCount`. Un fichier forgé (ou une mise à jour d'`Enclosure` par une autre voie que `SetSheetCount`)
s'ouvre avec des éléments sur une plaque inexistante ; seul `LayoutChecker` le signale. Acceptable (référence « hors règles » signalée) mais
à documenter, ou refuser à l'ouverture. Test : `Load` d'une armoire Plates=1 + item Sheet=3 → attendu explicite.

### m5 — Empreintes de révision : nombre non borné par ligne
`DrawingRevisions.Check` borne longueur des clés/valeurs mais pas leur nombre ni leur forme (GUID de folio) ; le volume reste borné par la
limite de 16 Mo par entité (≈ 100 000 entrées, `ImmutableSortedDictionary.CreateRange` en O(n log n)) : coût acceptable. Suggestion :
`Fingerprints.Count <= MaxFolios`, clés = GUID, valeurs = 16 hexadécimaux. Les lignes anciennes portant encore des empreintes sont lues et
ignorées comme documenté.

### m6 — Test Domain instable
1 échec au premier `dotnet test` de LammeCAD.Domain.Tests (1779/1780), 1780/1780 au second, sans recompilation. Identifier le test
(journal trx) : dépendance à l'heure, à l'ordre ou au parallélisme.

## Points vérifiés sans défaut
- `ProjectStore` : v2 → migration no-op sur copie temporaire (original intact, `user_version` inchangé) ; v3 lu directement ; v4 →
  `UnsupportedVersionException` non requalifiée en corruption ; écriture toujours v3 via `AtomicWrite` (temporaire + `integrity_check` + `File.Replace`).
- `MacroOccurrence.Check` appelée au chargement (`ValidateWhole`) ; `ValueList/ValueMap` sont des structs (pas de nul) ; références mortes tolérées
  par conception ; plafond de 4 000 occurrences.
- `SheetOffset/ExtraPlates/ExtraDoors` omis à 0 : fichiers mono-plaque et empreintes de folio inchangés octet pour octet.
- Undo : `MacroOccurrenceService.Update` = une transaction racine, sous-transactions imbriquées annulées par `Dispose` sur refus ; rollback si rien
  n'a changé ; `InsertCore` ouvre la transaction avant la création des folios (un refus ne laisse aucun folio). `FolioService.Place` : déplacement,
  section et renumérotation automatique dans une seule étape.
- `DuctFill` : table avec champ `source` obligatoire, commentaire « À VALIDER », hypothèses `Source` explicites, aucune mention de conformité.
