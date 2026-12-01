# Revue P20/d — Éditeur de symboles intégré (commit 70b4a9f)

Relecteur indépendant, 2026-11-29. Spec : `docs/specs/21-editeur-symboles.md`.
Build : `dotnet build LammeCAD.slnx -warnaserror` OK (0 avertissement). Tests ciblés `SymbolEditor|UserSymbol` : 30/30 verts
(Application 14, Infrastructure 7, UI 8, Rendering 1).
Tests de rupture écrits dans un worktree jetable (supprimé) : **5 défauts reproduits** (B1, B2, B3, I1, I2 ci-dessous) ;
13 entrées `.vsym` structurellement hostiles (point à 1 ou 3 coordonnées, `kind`/`type`/`role` inconnus, nuls, attributs
non textuels, 1e308) : toutes refusées proprement, aucune exception.

## Bloquant

### B1 — Connexion broche-sur-broche perdue sans avertissement [CRITIQUE]
`src/LammeCAD.Application/SymbolEditing/SymbolOccurrences.cs:44-55` (via `SymbolReplace.ConnectedPins`, `SymbolReplace.cs:80-92`).
Le moteur de potentiels relie aussi les broches **coïncidentes de symboles différents** (`PotentialEngine.cs:219-229`), mais
`ConnectedPins` ne voit que les extrémités de fil et les liens logiques ; et `moved` exige `touching.Count > 0` (fils seulement).
Scénario reproduit : broche 2 de `user.a` posée sur la broche 1 de `user.b` (sans fil) ; on déplace la broche 2 de 5 mm dans
l'éditeur : `Analyze(...).CanUpdate == true`, la mise à jour est proposée, le moteur compte un potentiel de plus après : la
continuité est rompue en silence.
Correctif : dans `Analyze`, considérer comme raccordée toute broche d'un autre symbole du même folio à `Point2.Tolerance`
de la position monde (ancien catalogue) et traiter « déplacée » si fil **ou** broche coïncidente. Mieux : comparer les
potentiels avant/après (voir B2) plutôt que dupliquer la règle de connexion du moteur.

### B2 — Raccordement créé en silence (broche déplacée/ajoutée sur une extrémité de fil ou une autre broche) [CRITIQUE]
`SymbolOccurrences.cs:44-58` : seules les broches raccordées **avant** sont examinées.
Scénario reproduit : fil en attente dont une extrémité est en (100,115) ; la broche 2 libre de l'occurrence en (100,110)
est déplacée en (0,15) (ou une broche nouvelle y est ajoutée) : `CanUpdate == true`, le fil est désormais raccordé : fusion de
potentiels (court-circuit possible entre deux équipotentielles) sans question ni liste.
Correctif : solution unique pour B1/B2/B3 : exécuter `PotentialEngine` sur les folios des occurrences avec l'ancien et le
nouveau catalogue et comparer la partition des `NodeRef` (en ignorant les broches nouvelles restées libres) ; toute
différence = refus avec liste (folio, repère, broche, fils).

### B3 — Changement de rôle d'un symbole utilisé non contrôlé [CRITIQUE]
`src/LammeCAD.UI/ViewModels/MainViewModel.SymbolEditor.cs:97-103` + `SymbolOccurrences.Analyze` (ignore `Role` et `InternalLinks`).
Le rôle pilote les potentiels (`Earth` : fusion PE ; `OffPageIn/Out` : liaison inter-folios, `PotentialEngine.cs:149`),
les bornes, le tableau de contacts, les repères. Scénario reproduit : `Generic` vers `Earth` sur un symbole utilisé :
`CanUpdate == true`. De même `OffPageIn` vers `Generic` coupe en silence les liaisons de renvoi de toutes les occurrences.
`SymbolReplace.Plan` refuse pourtant un changement de famille de rôle (`SymbolReplace.cs:50-54`) : l'éditeur contourne cette garde.
Le test `SymbolEditorUiTests.cs:208` change justement le rôle Coil vers Generic d'un symbole utilisé « pour isoler la règle »,
ce qui masque le trou.
Correctif : `before.Role != after.Role` (ou `InternalLinks` différents) avec occurrences > 0 : refus, ou comparaison de
potentiels (B2) plus refus si la famille `DeviceModel.IsDeviceRole` change pour une occurrence liée à un composant.

## Important

### I1 — « Modifier une copie » d'un symbole livré à broches 2,5 mm : enregistrement impossible
`src/LammeCAD.Infrastructure/Libraries/UserSymbolStore.cs:110` : le validateur du magasin appelle `SymbolEditorRules.Check(s)`
**sans contexte** : les broches héritées sur 2,5 mm deviennent bloquantes ; `LibraryFileStore.Save` (l.189) et la relecture
avant écriture (l.271) refusent, alors que l'éditeur n'affiche qu'un avertissement et active « Enregistrer ».
Reproduit : copie de `iec.conn.twisted_pair` sans modification : « Symbole refusé : Broche 1a hors de la grille de
raccordement (-2,5 ; -10) ». Environ 360 broches livrées concernées (IEC 289, ANSI 50, JIC 12, fluide 8). Spec § 3 non tenue.
Si l'on corrigeait l'écriture seule, le `.vsym` serait omis de `List()` au démarrage et toutes ses occurrences
deviendraient « symbole inconnu ».
Correctif : grille de 2,5 mm (`SymbolValidator`) au niveau fichier, la règle 5 mm restant une règle d'**édition** ; ou
persister un marqueur des broches héritées (attribut, ex. `source.pins`) reconnu par le codec. Le test
`UserSymbolStoreTests.cs:70` fige le comportement fautif et doit être revu.

### I2 — Annulation dans le projet après mise à jour du symbole : déconnexion silencieuse
`MainViewModel.SymbolEditor.cs:104-106` : la mise à jour change le catalogue hors de toute `Transaction` ; l'historique du
document rejoue ensuite ses `ChangeSet` contre une géométrie de symbole différente (ADR-0003 : annulation exacte).
Reproduit : symbole + fil sur la broche 2 ; suppression du fil ; broche 2 (désormais libre) déplacée et enregistrée ;
Ctrl+Z dans le folio : le fil revient sur l'ancienne position, broche 2 non raccordée, fil en l'air, aucun message.
Correctif minimal : vider l'historique d'annulation du document (annoncé dans la question) ou refuser la mise à jour si
l'historique touche des occurrences ; correctif complet : définition versionnée/embarquée (I3).

### I3 — Projets non ouverts et projets échangés
- Seul le projet ouvert est analysé (`MainViewModel.SymbolEditor.cs:98-100`) ; la suppression n'est refusée que pour le
  projet ouvert (l.161-162). Un autre `.vcad` utilisant `user.k` subit à sa prochaine ouverture déplacement/suppression de
  broches sans aucun contrôle.
- Projet ouvert sans le `.vsym` : comportement acceptable (symbole remplacé à l'affichage, anomalie `UnknownSymbol` du moteur,
  `PotentialEngine.cs:131-134`) mais aucun message à l'ouverture listant les clés `user.*` manquantes, et pas d'export
  « symboles utilisateur de ce projet ».
- Plus grave : un poste ayant **un autre** `user.k` (même clé, broches différentes) rebranche le projet en silence.
Correctif : embarquer les définitions `user.*` utilisées dans le `.vcad` (la définition embarquée fait foi pour le projet,
écart signalé si la bibliothèque locale diffère), ou au minimum une empreinte par clé enregistrée dans le projet et vérifiée
à l'ouverture. À défaut, noter l'écart dans `PROGRESS.md` comme risque de connexion (spec § 8 ne parle que d'échange).

### I4 — Plus de 1 000 symboles utilisateur : symboles invisibles et doublons possibles
`UserSymbolStore.Import` (l.139-174) ne borne pas le total ; `LibraryFileStore.List` s'arrête à `MaxListed = 1000`
(`LibraryFileStore.cs:95-99`). Un lot de 1 000 importé dans une bibliothèque de 500 écrit 1 500 fichiers dont 500 n'entrent
jamais au catalogue (occurrences « inconnues »), et `Save` (existence vérifiée via `List()`) peut réécrire une clé non listée
dans un second fichier. Correctif : refuser l'import si `List().Count + lot > MaxListed` et refuser un nouveau `Save` à la limite.

### I5 — Import « tout ou rien » non garanti
`UserSymbolStore.cs:166-169` : le retour arrière ignore l'erreur de `Delete` ; échec d'écriture au n-ième symbole puis échec
de suppression = lot partiel, message muet. Chemin non testé (`beforeReplace` permettrait l'injection).
Correctif : écrire tous les temporaires puis renommer ; au minimum agréger les échecs de `Delete` au message, et tester.

## Mineur
- M1 `SymbolEditorWindow.cs:327-328` : Ctrl+S est traité pendant la saisie mais les champs sont liés en `LostFocus` (l.295) :
  la valeur en cours de frappe n'est pas enregistrée ; le modèle est marqué propre puis redevient modifié à la perte du focus.
  Correctif : `UpdateSource()` du champ focalisé avant `Save`.
- M2 `UserSymbolStore.cs:59-61` : le message d'erreur inclut `ex.Message` de System.Text.Json (anglais, chemins JSON) dans
  l'interface française.
- M3 `MainViewModel.SymbolEditor.cs:98` : `before` vient du catalogue en mémoire ; un `.vsym` modifié entre-temps par une autre
  instance (ou une seconde fenêtre d'éditeur sur le même symbole) est écrasé sans contrôle (dernière écriture gagne).
- M4 `UserSymbolStore.ExportBatch` (l.180-209) duplique `WriteAtomic` sans point d'injection `beforeReplace` (échec non testable).
- M5 `SymbolEditorModel.cs:239-240` : les textes ne tournent pas avec la sélection ; à documenter si voulu.
- M6 La question « mettre à jour les N occurrences ? » ne dit pas ce qui change ; après B2 elle devrait lister les contacts modifiés.

## Tests qui ne prouvent pas ce qu'ils annoncent
- `SymbolEditorUiTests.cs:193-236` (mise à jour d'un symbole utilisé) : change le rôle d'un symbole utilisé (masque B3), ne
  vérifie ni le recalcul des potentiels ni l'absence de nouveau contact.
- `SymbolEditorUiTests.cs:172` (copie d'un livré) : `iec.contact.no` a ses broches sur 5 mm ; le cas 2,5 mm (I1), seul cas où
  la règle des broches héritées sert, n'est pas couvert.
- `UserSymbolStoreTests.cs:70` fige I1 comme comportement voulu.
- Aucun test de broches coïncidentes (B1), de contact créé (B2), de rôle (B3), d'annulation projet après mise à jour (I2),
  de retour arrière d'import (I5).

## Points vérifiés conformes
Catalogue composé : un livré n'est jamais masqué (`UserSymbols.cs:21,28`), clés `user.*` seules, ordre livré puis utilisateur,
rechargement après chaque écriture (`RefreshUserSymbols` puis `UseCatalog` : potentiels et renvois recalculés). Fichiers : taille
bornée avant lecture (magasin et import), UTF-8 strict, profondeur 16, nombres finis, lot de 1 000 au plus, clés uniques,
`SymbolValidator` + règles, écriture atomique relue avant remplacement, noms réservés Windows évités, `:` refusé.
Suppression refusée si utilisé dans le projet ouvert. Broches raccordées supprimées/renommées ou déplacées sous un fil :
refus avec liste (folio, repère, broche, fils). Raccourcis propres à la fenêtre, canoniques, cohérents avec
`ShortcutRules.Protected`/`ToolKeys`, ignorés pendant la saisie. i18n fr/en : mêmes clés, toutes les clés utilisées présentes.
