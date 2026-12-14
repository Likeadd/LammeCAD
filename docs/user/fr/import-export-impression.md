# Import, export et impression

## Import

- **Importer des données** (`file.import.data`, fait) : équipements, bornes, câbles et articles, depuis CSV ou Excel. Les fichiers sont traités comme non fiables.
- L'import se fait en deux temps : aperçu exact des messages et des actions, puis application.
- Politique « tout ou rien » : l'import est appliqué entièrement ou pas du tout.
- L'application forme une seule étape d'annulation.
- **Importer un dessin DXF** (`file.import.dxf`, partiel) : DXF ASCII seulement (toutes versions). Le dessin devient de la géométrie inerte (lignes, polylignes, cercles, arcs, ellipses, textes, blocs développés) sur des calques LammeCAD, dans un nouveau folio ou un folio existant, ajusté à la feuille ou à l'échelle choisie ; jamais de fil, de symbole ni de composant. L'aperçu donne les compteurs, les unités détectées et les éléments ignorés par type (SPLINE, HATCH, SOLID, cotes, espace papier). Un fichier hors des bornes de sécurité (taille, nombre d'entités, imbrication de blocs) est refusé en entier. Une seule étape d'annulation.
- **Importer un projet SEE Electrical Expert** (`file.import.assistant`, partiel) : choisissez votre fichier `.seexpprj`. Un nouveau projet est créé avec les folios, repères, numéros de fil, renvois, bornes, câbles, voies d'automate, références de matériel (toutes celles d'un équipement) et révisions. Les champs du cartouche (désignation, client, affaire, adresse du site, société) remplissent les informations du projet ; les liaisons réseau et fibre optique reçoivent leur classe de fil. Sont aussi repris : les signataires et dates de chaque folio (l'émetteur SEE devient l'approbateur, à vérifier), les tensions nommées des potentiels, les butées d'arrêt des borniers quand leur code d'article est connu, les câbles blindés ou torsadés et les textes traduits dans d'autres langues (glossaire de traduction). Les schémas sont redessinés avec les symboles de LammeCAD ; un équipement sans équivalent reçoit un dessin simplifié dont les raccordements sont exacts. Le rapport liste tout ce qui diffère : lisez-le avant de créer le projet. Les images posées sur les folios (photo ou plan de l'armoire, par exemple) sont reprises, sans déformation ; vérifiez leur position. Un folio d'implantation sans appareil implanté est repris avec ses textes, traits et images ; des appareils implantés dans SEE sont repris comme symboles du folio, l'armoire et les rails sont à refaire dans LammeCAD. Une image posée sur un folio se déplace, se supprime et s'imprime comme les autres éléments ; elle ne se copie pas et ne pivote pas. Non repris : dessins des symboles et des cartouches de SEE, listes générées (à régénérer). Fermez le projet dans SEE avant l'import. Correspondances à valider par un électricien.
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
- Logo et révisions : voir « Logo et révisions du cartouche » ci-dessous. Éditeur graphique de cartouche et images multiples : voir « Éditeur de cartouche et images du projet » ci-dessous. Non disponible : impression XPS.

## Logo et révisions du cartouche

- **Logo** : `titleblock.logo.set` (menu Insertion) enregistre une image PNG ou JPEG (2 Mio et 8192 px au plus) **dans le projet** ; `titleblock.logo.remove` la retire. Le logo s'affiche dans le cartouche intégré `full` (choisi par `titleblock.settings` ou `titleblock.insert`) et dans tout cartouche importé qui contient une cellule image (champ « image.logo »). Il figure à l'écran, au PDF et à l'impression ; le DXF reçoit un cadre vide et le texte « logo ».
- **Nouvelle révision** : `titleblock.revision.new` ajoute une ligne (indice A, B, C…, date `aaaa-mm-jj`, auteur, description). Option « Reporter l'indice sur les folios modifiés » : seuls les folios dont le contenu a changé depuis la révision précédente prennent le nouvel indice (tous la première fois). Le cartouche `full` montre l'indice du folio et les 3 dernières révisions ; les champs `revision.N.index|date|author|description` (N = 1 à 6) sont disponibles pour un cartouche importé.
- Tout est annulable en une étape (Ctrl+Z).

## Éditeur de cartouche et images du projet

- **Ouvrir** : `titleblock.design` (menu Insertion, « Éditeur de cartouche… »). On choisit un cartouche du projet (modifié en place, son identifiant ne change pas), un cartouche intégré (**copié** sous un nouvel identifiant, par exemple `extended-perso` : l'intégré n'est jamais modifié) ou un cartouche vierge.
- **Dessiner** : outils Sélection, Libellé, Champ, Image, Ligne et Cadre. Tout s'accroche à la grille de 1 mm et reste dans le cadre du cartouche. Sélection : clic ; déplacer : glisser ; redimensionner : poignées aux extrémités d'une ligne et aux coins d'une image ; flèches : 1 mm (Maj : 5 mm) ; Suppr : supprimer ; Échap : abandonner un glissement ; molette : zoom ; bouton du milieu (ou Espace + glisser) : panoramique. Un glissement compte pour une seule étape d'annulation.
- **Propriétés** d'une cellule : libellé, champ (liste des champs avec la **valeur réelle** du projet : projet, folio, saisies du cartouche, révisions, variables, images), hauteur du texte, gras, alignement, longueur maximale, position ou cadre de l'image. Le cartouche a aussi sa largeur, sa hauteur, ses distances aux bords du folio, son identifiant (minuscules, chiffres et « - » ; fixé une fois enregistré) et son nom. Les valeurs invalides sont listées sous les propriétés et bloquent l'enregistrement.
- **Annuler / Rétablir** (boutons, Ctrl+Z / Ctrl+Y dans l'aperçu) : historique propre à l'éditeur, indépendant de celui du projet tant que rien n'est enregistré.
- **Enregistrer** : le cartouche devient une définition embarquée dans le projet (une étape d'annulation du projet) ; il s'affecte ensuite avec `titleblock.insert` ou `titleblock.settings`. **Exporter (.vtb)** produit le fichier d'échange, après la même validation que l'import. Fermer avec des modifications non enregistrées demande confirmation.
- **Images multiples** : `titleblock.images` (« Images du projet… ») gère jusqu'à 8 images (logo client, logo société, certification…) : ajouter, renommer, remplacer, supprimer (refusé tant qu'une cellule ou le logo du projet l'utilise ; les cartouches concernés sont listés). Une cellule image désigne son image par le champ « image.<nom> » ; le nom comporte 1 à 32 lettres, chiffres ou « _ » et est unique ; « image.logo » reste le logo du projet (`titleblock.logo.set`). Renommer une image met à jour les cellules des cartouches du projet ; remplacer garde le nom, donc les cellules suivent. Une cellule dont l'image n'existe pas reste vide (cadre en pointillés dans l'éditeur). Commandes : `titleblock.image.add`, `titleblock.image.rename`, `titleblock.image.replace`, `titleblock.image.remove`.
- Limites : un seul élément sélectionné à la fois, pas de copier/coller de cellules, pas de rotation de texte ; une cellule de texte se redimensionne par la hauteur de son texte. La fenêtre n'a pas été vérifiée à l'écran sur une session interactive.

## Signataires, documents joints et traduction

- **Signataires** (`folio.signatures`, `titleblock.signatures`) : dessiné, vérifié et approuvé par, avec leurs dates. Les valeurs du projet s'appliquent à tous les folios ; un folio peut les remplacer. Champs de cartouche : titleblock.drawnBy, titleblock.drawnDate, titleblock.checkedBy, titleblock.checkedDate, titleblock.approvedBy, titleblock.approvedDate.
- **Documents joints** (`file.attachment.add`, `file.attachment.export`, `file.attachment.remove`) : notices, PV ou plans fournisseurs enregistrés dans le fichier projet (12 Mo par fichier, 96 Mo et 32 fichiers au total). LammeCAD ne les ouvre pas ; il les conserve et les réenregistre. Ils ne sont pas ajoutés au PDF du dossier.
- **Traduction** (`file.translation.export`, `file.translation.import`, `file.translation.language`) : exportez les textes du projet (textes libres, titres de folio, description) en tableau CSV, complétez les colonnes fr, en, de, es, enregistrez-le en « CSV UTF-8 », puis réimportez-le. Les textes absents du projet sont signalés. Un tableau mal formé est refusé en entier. La langue de sortie traduit l'impression, le PDF et le DXF ; l'édition garde toujours le texte d'origine.
