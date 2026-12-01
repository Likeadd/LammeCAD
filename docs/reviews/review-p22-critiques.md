# Revue indépendante P20-i à P22-a — modules critiques

Commits relus : afc2531, 632995f (PotentialEngine) ; 5121e6c, d5675e0, 91698d9, 04b1ae2 (ProjectDocument, EmbeddedSymbol, Wire.Class) ; 70b4a9f, d5675e0 (SymbolOccurrences) ; c35843c (WireRubberBand).
Aucun fichier source n’a été modifié. Les sondes ont tourné depuis un harnais hors dépôt (scratchpad). Tests ciblés existants : Domain ~Potential 80/80, Application ~ProjectDocument|~SymbolEditor|~EditAndReplace|~Undo 117/117.

## Synthèse

| Sév. | Point | Défaut |
|---|---|---|
| Majeur | 5 | Échelon entre deux fils reroutés : la 2e extrémité ne suit pas → déconnexion silencieuse (Disconnected = 0) |
| Majeur | 3 | Ouverture d’un .vcad hostile : validation quadratique d’un EmbeddedSymbol (broches en double) → thread UI bloqué |
| Mineur | 3 | embeddedSymbol ajouté sans montée de version du format → une version antérieure déclare le fichier « corrompu » et perd Wire.Class |
| Mineur | 2 | ClearHistory() ne notifie rien (ni Changed ni Revision) |
| Mineur | 2 | IsReadOnly passé à vrai pendant une transaction ouverte : celle-ci reste validable |
| Mineur | 5 | La dérivation qui suit peut balayer une extrémité étrangère (connexion non signalée) ; dérivation sur un fil sélectionné non suivie |
| Sain | 1 | PotentialEngine : réutilisation des index de travail sans état résiduel |
| Sain | 4 | SymbolOccurrences : comparaison Split/Joined/Renamed/RoleChanged correcte et conservatrice |

---

## 1. PotentialEngine — index réutilisés entre folios : SAIN

Pourquoi aucun état ne peut fuir d’un folio à l’autre :
- SpatialHash.Clear() remet à zéro les trois états (_head, _entries, _layers).
- La tolérance est figée pour le moteur (Options en lecture seule), donc _size reste valide d’un folio à l’autre.
- ScratchScope.Dispose libère les index, y compris en cas d’exception.
- Reserve ne change que la capacité.
- Il n’y a pas d’accès concurrent : chaque appelant crée son propre moteur, et PotentialService tourne sur le thread UI.

Sonde différentielle : 200 tirages aléatoires, un folio A dense (1 à 400 fils) puis un petit folio B. Les potentiels de B sont identiques dans les quatre cas : Compute([A,B]), Compute en ordre inversé, Compute([B]) seul, Update([A,B]). Résultat : 0 écart.

Lacune de couverture (ce n’est pas un défaut) : aucun test ne vérifie qu’un index réutilisé donne le même résultat qu’un index neuf.
Test proposé : les potentiels du petit folio doivent être identiques entre Compute(grand + petit) et Compute(petit seul), et de même via Update.

## 2. ProjectDocument — IsReadOnly, ClearHistory, Indexed<T>

Indexed<T> est sain :
- Toutes les écritures passent par SetRaw : commit, rollback (l. 744/767), undo/redo (l. 303/317), et Load qui vide _byType.
- Forget invalide à la fois l’entité écrite et l’ancienne.
- Retirer des entrées pendant le parcours de Keys est permis depuis .NET Core 3.
- L’ordre relatif des T ne change pas quand on écrit une entité d’un autre type.

Undo/redo restent cohérents avec IsDirty. ClearHistory conserve l’état « modifié » (_baseId = TopId).

### 2.a [Mineur] ClearHistory() silencieuse
ProjectDocument.cs:66-72 : la méthode ne fait ni Revision++ ni notification.

Scénario :
1. SaveUserSymbol appelle UpdateEmbedded. Le commit lève Changed et le panneau Historique affiche N+1 étapes.
2. ClearHistory() vide l’historique.
3. Le panneau garde ses N+1 lignes alors que UndoHistory est vide. Un clic ne fait rien (UndoTo renvoie faux).

Les caches indexés sur Revision ne sont pas invalidés non plus. Je n’ai pas trouvé de rafraîchissement explicite sur ce chemin.

Correction (au choix) : faire incrémenter Revision par ClearHistory, lever un événement HistoryChanged, ou appeler History.Rebuild() après Doc.ClearHistory() (MainViewModel.SymbolEditor.cs:113).
Test : document avec 2 étapes, puis ClearHistory() → Revision doit avoir changé (elle reste identique aujourd’hui).

### 2.b [Mineur] IsReadOnly pendant une transaction
Le setter est public et sans garde. Begin est bien refusé, mais une transaction déjà ouverte reste validable, car Finish ne vérifie pas IsReadOnly.

Scénario : tx = doc.Begin(...) ; doc.IsReadOnly = true ; tx.Add(...) ; tx.Commit() → une étape est empilée sur un document en lecture seule. Le risque est théorique aujourd’hui : SetReadOnly n’est appelé qu’à l’ouverture.

Correction : lever une exception dans le setter si _active != null, ou vérifier IsReadOnly dans Finish.
Test : la séquence ci-dessus doit lever une exception.

Forme : le résumé XML de Begin (l. 213-216) est maintenant accolé à IsReadOnly. IsReadOnly porte donc deux résumés et Begin n’en a plus aucun.

## 3. Persistance .vcad — EmbeddedSymbol, Wire.Class

Vérifié par la sonde :
- Aller-retour Save puis Open : l’EmbeddedSymbol relu est égal à l’original, et Wire.Class = power est conservé.
- Ancien JSON sans Class : Class vaut "" (comportement attendu).
- Class à null : le fichier est refusé avec une InvalidDataException qui nomme l’entité (comportement attendu).
- Definition à null : le fichier est refusé proprement.
- Attributes ou Keywords à null : accepté sans exception, car ValueMap et ValueList tolèrent la valeur par défaut.
- Les éditions de fil conservent Class (elles passent par with).

### 3.a [Majeur] Déni de service à l’ouverture : validation quadratique d’un symbole embarqué

Chemin : ProjectStore.Open → Load → ValidateWhole → ValidateCore(EmbeddedSymbol) → SymbolEditorRules.Check.

Cause :
- Check continue après avoir détecté un dépassement de MaxPins ou de MaxPrimitives (SymbolEditorRules.cs:59-60).
- SymbolValidator.Validate émet un message « broche en double » par doublon.
- Pour chacun de ces messages, SymbolEditorRules.cs:101 reparcourt toutes les broches : le coût est en O(n²).

Mesures en Release (sonde) :
- 10 000 broches « 1 » (0,6 Mo) : 2,4 s.
- 40 000 broches (2,4 Mo) : 36 s.

Ordre de grandeur pire cas : une entité peut atteindre 16 Mo, et une broche minimale {"Id":"1"} fait environ 10 octets, soit environ 1,5 M de broches. Par extrapolation, l’ouverture prendrait des heures sur le thread UI. Un même fichier peut contenir jusqu’à 1000 entités de ce type (MaxDefinitions). L’import .vsym passe par le même chemin (UserSymbolStore.cs:71 et :119).

Correction :
1. Dans Check, faire un retour anticipé après les erreurs de nombre.
2. Dans ValidateCore, contrôler les bornes avant d’appeler Check.
3. Remplacer la boucle de la l. 101 par un dictionnaire Id → dernier index.

Test : ValidateWhole sur un EmbeddedSymbol de 50 000 broches « 1 » doit lever InvalidDataException en moins de 1 s.

### 3.b [Mineur] Nouveau type d’entité sans montée de version de format

Le type embeddedSymbol a été ajouté sans changer CurrentVersion (toujours 2). Conséquences pour une version antérieure de LammeCAD :
- à l’ouverture, elle lève ProjectCorruptedException (« entité … illisible ») au lieu d’annoncer un fichier plus récent ;
- elle ignore Wire.Class et le perd en réenregistrant le fichier.

Correction : passer à la version 3 (migration vide) et refuser une version supérieure avec un message dédié. À défaut, consigner la limite dans docs/PROGRESS.md.
Test : un fichier de version supérieure à CurrentVersion doit produire le message « version plus récente ».

## 4. SymbolOccurrences — comparaison de potentiels : SAIN

Compare calcule les potentiels complets avant et après la modification, avec un catalogue surchargé. Il détecte :
- Split : broche retirée d’un potentiel partagé, ou symbole exclu (géométrie invalide) dont les broches étaient partagées ;
- Joined : broche nouvelle ou déplacée qui rejoint quelque chose, y compris par un lien interne ajouté ou par la fusion des terres ;
- Renamed : noms forts modifiés ;
- RoleChanged : rôle du symbole modifié.

La définition before vient du catalogue courant, où la version embarquée l’emporte : la comparaison part donc des potentiels affichés. La méthode est conservatrice, toute différence bloque. Aucun défaut trouvé.

## 5. WireRubberBand — dérivations en T (c35843c)

### 5.a [Majeur] Échelon entre deux fils reroutés : déconnexion silencieuse

Cause (WireRubberBand.cs:49-64) : pour un fil rerouté r, seules les extrémités de la dérivation posées sur r sont suivies. Ensuite, seen.Add(b) exclut la dérivation du traitement des autres fils reroutés. Si l’autre extrémité est posée sur un second fil rerouté, elle reste en place.

Scénario reproduit par sonde :
- Données : rails L (0,0)-(0,40) et N (50,0)-(50,40), dont les extrémités sont sur des broches déplacées de +10 en X. Un échelon (0,20)-(50,20), non sélectionné, relie les deux rails.
- Résultat obtenu : L passe à x=10 et N à x=60, l’échelon devient (10,20)-(50,20). Son extrémité droite est en l’air, alors que Disconnected = 0.
- Conséquence : le potentiel qui passe par l’échelon est coupé sans avertissement.

Correction :
1. Construire une table « fil rerouté → (tracé avant, tracé après) ».
2. Pour chaque dérivation, évaluer Follow sur ses deux extrémités contre tous les fils reroutés.
3. Appeler Reroute une seule fois.
4. Compter dans lost toute extrémité qui était sur un tracé « avant » et ne trouve aucun tracé « après ».

Test : sur le scénario ci-dessus, le résultat attendu est soit un échelon (10,20)-(60,20) avec Disconnected == 0, soit un échelon inchangé avec Disconnected == 2.

### 5.b [Mineur] Effets de bord non signalés

- Balayage : l’extrémité qui suit s’allonge le long de son axe. Toute extrémité de fil ou broche située sur la portion balayée se retrouve raccordée en T. Exemple : la dérivation (-30,20)-(0,20) devient (-30,20)-(10,20) ; l’extrémité d’un fil tiers en (5,20) réunit alors deux potentiels. Les coudes existants ont le même comportement.
- Fil sélectionné : les dérivations posées sur un fil sélectionné (translaté, donc dans skip) ne suivent pas, car la seconde boucle ne parcourt que result. Constat fait à la lecture (SelectTool.cs:141, EditService.cs:60), non sondé.
- Jonction fixe : une extrémité qui suit peut quitter un fil fixe D (croisement avec point de jonction) sans être comptée.

Correction : comparer les connexions avant et après sur les fils touchés (même principe que SymbolOccurrences.Compare) et signaler les écarts.
Test : dérivation (-30,20)-(0,20), fil tiers finissant en (5,20), rail translaté de +10. La nouvelle jonction doit être signalée.
