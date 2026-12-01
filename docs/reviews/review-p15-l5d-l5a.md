# Revue indépendante P15 — L5-d (synoptique, 3506b90) et L5-a (63 symboles, dbcb550)

Référentiel : spec 16 § 3 et § 6, ADR-0003, ADR-0018/0019, CLAUDE.md, `docs/symbols-guide.md`.
Relecteur : agent `reviewer` (n'a écrit aucun des deux lots). Aucun code modifié.

Tests exécutés (ciblés) :
- `LammeCAD.Domain.Tests` (SynopticGeneratorTests + NewSymbolFamiliesTests) : 17/17 verts.
- `LammeCAD.Application.Tests` (SynopticServiceTests) : 4/4 verts.
- `LammeCAD.Infrastructure.Tests` (SymbolAssetsTests) : 2/2 verts.
- `LammeCAD.UI.Tests` (PowerUiTests, test Synoptic) : 1/1 vert.
- `LammeCAD.Rendering.Tests` (SynopticRenderTests + SymbolSheetRenderTests) : **1 échec** / 3 (voir M1).

Essais destructifs (script F# hors dépôt, sur `LammeCAD.Domain.dll`) : peigne de 2 000 et 20 000 tableaux, chaîne de 1 000 / 2 000 / 5 000 / 20 000 niveaux, troncature d'une description contenant un caractère hors BMP (U+1F50C).

Bilan : **0 bloquant, 3 majeurs, 14 mineurs.**

---

## Bloquants

Aucun.

## Majeurs

### M1 — `SynopticRenderTests` rouge : l'attente du test est fausse (pas de défaut du générateur ni du rendu)
`tests/LammeCAD.Rendering.Tests/SynopticRenderTests.cs:79`
`Ink(300, 40, 420, 270).Should().Be(0)` compte aussi le **cadre du folio** et le **cartouche**, qui ne font pas partie du synoptique.
Preuve (analyse des pixels de `artifacts/render-tests/synoptic-page1.png`, 2 px/mm) : les 2 903 pixels se trouvent entièrement sur
- les colonnes x = 404,5–405 mm et 409,5–410 mm (460 px chacune) : bord du cadre intérieur (`FolioFrame.InnerMargin` = 15, à droite) et extérieur (`OuterMargin` = 10) ;
- les lignes y = 253,5–254 mm et 262,5–263 mm (213 px chacune) : bord haut du cartouche standard (297 − 15 − 28 = 254) et sa ligne interne (254 + 9) ;
- le reste : graduations et repères de lignes de la bordure droite.
Sur la zone strictement intérieure (300–403 mm × 40–250 mm) : **0 pixel**. Le générateur ne dessine rien à droite ; les quatre cadres sont exactement aux coordonnées du test doré.
Conséquence : `dotnet test LammeCAD.sln` est rouge et `docs/PARITY.md` (ligne Synoptique) cite un test rouge comme preuve.
Correction : `Ink(300, 40, 403, 252).Should().Be(0, …)` (zone intérieure au cadre et au-dessus du cartouche) ; plus robuste : rendre le même folio sans le contenu `gen.syn` et comparer la différence.

### M2 — Débordement de pile (crash du processus) sur une chaîne d'alimentation profonde
`src/LammeCAD.Domain/SingleLine/SynopticGenerator.cs:83-84` (`Leaves`, `Height` récursifs via LINQ, non bornés)
Scénario : projet (fichier non fiable) où 2 000 tableaux s'alimentent en chaîne (R0 → R1 → …). Clic sur « Synoptique » → `Stack overflow.` : processus tué (non rattrapable par `RunPower`), travail non enregistré perdu. Mesuré : 1 000 niveaux OK ; 2 000, 5 000, 20 000 niveaux = crash ; la trace montre environ 2 900 cadres `Plan g__Leaves` + `Enumerable.Sum`. `PowerModel.Run` passe sans problème : le crash vient de L5-d.
Correction : calculer `Leaves` et `Height` itérativement (post-ordre avec pile explicite sur `kids`), ou borner `Height` par `depthCap` (seule la comparaison `Height ≤ depthLeft` est utile). Ajouter un test « chaîne de 10 000 tableaux → pas d'exception, pages chaînées ».

### M3 — `iec.safe.estop_2nc` : géométrie identique à `iec.relay.aux_block_2nc`, sans organe d'arrêt d'urgence
`assets/symbols/iec/safe_a.json:143` vs `assets/symbols/iec/relay_c.json:88`
Les 8 primitives et les 4 broches sont strictement identiques (comparaison canonique) : ni tête « coup de poing », ni liaison mécanique, ni marque d'ouverture positive. Sur un schéma, un arrêt d'urgence est indiscernable d'un bloc auxiliaire 2 NF : fonction de sécurité non identifiable. Doublon géométrique que la vérification préalable du § 3.1 devait détecter (`iec.ctrl.estop` existant dessine bien l'organe : tige + cercle plein).
Correction : reprendre l'organe de `iec.ctrl.estop`, relier les deux contacts par une liaison mécanique en tirets, marque d'ouverture positive (à valider comme `interlock_2nc`) ; ajouter à SA2 un contrôle « aucun nouveau symbole n'a la géométrie (primitives + broches) d'un symbole existant ».

## Mineurs

### Synoptique (L5-d)

- **m1 — Troncature qui coupe une paire de substitution** — `SynopticGenerator.cs:150` (`Cut`). Description de 19 « a » + U+1F50C + « zzzz » sur « TGBT » : le texte généré finit par U+D83D isolé puis « … ». Via `DomainJson`, l'aller-retour n'est **pas** égal (substitut remplacé) : après enregistrement/réouverture, chaque régénération produit 1 changement et 1 étape d'annulation (idempotence S2 cassée après relecture), caractère de remplacement affiché. Correction : reculer d'un caractère si `char.IsHighSurrogate(s[max - 2])` (ou couper par graphème, `StringInfo`).
- **m2 — Renvoi « → page n » ambigu avec le numéro de folio** — `SynopticGenerator.cs:224` et `:155`. `n` = rang de page du synoptique ; le cartouche affiche le numéro de folio (`max + rang`). Dans le PNG du test, « Synoptique — page 1 » porte « Folio 2 » : « → page 2 » renvoie l'utilisateur au folio 2, donc à la page elle-même. Conforme au texte de la spec, mais trompeur dès qu'il existe d'autres folios. Correction (spec + code) : « → synoptique p. n » ou « → folio N ».
- **m3 — Pages périmées impossibles à retirer par la commande** — `src/LammeCAD.UI/ViewModels/MainViewModel.Power.cs:77` (`CanExecute` = `Boards.Count > 0`) contre spec § 6.3 « aucun tableau → aucune page (pages existantes retirées) ». Après suppression de tous les tableaux (`RemoveBoard` ne touche pas au synoptique, cf. PROGRESS), la commande est désactivée : les pages restent avec des tableaux qui n'existent plus. Correction : actif aussi s'il existe un folio `FolioKind.Synoptic` ; corriger § 6.4 de la spec en conséquence.
- **m4 — Aucune borne sur le nombre de pages** — `SynopticGenerator.cs:114-137`. 20 000 tableaux en peigne → 4 000 folios, 168 000 entités en une transaction (plan : 1,6 s ; application/sauvegarde non mesurées). Pas de boucle infinie : chaque bloc place au moins son premier enfant (`leafCap ≥ 1`, `depthCap ≥ 2`), chaque tableau n'est placé qu'une fois, la file est donc finie. Correction : plafond (ex. 500 pages) avec refus par message.
- **m5 — « Ib 0 A » affiché quand le bilan ne fournit pas de valeur** — `SynopticGenerator.cs:193` (`bp?.DesignCurrent ?? 0`). Correction : « Ib — » si `bp == null`.
- **m6 — Tableaux invalides silencieusement absents** — `SynopticGenerator.cs:68-75` (`PowerModel` écarte les `Board.Error() != null`). Le tableau disparaît et ses enfants deviennent des racines « alimentation introuvable » alors que la cause est un tableau amont invalide. Correction : cadre « tableau invalide » ou mention ; au minimum documenter.
- **m7 — Chevauchement avec le cartouche sur formats non standard** — `SynopticGenerator.cs:87`. `depthCap` réserve 45 mm en bas sans tenir compte du cartouche (28 ou 40 mm à 15 mm du bord). Ex. 420 × 320 : `depthCap` = 4, cadres du 4e niveau jusqu'à y = 270, cartouche étendu dès y = 265 et x = 225 → les feuilles des colonnes 4-5 recouvrent le cartouche. A3 et A4 paysage : pas de chevauchement (vérifié). Correction : capacité verticale = `Height − 15 − hauteur du cartouche − marge`.
- **m8 — Textes du dessin non localisés** — `SynopticGenerator.cs:31, 146-149, 155-157, 181, 190, 224` et messages `src/LammeCAD.Application/Power/PowerService.cs:201-218`. Cohérent avec l'unifilaire, à inscrire dans le report i18n (PROGRESS).
- **m9 — Écart S5 tranché : la spec est fausse, l'implémentation est juste.** Capacité A3 = floor((420 − 2 × 15) / (60 + 15)) = floor(5,2) = 5 feuilles/page ; 18 enfants = 5 + 5 + 5 + 3 → **4 pages**. 2 pages exigeraient 9 feuilles/page (675 mm de large) : impossible en A3 avec les constantes figées par § 6.2. Texte proposé pour § 6.5 S5 : « S5 8 tableaux en peigne sous le TGBT (A3) → 2 pages : page 1 = TGBT + TD1…TD5 et « → page 2 » ; page 2 = cadre de rappel en tirets « suite de TGBT » + TD6…TD8 ; 18 tableaux → 4 pages, 3 cadres de rappel, renvois « → page 2 », « → page 3 », « → page 4 ». » Les deux cas sont déjà testés (`tests/LammeCAD.Domain.Tests/Power/SynopticGeneratorTests.cs:151` et `:171`).

Vérifié conforme (L5-d) : une seule transaction « Générer le synoptique », aucune mutation hors transaction ; plan vide ou 0 changement → aucun `ChangeSet` ; undo/redo exacts (test service) ; seul le contenu `gen.syn` des folios `folio/k` du propriétaire est modifié/supprimé, folio portant du contenu utilisateur conservé (`PageBuilder.Diff`, S6) ; aucune broche ni symbole (S7) ; boucles et liens pendants → racines mentionnées sans exception (S3) ; invariance par permutation (FsCheck) ; bandeau sur chaque page ; Id dérivés uniques (un rappel ne tombe jamais sur sa page source : `blk.SourcePage < pages.Count`) ; renvois calculés après pagination complète, donc justes ; format < 297 × 210 ou NaN refusé par message. Test doré S1 non tautologique (coordonnées et textes littéraux).

### Symboles (L5-a)

Contrôles automatisés sur les 63 symboles (clés, grille, broches, rôles, encombrement, doublons géométriques contre les 581 existants) : clés uniques (644 au total), format `norme.famille.nom`, `source` présent partout, broches toutes sur la grille de 2,5 mm et **toutes à l'extrémité d'un trait**, rôles `coil`/`contactNo`/`contactNc` au bon nombre de broches, encombrement ≤ 60 mm, hauteurs de texte dans [2 ; 4,5], 2 à 5 mots-clés. Aucune forme reconnaissable d'un produit tiers : compositions génériques (cercle + lettre, rectangle + texte, contacts du jeu existant) ; repères A1/A2, S11…S22, 13-14/23-24 du module de sécurité = conventions d'usage.

- **m10 — `ansi.elec.capacitor` doublon de `ansi.pwr.capacitor_1p`** — `assets/symbols/ansi/elec_a.json:36` vs `assets/symbols/ansi/pwr_c.json:144`. Géométrie identique, même norme : viole « pas de doublon fonctionnel dans une même norme » et la vérification préalable du § 3.1. Deux plaques droites ressemblent aussi au contact NO ANSI des `ansi.sens` (famille). Correction : retirer la clé (et la lister comme écartée dans SA2) ou la dessiner avec une armature courbe (forme IEEE 315), à valider.
- **m11 — Fiches/prises « ANSI » = copies des symboles IEC de LammeCAD** — `assets/symbols/ansi/term_a.json:20, 34…` : `plug_2p/3p/4p` et `receptacle_2p/3p/4p` identiques à `iec.term.plug_Np`/`iec.term.socket_Np` ; `ansi.term.terminal` identique à `jic.pwr.terminal`. Pas de problème de propriété (copie interne), mais `source` annonce IEEE 315 pour une forme IEC. Correction : formes IEEE 315 (contacts mâle/femelle en chevrons), ou retrait au profit des clés existantes, ou `source` exacte.
- **m12 — Capteurs de procédé ANSI sans organe** — `assets/symbols/ansi/sens_a.json:5, 76…` : débit/niveau/pression/température ne diffèrent que par une lettre ; `flow_no` = `temp_no`, `flow_nc` = `level_nc` = `pressure_nc` hors texte ; le trait d'actionneur (de x = −7 à −4, y = 0) ne touche pas le contact. Mention « à valider » présente ; à signaler dans PROGRESS.
- **m13 — Marque d'ouverture positive simplifiée, verrouillage sans organe** — `assets/symbols/iec/safe_a.json:60, 83` : un trait oblique tient lieu de marque ; `interlock_2nc` sans organe de protecteur. Signalé « à valider » dans `source` : conforme à la règle, à faire valider.
- **m14 — Test d'assets qui masque une instabilité** — `tests/LammeCAD.Infrastructure.Tests/SymbolAssetsTests.cs:43` : reprise après `LibraryValidationException` avec `Thread.Sleep(3000)` (« d'autres agents écrivent encore dans assets/ »). Une erreur de validation intermittente est réessayée en silence ; 3 s de pause. Correction : supprimer la reprise.

Divers (non comptés) : `ansi.meas` identiques à `iec.meas` (cercle + lettre dans les deux conventions : acceptable) ; marques `iec.conn` sans broche (annotations, acceptées par le validateur).

---

## Corrections attendues avant clôture
1. M1 : corriger l'assertion du test de rendu (zone intérieure), relancer `LammeCAD.Rendering.Tests`.
2. M2 : `Leaves`/`Height` itératifs + test chaîne profonde.
3. M3 : redessiner `iec.safe.estop_2nc` + test « pas de géométrie identique à un symbole existant ».
4. m9 : corriger S5 dans la spec 16 § 6.5 (texte proposé ci-dessus).

## Traité / non traité (correctif « fix(p14): corrige les défauts de la revue L5-d et L5-a »)

Traité :
- M1 : `SynopticRenderTests` : `Ink(300, 40, 403, 252)` (zone intérieure au cadre et au-dessus du cartouche).
- M2 : `Leaves`/`Height` calculés en post-ordre itératif (pile explicite) ; le reste de la récursion est borné par `depthCap`. Une chaîne de 2 000 tableaux donne un refus propre (plafond de pages, voir m4), plus de dépassement de pile. Tests `Revue_M2_…`, `Revue_m4_…`.
- M3 : `iec.safe.estop_2nc` redessiné (tête coup de poing pleine, liaison mécanique en tirets entre les deux contacts) ; test `Revue_M3_…` : aucun symbole de la bibliothèque n'a la même géométrie (primitives + broches). La marque d'ouverture positive n'est pas représentée (m13, à valider).
- m4 : plafond `SynopticGenerator.MaxPages` = 500 pages, `SynopticLimitException`, message du service, aucune page générée.
- m5 : « Ib — » quand le bilan ne fournit pas de valeur (au lieu de « Ib 0 A »).
- m10 : `ansi.elec.capacitor` conservé mais redessiné avec une armature courbe (IEEE 315), source corrigée ; distinct de `ansi.pwr.capacitor_1p` (test).
- m14 : reprise `Thread.Sleep(3000)` supprimée de `SymbolAssetsTests`.
- m9 : spec 16 § 6.5 S5 corrigée (8 tableaux → 2 pages ; 18 tableaux → 4 pages, 3 rappels, renvois pages 2/3/4).

Non traité : m1 (paire de substitution coupée par `Cut`), m2 (renvoi « → page n » vs numéro de folio), m3 (commande désactivée sans tableau), m6, m7, m8 (i18n), m11, m12, m13.
