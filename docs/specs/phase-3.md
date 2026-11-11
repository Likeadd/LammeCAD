# Spécification phase 3 — câblage et potentiels **[CRITIQUE]**

Décision d'architecture : ADR-0004. Code : `src/VoltCAD.Domain/Potentials/` · Tests : `tests/VoltCAD.Domain.Tests/Potentials/`.

## Interfaces (Domain, aucune dépendance)

```csharp
readonly record struct NodeRef(EntityId Entity, string Pin = "") : IComparable<NodeRef>   // Pin vide = fil
sealed record Potential(NodeRef Id, ValueList<NodeRef> Members, ValueList<string> Names, string? Number)
sealed record Issue(IssueKind Kind, EntityId FolioId, NodeRef Subject, string Detail)
enum IssueKind { UnconnectedPin, FloatingWire, ShortCircuit, OffPageUnmatched, WireNumberConflict, WireNumberDuplicate, UnknownSymbol, InvalidGeometry }
sealed record PotentialOptions(bool MergeEarth = true, double Tolerance = Point2.Tolerance)

sealed class PotentialResult {
    IReadOnlyList<Potential> Potentials;                       // triés par Id
    IReadOnlyDictionary<NodeRef, Potential> ByNode;           // broche → potentiel, fil → potentiel
    IReadOnlyDictionary<EntityId, ValueList<Point2>> Junctions; // par folio, triés X puis Y ; folios sans jonction absents
    IReadOnlyList<Issue> Issues;                              // triées (Kind, Subject, Detail)
    Potential? OfWire(EntityId); Potential? OfPin(EntityId, string); ValueList<Point2> JunctionsOf(EntityId);
}

sealed class PotentialEngine(ISymbolCatalog catalog, PotentialOptions? options = null) {
    const string LabelAttribute = "label"; const string EarthName = "PE";
    PotentialResult Result { get; }                                     // dernier résultat
    PotentialResult Compute(IEnumerable<FolioEntity> entities);        // complet, vide le cache
    PotentialResult Update(IEnumerable<EntityId> touchedFolios,
                           Func<EntityId, IEnumerable<FolioEntity>> folioContent); // contenu COMPLET du folio ; vide = supprimé
}
```
Entrées : seules `Wire` et `SymbolInstance` sont lues ; les autres `FolioEntity` sont ignorées. `Update` lève `ArgumentException` si une entité fournie n'appartient pas au folio demandé. Tolérance ≤ 0 ou non finie → `ArgumentOutOfRangeException`.

Intégration Application (hors périmètre de cette tâche) : sur `ProjectDocument.Changed`, `Load` → `Compute(doc.Entities.OfType<FolioEntity>())` ; sinon folios touchés = `FolioId` des `Before`/`After` des `EntityChange` de type `FolioEntity` → `Update(touched, doc.EntitiesOf)`. Changement de catalogue → `Compute`.

## Règles
Nœuds : chaque fil (entier) et chaque broche (`ConnectionPoint` d'un symbole connu ; identifiants vides ou en double ignorés, le premier gagne). Position monde d'une broche = `SymbolInstance.Transform.Apply(position locale)`. « Coïncide » = `Point2.Near(…, Tolerance)` (Tchebychev).

Connexions, **dans un même folio** :
1. Extrémité de fil (premier ou dernier point) coïncidant avec une broche.
2. Extrémité de fil A sur un fil B ≠ A (extrémité, sommet ou intérieur d'un segment de B).
   - sur une extrémité de B : connexion simple ;
   - sinon (intérieur de segment **ou sommet intérieur** de B) : **jonction en T**, point enregistré.
3. Deux broches coïncidentes de symboles différents (symbole posé sur un autre).
4. Broches d'un même `InternalLink` (borne traversante, pont) ; identifiants inconnus ignorés.

Ne sont **pas** des connexions : croisement de segments sans extrémité ; sommets intérieurs coïncidents de deux fils sans extrémité ; broche posée sur l'intérieur d'un fil ; extrémité d'un fil sur lui-même ; broches coïncidentes d'un même symbole.

Connexions globales (entre folios) :
5. Renvois (rôle `OffPageIn` / `OffPageOut`) : attribut `label` du `SymbolInstance`, `Trim()`, comparaison **ordinale** (sensible à la casse). Toutes les broches des renvois de même label non vide sont fusionnées, quels que soient le folio et le sens.
6. `MergeEarth` (défaut vrai) : toutes les broches des symboles de rôle `Earth` forment un seul potentiel.

Jonctions dessinées (par folio) : tout point de jonction en T, et tout point où **≥ 3 extrémités de fils** coïncident. Doublons à tolérance fusionnés (le premier rencontré dans l'ordre canonique est conservé).

Noms d'un potentiel (`Names`) : labels non vides de renvois ; `PE` s'il contient une broche de rôle `Earth` (même si `MergeEarth` = faux) ; pour une broche d'un symbole de rôle `Source`, son `Label` (`Trim`) ou à défaut son `Id`.

Numérotation de base : numéros des fils `NumberLocked` non blancs (`Trim`). Exactement un numéro distinct → `Potential.Number` (propagé à tous les fils du potentiel) ; zéro → `null` ; plusieurs → `null` + anomalie. Les numéros non verrouillés sont ignorés (repérage automatique : phase suivante).

## Détection (`Issue`)
| Kind | Règle | Subject | Detail |
|---|---|---|---|
| UnconnectedPin | broche sans extrémité de fil ni broche coïncidente d'un autre symbole (liens internes et renvois ne comptent pas) | broche | `Label` de la broche |
| FloatingWire | le potentiel du fil ne contient **aucune** broche | fil | — |
| ShortCircuit | potentiel portant ≥ 2 noms distincts (ex. L1/N d'une source, L1/L2, label/PE) | Id du potentiel | noms triés joints par « / » |
| OffPageUnmatched | renvoi sans label, ou label sans au moins un `OffPageIn` **et** un `OffPageOut` dans le projet | symbole | label ou « renvoi sans label » |
| WireNumberConflict | ≥ 2 numéros verrouillés distincts dans un potentiel | Id du potentiel | numéros triés |
| WireNumberDuplicate | même numéro verrouillé sur ≥ 2 potentiels (une anomalie par potentiel) | Id du potentiel | numéro |
| UnknownSymbol | `SymbolKey` absente du catalogue ; symbole ignoré | symbole | clé |
| InvalidGeometry | fil non orthogonal / < 2 points / coordonnée non finie, ou position de symbole non finie ; entité ignorée | entité | — |

`FolioId` d'une anomalie de potentiel = folio du nœud `Id`.

## Invariants
1. Chaque nœud (fil valide, broche de symbole connu) appartient à **exactement un** potentiel ; `ByNode.Count = Σ |Members|`.
2. `Potential.Id = min(Members)` ; `Members` triés, `Names` triés distincts.
3. Résultat identique (forme canonique) pour toute permutation de l'entrée.
4. `Update` ≡ `Compute` sur l'état complet résultant.
5. Partition ≡ référence naïve (arêtes par test exhaustif des paires + parcours en largeur).
6. Aucun `Wire` ni `SymbolInstance` silencieusement ignoré : toute entité de ces types écartée produit une anomalie (les défauts de définition de symbole relèvent de `SymbolValidator`).

## Cas limites
Folio vide ou sans fil ni symbole ; fil fermé (extrémités confondues) ; segment de longueur nulle ; fils superposés colinéaires (extrémité sur l'autre → T) ; extrémité à 0,005 mm d'une broche (connectée) / à 0,02 mm (non) ; symbole tourné/miroir ; renvoi présent sur un seul folio ; renvois de même sens uniquement ; PE désactivé ; coordonnées énormes (taille de cellule adaptée, ≤ ~1024 cellules par axe) ; NaN.

## Critères d'acceptation
- Tests unitaires : T (segment et sommet intérieur), croisement, sommets coïncidents (2 → pas de point, 3 → point), tolérance, broche au milieu d'un fil, rotation, broches coïncidentes, borne traversante, pont, renvoi inter-folios + renvois orphelins, PE (activé/désactivé), court-circuit (source, labels, label/PE), fil flottant (y compris branche en T reliée), numéro propagé / conflit / doublon, Id = min, symbole inconnu, géométrie invalide, `Update` (label modifié, folio supprimé), erreurs d'API.
- FsCheck : permutation (300 cas), équivalence BFS naïve avec/sans PE (300 cas), `Update` ≡ `Compute` sur 3 mutations successives (200 cas).
- Performance : 5 000 symboles + 5 001 fils (20 001 segments) sur un folio : `Compute` et `Update` du folio < 300 ms en build Debug (mesuré ≈ 110-180 ms).
- `dotnet build -warnaserror` vert ; relecture par un `reviewer` qui n'a pas écrit le module.
