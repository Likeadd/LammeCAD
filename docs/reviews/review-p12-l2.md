# Revue P12 L2 (commit f1f3918) — propriétés, repère manuel, coupure de fil, couleur, longueur

Périmètre : spec 13 L2-a, L2-b. Modules **[CRITIQUE]** : coupure de fil (potentiels), repère manuel (I3), undo/redo.

## Défauts confirmés et corrections

| # | Gravité | Lieu | Défaut | Correction | Tests (échouaient avant) |
|---|---|---|---|---|---|
| 1 | Bloquant | `WireBreak.cs:70`, `WireService.Break` | Fil A (0,0→0,50), fil B (0,50→50,50), repère « 7 » verrouillé sur le potentiel ; coupure avec écart de A en (0,20) : seule la 2e partie A2 était dénumérotée, B gardait « 7 » verrouillé dans le potentiel de A2 → `WireNumberDuplicate:7` (I3). | `WireService.Break` recalcule les potentiels sur l'état coupé avant d'écrire ; tous les fils de l'ancien potentiel (2e partie comprise) qui ne sont plus dans le potentiel de la 1re partie perdent numéro et verrou, **dans la même transaction** (une étape d'annulation). Choix retenu plutôt que le refus : la coupure avec écart a pour but de séparer deux potentiels ; la 1re partie garde son numéro, l'autre côté repasse en numérotation automatique, aucun numéro n'est dupliqué. Un fil généré à modifier → refus. | `Gap_break_clears_number_and_lock_on_every_wire_of_the_potential_that_no_longer_holds_the_first_part` |
| 2 | Bloquant | `WireBreak.cs:57-67` | Deux fils croisés sans jonction ; coupure sans écart au croisement : la nouvelle extrémité tombe sur l'autre fil → té (`PotentialEngine` l. 203-207), 2 potentiels → 1. Même chose si l'extrémité créée par l'écart tombe sur le croisement. | Refus (`p12.l2.break.contact`, message français) si, après coupure, un potentiel d'une des deux parties contient un nœud (fil ou broche) qui n'était pas dans le potentiel du fil coupé. Contrôle par comparaison des potentiels avant/après : couvre point de coupure et extrémité d'écart. | `Break_on_an_unconnected_crossing_is_refused_and_keeps_the_partition` (sans écart et écart), `Break_never_merges_potentials` (FsCheck, 200 cas : croisement / té / disjoint + broche, avec ou sans écart) |
| 3 | Bloquant | idem | Un fil passant sur une broche n'y est pas relié ; une coupure à ce point le reliait (1 membre → 3). | Même contrôle que 2. | `Break_on_a_pin_the_wire_passes_over_is_refused_and_keeps_the_partition`, FsCheck ci-dessus |
| 4 | Mineur | `TaggingService.AssignToComponent` (`component.tag.assign`) | (a) ancien composant supprimé même s'il est cible d'un `LayoutItem` (cible pendante) ; (b) verrou de repère de l'équipement ignoré ; (c) ni longueur ni caractères de contrôle contrôlés. | (a) composant visé par un élément d'implantation conservé (même règle que Couper) ; (b) symbole d'un équipement verrouillé à rattacher ailleurs → `InvalidOperationException`, aucune écriture ; (c) repère > `MaxTagLength` (64, comme le repère manuel de fil) ou avec caractère de contrôle → `ArgumentException`. | `Tag_assign_keeps_an_emptied_component_that_a_layout_item_targets`, `Tag_assign_refuses_a_locked_device_and_an_invalid_tag_without_changeset` |

Propriété FsCheck (`Break_never_merges_potentials`) : soit refus sans `ChangeSet` et partition inchangée ; soit, sans écart, partition identique (2e partie comptée comme le fil d'origine) ; avec écart, chaque potentiel après est inclus dans un potentiel avant et ceux qui ne contenaient pas le fil coupé sont inchangés.

## Points vérifiés sans défaut

- Annulation identique : coupure, repère manuel, couleur, propriétés → `Undo` restaure l'état octet pour octet (instantanés égaux), `Redo` rejoue.
- Fil généré : repère manuel, coupure et couleur refusés sans `ChangeSet`.
- `Wire.Color` : un ancien fichier sans la colonne se lit (couleur vide) ; une valeur inconnue est refusée à la lecture.
- Révisions : vérification faite sur les octets d'origine du fichier.
- Diff de révisions : aucun faux changement sur les nouveaux champs.
- `wire.length.calc` : conforme à la spec (estimation indicative sur instantané cohérent, réserve par extrémité, jamais stockée).
