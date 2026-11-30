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
- Options PDF : signets, liens de renvois et **PDF/A-2b** (SkiaSharp). **PDF/A-3b n'est pas proposé** : SkiaSharp ne produit que du PDF/A-2b, et l'identification du fichier n'est pas réécrite. Un contrôle interne minimal est couvert par les tests (métadonnées XMP, polices incorporées, pas de chiffrement, liens `/F 4`) ; il **ne remplace pas** une validation par veraPDF.
- Non disponibles : DXF binaire ou version R2000 et plus, SVG et PNG par lot.

## Impression

- **Mise en page d'impression** (`file.page.setup`, fait) : format, orientation, mise à l'échelle et centrage. Chaque réglage forme une étape d'annulation.
- **Aperçu avant impression** (`file.print.preview`, fait).
- **Imprimer** (`file.print`, partiel) : l'impression vectorielle n'a pas été vérifiée sur une imprimante réelle. Les pages de tailles différentes ne sont pas vérifiées en impression physique.
- **Réglages du cartouche** (`titleblock.settings`, fait) : 2 modèles intégrés.
- Logo et révisions : voir « Logo et révisions du cartouche » ci-dessous. Non disponibles : éditeur graphique de cartouche, impression XPS.

## Logo et révisions du cartouche

- **Logo** : `titleblock.logo.set` (menu Insertion) enregistre une image PNG ou JPEG (2 Mio et 8192 px au plus) **dans le projet** ; `titleblock.logo.remove` la retire. Le logo s'affiche dans le cartouche intégré `full` (choisi par `titleblock.settings` ou `titleblock.insert`) et dans tout cartouche importé qui contient une cellule image (champ « image.logo »). Il figure à l'écran, au PDF et à l'impression ; le DXF reçoit un cadre vide et le texte « logo ».
- **Nouvelle révision** : `titleblock.revision.new` ajoute une ligne (indice A, B, C…, date `aaaa-mm-jj`, auteur, description). Option « Reporter l'indice sur les folios modifiés » : seuls les folios dont le contenu a changé depuis la révision précédente prennent le nouvel indice (tous la première fois). Le cartouche `full` montre l'indice du folio et les 3 dernières révisions ; les champs `revision.N.index|date|author|description` (N = 1 à 6) sont disponibles pour un cartouche importé.
- Tout est annulable en une étape (Ctrl+Z).
