# Spec 19 — Interface épurée « Rail + dock » (P18)

Maquette validée par l'utilisateur : proposition **B · Rail + dock flottant** (canevas « LammeCAD — Propositions d'interface »).
Objectif : un logiciel très simple au premier abord, qui garde les commandes de base de SEE Electrical (Symbole, Fil, Câble, Renvoi, Texte, Repérage, Bornier, Nomenclature, Vérification) et reste entièrement personnalisable.

## Contraintes (non négociables)
- Ne pas toucher au moteur (Domain, potentiels, raccordement, repérage, Transaction/undo), ni au format `.vcad`.
- Aucune commande supprimée : tout ce qui sort de l'écran reste accessible par Ctrl+K, le menu « ≡ » et les raccourcis existants.
- Réutiliser les identifiants de commande et raccourcis **existants** du registre (ne pas en inventer ; le libellé de raccourci affiché vient du registre).
- Jetons `Volt.*` en DynamicResource uniquement (thèmes sombre/clair/mono/contraste élevé doivent marcher ; `ThemeAudit` vert).
- Interface en français + clés i18n anglaises comme le reste.
- Aucun élément graphique propriétaire de SEE Electrical.
- La disposition actuelle reste disponible : préréglage « Classique » (les 4 préréglages P17 sont conservés).

## Mise en page (préréglage par défaut « Épuré »)
```
┌ Barre supérieure 44 px ──────────────────────────────────────────────────────┐
│ ⚡ Projet / Folio · ●  [ Que voulez-vous faire ?  Ctrl K ]  ↶ ↷  ⚙  ≡       │
├────┬──────────────┬──────────────────────────────────────────────────────────┤
│Rail│ Panneau      │  Espace CAO (onglets de folios discrets en haut)         │
│64px│ volant 248px │        [mini-barre contextuelle près de la sélection]    │
│    │ (optionnel)  │                                    ┌ Propriétés ┐        │
│    │              │                                    │ carte      │        │
│    │              │  X/Y · zoom · grille     [ dock d'outils ]  └────────────┘│
└────┴──────────────┴──────────────────────────────────────────────────────────┘
```
- Plus de deuxième rangée de domaines, plus de barre d'état séparée par défaut (ses infos passent en surimpression bas-gauche du canevas ; la barre d'état reste affichable via le menu Affichage).
- Panneaux arrondis 12 px, écart 8 px, pas de bordure visible entre zones (séparation par la couleur de fond : `Volt.Bg` / `Volt.Panel` / `Volt.Surface`), ombres douces pour les éléments flottants.

### 1. Barre supérieure
Logo · nom du projet / folio actif (cliquable → renommer) · pastille d'état d'enregistrement (vert = enregistré, orange = modifié) · champ de recherche central qui ouvre la palette Ctrl+K existante · Annuler / Rétablir · Apparence (⚙) · menu « ≡ » contenant le menu classique complet (Fichier, Édition, Affichage… actuel). Hauteur 44 px, une seule rangée, aucun débordement à 1 366 px.

### 2. Rail d'espaces de travail (gauche, 64 px)
Boutons icône + libellé court (10 px) : Projet, Symboles, Bornes, Câbles, Automates, Implantation, Rapports, Contrôle. Clic → ouvre le panneau volant de cet espace ; re-clic sur l'actif → ferme. Échap dans le panneau → ferme. État (espace ouvert ou fermé) mémorisé.

### 3. Panneau volant (248 px, à droite du rail, pousse le canevas — ne le recouvre pas)
Titre + bouton fermer ; grille 2 colonnes de tuiles d'outils (icône + libellé, 64 px de haut) ; puis la liste propre à l'espace, en réutilisant les vues/VM existants :
| Espace | Tuiles (commandes existantes) | Liste |
|---|---|---|
| Projet | Nouveau folio, Calques, Cartouche, Importer (assistant) | Arbre des folios (explorateur, vue Folios) |
| Symboles | — | Bibliothèque (LibraryPanel : recherche, favoris, récents, glisser) |
| Bornes | Nouveau bornier, Générer, Liste des bornes | Borniers (vue Bornes de l'explorateur) |
| Câbles | Nouveau câble, Affecter, Liste des câbles | Câbles |
| Automates | Carte E/S, Adressage, Table E/S | Automates |
| Implantation | commandes d'implantation existantes | — |
| Rapports | Nomenclature, Liste des fils, Sommaire, Export PDF | — |
| Contrôle | Vérifier, Anomalies | Centre de diagnostic (DiagnosticsPanel) |
Une tuile dont la commande n'existe pas n'est pas affichée (pas de bouton mort).

### 4. Dock d'outils flottant (bas-centre du canevas)
Par défaut : Sélection, Symbole, Fil, Câble, Renvoi, Texte, Repérer — chaque bouton : icône + raccourci en petit, infobulle « Nom (raccourci) », outil actif surligné couleur d'accent. Bouton « + » : menu pour ajouter/retirer des commandes du dock (toute commande du registre ayant une icône) ; ordre et contenu persistés dans les préférences utilisateur ; « Réinitialiser ». Masquable (Affichage).

### 5. Mini-barre contextuelle
La barre contextuelle P17 (ContextToolbar/ContextToolbarCatalog) devient flottante, positionnée au-dessus de la sélection (en coordonnées écran, recalée dans le canevas si elle sortirait), masquée sans sélection et pendant un glisser/zoom.

### 6. Carte de propriétés flottante
En haut à droite du canevas, apparaît quand la sélection n'est pas vide : en-tête (repère + type), 3 à 5 champs essentiels (repère, fonction, référence article… selon le type, issus de l'InspectorViewModel existant), lien « Toutes les propriétés (n) › » qui ouvre l'inspecteur complet (panneau ancrable existant). Disparaît sans sélection. Épinglable (reste ouvert). Ne vole jamais le focus du canevas.

### 7. Surimpression bas-gauche
X/Y (mm), zoom, grille, accrochage — texte `Volt.TextMuted`, cliquable pour les réglages existants.

## Personnalisation
- Affichage › « Interface » : Épurée (défaut) / Classique ; afficher dock, carte de propriétés, mini-barre, barre d'état, libellés du rail.
- Les panneaux AvalonDock restent disponibles (Affichage › Panneaux) et les dispositions personnalisées P17 continuent de marcher.
- Projet existant / préférences P17 existantes : premier lancement → Épuré, sans perte des dispositions enregistrées.

## Tests attendus
- VM : rail (ouvrir/fermer/basculer, mémorisation), dock (ajout/retrait/ordre/persistance/réinitialisation, raccourcis issus du registre), carte (visible ssi sélection, champs selon type), tuiles absentes si commande absente.
- UI (vraie MainWindow) : barre supérieure sans débordement à 1 366 px, 4 thèmes lisibles (ThemeAudit), les 14 scénarios P17 toujours verts, préréglage Classique restaure l'ancienne disposition.
- Rendu : capture PNG 1920×1080 sombre et clair dans `artifacts/ui-shots/` (`epure-*.png`).
