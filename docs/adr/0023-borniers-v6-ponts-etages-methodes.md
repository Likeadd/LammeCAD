# ADR-0023 — Borniers : ponts sur plusieurs rangs, numérotation des étages, réglages par racine

**Statut** : accepté · **Date** : 2026-12-15 · Complète ADR-0006 § 5 et ADR-0017.
Demande de l'utilisateur : reprendre les fonctions de borniers annoncées pour SEE Electrical Expert V6. Les fonctions sont recréées ici ; rien de SEE (fichier, texte, symbole) n'est repris.

## Décisions
1. **Emplacements de pont.** Un niveau de borne peut porter un pont dans 8 emplacements : côté gauche (arrivée) et côté droit (départ), rangs 1 à 4. Chaque emplacement a une clé : `L1`…`L4`, `R1`…`R4`.
   - L'ancien champ `TerminalLevel.Bridge` reste la vérité de l'emplacement `L1`. Les projets existants ne changent donc pas.
   - Les sept autres emplacements sont rangés dans `TerminalLevel.ExtraBridges` (clé d'emplacement → label). Une clé inconnue, ou `L1` dans ce dictionnaire, est refusée à l'écriture.
   - Un pont est valide si tous ses membres sont au même niveau et dans le même emplacement. Deux ponts se chevauchent seulement s'ils partagent le niveau et l'emplacement : c'est ce qui permet plusieurs ponts superposés sur des rangs différents.
   - Un pont ne réunit toujours pas les potentiels (ADR-0006) : c'est une liaison documentaire, contrôlée par `BridgeJoinsPotentials`.
2. **Capacité.** `Terminal.BridgeRanksLeft` et `BridgeRanksRight` (1 à 4, défaut 1) donnent le nombre de rangs de pont disponibles. Ajouter un pont au-delà de la capacité d'un membre est refusé.
3. **Cavalier → pont mécanique.** Un cavalier dont tous les membres sont au même niveau, sur au moins deux bornes, devient un pont dans le premier emplacement libre (ordre `L1`, `R1`, `L2`, `R2`…) sans chevauchement ni dépassement de capacité. Sinon, refus motivé.
4. **Numérotation des étages.** Le bornier porte `FirstLevel` (« 1 », « A », « a », « 10 »…) et `LevelOrder` :
   - `PerTerminal` : chaque borne recommence (A B C, A B C) ;
   - `AcrossTerminals` : la suite continue de borne en borne (A B C D, E F G H) ;
   - `ByLevel` : tous les 1ers étages se suivent, puis les 2es, etc.
   Les noms calculés sont **écrits** dans `TerminalLevel.Name` par un plan (une transaction) ; la désignation reste lue depuis les noms. Seules les bornes à plusieurs niveaux sont nommées. Le réglage par défaut (`1`, `PerTerminal`) donne les mêmes noms qu'avant.
5. **Renuméroter à partir d'ici.** À partir d'une borne, les bornes suivantes du bornier reçoivent les numéros `n`, `n+1`… (incrément de `TerminalNumbering.Increment`) et sont **verrouillées**, sinon la numérotation automatique les écraserait. Un nom de premier étage facultatif renomme aussi leurs étages. Un numéro en double dans le bornier fait refuser le plan.
6. **Réglages par racine (« méthodes »).** Des valeurs par défaut sont associées à une racine de repère (`X`, `XP`, `XA`…) et rangées dans les réglages du projet (`ProjectInfo.Settings`, clé `strip.root.<RACINE>`, texte `clé=valeur;…`). La racine la plus longue qui préfixe le repère (sans « - » initial) s'applique quand le caractère suivant n'est pas une lettre. Elles servent à la création d'un bornier, à l'ajout de bornes, et à la commande « Mettre à jour selon la méthode », qui les réapplique à un bornier existant en une transaction.
7. **Configurations de génération nommées.** Les options du folio de bornier (format, hauteur de ligne) peuvent être enregistrées sous un nom (`strip.gen.<nom>`). L'une d'elles est la configuration par défaut (`strip.gen-default` = nom), utilisée par « Générer le folio de bornier » quand aucune option n'est donnée.
8. **Fils par côté.** `Terminal.MaxWiresPerSide` (0 = sans limite, au plus 50, ce qui couvre les bornes à commun) ; le contrôle de cohérence signale un côté qui reçoit plus de fils.

## Conséquences
- Le format JSON du projet gagne quatre champs facultatifs (`extraBridges`, `bridgeRanksLeft`, `bridgeRanksRight`, `maxWiresPerSide`) et deux sur le bornier (`firstLevel`, `levelOrder`). Un projet sans eux se lit à l'identique. Ces champs imposent le format `.vcad` v5 (`MigrationV4ToV5`, sans changement SQL, 2026-12-21) : un lecteur v4 (v0.3.1) les ignorait puis les effaçait en réenregistrant ; il refuse désormais le fichier (« version plus récente »).
- L'échange neutre et le format XML n'exportent que l'emplacement `L1`. Les autres emplacements sont signalés comme non exportés (perte listée), pas perdus en silence.
- Le folio de bornier dessine chaque emplacement à sa place : à gauche de la case pour `L`, à droite pour `R`, décalé de 1,5 mm par rang.

## À VALIDER par un électricien/BE
Nombre maximal de fils par côté de borne : réglage utilisateur, sans valeur normative par défaut.


## Compléments après revue (lot 1)

- Conversion cavalier → pont : mêmes refus que l'ajout de pont (borne de réserve, mélange PE / non PE), le cavalier est laissé avec une note.
- Le document refuse un pont posé sur un emplacement absent de la borne (rangs insuffisants), y compris depuis un fichier ou un import ; l'inspecteur ne modifie plus rangs, fils par côté ni étages du bornier.
- Ajout de bornes : seules les bornes ajoutées reçoivent des noms d'étages ; le nombre d'étages vient de la méthode de la racine quand l'appelant ne le donne pas.
- « Mettre à jour selon la méthode » réapplique les réglages (premier numéro, étages, capacités, article) ; la renumérotation des bornes non verrouillées reste la commande de numérotation automatique.
- Folio de bornier : L1 à gauche de la case comme les autres rangs gauches (revu au bêta-test), rangs droits après la case (1,5 mm par rang) ; vue d'extrémité : décalage borné à la hauteur de l'étage.
