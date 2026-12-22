# ADR-0024 — Fichiers DWG et affichage par la carte graphique

**Statut** : accepté · **Date** : 2026-12-22 · Demande de l'utilisateur. Amende ADR-0012 § 1 (formats non documentés), ADR-0019 (import DXF sans bibliothèque) et la spec 11 (GPU hors périmètre). Complète ADR-0015.

## 1. DWG
1. **Bibliothèque : ACadSharp 3.8.67** (MIT, sans dépendance). Elle lit AC1014 à AC1032 et écrit AC1024. Les bibliothèques sous GPL ou sous licence commerciale sont écartées.
2. **Le DXF reste le seul format interne.** Un `.dwg` est converti en DXF ASCII, puis suit `DxfReader` : mêmes bornes, même aperçu, même rapport, géométrie inerte (I20). L'export relit le DXF R12 de `DxfExport` et l'écrit en DWG 2010.
3. **Lecture dans un processus à part.** Sur un fichier abîmé, la bibliothèque peut boucler et consommer plusieurs gigaoctets (mesuré : 11 Gio alloués en 38 s sur un fichier de 12 Ko muté). L'application se relance donc avec `--convert-dwg`, tas .NET plafonné à 1 Gio, arrêt après 30 s. Le projet ouvert ne risque rien.
4. **Pas de lecture partielle.** Au premier objet illisible, le fichier est refusé, avec le conseil de passer par le DXF : un dessin incomplet sans le dire serait pire.
5. **Défaut contourné** : ACadSharp 3.8.67 perd le centre des cercles et arcs d'un DXF R12. `DwgConverter.RestoreCenters` les reprend de notre lecture ; `DwgConverterTests` compare tout le dessin après aller-retour. À retirer si la bibliothèque est corrigée.

## 2. Carte graphique
1. **SkiaSharp reste en 2.88.9** : les images de référence ne changent pas. Son contrôle OpenGL n'existe pas pour WPF sous .NET 8 ; `GpuCanvasLayer` le remplace avec **OpenTK.GLWpfControl 4.3.6** (MIT).
2. **Une couche sous le canevas.** `FolioCanvas` garde souris, clavier et accessibilité ; il devient transparent. Le dessin (`PaintTo`) est le même des deux côtés.
3. **Même cache qu'en mémoire.** `FolioRasterCache` garde sa clé, ses décalages et ses aperçus ; seuls les pixels changent de place (`CachePixels`). Un test vérifie l'égalité pixel pour pixel des deux chemins, sur des surfaces en mémoire.
4. **Réglage désactivé par défaut** (Paramètres › Dessin), car aucune machine de test ne possède de carte graphique. Sans accélération matérielle, avec un pilote inadapté ou après une panne, la vue revient au dessin habituel et le réglage se coupe.

## Conséquences
- Paquets de plus livrés (ACadSharp, GLWpfControl, OpenTK, GLFW et `System.Runtime.CompilerServices.Unsafe`) : MIT et zlib, repris dans `THIRD-PARTY-NOTICES.txt`.
- Le gain de vitesse n'est pas mesuré sur une vraie carte graphique : à faire avant d'activer le réglage par défaut.
