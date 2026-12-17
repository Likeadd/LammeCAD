# Base d'articles de départ : livrée vide

`base-vide.json` ne contient aucun article. Il fait créer une base `articles.vlib` vide au premier démarrage, prête pour les imports de l'utilisateur
(voir `assets/articles-catalogue/README.md`).

Retirés le 2026-12-17 :
- 149 références relevées sur les sites Siemens, ABB, Schneider et Legrand (droit des bases de données) ;
- 41 références d'une nomenclature matériel réelle, dont le droit de réutilisation n'est pas établi.

`ShippedAssetsTests` échoue si un article revient ici. Ce dossier est distinct de `assets/articles` (base de démonstration fictive).
Une base `articles.vlib` déjà construite garde ses articles ; **Charger la base d'articles de départ** (`catalog.starter`) la rouvre sans les modifier.
