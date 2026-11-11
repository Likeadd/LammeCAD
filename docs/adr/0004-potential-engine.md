# ADR-0004 — Moteur de potentiels

**Statut** : accepté · **Date** : 2026-11-11 · **Module** : [CRITIQUE] · Spec : `docs/specs/phase-3.md`

## Contexte
Les potentiels (équipotentielles) sont **calculés**, jamais saisis ni persistés (CLAUDE.md, ADR-0002). Ils alimentent la numérotation des fils, les points de jonction dessinés, les contrôles (court-circuit, broche en l'air…) et plus tard les rapports. Contraintes : déterminisme et indépendance de l'ordre d'insertion (invariant ADR-0002 n° 2), 5 000 symboles / 20 000 segments recalculés en < 300 ms, mise à jour incrémentale après chaque `ChangeSet` (ADR-0003), Domain sans dépendance.

## Décision
1. **Graphe** : un nœud = un fil entier (`NodeRef(wireId, "")`) ou une broche (`NodeRef(symbolId, pinId)`). Un fil est un conducteur unique : ses segments n'ont pas besoin d'être des nœuds.
2. **Union-find** (compression par division de chemin, union vers le plus petit indice) plutôt qu'un parcours de graphe explicite : linéaire en pratique, pas d'arêtes stockées.
3. **Index spatial** : grille uniforme à tableau plat et listes chaînées d'entrées, chaque élément inscrit dans les cellules de sa boîte gonflée de la tolérance → une requête ponctuelle lit **une** cellule. Le `QuadTree` existant a été écarté : il garde à la racine tout élément chevauchant une médiane, ce qui est fréquent sur une grille de dessin régulière (requêtes O(n) dans le pire cas). Une première version « dictionnaire de listes » dépassait le budget (allocations par cellule).
4. **Deux étages** :
   - *local* (par folio, mis en cache) : géométrie, liens internes → composantes locales annotées (noms, labels, PE, numéros verrouillés) ;
   - *global* : union des composantes de même label de renvoi et des composantes PE, puis potentiels, numéros et anomalies.
   `Update(folios touchés, contenu)` ne refait que l'étage local des folios touchés, puis l'étage global (linéaire, sans géométrie). Le Domain ne connaît pas `ChangeSet` : l'Application traduit un `ChangeSet` en folios touchés (`FolioId` des `Before`/`After`) et fournit `doc.EntitiesOf(folio)`.
5. **Identifiant stable** : `Potential.Id` = plus petit `NodeRef` membre (ordre GUID puis broche ordinal). Il ne change que si ce membre quitte le potentiel ou si un membre plus petit le rejoint.
6. **Déterminisme** : entités triées par identifiant avant tout traitement ; toutes les sorties (potentiels, membres, noms, jonctions, anomalies) sont triées.
7. **Tolérance** : distance de Tchebychev (`Point2.Near`) partout, y compris point-sur-segment (exact pour des segments orthogonaux). Paramétrable (`PotentialOptions.Tolerance`, défaut 0,01 mm).

## Règles tranchées
Voir la spec § Règles. Points saillants : un croisement sans extrémité n'est pas une connexion ; une broche au milieu d'un fil non plus (seules les **extrémités** de fil se connectent) ; deux broches coïncidentes de symboles différents se connectent ; court-circuit = potentiel portant ≥ 2 noms distincts.

## Conséquences
- Le résultat est un instantané immuable ; le moteur est un objet à état (cache) non thread-safe, propriété du document.
- Modifier le catalogue de symboles impose un `Compute` complet (le cache local dépend des définitions).
- L'étage global est O(N log N) sur tous les nœuds à chaque mise à jour (tri des membres, table nœud → potentiel) ; acceptable (≈ 130 ms en Debug pour 15 000 nœuds sur la machine de dev, dont l'essentiel en local). Si besoin : rendre l'étage global incrémental (diff des composantes).

## Alternatives écartées
- Potentiels persistés et maintenus à la main : contraire à CLAUDE.md, source de désynchronisation.
- Fil découpé en nœuds par segment : inutile, multiplie les nœuds par 4.
- Jonction implicite à tout croisement : contraire à IEC 60617 (le point de jonction matérialise la connexion).
