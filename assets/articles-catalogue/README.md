# Catalogue de matériel livré

10 319 articles (WAGO 6 894, Doepke 953, Fibox 2 472), produits par :

```
python -I tools/import_bdsee.py <bibliotheque_electrique.jsonl> assets/articles-catalogue
```

- Source : pages publiques des fabricants, relevées par l'utilisateur ; chaque article porte « Source » (date du relevé) et l'adresse de sa fiche.
- **Statut « À VALIDER »** : caractéristiques non vérifiées par un électricien ou un bureau d'études. Une valeur illisible est absente, jamais devinée.
- Les descriptions longues ne sont pas reprises. Vérifier les conditions de réutilisation des fabricants avant toute diffusion commerciale.
- Non couverts : goulottes, câbles au mètre, disjoncteurs moteur et variateurs (ces deux derniers viennent de `assets/articles-start`).
- Après ajout de références, augmenter `ShippedCatalogVersion` dans `MainViewModel.Reports.cs` : les bases existantes reçoivent alors les nouveautés.
