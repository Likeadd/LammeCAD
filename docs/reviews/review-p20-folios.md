# Revue P20/b — Folios générés de fin de dossier (commit e1dcd8a) [CRITIQUE]

Relecteur indépendant, 2026-11-29. Périmètre : `EndFolioGenerator`, `EndFolioDrawing`, `EndFolioModel`, `PageBuilder.Text` (angle), `EndFolioService`, commandes `report.endfolios.*`, formulaire, indicateur de l’explorateur, tests.

Vérifications faites :
- `dotnet build LammeCAD.slnx -warnaserror --artifacts-path artifacts/_rev20b` : 0 avertissement, 0 erreur.
- Tests ciblés `EndFolio` : Domain 7/7, Application 10/10, Rendering 4/4, UI 5/5.
- Test réputé instable `Generates_every_type_in_one_undo_step_at_the_end_with_marks` : 20/20 en isolé, Application.Tests complet 3/3 (1077/1077), solution filtrée `EndFolio` 5/5. Banc hors dépôt : les 10 tests de `EndFolioServiceTests` invoqués 300 fois chacun, 8 fils en parallèle (3000 exécutions) : 0 échec.
- Suite complète de la solution (sous charge, banc lancé en parallèle) : le test réputé instable passe. Trois échecs sans rapport : deux seuils de temps (`ThemeFileCodecTests` 346 ms > 200 ms, `RuleSetTests` 163 ms > 100 ms, sensibles à la charge) et la clé `symed.filter` absente des ressources, qui vient du travail non commité de l’éditeur de symboles (arbre de travail, hors e1dcd8a).
- Banc hors dépôt (console jetable qui charge le montage `EndFolioProject` des tests) : formats limites, aller-retour JSON, renumérotation, bornier vidé, page supprimée, annulation après mise à jour, mise à jour après génération A4, détachement avec référence, gros projet.

Résultats positifs confirmés :
- Une génération = une transaction = une étape d’annulation. L’annulation après une mise à jour restaure l’état exact (comparaison JSON entité par entité).
- Idempotence : une 2e génération ou une mise à jour sans changement n’écrit rien. Sur le gros projet : aperçu vide.
- Empreinte `gen.hash` stable après un aller-retour `DomainJson` : 0 faux positif. Une modification ou un ajout manuel est bien refusé sans aucune écriture.
- Bornier vidé : son groupe disparaît et rien n’est dupliqué. Page supprimée à la main : elle est recréée, la numérotation reste continue.
- Gros projet (4 863 entités, 2 000 fils, 50 borniers, 200 folios dessinés, 174 folios générés, 20 488 entités écrites) : génération 1,5 s ; aperçu de mise à jour 1,5 s ; `CanExecute` de la mise à jour 0,04 ms ; `Modified()` 78 ms. Le coût est acceptable. Il n’y a pas de barre de progression : 1,5 s de gel de l’interface.

## Bloquant

### B1. Renumérotation silencieuse des folios dessinés : repères `{F}`, numéros de fil `{F}` et renvois figés deviennent faux
- `src/LammeCAD.Domain/Reports/EndFolioGenerator.cs:255-262` (`Layout`) : si un seul folio non généré suit le premier folio généré, **tous** les folios sont renumérotés de 1 à n.
- Scénario 1 (banc) : folios dessinés 1, 10 et 20 (numérotation par fonction, courante). On génère la liste des folios « après le folio 1 », c’est-à-dire le sommaire en tête de dossier, l’usage normal. Résultat : `Folio 1=1, Liste des folios=2, S10=3, S20=4`. Les folios 10 et 20 deviennent 3 et 4.
- Scénario 2 (banc, flux courant) : génération en fin de projet (folios 1 à 10), puis l’utilisateur ajoute un schéma n° 11 après le bloc. Il ajoute 25 bornes, puis lance « Mettre à jour ». Le schéma 11 devient **12**.
- Conséquences : les repères calculés avec `{F}` (`TagEngine.cs:75`) et les numéros de fil `{F}` (`WireNumbering.cs:106`) sont **persistés** sur les composants et les fils. Ils désignent désormais un autre folio, sans aucun avertissement ni contrôle. Les textes figés qui citent un numéro de folio deviennent faux eux aussi : rapports insérés, autres folios générés, renvois /folio.colonne écrits dans des tableaux. La doc (`rapports-catalogue.md`) le mentionne en une ligne, mais l’interface ne prévient pas et aucune confirmation n’est demandée. Aucun test ne couvre le cas de folios dessinés non contigus.
- Correctif : ne jamais renuméroter les folios dessinés.
  - Numéroter les folios générés dans les trous disponibles (sommaire après le folio choisi : numéros libres entre ses voisins) ; sinon les placer en fin de projet.
  - Si un décalage est inévitable, refuser l’opération (comme pour un folio modifié à la main) et proposer explicitement « renuméroter le projet ». Cette renumérotation doit relancer le repérage et la numérotation des fils `{F}` dans la même transaction, ou au minimum lister les repères et fils touchés.
  - Ajouter des tests : folios 1/10/20 + sommaire en tête, numéros dessinés inchangés ; schéma ajouté après le bloc + mise à jour, numéro inchangé.

## Important

### I1. Détachement : le contenu ajouté à la main change d’identifiant et de calque, ses références sont rompues
- `EndFolioGenerator.cs:127-132` : **toutes** les entités du folio détaché reçoivent `EntityId.New()` et `Layer = "0"`, y compris celles de l’utilisateur (calque ≠ calque généré).
- Scénario (banc) : sur une page « repères de fils », l’utilisateur trace un fil n° 999 sur le calque « Cablage » et l’affecte à une âme de câble (`CableService.AssignWires`). Il régénère, puis confirme le détachement. Résultat : le fil n’a plus son identifiant, `CableCore.Wire` pointe dans le vide (1 âme orpheline), et le calque « Cablage » devient « 0 ». `ProjectDocument.ValidateWhole` accepte cet état : l’affectation est perdue sans aucun message. La même rupture vaut pour une borne liée à un symbole posé là, les renvois, les liens maître/esclave et les sélections d’impression qui visent l’identifiant du folio.
- Le test `EndFolioGeneratorTests.Added_content_is_refused_then_detached_with_new_identifiers_and_the_user_layer` n’ajoute qu’un texte déjà sur le calque « 0 ». Il ne peut donc pas détecter la perte de calque, et son nom promet le contraire de ce que fait le code.
- Correctif :
  - Changer d’identifiant uniquement pour les entités du calque généré, dont l’identifiant est dérivé et sera réutilisé par le nouveau groupe. Elles passent sur un calque ordinaire.
  - Laisser les entités de l’utilisateur intactes (même Id, même calque), seul leur `FolioId` est mis à jour.
  - Mieux encore : garder l’identifiant du folio détaché et faire porter au nouveau groupe un sel de génération (compteur stocké dans `ProjectInfo` ou dans la clé de groupe), ce qui évite de déplacer quoi que ce soit.
  - Ajouter des tests : entité utilisateur référencée par une âme et sur un calque « Cablage », identifiant et calque conservés, aucune référence orpheline.

### I2. « Mettre à jour » remet les folios générés en A3 : le format choisi n’est pas mémorisé
- `src/LammeCAD.UI/ViewModels/MainViewModel.Reports.cs:207` (`new EndFolioRequest(AllKinds, Update: true)`, `Format` nul), `EndFolioService.cs:80` (`Format ?? new GeneratedFolioOptions()`) et `EndFolioGenerator.cs:219` (`Width/Height = o.Format`).
- Scénario (banc) : génération en A4 (297 × 210), puis « Mettre à jour » sans aucun changement. Résultat : 1 052 entités réécrites, tous les folios générés repassent en 420 × 297 et sont repaginés. Ce n’est pas une mise à jour, c’est un reformatage. La même chose arrive à chaque appel par `p is EndFolioRequest` sans format.
- Correctif : en mise à jour, reprendre le format du groupe existant (largeur et hauteur de sa page 1). On peut aussi mémoriser le format dans une propriété du folio (`gen.format`). Ajouter un test : génération A4 puis mise à jour, 0 changement.

### I3. Pagination : boucle bornée qui lève une exception pour des formats que l’API accepte
- `EndFolioGenerator.cs:21` (`MaxIterations = 8`), `:156-194`, `EndFolioDrawing.cs:36` (`perPage` ramené à 1).
- Le point fixe ne dépend que du sommaire : s = ⌈(M + s) / P⌉, où M est le nombre de folios hors sommaire et P le nombre de lignes par page.
  - P = 1 : pas de point fixe. Avec `GeneratedFolioOptions(420, 100)` ou `(420, 297, RowHeight: 200)`, que `Validate()` accepte tous les deux, le banc lève `InvalidOperationException: pagination des folios générés instable`.
  - P = 2 : la convergence prend environ log₂(M) tours, donc l’exception survient dès que M dépasse environ 250 folios.
  - Avec A3/A4/A2 et 6 mm par ligne (P ≥ 19), la convergence se fait en 2 ou 3 tours. Le formulaire ne propose que ces formats, mais le service est public, par exemple pour la ligne de commande et les extensions.
- La boucle ne peut pas osciller (la fonction est monotone), donc il n’y a pas de boucle infinie. Le seul risque est cette exception.
- Correctif : calculer directement le nombre de pages du sommaire, en prenant le plus petit s tel que s·P ≥ M + s, soit s = ⌈M / (P − 1)⌉. Refuser explicitement P < 2 dans la validation du format, ou le rendre impossible, avec un message clair. Ajouter un test pour chaque cas limite.

### I4. Plan de bornier très éloigné d’un plan professionnel (constat sur `bornier-x1-p1.png`)
- `EndFolioDrawing.cs:74` (`Pitch = 16`, `LevelH = 10`), `:90-92`, `:119-124`, `:166-176`.

| Attendu (plan de bornier pro) | Constaté |
|---|---|
| Réglette compacte au pas d’environ 5 mm (60 à 70 bornes par A3) | Pas de 16 mm : 22 bornes par A3. Les 30 bornes de X1 occupent 2 folios au lieu d’un. |
| Cases encadrées au-dessus et en dessous de chaque borne : n° de fil amont / aval | Aucune case. Texte vertical libre entre des séparateurs de 90 mm, plus de 80 % de la hauteur est vide. Pas de ligne d’en-tête « Renvoi / Fil / Câble ». |
| Renvoi folio.colonne pour chaque raccordement | Présent (« X2:1 /1.2 ») mais au plus 3 cibles agrégées par côté, puis « … (+n) ». Les cibles sans repère s’affichent « ?:1 /1.8 ». |
| Câble dessiné comme une accolade sous les bornes concernées : repère, type, section ; n° d’âme sous chaque borne | Repère + âme + couleur répétés à chaque borne (« W01/1 GNYE »). Ni type, ni section, ni accolade. |
| Repère du bornier dans un cadre à gauche | Présent (cadre de 18 × 28 mm, « X1 » vertical). Conforme. |
| Bornes de réserve « RES. » | Texte de 1,8 mm, plus petit que le minimum lisible de 2,5 mm sur A3. Le montage n’a aucune borne de réserve, aucun rendu ni test ne le vérifie. |
| Ponts | Points et traits de 1,8 mm. Un pont coupé par un saut de page n’a aucun renvoi. |
| Titre | Répété en haut (5 mm), en plus du cartouche, avec un « 1/2 » redondant. |

- Correctif : refaire la mise en page.
  - Pas d’environ 6 mm et réglette de 8 mm de haut.
  - Au-dessus et en dessous : 3 bandes de cases (renvoi /folio.colonne en texte vertical de 2,5 mm, n° de fil, n° d’âme), avec un libellé de bande à gauche.
  - Accolade de câble sous les bornes : repère, type, section.
  - « RES. » en 2,5 mm. Masquer « ? » ; un renvoi de saut de page pour les ponts.
  - Ajouter des tests de rendu : bornes par page ≥ 60 en A3, réserve visible.

### I5. Tableau des repères de fils : origine et destination arbitraires, désignations « ?:1 » publiées
- `EndFolioGenerator.cs:338-343`, `:355-356` : les extrémités sont triées par ordre alphabétique. « Origine » désigne donc simplement la plus petite chaîne. Sur `fils-p1.png`, les fils 7 à 30 ont « ?:1 » en origine et « X1:7 » en destination, parce que « ? » < « X ». Le filtre `e != "?"` n’écarte pas « ?:1 ».
- Les fils 31 à 80 (non raccordés) ont une origine et une destination vides, sans aucune indication.
- Correctif :
  - Orienter les extrémités par la topologie : côté A/B du bornier, ou ordre du tracé (point 0 du fil). À défaut, trier par emplacement (folio, colonne).
  - Écarter, ou afficher en clair (« non repéré »), toute désignation qui commence par « ? ».
  - Ajouter des tests sur le contenu : au moins 3 lignes vérifiées cellule par cellule.

### I6. Nomenclature : repères tronqués, aucune donnée vérifiée par les tests
- `EndFolioGenerator.cs:317` (`MaxChars` 24 pour les repères). Sur `nomenclature.png`, « X1:1, X1:2, X1:3, X1:4,… » : 26 des 30 repères sont perdus dans un document de livraison.
- Correctif : compresser les plages (« X1:1…30 »), ou répartir les repères sur plusieurs lignes, ou les abandonner en colonne et ajouter une ligne par groupe de repères. Le test (`GroupFolios("bom").Should().NotBeEmpty()`) ne vérifie ni la référence, ni le fabricant, ni la quantité tirés de la base d’articles. Il faut ajouter un test qui lit les cellules (DEMO-BORNE-4 / 30, DEMO-CONT-9 / 3).

### I7. Le test « instable » : cause non reproduite. Les tests de rendu et de données prouvent peu
- `Generates_every_type_in_one_undo_step_at_the_end_with_marks` : 0 échec sur environ 3 030 exécutions (isolé, assemblage complet, solution, parallèle intra-processus).
  - Le chemin de code n’utilise ni horloge, ni hasard, ni état statique mutable. `Text.Current` est en `AsyncLocal`, la culture n’est pas en cause. `PotentialService` est synchrone. Le seul non-déterminisme est l’ordre des `Guid` (`EntityId.New()`), qui sert de départage.
  - Ce départage diffère entre le générateur (`OrderBy(Number).ThenBy(Id)`, `EndFolioGenerator.cs:109`, `:151`) et le document (`Folios` : `ThenBy(Name)`, `ProjectDocument.cs:70`). À numéros égaux, l’ordre final dépend du tirage des identifiants. Le montage n’a pas de numéros égaux, ce n’est donc pas la cause ici, mais c’est un défaut réel d’ordre aléatoire.
  - Hypothèse la plus probable : l’instabilité observée venait d’une version antérieure de la pagination (commentaire « 34 lignes par page (au-dessus du cartouche) »), corrigée dans ce commit.
  - Recommandation : utiliser le même départage partout (Number, Name, Id). Si l’échec réapparaît, consigner le message exact de FluentAssertions.
- `EndFolioRenderTests` ne vérifie que des seuils d’encre (« > 500 pixels »). Ces tests passent avec des textes superposés, tronqués ou illisibles. Les défauts I4, I5 et I6 sont tous passés.
- Aucun test pour : folios dessinés non contigus (B1), format en mise à jour (I2), P < 2 (I3), détachement d’une entité référencée (I1), contenu exact des tableaux, bornes de réserve, bornes à plusieurs niveaux, ponts sur deux pages, ajout d’un bornier en mise à jour.

## Mineur

### M1. Type du folio faux dans la liste des folios
- `EndFolioGenerator.cs:214` : sommaire, liste des câbles et repères de fils sont tous `FolioKind.Bom`. Sur `sommaire.png`, la colonne Type affiche « Nomenclatures » pour la liste des folios, les câbles et les fils. Il faut un type distinct (liste, tableau), ou dériver le libellé du groupe.

### M2. Titre de cartouche tronqué
- Sur `nomenclature.png` et `fils-p1.png`, le cartouche affiche « Nomenclature matériel —… » et « Tableau des repères de ... » : la pagination « 1/1 » disparaît. Il faut raccourcir les libellés de titre (« Repères de fils ») ou porter la pagination dans un champ dédié du cartouche.

### M3. Mise en page des tableaux
- `EndFolioDrawing.cs:20` : bande d’en-tête de 17 mm pour un texte de 3 mm, de la place perdue sur chaque page.
- Le sommaire n’a pas de date ni d’indice par folio (limite documentée).
- Liste des câbles : pas d’âmes utilisées / de réserve ; origine et destination réduites au repère du bornier.
- Nomenclature : pas d’unité.

### M4. Empreinte partielle
- `EndFolioGenerator.cs:53-78` : `GraphicShape.StartAngle/SweepAngle` ne sont pas hachés. Pour un type autre que texte ou forme, seul le nom du type est haché : un symbole déplacé sur le calque généré n’est pas vu. Le risque est faible, l’ajout de ces champs est trivial.

### M5. `PageOf` limité à 500 pages, coût quadratique
- `EndFolioGenerator.cs:42-50` : au-delà de 500 pages (environ 17 000 fils sur A3), les pages ne sont plus reconnues. `Layout` les traite alors comme des folios dessinés, alors que `PageBuilder.Diff` les gère encore : on obtient des identifiants en double dans `layout.Folios`.
- Chaque appel calcule jusqu’à k `DerivedId` : l’explorateur en fait n²/2 par rafraîchissement (2 ms pour 174 folios générés, acceptable).
- Correctif : stocker le rang dans la marque (`gen.end` = « wires#12 ») et vérifier `FolioId(owner, k) == f.Id` en un seul calcul.

### M6. Titre utilisateur écrasé
- `GeneratedTitle` (`^.+ — \d+/\d+$`) : un titre saisi par l’utilisateur sur un folio généré, de la forme « Schéma — 1/2 », est écrasé à la régénération.

### M7. Folio généré renuméroté à la main
- Un folio généré renuméroté à la main (99) est ramené en fin de projet à la mise à jour (banc : sommaire 2 → 99 → 5). Sa place choisie est perdue sans message.

### M8. Code mort
- `EndFolioGenerator.cs:295` : `_ = virt; _ = wanted; _ = counts;` sont des paramètres inutiles de `Finish`, à retirer.

### M9. Recherche/remplacement dans tout le projet
- Toute édition automatique de textes du projet (rechercher / remplacer sur tout le projet) qui touche un folio généré le rend « modifié ». La prochaine mise à jour est alors refusée, et l’utilisateur n’en voit pas la cause. Exclure les calques `gen.*` de ces commandes, ou le signaler.

## Traité / non traité (correctifs p20/e)

### Traité
- **B1** : plus aucune renumérotation d'un folio dessiné. Les folios générés prennent des numéros libres (trou qui suit le folio choisi s'il est assez grand, sinon fin de projet avec message `PlacedAtEnd`) ; une page existante garde son numéro, une page ajoutée prend les numéros libres suivants. Aucune confirmation de renumérotation n'est donc nécessaire : le projet n'est jamais décalé. Tests : folios 1/10/20 avec sommaire en tête (numéros dessinés inchangés, aucun folio dessiné réécrit), trou insuffisant (fin de projet), schéma ajouté après le bloc puis mise à jour.
- **I1** : le détachement ne change plus aucun identifiant ni calque de contenu utilisateur ; le folio garde son identifiant, le contenu généré passe sur le calque « 0 », le nouveau groupe prend un autre espace d'identifiants (clé `~n`). aucune âme orpheline après détachement (`CableCheck.MissingWire` vide). **Écart** : `ValidateWhole` n'a pas été durci : les liens faibles pendants sont admis par conception (ElectricalIntegrityTests, « contrôlés par les moteurs ») et un refus à l'ouverture empêcherait d'ouvrir d'anciens fichiers ; l'âme orpheline est détectée par `CableCheck.MissingWire` (testé). Tests : fil sur un calque « Cablage » affecté à une âme (même Id, même calque, 1 âme), détection de l'âme orpheline, test de détachement corrigé (Domain et Application).
- **I2** : à la mise à jour le format est repris des folios générés existants (largeur et hauteur de la page 1) ; les types sont ceux des groupes présents, les positions sont les numéros existants. Test A4 puis mise à jour : 0 changement.
- **I3** : nombre de pages du sommaire calculé directement (s = ⌈M / (P − 1)⌉) ; un format qui ne tient pas deux lignes est refusé par une `ArgumentException` claire. Tests : P = 2 et P = 4 avec 100 folios, deux formats refusés.
- **I4** : plan de bornier refait : pas de 6 mm (60 bornes par A3), bandes fil / âme / câble / renvoi au-dessus et en dessous avec libellés, accolade de câble (repère, type, section), « RES. » en 2,5 mm, renvois verticaux en 2,5 mm sans limite à trois cibles (deux par borne, puis « +n »), repère inconnu écrit « — », repère du bornier encadré à gauche, renvoi de page des ponts, titre répété supprimé.
- **I5** : origine = extrémité la plus en amont du schéma (folio, colonne, rangée), destination = la suivante, « — » si non raccordé ; jamais « ?: ». Test cellule par cellule (3 lignes + non raccordé).
- **I6** : nomenclature à une ligne par article, repères complets sur plusieurs lignes (plus de troncature) ; test des cellules depuis la base d'articles (DEMO-BORNE-4 / 30, DEMO-CONT-9 / 3, fabricant, désignation).
- **I7** : tests sémantiques (textes, positions, hauteurs, contenu des cellules) à la place des seuils d'encre seuls ; ordre des folios à numéro égal = numéro, nom, identifiant partout (générateur et document). Cause du test instable toujours inconnue ; si l'échec revient, consigner le message exact.
- **M1** : le type du sommaire dérive du groupe (« Liste des folios », « Nomenclature »…). **M2** : libellés courts (« Nomenclature », « Repères de fils »), pagination visible dans le cartouche. **M3** : bande d'en-tête réduite à 10 mm. **M4** : empreinte avec angles d'arc ; toute autre entité par sa sérialisation. **M5** : rang stocké dans `gen.page`, reconnaissance en un seul calcul, plus de limite à 500 pages. **M6** : un titre saisi par l'utilisateur est conservé (comparaison au dernier titre généré, `gen.title`). **M7** : une page garde son numéro (plus de retour en fin de projet). **M8** : code mort retiré. **M9** : « Rechercher et remplacer » ignore le contenu des calques `gen.*`.

### Non traité
- M3 (reste) : pas de date ni d'indice par folio dans le sommaire, pas d'âmes utilisées/de réserve dans la liste des câbles, pas d'unité dans la nomenclature.
- Niveaux multiples d'une borne : raccordements partagés entre les niveaux de la borne.
- Pont réparti sur deux pages : un renvoi de page seulement, pas de trait continu.
- Aucune barre de progression (1,5 s pour 2 000 fils).
- Le trou de numéros insuffisant ne propose pas de renumérotation du projet (volontairement : fin de projet à la place). Une renumérotation avec mise à jour des repères `{F}` et des numéros de fil n'est pas implémentée.
- M9 : pas de test automatisé du filtre de « Rechercher et remplacer » (modification de deux lignes dans `FindReplaceService`).
