# Revue [CRITIQUE] — P16 / L6-a (modèle d'apparence, ui.json versionné, folio personnalisable, noir et blanc)

Commit relu : `5e80c8d`. Référentiel : spec 17 (§ 2 A1-A10, § 3, § 6, § 8 L6-a, § 12), ADR-0020, ADR-0013, CLAUDE.md.
Relecteur indépendant (n'a pas écrit le lot). Aucun code modifié.

## Synthèse

| Sévérité | Nombre |
|---|---|
| Bloquant | 0 |
| Majeur | 1 |
| Mineur | 9 |

Tests exécutés (ciblés, build partiel) : `LammeCAD.Application.Tests` filtre `Appearance` : 65/65 ; `LammeCAD.UI.Tests` filtres `AppearancePersistenceTests|FolioAppearanceTests|ThemeTests` : 66/66.
Sonde hors dépôt (console liée aux DLL compilées, dossier scratchpad) : scénarios ci-dessous reproduits, sorties citées.

## Majeur

### M1 — A5 contournable : une surcharge validée dans un mode devient invisible dans un autre (bascule de mode, contraste élevé, ui.json)
- `src/LammeCAD.UI/ViewModels/MainViewModel.Appearance.cs:88` : le contrôle de contraste n'évalue la candidate que pour le mode effectif courant (`_activeMode`).
- `src/LammeCAD.UI/ViewModels/MainViewModel.Appearance.cs:45-46` (`SetInterfaceMode`, aussi utilisé par `view.theme.toggle`) : aucun contrôle ; les surcharges du folio « suivre l'interface » sont conservées et appliquées à la nouvelle base.
- `src/LammeCAD.Application/Appearance/AppearanceComposer.cs:17-19` : en contraste élevé « suivre », les surcharges sont ignorées, donc toute couleur passe le contrôle (aucun refus possible) puis s'applique au retour en clair/sombre.
- `src/LammeCAD.UI/UiSettings.cs:199` : un `ui.json` v1 est seulement `Validated()` (bornes), jamais soumis à A5.

Scénarios reproduits :
1. Interface claire, `appearance.folio.color wire #000000` (choix naturel : fils noirs) puis `ink #000000` → acceptés (21:1). Ctrl+Maj+T → sombre : papier `#0B0B0B`, sonde : `ink/paper=1.07, wire/paper=1.07` → schéma invisible, aucun refus ni avertissement.
2. Interface contraste élevé, `appearance.folio.color ink #FFFFFF` → accepté sans message (sonde : 0 refus en HC) ; retour au clair → encre blanche sur papier blanc (1 refus si évalué en clair).
3. `ui.json` édité ou issu d'une version boguée : `{"AppearanceVersion":1,"Appearance":{"Folio":{"Overrides":{"Ink":"#FFFFFF","Wire":"#FFFFFF"}}}}` → chargé tel quel, dessin invisible dès le démarrage.

Correction proposée :
- Filet de sécurité pur dans `AppearanceComposer.Folio` : après application des surcharges, toute surcharge d'`Ink`/`Wire`/`Paper` qui donne < 1,5:1 est ignorée (retour à la base pour ce rôle) — déterministe (A9), couvre bascule de mode, mode système qui change, ui.json.
- Dans `SetFolioColor`, si `Source == FollowInterface`, évaluer la candidate pour chaque mode résolu où les surcharges s'appliquent (Light, Dark, Monochrome) et refuser si l'un est < 1,5:1 (avertir sinon, en nommant le mode).
- Tests : (a) wire/ink `#000000` en clair puis bascule sombre → palette lisible ; (b) saisie en HC refusée si invisible dans un autre mode ; (c) ui.json à encre invisible → encre de la base.

## Mineurs

### m1 — Un seul champ illisible fait perdre tout l'objet Appearance v1
`src/LammeCAD.Application/Appearance/AppearanceComposer.cs` (`AppearanceJson.TryRead`, l. 65-79) + `src/LammeCAD.UI/UiSettings.cs:199`. Sonde : `{"Interface":{"Mode":"Dark","FontSize":14},"Folio":{"Overrides":{"Wire":"#FF0000","Ink":"#12345"}}}` sans `Theme` → mode **Light**, taille 12, fil perdu. La spec § 3 dit « valeur hors bornes ramenée au défaut » (par champ). Correction : convertisseur `RgbColor?` tolérant (couleur illisible → `null` = défaut du rôle) et énumérations tolérantes, de sorte que seul le champ fautif retombe au défaut.

### m2 — Réinitialisation complète de ui.json (langue, espace de travail, objet futur perdus) sur des écarts de type plausibles d'une version future
`src/LammeCAD.UI/UiSettings.cs:135`, `:170`, `:224`. Sonde : `"Theme":"Sepia"` (une version future ajoute un mode, comme ce lot a ajouté Monochrome), `"AppearanceVersion":"2"`, `1.0`, `99999999999`, ou objet `Appearance` de profondeur > 64 → `JsonException` → `new UiSettings()` : `Language` perdu, et la sauvegarde suivante écrase l'objet de version future (contraire à D3). Correction : lire `Theme` et `AppearanceVersion` de façon tolérante (`JsonElement` ou convertisseur → `null` si inconnu) ; consigner dans ADR-0020 la règle « `Theme` n'écrit qu'une valeur connue des versions antérieures ».

### m3 — Lecture JSON des énumérations trop permissive et incohérente avec les ids
`src/LammeCAD.Application/Appearance/AppearanceComposer.cs:59` (`JsonStringEnumConverter` par défaut) : entiers acceptés (`"Mode":4` → Monochrome), listes de drapeaux acceptées (`"Mode":"Dark, HighContrast"` → **System**, sonde), casse ignorée ; à l'inverse `PresetId` est sensible à la casse (`"Dark"` → « suivre » silencieusement, `FolioPresets.Find`). Sans gravité pour ui.json (bornage), mais **L6-c ne doit pas réutiliser `AppearanceJson`** (spec § 5 : casse exacte, refus intégral). Correction : `new JsonStringEnumConverter(allowIntegerValues: false)` + rejet des valeurs composées ; documenter.

### m4 — Écart non documenté : miroir `Theme = "Light"` pour Monochrome
`src/LammeCAD.UI/UiSettings.cs:205`. La spec A2/§ 3 dit « `Theme` = `Interface.Mode` en miroir ». L'écart est justifié (un build antérieur lirait `"Monochrome"` comme JSON invalide et perdrait tout ui.json) et testé (`AppearancePersistenceTests.Monochrome_is_mirrored_as_Light...`), mais n'apparaît ni dans la spec, ni dans ADR-0020, ni dans PROGRESS.md. Correction : une ligne dans ADR-0020 § 4 / spec § 3.

### m5 — Noir et blanc incomplet hors du dictionnaire provisoire (accent bleu AvalonDock)
`src/LammeCAD.UI/MainWindow.xaml.cs:195` : `Dock.Theme = IsDark ? Vs2013Dark : Vs2013Light` → en Monochrome, onglets/titres actifs AvalonDock bleus, contraire à D4 (« accent forcé noir »). PROGRESS.md signale `Monochrome.xaml` provisoire mais pas cet écart. Correction : le mentionner dans PROGRESS.md comme reporté à L6-b/L6-e (VoltDockTheme), « non vu à l'écran ».

### m6 — Rôle `muted` (texte discret) jamais contrôlé
`src/LammeCAD.Application/Appearance/AppearanceComposer.cs:44-48` et `MainViewModel.Appearance.cs:98` : `appearance.folio.color muted #FFFFFF` sur papier blanc → accepté sans avertissement alors qu'il s'agit de texte. Correction : `Check("muted/paper", p.Muted, 3, false)` (avertissement seulement).

### m7 — Refus attribué au mauvais rôle quand la palette est déjà invalide
`MainViewModel.Appearance.cs:89` : après M1 (encre invisible), `appearance.folio.color wire #FF0000` est refusé avec le message `ink/paper` ; l'utilisateur ne comprend pas. Disparaît avec le filet de M1 ; sinon ne refuser que si la paire touchée par le rôle modifié (toutes pour `paper`) passe sous 1,5.

### m8 — Commande sans effet = réécriture et perte de l'objet futur
`MainViewModel.Appearance.cs:30-35` : `appearance.folio.set follow` alors que le folio suit déjà, ou `appearance.interface.set` sur le mode courant, réécrit ui.json en v1 et efface l'objet `Appearance` de version future (D3 : « tant que l'utilisateur ne change rien »). Correction : si `settings.Validated() == _appearance`, journaliser et ne rien écrire.

### m9 — Tests : tautologie et trous
- `tests/LammeCAD.UI.Tests/FolioAppearanceTests.cs:40-44` : le cas `Monochrome` de `A1_default_appearance...` est tautologique (`AppThemes.For(Monochrome)` est défini par `ToTheme(FolioPresets.MonoBlackOnWhite)`, `ThemeSupport.cs:62`). Comparer aux valeurs littérales de la spec.
- `FolioAppearanceTests.cs:309` (A3) : PDF et DXF seulement ; l'aperçu de plan d'implantation (`MainViewModel.Layout.cs:317`) et l'impression ne sont pas couverts ; la spec cite « PDF + PNG » (aucun export PNG d'UI n'existe : l'écrire dans PROGRESS ou couvrir l'aperçu d'implantation).
- Aucun test de M1 (surcharge + bascule de mode / HC / ui.json).
- A2/A9 : générateurs `System.Random` au lieu de FsCheck (écart mineur, à consigner).

## Vérifié conforme
- A1 : `Rendering.Theme` non modifié ; aucune référence PNG existante touchée par le commit ; égalité record Light/Dark/HC et 11 couleurs XAML = `InterfacePalettes`.
- `ThemeMode` déplacé : mêmes noms, convertisseur chaîne conservé, `Monochrome` ajouté en fin ; cycle `view.theme.toggle` inchangé (Monochrome → Light), testé.
- `IsDark` par luminance : identique à l'ancien `!= Light` pour les 3 modes existants, faux en Monochrome.
- `RgbColor.TryParse` : refuse `#RGB`, `#RRGGBBAA`, espaces internes, chiffres non ASCII ; casse libre ; `ToString` en majuscules.
- Version future conservée sur sauvegarde d'une autre préférence (sonde : objet inconnu intact après `ShowGrid=false; Save`).
- A4 (aucun `ChangeSet`, révision, Ctrl+Z, `.vcad` sans apparence) et A10 (clé de cache, `RaiseRedraw` sur tous les folios, aperçu de symbole via `ThemeChanged`) testés.
- Écriture atomique (temporaire unique + remplacement), limite 1 Mio, exceptions de lecture élargies.
- Palettes intégrées : C1 vérifié (noir sur blanc : grille 3,36, accent 5,10, discret 7,00 ; blanc sur noir : grille 4,12, accent 8,03).
- Clés fr/en présentes pour toutes les chaînes utilisées par les commandes.

## Traité / non traité (correctif `fix(p16)`)

- Traités, test d'abord (vu échouer) : M1, m1, m2, m3, m6, m7, m8, m9 (A1 Monochrome en littéraux, FsCheck pour A2/A9/ui.json, M1 couvert).
- Documentés : m4 (miroir `Theme = Light`, ADR-0020 § 4), m5 (accent AvalonDock bleu en noir et blanc, reporté L6-e, PROGRESS).
- M1 : le filet est dans `AppearanceComposer.FolioSafe` (utilisé par le rendu) ; `Folio` reste sans filet car `ThemeFileCodec` (L6-c, non modifié) l'utilise pour son refus A5.
- Non traités : m9 partiel (aperçu d'implantation et impression hors A3 ; `ContrastTests` et `ThemeFileCodecTests` gardent `System.Random`).
