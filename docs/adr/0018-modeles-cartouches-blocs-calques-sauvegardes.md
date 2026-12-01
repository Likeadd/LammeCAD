# ADR-0018 — Modèles de projet, cartouches de projet, blocs, calques et sauvegardes

**Statut** : accepté · **Date** : 2026-11-21 · **Module** : fichier, insertion, affichage, environnement (F-01, F-13, F-14, F-17, F-20, F-21) · Lot : P14 · Spec : `docs/specs/15-projet-cartouche-blocs-calques.md` · Amende ADR-0016 § 5 (calques) sans le contredire ; réutilise ADR-0003 (undo) et ADR-0017 § 1 (plans purs).

## Contexte
P14 ajoute des modèles de projet, des cartouches embarqués, une bibliothèque de blocs, des sauvegardes/espaces de travail et une table de calques. Les règles ci-dessous dépassent les ADR précédents. Les conventions normatives (formats de papier, étiquette de référentiel) sont **À VALIDER par un électricien/BE avant usage réel** ; aucune conformité n'est affirmée.

## Décision

### 1. Plans purs (rappel ADR-0017 § 1)
Toute écriture dans le document passe par un plan Domain calculé sur un instantané, portant `Revision` ; refus = aucun `ChangeSet` ; l'Application applique en **une** transaction nommée ; plan périmé (`Revision` ≠ courante) = `StalePlanException`, rien d'écrit ; plan identique à l'état = aucun `ChangeSet`.

### 2. Modèle de projet
Un modèle est un fichier `.vcadt` de **même schéma** que `.vcad` (méta `kind = template`, `template_name`, `template_description`), sans nouveau format ni migration. Écrit par `ProjectStore.WriteAtomic`, lu **uniquement** par `OpenReadOnly` (taille bornée avant ouverture, `integrity_check`). `Strip` retire toujours l'historique ; `keepFolioContent = false` ne garde que `ProjectInfo`, `Folio` et les types de définition (cartouche, calque) s'ils existent, par nom de type, sans dépendance de compilation. À l'instanciation, seuls `ProjectInfo.Id` et `Name` changent. Le document courant n'est jamais modifié ni marqué enregistré. Modèles intégrés (`iec-a3`, `ansi-b`) écrits en code, `Source` portée (ISO 216, ASME Y14.1), aucun contenu tiers.

### 3. Propriétés et réglages par défaut du projet
Aucun champ nouveau sur `ProjectInfo` : clés `project.*` et `defaults.folio.*` dans `Settings`. Seules ces clés sont écrites par le dialogue, les autres sont préservées. La validation s'applique à la **saisie** ; une valeur lue d'un fichier hors liste (`Standard`, `Language`) est conservée telle quelle (I16). `ProjectDefaults.NewFolio` : valeur absente ou illisible → défaut de `Folio`.

### 4. Cartouche (L4-b)
Gabarit personnalisé = entité `TitleBlockDefinition` **embarquée** dans le projet ; affectation et variables par folio dans `Folio.Properties` (le folio prime sur le projet). Résolution pure : folio, puis projet, puis `standard` ; identifiant inconnu → `Standard` (association tolérée, I8). Import = entrée non fiable (≤ 256 Kio, profondeur ≤ 16, `Validate` à l'import **et** au chargement).

### 5. Blocs (L4-c)
Bibliothèque **utilisateur** (fichiers `.vblock`), jamais dans le projet. Enveloppe `lammecad.block` autour du fragment ADR-0016, **une seule** validation de contenu (`ClipboardCodec.TryDecode`). Insertion = collage ADR-0016 § 5-6 : nouveaux équipements, repérage I3 dans la même transaction.

### 6. Fichiers (I13) et sauvegardes (L4-d)
Toute écriture = temporaire unique dans le même dossier puis remplacement ; échec = destination inchangée, temporaire supprimé. `SaveCopy` n'altère ni chemin, ni état « modifié », ni verrou, ni journal. Sauvegarde de secours : rotation limitée au motif du dossier `<nom>.backups`, suppression par chemin explicite ; restauration précédée d'une sauvegarde de l'état courant (réversible). Espaces de travail : XML AvalonDock, DTD interdite, taille bornée avant lecture, folios jamais créés ni fermés.

### 7. Calques (L4-e)
Une `LayerDefinition` par calque ; correspondance nom/`FolioEntity.Layer` ordinale insensible à la casse ; « 0 » indestructible ; `VC_` réservé. Masqué = écran et sorties, non pointable ; verrouillé = dessiné, non pointable. Couleur appliquée au dessin, aucune entité réécrite. **I15** : aucun effet électrique (potentiels, repérage, rapports, vérification lisent tout sans filtre de calque). `Rename` et `Delete` atomiques. Amende ADR-0016 § 5 : le collage conserve toujours les noms de calque d'origine ; seul un avertissement est ajouté si le calque cible est masqué ou verrouillé.

### 8. Compatibilité (I16)
Champs nouveaux optionnels à valeur par défaut, entités ajoutées par `JsonDerivedType`, `user_version` inchangé, un fichier P13 se relit à l'identique, images de référence inchangées octet pour octet.

## Conséquences
- Un modèle est un projet : toute évolution du schéma projet le couvre sans code supplémentaire.
- Les réglages par défaut dans `Settings` n'ajoutent pas de migration, mais sont des chaînes/valeurs faiblement typées : toute lecture tolère l'absence et l'illisible.
- Reportés (hors P14) : éditeur graphique de cartouche, macros, blocs dans le projet, calques par folio, gel de calque, sauvegarde automatique à chaque enregistrement.
