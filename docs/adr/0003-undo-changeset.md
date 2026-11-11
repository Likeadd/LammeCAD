# ADR-0003 — Undo/redo par ensembles de changements

**Statut** : accepté · **Module** : [CRITIQUE]

## Contexte
Undo/redo illimité, exact, sur toutes les opérations, avec regroupement de transactions (ex. un déplacement de sélection = 1 étape).

## Décision
Les entités étant immuables, une modification est un triplet `EntityChange(Id, Before?, After?)` :
- insertion : `Before = null`, `After = entité` ; suppression : `Before = entité`, `After = null` ; mise à jour : les deux.
- Une `Transaction` accumule les changements ; `Commit` produit un `ChangeSet` immuable empilé dans `UndoStack`.
- **Undo** = appliquer les `EntityChange` inversés dans l'ordre inverse ; **Redo** = les rejouer. Aucune logique métier à inverser → pas de commande « inverse » à écrire, donc pas de désynchronisation possible.
- Une nouvelle transaction vide la pile redo. Les transactions imbriquées sont fusionnées dans la transaction parente (une seule étape d'annulation). Un `ChangeSet` vide n'est pas empilé.
- L'état modifié est signalé par un compteur de révision du document (`Revision`) ; `IsDirty` compare à la révision sauvegardée.
- Le document publie `Changed(ChangeSet)` : rendu, index spatial, moteur de potentiels et ViewModels s'abonnent et se mettent à jour **de manière incrémentale**.

## Invariants testés
`apply(cs); undo(); ` ≡ état initial ; `undo(); redo();` ≡ état après ; tout enchaînement aléatoire d'opérations suivi de N undo restaure l'état initial (FsCheck).
