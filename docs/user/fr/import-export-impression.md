# Import, export et impression

## Import

- **Importer des données** (`file.import.data`, fait) : équipements, bornes, câbles et articles, depuis CSV ou Excel. Les fichiers sont traités comme non fiables.
- L'import se fait en deux temps : aperçu exact des messages et des actions, puis application.
- Politique « tout ou rien » : l'import est appliqué entièrement ou pas du tout.
- L'application forme une seule étape d'annulation.
- **Importer un dessin DXF** (`file.import.dxf`, partiel) : DXF ASCII seulement (toutes versions). Le dessin devient de la géométrie inerte (lignes, polylignes, cercles, arcs, ellipses, textes, blocs développés) sur des calques VoltCAD, dans un nouveau folio ou un folio existant, ajusté à la feuille ou à l'échelle choisie ; jamais de fil, de symbole ni de composant. L'aperçu donne les compteurs, les unités détectées et les éléments ignorés par type (SPLINE, HATCH, SOLID, cotes, espace papier). Un fichier hors des bornes de sécurité (taille, nombre d'entités, imbrication de blocs) est refusé en entier. Une seule étape d'annulation.
- **Importer un format de dessin binaire propriétaire** (`file.import.binary-drawing`, à faire) : non pris en charge, format sous licence non publiquement documenté. Contournement : convertir le fichier en DXF ASCII avec un outil tiers dont vous détenez la licence, puis utiliser « Importer un dessin DXF ».
- Non disponibles : import PDF ou image ; DXF binaire ; suppression par import ; effacement d'un champ par import.

## Export

- **Exporter les données** (`file.export.data`, fait) : listes en Excel ou CSV. Les cellules sont protégées contre l'injection de formules.
- **Exporter en PDF** (`file.export.pdf`, fait) : format vectoriel, dimensions de page exactes.
- **Exporter le plan d'implantation** (DXF, `layout.export.dxf`, fait) : DXF R12.
- Non disponibles : DXF binaire ou version R2000 et plus, PDF/A, liens et signets PDF, SVG et PNG par lot.

## Impression

- **Mise en page d'impression** (`file.page.setup`, fait) : format, orientation, mise à l'échelle et centrage. Chaque réglage forme une étape d'annulation.
- **Aperçu avant impression** (`file.print.preview`, fait).
- **Imprimer** (`file.print`, partiel) : l'impression vectorielle n'a pas été vérifiée sur une imprimante réelle. Les pages de tailles différentes ne sont pas vérifiées en impression physique.
- **Réglages du cartouche** (`titleblock.settings`, fait) : 2 modèles intégrés.
- Non disponibles : cartouches utilisateur et logo, impression XPS.
