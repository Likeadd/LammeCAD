# ADR-0021 — Refonte UI 2026 : palettes, découpage de la fenêtre, échanges par adaptateurs

**Statut** : accepté · **Date** : 2026-11-25 · Spec : `docs/specs/18-refonte-ui-2026.md` · Audit : `docs/audit-ui-2026.md` · Remplace partiellement ADR-0020 (valeurs A1 clair et sombre) et la spec 12 (disposition) ; conserve la règle de propriété de la spec 12 § 0.

## Décisions
1. **Palettes** : les 11 couleurs par défaut des modes Light et Dark sont **remplacées** (spec § 3). L'invariant A1 d'ADR-0020 change de valeurs pour ces deux modes ; **ses tests sont mis à jour dans L7-b**. Noir et blanc, contraste élevé, palettes de folio, `Rendering.Theme`, impression et exports sont inchangés.
2. **Réglages explicites conservés** : `AppearanceVersion` reste 1, aucune migration. Les valeurs écrites dans `ui.json` (mode, accent, police, taille, coins, cadre) sont relues telles quelles ; seules les valeurs absentes prennent les nouveaux défauts. Mode par défaut : `Light`, inchangé.
3. **Bordures et erreur** : #354153 (1,27 à 1,67:1) est un séparateur décoratif ; un contour nécessaire à l'identification d'un contrôle utilise `BorderStrong` (≥ 3:1). #E45D65 (3,78 à 4,97:1) sert aux pictogrammes et aplats ; le texte d'erreur utilise `ErrorInk` #EF8087 (≥ 5,07:1).
4. **Police** : Inter n'est pas dans le dépôt, aucun téléchargement. Défaut : Segoe UI Variable Text, Segoe UI, puis police système. Embarquer Inter plus tard exige sa licence OFL 1.1 et un nouvel ADR.
5. **Fenêtre découpée** : un `UserControl` par panneau (`LammeCAD.UI/Panels`), `ContentId` stables, contrôles lus par les tests exposés par renvoi interne.
6. **Points d'extension** : méthodes `partial void` de `MainViewModel`, chaînes et icônes par domaine ; deux lots parallèles n'ont aucun fichier commun.
7. **Recherche** : nouvelle commande `tools.search` (Ctrl+K) ; `tools.command-palette` garde Ctrl+Shift+P. Une surcharge utilisateur de raccourci prime toujours sur un défaut.
8. **Cadre** : `Native` reste le défaut pendant toute la refonte. L7-h passe à `Custom` seulement si la porte F1 (spec § 10 : B1 à 1366 px, capture réelle) est franchie ; sinon il reste natif. Un choix enregistré n'est jamais changé.
9. **Échanges** : modèle neutre pur `Domain/Exchange/Neutral`, port `IProjectAdapter` dans Application, implémentations dans Infrastructure. Lecture d'une copie privée de la source, empreinte contrôlée avant et après.
10. **SEE** : `SeePrjAdapter` reconnaît l'extension `.seeprj` et n'ouvre pas le fichier ; aucune rétro-ingénierie, aucun renommage, aucun export. Toute lecture future exige documentation, API ou SDK autorisé, et un nouvel ADR. `.sep` n'est jamais traité comme `.seeprj`. Voir ADR-0022 pour `.seexpprj`.
11. **XML** : `lammecad-exchange` version 1, entrée non fiable (flux, DTD interdite, sans résolveur, bornes), refus intégral, nouveau projet seulement, validations existantes du document.

## Conséquences
L7-a (extraction) est un préalable exclusif. Les captures d'interface claires et sombres changent en L7-b ; les références de `LammeCAD.Rendering.Tests` ne changent pas. Une clé de chaîne en double entre dictionnaires est une erreur de test.
