# Catalogues de fabricants : aucun n'est livré

Ce dossier ne contient plus de données. Les 10 319 articles WAGO, Doepke et Fibox relevés sur les sites des fabricants ont été retirés le 2026-12-17 :
un catalogue en ligne est protégé par le droit du producteur de base de données, et le redistribuer demande l'accord écrit du fabricant.

- **L'utilisateur importe lui-même les catalogues officiels** dans LammeCAD : BMEcat 1.2 ou 2005 avec classes ETIM (`catalog.import.bmecat`), CSV ou Excel
  (assistant d'import), modèle de classes ETIM (`catalog.import.etim`).
- `tools/import_bdsee.py` reste disponible pour un **usage personnel**. Ses sorties ne doivent être ni ajoutées au dépôt ni livrées sans accord écrit du fabricant.
- Garde-fous : `ShippedAssetsTests` échoue si un `.json` revient ici, `build/publish.ps1` et `packaging/msix/build.ps1` refusent de construire le paquet.
- Avec un accord écrit : conserver l'accord, ajouter le fichier, rétablir le `Content` de `LammeCAD.UI.csproj`, adapter les garde-fous, puis augmenter
  `ShippedCatalogVersion` (`MainViewModel.Reports.cs`) pour que les bases existantes reçoivent les articles.
