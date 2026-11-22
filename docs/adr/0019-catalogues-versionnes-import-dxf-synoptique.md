# ADR-0019 — Catalogues versionnés, import DXF, format de dessin binaire propriétaire, synoptique

**Statut** : accepté · **Date** : 2026-11-22 · **Module** : catalogue, import/export, symboles, tableaux (F-09, F-10, F-14) · Lot : P15 · Spec : `docs/specs/16-bibliotheque-catalogues-import-synoptique.md` · Réutilise ADR-0003 (undo), ADR-0007 (catalogue hors projet), ADR-0009 (tableaux), ADR-0012 (formats ouverts, entrées non fiables), ADR-0017 § 1 et ADR-0018 § 1 (plans purs, `Revision`).

## Contexte
P15 ajoute des catalogues versionnés, un import DXF, un synoptique multi-tableaux et des symboles. Les tables normatives et formes graphiques restent **À VALIDER par un électricien/BE avant usage réel**.

## Décision

### 1. Catalogue versionné dans le `.vlib`
Journal en **ajout seul** (`catalog_versions`, `catalog_history`) écrit dans la **même transaction SQLite** que les articles ; rétention 200 versions ; une écriture sans effet n'écrit aucune version ; retour arrière = **nouvelle** version `Rollback` (réversible), état attendu contrôlé dans la transaction (`StaleCatalogException`) ; historique corrompu non bloquant (`HistoryUsable = false`, retour arrière refusé, catalogue ouvert, l'état des articles reste la seule vérité). Tables créées à la première écriture, `meta.format` inchangé : un `.vlib` ancien s'ouvre à l'identique. Le catalogue reste hors projet et hors annulation du document ; le projet n'épingle aucune version.

### 2. Doublons
Exacts (même clé pliée) = erreur, inchangé. Probables (référence compacte, couple fournisseur/référence fournisseur) = avertissement, jamais fusionnés ni bloquants.

### 3. Aucune donnée de tiers
Aucune donnée de fabricant réel embarquée ; seuls des jeux fictifs marqués (`DEMO`, `EXEMPLE FICTIF`, références `DEMO-`/`FICTIF-`). L'utilisateur fournit ses catalogues. Profils de correspondance d'import = entrée non fiable (taille, profondeur, champs validés), stockés hors projet.

### 4. Import DXF
ASCII seulement ; lecteur pur dans le Domain sans bibliothèque tierce ; bornes vérifiées avant allocation ; refus intégral plutôt que troncature ; géométrie seulement (aucun fil, symbole ni composant) ; calques DXF → `LayerDefinition` nouvelles uniquement.

### 5. Format de dessin binaire propriétaire
Refusé par signature ; contournement documenté (conversion externe en DXF ASCII). Aucun lecteur tiers (format non publiquement documenté, ADR-0012 § 1).

### 6. Synoptique
Primitives (`GraphicShape`, `TextItem`) sur le calque `gen.syn`, non des symboles (contrairement à l'unifilaire ADR-0009 § 10) : aucune broche, donc aucune anomalie de potentiel ni effet électrique.

### 7. Symboles
JIC gelé (couvert par `ansi`) ; aucun symbole existant modifié ; sources publiques citées par famille, conformité graphique À VALIDER.

## Conséquences
Retour arrière de catalogue réversible mais non annulable par Ctrl+Z ; coût de stockage borné par la rétention ; les revues [CRITIQUE] portent sur L5-b et L5-c.
