# Base d'articles de démonstration

Données **entièrement fictives** (fabricant « DEMO », références `DEMO-…`, prix et caractéristiques inventés) : aucune référence ni donnée de fabricant réel, ne pas utiliser pour une étude réelle.
Format : `lammecad-articles/1` (voir `docs/specs/phase-6.md` § 1), un fichier JSON par famille, UTF-8 sans BOM, devise EUR, câbles/rails/goulottes au mètre.
Les canaux ne citent que des clés de symboles existant dans `assets/symbols/` ; chaque article porte la caractéristique `Note` = « Donnée de démonstration fictive ».
Vérifier : `dotnet run --project artifacts/articles-check` (lecture par `ArticleJson.Parse`, unicité des références, symboles, remplaçants, accessoires ; doit afficher `Erreurs : 0`).

## Exemple d'import tableur (jeu fictif distinct)

`exemple-catalogue-fictif.csv` (UTF-8, séparateur « ; », 20 lignes) et son profil `exemple-catalogue-fictif.mapping.json` servent à essayer **Importer un catalogue (CSV, Excel)…** : les en-têtes sont volontairement « étrangers » à LammeCAD (« Code article », « Libellé », « Marque », « Prix HT », « Famille », « Réf. fournisseur »), le profil (`lammecad.import-mapping/1`) les rattache aux champs du schéma.
Fabricant **EXEMPLE FICTIF**, références `FICTIF-…`, désignations suffixées « (donnée fictive) » : **aucune donnée de fabricant réel**. Il contient volontairement deux couples de doublons probables (`FICTIF-DJ-16A`/`FICTIF-DJ16A`, `FICTIF-BT-10`/`FICTIF-BT10`, signalés sans bloquer) et une désignation commençant par « = » (stockée telle quelle, jamais évaluée, neutralisée à l'export tableur).
Ces deux fichiers ne font pas partie de la base de démonstration `DEMO` : seuls les `*.json` hors `*.mapping.json` sont fusionnés par `ArticleLibrary.BuildFromFolder`.
