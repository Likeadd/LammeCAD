# Implantation d'armoire

## Armoire

- **Placer une armoire** (`layout.panel.place`, fait), **Modifier l'armoire** (`layout.panel.edit`, fait) : aucune dimension par défaut ; le formulaire reprend les dimensions de la dernière armoire.
- **Supprimer l'armoire** (`layout.panel.delete`, fait) : supprime en cascade les éléments d'implantation, en une étape d'annulation.

## Éléments

- **Placer un composant en implantation** (`layout.component.place`, fait) : l'encombrement vient de l'article affecté (largeur × hauteur × profondeur en mm, saisis dans la fiche article de la base) ; sans dimension d'article, l'encombrement reste inconnu tant qu'il n'est pas saisi sur l'élément.
- **Ajouter un rail DIN** (`layout.rail.add`), **une goulotte** (`layout.duct.add`), **un accessoire** (`layout.accessory.add`) : fait.
- **Ajouter une cote** (`layout.dimension.add`, fait).
- **Pivoter un élément** (`layout.item.rotate`, quart de tour) et **Poser un élément sur un rail** (`layout.item.mount`) : fait. Un rail entraîne ses appareils lors d'un déplacement.
- **Supprimer un élément** (`layout.item.delete`, fait).
- L'accrochage se fait sur le rail, puis sur les bords, puis sur la grille de 5 mm.

## Contrôle et export

- **Contrôler l'implantation** (`layout.check`, fait) : contrôle géométrique **indicatif** (19 types d'anomalies). Aucune distance d'isolement normative n'est vérifiée.
- **Exporter la liste d'implantation** (`layout.export`, fait) : Excel, CSV, PDF et PNG avec plan.
- **Exporter le plan d'implantation** (`layout.export.dxf`, fait) : DXF.
- **Afficher ou masquer la grille d'implantation** (`layout.grid.toggle`, fait).
- **Liste « À placer »** : liste tous les objets du schéma non placés (appareils, borniers, automates, avec ou sans article ; la mention « sans article » le signale).

## Synchronisation avec le schéma

- **Synchroniser avec le schéma** (`layout.bom.sync`, fait) : l'implantation lit toujours le schéma en direct (repère, article, encombrement) ; la commande n'écrit rien. Elle écrit dans le journal l'état : objets à placer (avec et sans article), encombrements inconnus, éléments orphelins, puis ouvre la fenêtre « Implantation ».
- **Élément orphelin** : si un composant, un bornier ou un automate est supprimé du schéma, son élément d'implantation n'est **jamais supprimé en silence** : il reste dessiné (marqueur « ? », couleur d'anomalie) et signalé « Cible absente ». **Supprimer les éléments orphelins** (`layout.orphans.remove`, fait) les retire après confirmation, en une étape d'annulation.

## Disposition automatique

- **Disposition automatique de la plaque** (`layout.auto.arrange`, fait) : range les appareils « À placer » sur des rails de la plaque de montage. Le formulaire demande l'espacement, la section du rail (hauteur, profondeur : **aucune valeur par défaut**, reprise de la dernière disposition ou d'un rail déjà posé), une section de goulotte facultative (vide = sans goulotte), l'ordre (repère, ou lettre de fonction puis repère) et une zone facultative qui borne la disposition.
- Méthode : les rails horizontaux existants sont d'abord complétés ; le reste est rangé en rangées sous l'existant, chaque rangée avec un rail neuf centré sur l'axe des appareils, une goulotte avant la première rangée et après chacune ; une rangée pleine ouvre la suivante.
- Un **aperçu** (rapport) liste ce qui sera posé et ce qui n'a pas tenu avec la raison : encombrement inconnu (article absent du catalogue ou sans dimension), trop large ou trop haut pour la plaque, profondeur utile dépassée, plus de place. Après confirmation, tout est écrit en **une seule étape d'annulation** ; si rien ne peut être placé, rien n'est écrit.
- **Placer l'appareil sélectionné sur la plaque (un clic)** (`layout.component.autoplace`, fait) : applique la dernière disposition de la session à l'objet choisi dans « À placer » (sans dernière disposition, le formulaire s'ouvre).

## Générer l'implantation en un clic

- **Générer l'implantation** (`layout.generate`, bouton du même nom dans la fenêtre d'implantation, rubrique Équipement du menu Implantation, fait) : sans armoire, la pose d'armoire est d'abord demandée. Puis chaque plaque de montage reçoit les appareils « À placer » sur des **rails DIN TH35-7,5** créés selon la place nécessaire, avec une **goulotte avant la première rangée et après chacune**, et **une goulotte verticale de chaque côté** quand la plaque est vide. La **section des goulottes** dépend du nombre d'appareils (jusqu'à 8 : 40 × 40 ; 20 : 60 × 60 ; 40 : 80 × 80 ; au-delà : 100 × 80 mm, tableau indicatif à valider) ; si les fils du schéma remplissent trop une goulotte (seuil du « Remplissage des goulottes »), la plaque est recalculée avec la section suivante ; si tout ne tient pas, des goulottes plus petites puis sans goulottes latérales sont essayées, et le reste passe sur la plaque suivante. Boutons, voyants et IHM vont sur la porte. Un aperçu (appareils, rails, goulottes, non placés) est demandé avant d'écrire ; le tout, cotes comprises, est **une seule étape d'annulation**.
- **Coter le matériel** (`layout.dimension.auto`, fait) : pour chaque rangée, une chaîne de cotes au-dessus des appareils (bord gauche de la face, bord gauche de chaque appareil, bord droit du dernier, bord droit de la face) et, à droite de la vue, les axes des rails depuis le haut. Les intervalles trop petits pour être lus à l'échelle de la vue (moins de 4 mm sur le papier, par exemple des bornes jointives) sont cotés ensemble. Relancer la commande remplace les cotes automatiques précédentes ; les cotes ajoutées à la main sont gardées.
- Les cotes hors-tout de l'armoire sont placées à l'intérieur du cadre du folio.

## Zones

- **Créer une zone** (`layout.zone.create`, fait) : rectangle nommé (par exemple « Puissance ») sur une face. Une zone ne produit ni ligne de nomenclature ni chevauchement ; seul un dépassement de la face est signalé. On la sélectionne par sa bande de titre. Une zone peut borner la disposition automatique.

## Encombrement et graphisme

- Chaque appareil est dessiné à la **taille de la fiche article** (largeur, hauteur, profondeur), avec son repère dedans. Sans dimension d'article, l'encombrement est **inconnu** : marqueur pointillé « ? » avec le repère dessous, signalé « Dimension inconnue » ; aucune valeur n'est inventée.
- Un graphisme générique par famille (disjoncteur, contacteur, relais, bornier, alimentation, automate) est dessiné à partir de primitives simples ; la famille vient de la clé de vue de l'article, sinon des mots de sa famille ou de sa désignation. Il est indicatif et omis quand l'emprise est trop petite à l'échelle.

## Impression et PDF du folio d'implantation

- Une vue d'implantation posée sur un folio s'imprime et s'exporte en PDF avec ses cotes (cotes hors-tout et cotes saisies) et une **nomenclature d'implantation** (repère, type, article, encombrement) placée à droite des vues, dans la zone libre du cadre. Un tableau qui ne tient pas est tronqué par une ligne qui l'indique ; l'export de la liste d'implantation donne la liste complète.

## Plusieurs plaques et plusieurs portes

- Une armoire compte **1 à 16 plaques de montage** et **1 à 16 portes** (champs « Nombre de plaques de montage » et « Nombre de portes » du formulaire d'armoire). Toutes les plaques ont les dimensions de plaque de l'armoire, toutes les portes ses dimensions extérieures.
- Chaque élément, chaque vue et chaque cote porte l'**indice** de sa plaque ou de sa porte. Une vue d'implantation montre une seule plaque ou porte ; le titre de la vue la nomme (« Plaque 2 ») dès que l'armoire en compte plusieurs. **Afficher l'armoire sur le folio** (`layout.view.place`) crée une vue pour chaque plaque et chaque porte qui n'en a pas.
- Les contrôles (chevauchement, écart, marge, profondeur utile, rail) s'appliquent **plaque par plaque** : deux éléments à la même position sur deux plaques ne se chevauchent pas, et un rail d'une autre plaque ne porte pas l'appareil. Un élément qui désigne une plaque ou une porte absente est signalé « Élément invalide ». La liste d'implantation indique « Plaque 2 » ou « Porte 2 » quand l'armoire en compte plusieurs.
- On ne peut pas réduire le nombre de plaques ou de portes tant que celle qu'on retire porte un élément, une vue ou une cote : rien n'est supprimé en silence.
- **Fichiers existants** : un projet créé avant cette version se lit comme une armoire à une plaque et une porte ; aucun élément n'est modifié à l'ouverture. Le fichier n'écrit les nouveaux champs qu'à l'enregistrement suivant.

## Disposition automatique : rails verticaux et face avant

- Le formulaire de **disposition automatique** choisit la **face** (plaque de montage ou face avant), l'**indice** de la plaque ou de la porte, le **sens des rails** (horizontaux ou verticaux) et, avec une zone, de ne disposer que les **appareils affectés à la zone**.
- **Rails verticaux** : les appareils sont empilés le long de rails posés à la verticale, rangés en colonnes à la suite de l'existant ; les rails verticaux déjà posés sont complétés avant d'en créer. Même algorithme que les rails horizontaux (écarts, marges, profondeur utile, goulottes verticales).
- **Face avant** : les boutons, voyants et IHM (famille lue sur la clé de vue de l'article, sinon sur sa famille ou sa désignation) sont rangés en grille sur la porte choisie, sans rail ni goulotte ni contrôle de profondeur ; ceux qui ne tiennent pas sont listés avec la raison. Sans choix explicite des objets, la disposition de la plaque ne reprend plus ces appareils de face avant (ils attendent leur disposition de porte).

## Zones liées aux appareils

- L'appartenance à une zone est **affectée** (commande `layout.zone.assign` : sélectionner la zone et des appareils posés, ou un objet de la liste « À placer », puis lancer la commande ; la relancer retire les appareils déjà affectés) ou **calculée** (le centre de l'emprise d'un appareil posé est dans la zone). L'appartenance est l'union des deux ; l'affectation, qui peut viser un appareil pas encore posé, est stockée dans l'attribut « zone.members » de la zone (aucune migration).
- Utilisée comme **filtre** : « Seulement les appareils affectés à la zone » dans la disposition automatique place ces appareils dans la zone et laisse les autres.

## Remplissage des goulottes

- Le **taux de remplissage** de chaque goulotte est affiché sous elle dans la vue (rouge au-dessus du seuil), donné dans le journal par **Contrôler l'implantation** (`layout.check`) et signalé « Goulotte trop remplie » au-dessus du seuil.
- **Rattachement des fils** : pour chaque liaison entre deux appareils (ou borniers) posés sur la même plaque, un chemin orthogonal en L relie les centres d'emprise (deux variantes, celle qui traverse le plus de goulottes est retenue) ; le fil est compté dans **toutes les goulottes que ce chemin traverse**. Deux appareils alignés sans goulotte entre eux : fil non rattaché (compté dans le résumé). **Rattachement manuel** : sélectionner une goulotte puis **Fil → goulotte…** (`layout.duct.attach`), saisir le numéro de fil tel qu'affiché sur le schéma (le relancer avec le même numéro détache le fil). Un fil rattaché à au moins une goulotte de sa plaque ou porte emprunte **uniquement** celles-ci (le chemin en L ne s'applique plus à lui) ; un **fil sans numéro** se rattache par son identifiant de liaison « @… » (affiché entre parenthèses dans le journal de **Calculer la longueur des fils**, à saisir à la place du numéro). Le rattachement est stocké dans l'attribut « duct.wires » de la goulotte (aucune migration).
- Le taux de remplissage est aussi **imprimé et exporté en PDF** sous chaque goulotte, avec la même valeur qu'à l'écran.
- **Section du fil** : celle de la ligne de raccordement quand elle est connue (âme de câble) ; sinon la **section supposée** des réglages (1,5 mm² par défaut), signalée dans le journal (« dont N de section supposée »). Le **diamètre extérieur** vient de la table `assets/wires/conductor-outer-diameters.json` (champ `source`, mention « À VALIDER par un électricien/BE avant usage réel »). La section tabulée immédiatement supérieure est prise pour une section intermédiaire ; au-delà de la table, le fil est ignoré et compté « diamètre inconnu ».
- Taux = Σ π·d²/4 des fils / (hauteur × profondeur de la goulotte, parois ignorées). **Réglages du remplissage des goulottes** (`layout.ductfill.settings`) : seuil (70 % par défaut, valeur usuelle à valider) et section supposée, enregistrés dans les réglages du projet. **Aucun taux n'est présenté comme conforme à une norme** : calcul indicatif à valider par un électricien ou un bureau d'études.
- Les longueurs de fils estimées existent par ailleurs (`wire.length.calc`) : elles refusent deux extrémités sur deux plaques ou deux portes différentes. Quand le fil emprunte une goulotte (rattachement manuel ou chemin en L), la longueur suit le trajet extrémité → goulotte → extrémité (distances de Manhattan, + la réserve par extrémité) et la ligne du journal est marquée « estimée via N goulotte(s) » : valeur indicative, jamais inférieure au trajet direct.

## Changer un élément de plaque ou de porte

- **Changer de plaque/porte…** (`layout.item.sheet`) : sélectionner un ou plusieurs éléments de la vue, choisir la plaque ou la porte d'arrivée (de la même armoire, qui doit exister). La position en mm de face est conservée ; un rail entraîne les appareils posés dessus, un appareil laissé sans son rail est détaché. Une seule étape d'annulation ; les contrôles et les taux de remplissage sont recalculés (vérifier débordements et chevauchements sur la face d'arrivée). Les cotes ne sont pas déplacées.

## Armoire : plaques, côtés, perçage, thermique

- **Plaques de dimensions différentes** (`layout.plate.size`, **Taille plaque**) : la plaque 1 a les dimensions de l'armoire ; chaque plaque 2 à 16 peut recevoir sa largeur × hauteur (au plus celles de l'armoire). Contrôles, vue, disposition automatique et outil de placement utilisent la taille de la plaque concernée ; un élément qui dépasse d'une plaque plus petite est signalé « Hors de la face ». Stockage : attributs « plate.size.N » de l'armoire. Les portes gardent les dimensions de l'armoire.
- **Longueur de fil entre deux plaques/portes** : régler un **point de liaison** par plaque/porte (`layout.sheet.link`, **Point de liaison**) : position en mm de face d'une charnière ou d'un passe-câbles, plus une longueur de passage ajoutée (défaut 0). Un fil entre deux plaques/portes d'une même armoire passe par le point de liaison de chacune : longueur = distance de Manhattan appareil → point + passage + point → appareil + réserve par extrémité, marquée **estimée** (« estimée via le point de liaison »). Sans point réglé sur l'une des deux, la ligne reste « non calculable » : aucune valeur n'est inventée. Stockage : attributs « link.F.N » / « link.P.N » et « link.gap » de l'armoire. Valeurs saisies, sans source normative : à valider par un électricien/BE avant usage réel.
- **Vues de côté** (`layout.view.side`, **Vues de côté**) : pose sur le folio d'implantation les vues de gauche, de droite et de dessus (même échelle, côte à côte). Les profondeurs viennent des articles (ou des dimensions saisies) : plaque au fond, porte à l'avant ; vue de gauche : fond à gauche ; vue de droite : avant à gauche ; vue de dessus : fond en haut. Un élément dont la profondeur est inconnue **n'est pas dessiné** : il est repéré par « ? » et compté dans la légende. La position de la plaque dans l'armoire n'est pas connue : par défaut elle est alignée en haut à gauche (indiqué dans la légende) ; l'attribut « plate.offset » de l'armoire (« x;y » en mm) la décale. Les vues s'impriment et s'exportent en PDF comme les autres.
- **Perçage de porte** : la découpe de chaque appareil, bornier ou automate posé sur une porte est **lue sur l'article** (caractéristique « Perçage » ou « Découpe » : « 22,5 » ou « Ø22,5 mm » = ronde ; « 30 x 40 » ou « 92 × 138 mm » = rectangulaire), centrée sur l'emprise de l'appareil (hypothèse à valider). Caractéristique absente, illisible ou encombrement inconnu : ligne **signalée**, aucune valeur par défaut. **Plan de perçage** (`layout.view.drilling`) : une vue par porte avec les découpes à leur position et leurs dimensions, « ? » pour les appareils sans découpe connue. **Exporter perçage** (`layout.drilling.export`) : Excel, CSV ou PDF (plan en page 1), avec la source et l'avertissement en bandeau.
- **Estimation thermique simplifiée** (`layout.thermal`, `layout.thermal.settings`, `layout.thermal.export`) : **estimation non conforme, à valider par un électricien/BE avant usage réel** (ni IEC/TR 60890 ni IEC 61439-1 § 10.10). La **puissance dissipée** de chaque appareil est lue sur l'article (caractéristique « Puissance dissipée », « Pertes » ou « Dissipation », en W, multipliée par la quantité) et sommée par armoire ; un article sans valeur est signalé et la somme devient une borne inférieure (« ≥ »). L'**échauffement** n'est estimé que si l'utilisateur renseigne le coefficient d'échange **k** (W/(m²·K), à reprendre de la documentation du fabricant d'armoire, aucune valeur par défaut) et le mode de pose (au sol ou murale) : ΔT = P / (k × A), A = surface extérieure 2·(L·H + L·P + H·P) moins les faces qui n'échangent pas (dessous ; dessous et fond en pose murale), en régime établi et en convection naturelle, sans ventilation ni climatisation. Exemple calculé à la main : armoire 800 × 2 000 × 400 mm au sol, k = 5,5, P = 300 W : A = 5,12 m², ΔT = 300 / 28,16 = 10,65 K. Ordre de grandeur uniquement.
- **Ventilation et climatisation** (dans `layout.thermal.settings`) : renseignez en plus la température ambiante et la température intérieure maximale (°C). L'estimation thermique indique alors si la convection naturelle suffit, sinon le débit minimal d'un ventilateur filtrant (m³/h) et la puissance minimale d'un climatiseur (W). Bilan utilisé : chaleur évacuée par l'enveloppe Qe = k × A × (Tmax − Tamb) ; climatiseur ≥ P − Qe ; ventilateur ≥ 2,985 × (P − Qe) / (Tmax − Tamb), avec 2,985 = 3 600 / (1,2 × 1 005) pour de l'air vers 20 °C au niveau de la mer. Si l'air ambiant est plus chaud que le maximum intérieur, seule la climatisation est proposée. Exemple calculé à la main : P = 1 000 W, k × A = 11 W/K, 25 °C ambiants, 35 °C maximum : Qe = 110 W, climatiseur ≥ 890 W ou ventilateur ≥ 266 m³/h. Altitude, humidité et encrassement des filtres ne sont pas pris en compte : à valider par un électricien/BE.
- Les vues de côté et le plan de perçage sont enregistrés comme vues d'implantation avec le membre « projection » : **format de fichier v4** (un fichier v3 s'ouvre sans changement ; un fichier v4 est refusé par une version antérieure du logiciel).

## Panneau d'implantation

- Les commandes **Affecter à la zone**, **Remplissage goulottes…**, **Changer de plaque/porte…** et **Fil → goulotte…** ont leur bouton dans la fenêtre d'implantation, en plus du menu.
- Les commandes de la section « Armoire : plaques, côtés, perçage, thermique » ont aussi leur bouton.

## Limites

- Contrôle des distances d'isolement (`layout.clearance.check`) non disponible ; les contrôles restent géométriques sur des seuils saisis, **ni IEC 61439 ni distance d'isolement**.
- La disposition automatique ne fait aucun calcul thermique et n'optimise pas l'accessibilité.
- Reports P26 : dimensions propres des portes (seules les plaques en ont), vues de côté de plusieurs plaques en profondeur, cotes sur les vues de côté, rotation d'une découpe de porte, estimation thermique selon IEC/TR 60890 (constantes tabulées non reproduites), ventilation et climatisation.

## Portes, vues de côté et découpes

- **Taille porte** : une porte peut être plus petite que l'armoire (largeur × hauteur en mm). Sans saisie, elle garde la taille de l'armoire. Le contrôle de dépassement, le plan de perçage et les exports utilisent cette taille.
- **Vues de côté et de dessus** : chaque appareil reçoit une cote de profondeur et une cote de position (12 au plus par série ; au-delà, une légende le signale).
- **Rotation des découpes** : la découpe suit la rotation de l'appareil (à 90° et 270°, largeur et hauteur sont échangées). Une découpe qui dépasse de sa porte est signalée. Le plan de perçage exporté ajoute les colonnes « Rotation (°) », « Découpe posée (mm) » et « Dimensions porte (mm) ».
- **Position porte** : une porte plus petite que l'armoire se place dans la face avant (X depuis le bord gauche, Y depuis le bord haut de l'armoire, en mm, coin haut-gauche de la porte). Sans saisie, elle reste en haut à gauche (0 ; 0), comme avant. Une porte qui sortirait de l'armoire est refusée, y compris quand on l'agrandit ensuite. Les vues de dessus et de côté dessinent les appareils de chaque porte à sa place (deux portes côte à côte ne se superposent plus) ; la vue de face et le plan de perçage d'une porte placée portent la légende « Porte n en (x ; y) mm ». Le plan de perçage exporté ajoute « Position porte (mm) » et « Centre dans l'armoire (mm) ». La position est un réglage de l'armoire, retiré avec la porte quand on réduit le nombre de portes.
- **Chevauchement de portes** : deux portes placées (position ou taille propre) dont les rectangles se recouvrent sont signalées par le contrôle d'implantation (« Portes qui se chevauchent ») sans empêcher d'ouvrir le fichier ; **Taille porte** et **Position porte** refusent de créer un nouveau chevauchement, et les vues de côté et de dessus tracent le contour de chaque porte placée à sa position.
- **Décalage de découpe** : si l'article porte la caractéristique « Décalage découpe » (ou « Décalage perçage ») au format « dx;dy » en mm (X vers la droite, Y vers le bas, appareil non tourné), le centre de la découpe est décalé d'autant par rapport au centre de l'appareil et le décalage tourne avec l'appareil. Sans cette caractéristique, la découpe reste centrée. Une valeur illisible est signalée (découpe non placée), jamais ignorée. Valeur à reprendre de la fiche du constructeur et à faire valider.
