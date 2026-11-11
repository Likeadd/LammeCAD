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

## Amendement 2026-11-11 (suite de la revue P0, `docs/reviews/review-p0-critical.md`)
- **Pile de transactions** : `Begin` empile ; seule la transaction la plus interne accepte `Add/Update/Remove/Commit`. `Commit` d'un parent dont un enfant est ouvert lève `InvalidOperationException` ; `Rollback`/`Dispose` d'un parent annule d'abord les enfants ouverts (qui deviennent inutilisables).
- **Révision de base** : l'éviction par `UndoLimit` mémorise l'identifiant de l'étape évincée ; une pile vide n'est donc « enregistrée » que si l'état l'est vraiment.
- **`MarkSaved` interdit pendant une transaction** (`InTransaction`) ; `ProjectStore.Save` refuse aussi.
- **Coalescence** : `Before → After` de type ou de folio différents est émis comme suppression puis insertion (deux `EntityChange` du même id, ordonnés) ; les abonnés appliquent les changements dans l'ordre.
- **Notifications** : chaque abonné de `Changed` est appelé même si un autre lève (exceptions relancées après) ; modifier le document (`Begin`, `Undo`, `Redo`, `Load`) pendant une notification est interdit.
- **Chargement validé** : `Load` applique aux entités chargées les mêmes règles que l'édition (valeurs finies, références, unicité des id, un seul `ProjectInfo`) ; échec = `InvalidDataException`, document inchangé.
