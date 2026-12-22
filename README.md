# LammeCAD

[![CI](https://github.com/Likeadd/LammeCAD/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/Likeadd/LammeCAD/actions/workflows/ci.yml)
[![Licence : propriétaire](https://img.shields.io/badge/licence-propri%C3%A9taire-red)](LICENSE)

**Logiciel Windows de CAO électrique** pour dessiner des schémas, repérer, câbler, implanter des armoires et produire le dossier complet d'une installation.

Tout est recréé à partir des normes publiques (IEC 60617 / NF EN 60617, ANSI/NEMA, JIC) : aucun symbole, format ni texte propriétaire n'est repris.

![LammeCAD, thème clair : bibliothèque de symboles, folio et propriétés](docs/images/lammecad-clair.png)

![LammeCAD, thème sombre : explorateur de projet, historique, résultats de vérification et aperçu du symbole](docs/images/lammecad-sombre.png)

## Fonctions principales

| Domaine | Ce que fait LammeCAD |
|---|---|
| **Schémas** | Folios multifilaires et unifilaires, cartouches personnalisables, renvois croisés, fils, câbles, textes, calques |
| **Symboles** | Plus de 600 symboles IEC et ANSI, éditeur de symboles, bases de symboles par projet |
| **Potentiels** | Calcul automatique des équipotentielles, tensions nommées, contrôle des conflits |
| **Repérage** | Repères IEC 81346 (fonction, localisation, produit), numérotation automatique des fils et des bornes |
| **Bornes et câbles** | Borniers avec accessoires automatiques, câbles blindés ou torsadés, affectation des conducteurs, connecteurs |
| **Automates** | Cartes d'E/S, adressage, assistant d'E/S, folios générés |
| **Armoire** | Implantation 2D des appareils, rails, goulottes, taux de remplissage |
| **Calculs** | Bilan de puissance, sections et chutes de tension (tables marquées « à valider ») |
| **Rapports** | 16 modèles : nomenclature, liste d'achat, câbles, borniers, câblage, étiquettes… |
| **Vérification** | Règles d'intégrité (broches non connectées, repères en double, tensions incompatibles…) |
| **Dossier** | Impression PDF, signataires par folio, documents joints, révisions |
| **Traduction** | Glossaire CSV (fr, en, de, es) et choix de la langue de sortie |
| **Échanges** | Import et export DXF et DWG, import Excel et projets SEE Electrical Expert (`.seexpprj`), export de tableaux et de PDF |
| **Macros** | Bibliothèque de macros, occurrences mises à jour en un clic |

L'interface existe en français et en anglais. La documentation utilisateur existe en français, anglais, allemand et espagnol.

Exemple de symboles de commande IEC dessinés par LammeCAD :

![Planche de symboles de commande IEC](docs/qc/ctrl_a.png)

## Installation

Téléchargez la dernière version dans les [Releases](https://github.com/Likeadd/LammeCAD/releases) : installateur, exécutable autonome ou zip portable pour Windows x64.

## Compiler depuis les sources

Prérequis : Windows 10 ou plus récent, et le SDK .NET 8 ou plus récent.

```powershell
dotnet build LammeCAD.slnx -warnaserror
dotnet test  LammeCAD.slnx
dotnet run --project src/LammeCAD.UI
```

## Architecture

Application WPF / .NET 8 en architecture propre : les dépendances ne vont que vers le bas.

| Projet | Rôle |
|---|---|
| `LammeCAD.Domain` | Entités immuables, géométrie, moteur de potentiels, règles métier (aucune dépendance) |
| `LammeCAD.Application` | Document, transactions, annuler/rétablir, commandes, outils |
| `LammeCAD.Infrastructure` | Fichiers projet SQLite (`.vcad`, `.vlib`), import et export |
| `LammeCAD.Rendering` | Rendu SkiaSharp, testable sans écran |
| `LammeCAD.UI` | Interface WPF (MVVM, AvalonDock) |
| `LammeCAD.Cli` | Outils en ligne de commande (vérification, export) |

Chaque modification du projet passe par une transaction, ce qui rend l'annulation exacte. Les fichiers projet sont écrits de façon atomique et contrôlés à l'ouverture.

Plus de 5 000 tests automatisés couvrent le domaine, l'application, l'infrastructure, le rendu et l'interface.

## Documentation

- [Guide utilisateur (français)](docs/user/fr/index.md) · [English](docs/user/en/index.md) · [Deutsch](docs/user/de/index.md) · [Español](docs/user/es/index.md)
- [Prise en main](docs/user/fr/prise-en-main.md)
- [Raccourcis clavier](docs/user/fr/raccourcis.md)
- [Limites connues](docs/user/fr/limites.md)
- [Décisions d'architecture (ADR)](docs/adr)
- [Avancement](docs/PROGRESS.md)

## Avertissement

Les tables normatives (sections, chutes de tension, protections) sont fournies à titre indicatif. Elles doivent être validées par un électricien ou un bureau d'études avant tout usage réel.

## Licence

Logiciel propriétaire, tous droits réservés : voir [LICENSE](LICENSE). Toute copie, modification ou redistribution est interdite sans autorisation écrite.

Les composants tiers restent soumis à leurs propres licences : voir [Licences des composants tiers](docs/user/fr/licences.md).
