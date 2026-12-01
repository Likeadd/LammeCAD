# Spécification phase 3 — câblage et potentiels **[CRITIQUE]**

Décision d'architecture : ADR-0004. Code : `src/LammeCAD.Domain/Potentials/` · Tests : `tests/LammeCAD.Domain.Tests/Potentials/`.

## Interfaces (Domain, aucune dépendance)

```csharp
readonly record struct NodeRef(EntityId Entity, string Pin = "") : IComparable<NodeRef>   // Pin vide = fil
sealed record Potential(NodeRef Id, ValueList<NodeRef> Members, ValueList<string> Names, string? Number)
sealed record Issue(IssueKind Kind, EntityId FolioId, NodeRef Subject, string Detail)
enum IssueKind { UnconnectedPin, FloatingWire, ShortCircuit, OffPageUnmatched, WireNumberConflict, WireNumberDuplicate, UnknownSymbol, InvalidGeometry }
sealed record PotentialOptions(bool MergeEarth = true, double Tolerance = Point2.Tolerance)

sealed class PotentialResult {                                 // collections en lecture seule (aussi par transtypage)
    IReadOnlyList<Potential> Potentials;                       // triés par Id
    IReadOnlyDictionary<NodeRef, Potential> ByNode;           // broche → potentiel, fil → potentiel
    IReadOnlyDictionary<EntityId, ValueList<Point2>> Junctions; // par folio, triés X puis Y ; folios sans jonction absents
    IReadOnlyList<Issue> Issues;                              // triées (Kind, Subject, Detail)
    Potential? OfWire(EntityId); Potential? OfPin(EntityId, string); ValueList<Point2> JunctionsOf(EntityId);
}

sealed class PotentialEngine(ISymbolCatalog catalog, PotentialOptions? options = null) {
    const string LabelAttribute = "label"; const string EarthName = "PE"; const double MaxCoordinate = 1e9;
    PotentialResult Result { get; }                                     // dernier résultat
    PotentialResult Compute(IEnumerable<FolioEntity> entities);        // complet, vide le cache
    PotentialResult Update(IEnumerable<EntityId> touchedFolios,
                           Func<EntityId, IEnumerable<FolioEntity>> folioContent); // contenu COMPLET du folio ; vide = supprimé
}
```
Entrées : seules `Wire` et `SymbolInstance` sont lues ; les autres `FolioEntity` sont ignorées. `Update` lève `ArgumentException` si une entité fournie n'appartient pas au folio demandé ; `Compute`/`Update` lèvent `ArgumentException` si un même `NodeRef` apparaît deux fois (identifiant d'entité en double, dans un folio ou entre folios). Tolérance ≤ 0 ou non finie → `ArgumentOutOfRangeException`.
**Atomicité** : `Compute` et `Update` calculent le nouvel état à part ; le cache et `Result` ne sont remplacés qu'en cas de succès. Toute exception (entrée invalide, catalogue, `folioContent`) laisse le moteur dans l'état précédent.

Intégration Application (hors périmètre de cette tâche) : sur `ProjectDocument.Changed`, `Load` → `Compute(doc.Entities.OfType<FolioEntity>())` ; sinon folios touchés = `FolioId` des `Before`/`After` des `EntityChange` de type `FolioEntity` → `Update(touched, doc.EntitiesOf)`. Changement de catalogue → `Compute`.

## Règles
Géométrie valide : toute coordonnée (points de fil, position de symbole, position **monde** de chaque broche) est finie et vérifie |v| ≤ `MaxCoordinate` = 1e9 mm ; un fil a ≥ 2 points, chaque segment a |dx| ou |dy| < max(`Tolerance`, `Point2.Tolerance`) (tout fil accepté par `Wire.IsOrthogonal` l'est), et n'est pas de longueur nulle (au moins un point hors tolérance du premier). Sinon : entité ignorée + `InvalidGeometry`. Aucune exception ni comportement dépendant du runtime.

Nœuds : chaque fil (entier) et chaque broche (`ConnectionPoint` d'un symbole connu ; identifiants vides ou en double ignorés, le premier gagne). Position monde d'une broche = `SymbolInstance.Transform.Apply(position locale)`. « Coïncide » = `Point2.Near(…, Tolerance)` (Tchebychev). « Sur un segment » : dans la plage du segment le long de son axe principal (± tol) et à ± tol, en travers, du segment interpolé au point le plus proche de cette plage ; exactement la distance de Tchebychev pour un segment orthogonal, jamais plus permissif pour un segment quasi orthogonal (une extrémité à 0,019 mm d'un fil légèrement incliné n'est pas connectée).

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

Noms d'un potentiel (`Names`, union triée des deux catégories) :
- **noms forts** : `PE` s'il contient une broche de rôle `Earth` (même si `MergeEarth` = faux) ; pour une broche d'un symbole de rôle `Source`, son `Label` (`Trim`) ou à défaut son `Id` ;
- **labels de renvoi** : labels non vides des renvois. Un label est une adresse de liaison (« A », « 12.3 », « 24V »), pas une affirmation sur le nom du potentiel.

Règle de court-circuit (ADR-0004 § 8) : `ShortCircuit` si et seulement si le potentiel porte **≥ 2 noms forts distincts**, ou **≥ 2 labels de renvoi distincts**. Un label face à un nom fort n'est jamais un court-circuit. Cas limites :

| Potentiel | Court-circuit | Raison |
|---|---|---|
| L1 + N (même source ou non) | oui | 2 noms forts |
| L1 + PE | oui | 2 noms forts |
| renvoi « A » + broche source L1 | non | label + nom fort (sonde P9 de la relecture) |
| renvoi « 24V » + broche « + » d'une source | non | idem |
| renvoi « L1 » + broche source « N » | non | le label n'est pas un nom ; si le folio d'en face relie « L1 » à une autre source L1, ce sont les noms forts (L1 + N) qui le signalent |
| renvoi « PE-1 » + symbole Earth | non | label + PE |
| renvois « A » et « B » reliés | oui | 2 labels : fusionne deux liaisons inter-folios distinctes |
| renvois « A » ×2 (même label) | non | 1 label |
| L1 (folio 1) → renvoi « A » … renvoi « A » → N (folio 2) | oui | les renvois propagent les noms forts : L1 et N sur un même potentiel |

Numérotation de base : numéros des fils `NumberLocked` non blancs (`Trim`). Exactement un numéro distinct → `Potential.Number` (propagé à tous les fils du potentiel) ; zéro → `null` ; plusieurs → `null` + anomalie. Les numéros non verrouillés sont ignorés (repérage automatique : phase suivante).

## Détection (`Issue`)
| Kind | Règle | Subject | Detail |
|---|---|---|---|
| UnconnectedPin | broche sans extrémité de fil ni broche coïncidente d'un autre symbole (liens internes et renvois ne comptent pas) | broche | `Label` de la broche |
| FloatingWire | le potentiel du fil ne contient **aucune** broche | fil | — |
| ShortCircuit | ≥ 2 noms forts distincts (L1/N, L1/L2, L1/PE) ou ≥ 2 labels de renvoi distincts (A/B) ; label + nom fort : non | Id du potentiel | tous les `Names` triés joints par « / » |
| OffPageUnmatched | renvoi sans label, ou label sans au moins un `OffPageIn` **et** un `OffPageOut` dans le projet | symbole | label ou « renvoi sans label » |
| WireNumberConflict | ≥ 2 numéros verrouillés distincts dans un potentiel | Id du potentiel | numéros triés |
| WireNumberDuplicate | même numéro verrouillé sur ≥ 2 potentiels (une anomalie par potentiel) | Id du potentiel | numéro |
| UnknownSymbol | `SymbolKey` absente du catalogue ; symbole ignoré | symbole | clé |
| InvalidGeometry | fil non orthogonal / < 2 points / de longueur nulle, ou coordonnée (fil, symbole, broche en repère monde) non finie ou hors de ±1e9 mm ; entité ignorée | entité | cause en clair (« fil non orthogonal », « fil de longueur nulle », « coordonnée non finie ou hors de ±1e9 mm »…) |

`FolioId` d'une anomalie de potentiel = folio du nœud `Id`.

## Invariants
1. Chaque nœud (fil valide, broche de symbole connu) appartient à **exactement un** potentiel ; `ByNode.Count = Σ |Members|`.
2. `Potential.Id = min(Members)` ; `Members` triés, `Names` triés distincts.
3. Résultat identique (forme canonique) pour toute permutation de l'entrée.
4. `Update` ≡ `Compute` sur l'état complet résultant.
5. Partition ≡ référence naïve (arêtes par test exhaustif des paires + parcours en largeur).
6. Aucun `Wire` ni `SymbolInstance` silencieusement ignoré : toute entité de ces types écartée produit une anomalie (les défauts de définition de symbole relèvent de `SymbolValidator`).

## Cas limites
Folio vide ou sans fil ni symbole ; fil fermé (extrémités confondues : 2 extrémités au même point) ; segment de longueur nulle dans un fil (sans effet) ; fil entier de longueur nulle (`InvalidGeometry`, aucun point de jonction) ; fils superposés colinéaires (extrémité sur l'autre → T) ; extrémité à 0,005 mm d'une broche (connectée) / à 0,02 mm (non) ; fil quasi orthogonal (test sur sa droite) ; symbole tourné/miroir ; renvoi présent sur un seul folio ; renvois de même sens uniquement ; dernier renvoi correspondant supprimé par `Update` ; PE désactivé ; entité très éloignée (1e7 mm) ou segment de 2e9 mm : coût inchangé (hachage clairsemé à cellule fixe, aucune dépendance à l'étendue) ; coordonnée > 1e9 mm, infinie ou NaN, broche monde qui déborde : `InvalidGeometry` ; identifiant en double : `ArgumentException` ; panne en cours de calcul : état précédent conservé ; k broches empilées au même point : O(k²) (accepté, voir relecture m2).

## Critères d'acceptation
- Tests unitaires : T (segment et sommet intérieur), croisement, sommets coïncidents (2 → pas de point, 3 → point), sommets intérieurs coïncidents sans extrémité, extrémité sur soi-même, tolérance, fil quasi orthogonal, broche au milieu d'un fil, rotation, miroir, broches coïncidentes (symboles différents / même symbole), broche en double, borne traversante, pont, renvoi inter-folios + renvois orphelins + dernier correspondant supprimé, PE (activé/désactivé), court-circuit (2 noms forts, 2 labels, label + nom fort = non, court-circuit propagé par renvoi), fil flottant (y compris branche en T reliée), fil fermé, fil de longueur nulle, numéro propagé / conflit / doublon, Id = min, symbole inconnu, géométrie invalide (NaN, ∞, > 1e9, broche monde qui déborde), atomicité (panne injectée dans `Compute` et `Update`), identifiant en double, résultat non modifiable, `NodeRef` à broche nulle, erreurs d'API (tolérance 0, NaN, ∞, négative).
- FsCheck (graine `DoNotSize<int>` : toute la plage, rejouable, affichée en libellé) sur un générateur couvrant origines négatives et grandes, décalages autour de la tolérance, tolérances 0,003 à 2,5 mm, miroirs, broches en double, symboles inconnus, géométries invalides, fils éloignés et très longs : permutation (300 cas), équivalence à une référence naïve écrite depuis la spec (partition, jonctions, broches en l'air, fils flottants, courts-circuits, géométries invalides, symboles inconnus ; 500 cas), `Update` ≡ `Compute` sur 4 mutations (suppression, label, déplacement inter-folio, folio supprimé ; 200 cas).
- Performance : 5 000 symboles + 5 001 fils (20 001 segments) sur un folio : `Compute` et `Update` du folio < 300 ms en build Debug (mesuré ≈ 110-180 ms) ; **idem avec en plus un fil en (1e7, 1e7) et un segment de -1e9 à 1e9 mm** (avant correction : 32 s).
- `dotnet build -warnaserror` vert ; relecture par un `reviewer` qui n'a pas écrit le module.
