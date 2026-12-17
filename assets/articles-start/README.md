# Base d'articles de départ

Articles réels (fabricant, référence, désignation) extraits de la nomenclature matériel fournie par l'utilisateur : 41 références dédoublonnées (clé = référence pliée).
Aucun repère, folio, quantité ni nom de projet/client n'est conservé. Format `lammecad-articles/1`, une seule devise vide (aucun prix).

- Champ libre `Source` = « nomenclature utilisateur » ; `Statut` = « À VALIDER ».
- Le fabricant n'est renseigné que s'il figure sur la ligne d'origine (ou sur une autre ligne de la même référence) ; sinon il reste vide.
- La famille et les caractéristiques (`In`, `Pôles`, `Contacts`, `Tension bobine`…) sont **déduites de la désignation** : À VALIDER par un électricien/BE avant usage réel.
- Aucune référence ni caractéristique n'est inventée : un champ absent du texte d'origine est vide.

Les 149 références relevées sur les sites Siemens, ABB, Schneider et Legrand ont été retirées le 2026-12-17 (droit des bases de données) :
l'utilisateur importe lui-même les catalogues officiels, voir `assets/articles-catalogue/README.md`.

Une base déjà construite reçoit les références manquantes par **Charger la base d'articles de départ** (`catalog.starter`), sans modification des articles existants.

Ce dossier est distinct de `assets/articles` (base de démonstration fictive) ; il est chargé au premier démarrage dans `articles.vlib`.
