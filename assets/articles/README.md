# Base d'articles de démonstration

Données **entièrement fictives** (fabricant « DEMO », références `DEMO-…`, prix et caractéristiques inventés) : aucune référence ni donnée de fabricant réel, ne pas utiliser pour une étude réelle.
Format : `voltcad-articles/1` (voir `docs/specs/phase-6.md` § 1), un fichier JSON par famille, UTF-8 sans BOM, devise EUR, câbles/rails/goulottes au mètre.
Les canaux ne citent que des clés de symboles existant dans `assets/symbols/` ; chaque article porte la caractéristique `Note` = « Donnée de démonstration fictive ».
Vérifier : `dotnet run --project artifacts/articles-check` (lecture par `ArticleJson.Parse`, unicité des références, symboles, remplaçants, accessoires ; doit afficher `Erreurs : 0`).
