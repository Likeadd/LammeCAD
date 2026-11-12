# ADR-0005 — Repérage, numérotation des fils et renvois croisés

**Statut** : accepté · **Date** : 2026-11-11 · **Module** : [CRITIQUE] (F-05) · Spec : `docs/specs/phase-4.md`

## Contexte
Repérer les équipements (K1, =A1+L2-K1, 1CR), numéroter les fils et produire les renvois croisés bobine ↔ contacts et entre folios. Contraintes : Domain sans dépendance, déterminisme et indépendance de l'ordre d'insertion (ADR-0002), undo exact (ADR-0003), repères verrouillés intouchables, 5 000 symboles < 300 ms.

## Décisions
1. **Plans, pas de mutation.** `TagEngine.Plan` et `WireNumbering.Plan` sont des fonctions pures qui rendent une liste de changements (ancien → nouveau). L'Application les applique dans une seule `Transaction` : un plan = un pas d'annulation, et l'utilisateur peut prévisualiser.
2. **Équipement = groupe calculé.** `DeviceModel` regroupe les `SymbolInstance` par `ComponentId` (affectation explicite) puis par repère identique (ordinal) ; un `Component` existant au même repère absorbe les symboles libres. Le rattachement par repère permet de travailler sans `Component` (usage courant : on tape « K1 » sur le contact) ; l'affectation explicite reste prioritaire.
3. **Numérotation indépendante des repères courants.** En mode complet, l'attribution ne dépend que de l'ordre des ancres (folio, colonne, rangée, Y, X, Id), des lettres et des verrous. Conséquences : invariance par permutation et **idempotence** (les repères attribués étant uniques, le regroupement par repère est inchangé après application). Le mode « nouveaux seulement » (`renumberExisting = false`) garde les repères existants libres (premier dans l'ordre gagne).
4. **Gabarits unifiés** (`{L}{F}{C}{R}{N}` pour les repères, `{F}{C}{R}{N}{T}{S}` pour les fils, largeur `{N:2}`) : chaque schéma est un gabarit prédéfini, surchargeable par `tag.template` / `wire.template`. Compteur par **clé** = rendu sans `{N}` ; sans `{N}`, suffixe « .n » à partir de 2. Le compteur saute tout candidat déjà pris : aucune collision dans le projet (portée unique = projet, sur la désignation complète ; en IEC 81346, K1 sous =A1 et sous =A2 sont distincts, ce qui est conforme à la norme).
5. **IEC 81346** : désignation complète stockée dans `Tag` (`=A1+L2-K1`). Aspects fonction/localisation : attribut d'entité > folio > projet. Le `Folio` n'ayant pas d'attributs (et `Entities.cs` hors périmètre), les aspects de folio sont stockés dans `ProjectInfo.Settings` (`tag.folio.<GUID>.function`). À migrer vers un champ du folio si celui-ci gagne des attributs.
6. **ANSI/JIC** : gabarit `{N}{L}`, lettre IEC de la définition traduite par une table (`tag.letter.X` surcharge). `Component.FunctionCode` est utilisé **tel quel** (jamais traduit) : c'est ainsi qu'on obtient `2M` pour un démarreur alors que la bobine est de lettre K.
   Table par défaut (d'après l'usage NFPA 79 / JIC — `// À VALIDER par un électricien/BE avant usage réel`) : K→CR, S→PB, F→FU, Q→CB, M→MTR, H→LT, T→T, B→LS, Y→SOL, X→TB.
7. **Contact orphelin** : seulement si la lettre de définition du contact est celle d'une bobine du catalogue (calculé, pas codé en dur). Les contacts de boutons (S) ou d'auxiliaires de disjoncteur (F) n'ont pas de bobine.
8. **Numéros de fils par potentiel** : le groupe est le potentiel (`PotentialResult`), jamais le fil ; numéros verrouillés : un seul → propagé, plusieurs → conflit signalé et groupe laissé intact (aucune décision silencieuse).
9. **Renvois : recalcul complet.** `CrossReferenceEngine.Build` est O(n log n) sans géométrie (quelques ms pour 5 000 symboles, mesuré par test). Un incrémental (folios touchés) ne gagnerait rien de visible et ajouterait un cache à invalider ; à reconsidérer si une mesure le justifie.
10. **Comparaisons ordinales** (sensibles à la casse) pour repères et labels, comme les labels de renvoi d'ADR-0004.
11. **Exclusions** : bornes, ponts, renvois et terre ne sont pas des équipements (les borniers auront leur propre repérage `X1:1`).
12. **Cadre de folio = source unique `FolioFrame`** (Domain/Geometry ; révision du 2026-11-12, revue P4 B1). La grille de repérage était calculée sur toute la feuille alors que le cadre imprimé découpe le cadre intérieur (marge 15 mm) : 35 % des abscisses tombaient dans une autre colonne que celle imprimée. Marges (10 / 15 mm), découpage (Width − 30) / Columns, libellés (1…N ; A…Z, AA…) et `Locate` sont définis une seule fois ; `FolioGrid.Locate` et `SceneRenderer.DrawFrame` l'utilisent. Hors cadre intérieur : case la plus proche (un symbole posé dans la marge reste repérable) ; « sans repère » écarté : il imposerait un emplacement optionnel dans toute l'API pour un cas d'erreur de placement.
13. **Capacité « nP » en pôles** (révision du 2026-11-12, M1) : un contact de puissance occupe `poles` (attribut de définition), sinon broches / 2 pôles.

## Conséquences
- L'Application doit recalculer potentiels → renvois après chaque `ChangeSet` (coût négligeable) et proposer les plans sur commande.
- Un repère saisi à la main est écrasé par un repérage complet s'il n'est pas verrouillé : l'UI doit proposer le mode « nouveaux seulement » par défaut à l'insertion.
- Ordinal : « k1 » et « K1 » sont deux repères distincts (cohérent avec les labels ; contrôle de casse éventuel = règle de vérification ultérieure).

## Alternatives écartées
- Repères stockés uniquement sur `Component` (création forcée d'un composant par symbole) : alourdit le modèle et l'undo ; le groupe implicite par repère suffit.
- Numérotation conservant l'ordre des repères existants : non idempotente sous permutation et dépendante de l'historique.
- Renvois incrémentaux par folio : complexité sans gain mesurable (décision 9).
