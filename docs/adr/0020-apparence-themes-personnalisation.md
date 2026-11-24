# ADR-0020 — Apparence : modèle, persistance, jetons d'interface, fichiers de thème

**Statut** : accepté · **Date** : 2026-11-24 · Spec : `docs/specs/17-apparence-personnalisation.md` · Complète ADR-0013 (thèmes P11/L3) et ADR-0015 (clé du cache = thème).

## Contexte
Le thème actuel (`ThemeMode` UI, `AppThemes`, `Themes/*.xaml`) lie interface et canevas, pose les pinceaux du chrome en valeurs locales sur les seuls éléments existants et ne permet aucune personnalisation. Un défaut de bascule à chaud a été vu en session réelle sans être reproduit hors écran.

## Décisions
1. **Modèle pur dans Application** (`VoltCAD.Application.Appearance`) : `AppearanceSettings` = `InterfaceAppearance` + `FolioAppearance`, couleurs `RgbColor` opaques (`#RRGGBB`), sans WPF ni Skia. `ThemeMode` y est déplacé (mêmes noms et JSON) et reçoit `Monochrome`. Domain n'est pas concerné (préférence, pas règle métier).
2. **Thème d'interface et thème du folio indépendants** ; le folio « suit l'interface » par défaut. Conversion `FolioPalette` → `Rendering.Theme` en un seul point (UI). `Rendering.Theme` n'est pas modifié : défauts identiques record pour record, références d'images inchangées octet pour octet.
3. **Hors document** : jamais dans `.vcad`/`.vlib`, aucun `ChangeSet`, pas d'annulation. Impression et exports gardent leurs palettes fixes.
4. **Persistance** : `ui.json` reçoit `Appearance` + `AppearanceVersion` (1) ; migration depuis `Theme`/`DarkTheme` ; `Theme` réécrit en miroir pour les anciennes versions ; un objet de version future est conservé tel quel ; valeurs hors bornes ramenées au défaut, jamais d'exception.
5. **Jetons `Volt.*` en ressources d'application**, consommés uniquement par `DynamicResource` ; aucune valeur locale de pinceau dans le chrome (vérifié par `ThemeAudit`, aussi actif en Debug après chaque bascule). Mode `System` : écoute des changements Windows.
6. **Fichiers de thème `voltcad-theme/1`** (`.vctheme`) = entrée non fiable : 64 Kio, profondeur 4, clés dupliquées et propriétés inconnues refusées, refus intégral ; aucun chemin, URI ni XAML interprété ; noms de fichiers dérivés ; écriture atomique.
7. **Accessibilité** : palettes intégrées conformes WCAG (C1) ; personnalisation refusée sous 1,5:1, avertie sous le seuil ; contraste élevé prioritaire sur toute personnalisation ; cadre de fenêtre natif en contraste élevé Windows.

## Conséquences
Les dictionnaires `Themes/{Light,Dark,HighContrast}.xaml` disparaissent en L6-b après un test d'égalité des couleurs. Les tests de thème lisent leurs attentes dans les jetons. La refonte du chrome (L6-e) ne change que des gabarits pilotés par jetons. Décisions de détail : spec 17 § 12.
