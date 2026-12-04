# Audit UI/UX — Castor Studio

Audit réalisé le 4 décembre 2026 sur la branche `feat/sources-text` (commit `1c17b0e`), par lecture des 33 vues AXAML, des styles partagés (`Styles/Colors.axaml`, `Styles/Controls.axaml`, `Styles/DockTheme.axaml`) et des ressources graphiques. Les contrastes ont été mesurés selon la formule WCAG 2. L'application n'a pas été pilotée à l'écran : les constats de comportement visuel sont à confirmer sur une capture.

**Gravité.** 🔴 Critique : gêne une tâche d'antenne ou induit en erreur. 🟠 Majeure : incohérence visible ou dette qui ralentit chaque nouvelle vue. 🟡 Mineure : finition.

## Synthèse

L'application part d'une base saine, rare à ce stade : des tokens thémés sombre / clair, des contrastes de texte vérifiés par un test automatisé, des états vides avec mascotte, des messages d'état accessibles (régions live), des choix exclusifs en vrais groupes radio, et des commentaires qui documentent l'intention de chaque style. Les faiblesses tiennent surtout à l'**accumulation** : trop de niveaux de fond et de texte presque identiques, une douzaine de variantes de boutons, treize tailles de police, et un vocabulaire d'antenne qui change d'un écran à l'autre. Côté identité, la palette de l'interface n'a aucun lien avec le logo.

| Axe | Note | Commentaire |
| --- | --- | --- |
| Accessibilité des couleurs | 4 / 5 | Texte testé à 4,5:1 ; reste l'état « Arrêter » quasi invisible et des tailles trop petites. |
| Cohérence visuelle | 2,5 / 5 | Tokens présents mais doublonnés, styles locaux, valeurs en dur dans le dock et l'aperçu. |
| Clarté des parcours d'antenne | 3 / 5 | Bonne protection des actions risquées ; vocabulaire et hiérarchie des boutons à clarifier. |
| Rédaction | 3 / 5 | Ton juste et vouvoiement constant ; homonymie « Enregistrer », anglicismes, typographie. |
| Identité de marque | 2 / 5 | Logo chaud (ambre, brun), interface froide (bleu) et rouge sans origine. |

## Points forts à préserver

- `ColorContrastTests` échoue si une valeur de `Colors.axaml` passe sous 4,5:1 : gardez ce filet et étendez-le.
- `MessageBar` : région live `Polite`, `Assertive` pour une erreur, bouton ✕ de 24 px nommé.
- `Border.segmented` + `RadioButton.segment` : choix exclusif lisible au clavier et au lecteur d'écran, segment choisi inerte.
- Focus clavier distinct du survol (`:focus-visible`) sur la navigation Paramètres et les segments.
- Suppression d'enregistrements : la boîte nomme chaque fichier et refuse Entrée comme confirmation.
- Passage en direct en deux temps (bouton, puis flyout avec destination et titre) : protège d'un direct accidentel.
- États vides mascotte + titre + description + action, déclinés par thème.
- 64 info-bulles, dont plusieurs qui expliquent un état désactivé (`ToolTip.ShowOnDisabled`).

## Constats

### Identité

**🟠 I1 — La palette de l'interface ignore le logo.** Le logo est une tête de castor polygonale ambre et brune (couleurs dominantes échantillonnées, arrondies au pas de 16 : `#d08020`, `#f0e0a0`, `#a05010`, `#201000`). L'interface est bâtie sur un bleu (`AppAccentFill` `#5b7cf5`) et un rouge nommé « de marque » (`AppBrandRed` `#e5231b`) qui n'apparaît nulle part dans le logo. Résultat : l'application pourrait porter n'importe quel nom.
*Recommandation :* décider d'une couleur de marque. Piste : un ambre tiré du logo pour les moments de marque (mot-symbole, À propos, écran de démarrage, couverture), en gardant le bleu comme accent d'interaction. Renommer `AppBrandRed` en `AppControlCheckedFill` s'il reste rouge.

**🟠 I2 — Le rouge sert à la fois à « coché » et à « danger / enregistrement ».** Cases cochées et curseurs sont rouges (`AppBrandRed`), comme ENREGISTRER, ARRÊTER, les erreurs et l'état à l'antenne. Une case cochée se lit comme une alerte, et la case « Scène active » du flyout d'enregistrement est rouge à côté du bouton rouge ENREGISTRER.
*Recommandation :* cases et curseurs en `AppAccentFill`, comme le reste de la sélection. Le rouge redevient un signal.

### Couleur

**🔴 C1 — Les boutons « Arrêter » sont presque invisibles en sombre.** `AppStopBg` (`#251218`) est à 1,02:1 d'`AppSurface`, et `AppStopBorder` (`#2f1820`) à peine plus clair. Pendant un direct, ARRÊTER LE DIRECT se réduit à un texte rouge flottant. C'est le bouton le plus important à retrouver sous stress (`StreamControlsPaneView.axaml`).
*Recommandation :* contour en `StatusErrorBrush` à 3:1 minimum, ou fond nettement plus saturé ; vérifier la paire dans `ColorContrastTests`.

**🟠 C2 — Trop de fonds, trop proches.** Quatorze tokens de fond ; en sombre `AppBg` / `AppPanelBg` 1,03:1, `AppBg` / `AppSidebarBg` 1,02:1, `AppSurface` / `AppSurface2` 1,08:1. `AppNavHoverBg` et `AppBadgeBg` ont la même valeur. En clair, l'ordre annoncé « du plus clair au plus foncé » est faux (`AppBg` plus clair qu'`AppPanelBg`) et `AppVeryDarkBg` vaut `#d9dde9`.
*Recommandation :* une échelle sémantique de cinq marches (`bg`, `chrome`, `surface-1`, `surface-2`, `surface-3`) avec des écarts perceptibles (≥ 1,15:1 entre marches voisines) ; alias temporaires vers les anciens noms le temps de la migration.

**🟠 C3 — Six niveaux de texte pour trois perçus.** `AppFg2` / `AppFg3` : 1,06:1 en sombre, identiques en clair ; `AppFg6` = `AppFg5`.
*Recommandation :* quatre niveaux (`text-primary`, `text-secondary`, `text-tertiary`, `text-disabled`), en fusionnant `AppFg2`/`AppFg3` et en supprimant `AppFg6`.

**🟠 C4 — Deux verts pour la même action.** Le grand bouton DIFFUSER EN DIRECT est `AppGoLiveFill` (`#0b6b46`, texte clair) ; le bouton DÉMARRER qui le confirme dans le flyout est `StatusOkBrush` (`#2ecc8f`, texte foncé) en sombre. Et une fois en direct, l'état passe au rouge via la classe `session-state.live`, qui emprunte `StatusErrorBrush`.
*Recommandation :* DÉMARRER en `AppGoLiveFill`. Créer un `StatusLiveBrush` dédié (rouge d'antenne, convention des régies) au lieu de réutiliser la couleur d'erreur.

**🟠 C5 — Valeurs en dur hors de `Colors.axaml`.** `DockTheme.axaml` recopie une soixantaine d'hexadécimaux des tokens (dérive assurée au prochain changement de teinte) ; `StudioPreview.axaml` force le curseur de zoom en `#5b7cf5` (valeur sombre, aussi en clair) et un voile `#AA0B0B12`. Les clés Fluent des cases et curseurs répètent `#e5231b` / `#b3201a` au lieu de référencer `AppBrandRed`, qui n'est ainsi lu nulle part.
*Recommandation :* `{StaticResource}` vers les tokens dans les dictionnaires du dock et de l'aperçu ; un test qui refuse tout hexadécimal hors `Colors.axaml`.

**🟡 C6 — Tokens morts.** `AppBrandRed`, `AppFg6`, `AppLiveBg`, `AppLiveBorder`, `AppVeryDarkBg` ne sont référencés par aucune vue.

### Typographie

**🟠 T1 — Treize tailles de police.** 9, 10, 11, 11,5, 12, 12,5, 13, 13,5, 14, 15, 16, 17, 20 px, toutes posées en ligne (`FontSize="…"` 185 fois). Les demi-pixels (11,5 / 12,5 / 13,5) ne se distinguent pas à l'œil de leurs voisins.
*Recommandation :* six styles nommés (11 · 12 · 13 · 15 · 17 · 20) exposés en classes (`TextBlock.caption`, `.body`…) ; supprimer les tailles en ligne.

**🟠 T2 — Texte trop petit.** 20 occurrences à 10 px et 3 à 9 px pour des informations utiles (nom du compte connecté, détail d'une session d'enregistrement). Sur un écran 1080p à 100 %, c'est en dessous du confort de lecture.
*Recommandation :* plancher à 11 px ; 10 px seulement pour un badge en capitales.

**🟡 T3 — Graisses interchangeables.** Le même rôle « libellé de bouton 12 px » est SemiBold (`ctrl-btn`, `platform-connect`) ou Bold (`dlg-btn`, `flyout-start`).

### Composants

**🟠 K1 — Une douzaine de variantes de boutons.** `primary`, `add`, `outline`, `tool`, `save`, `ctrl-btn`, `ctrl-btn.go-live`, `ctrl-btn.rec`, `dlg-btn`, `platform-connect`, `scene-menu-item`, `scene-toolbar-item`, `ai-pick`, plus `flyout-start` défini localement et de nombreux boutons stylés en ligne (« Arrêter » / « Supprimer… » des listes de sessions, recopiés deux fois). Hauteurs 28 / 32 / 34 / 36 px, rayons 5 et 6 px, survol tantôt par couleur, tantôt par opacité 0,88.
*Recommandation :* quatre intentions (`primary`, `secondary`, `ghost`, `danger`) × trois tailles (`sm` 28, `md` 34, `lg` 40), plus les deux boutons d'antenne. Survol toujours par un token `…Hover`.

**🟠 K2 — Hiérarchie inversée dans les listes de sessions.** « Supprimer… » (destructeur) est neutre, tandis qu'« Arrêter » (réversible) est rouge.
*Recommandation :* « Supprimer… » en `danger`, « Arrêter » en `secondary`.

**🟡 K3 — En-tête de flyout recopié cinq fois.** `TextBlock` 13 px Bold en capitales + `Rectangle` d'1 px, réécrit dans chaque flyout. Une classe `flyout-title` (ou un contrôle) suffit.

**🟡 K4 — Le badge d'état change selon l'orientation du panneau.** Panneau Statut : en paysage `radius-lg`, `AppBg`, `AppBorderStrong` ; en portrait `radius-sm`, `AppSurface3`, `AppBorder` (`StatusPaneView.axaml`).

**🟡 K5 — Opacités de désactivation multiples.** 0,4 (menu du canevas), 0,5 (outils, segments), 0,55 (bouton Enregistrer).

**🟡 K6 — Glyphes Unicode comme icônes.** ✕ ⋯ ⋮ ▾ ✎ ⟳ ⠿ ▶ › à côté d'icônes `Path` au trait. Rendu dépendant de la police de repli, épaisseurs incohérentes, et deux glyphes (⋯ et ⋮) pour « plus d'actions ».

**🟡 K7 — `Cursor="Hand"` sur tous les boutons.** Convention web ; les applications Windows de production gardent la flèche. Choisir une règle et l'appliquer partout.

### Parcours et interaction

**🔴 U1 — « Enregistrer » veut dire deux choses.** ENREGISTRER lance la capture vidéo ; « Enregistrer » applique les Paramètres ; « Enregistrer » / « Ne pas enregistrer » conserve des scènes. Dans un logiciel d'enregistrement, l'utilisateur peut croire lancer une capture en validant ses réglages, ou l'inverse.
*Recommandation :* voir la section « Rédaction et lexique » de [charte-graphique.md](charte-graphique.md#rédaction-et-lexique) : Appliquer / Conserver les modifications.

**🟠 U2 — Vocabulaire d'antenne instable.** Diffuser en direct, stream, live, direct, à l'antenne, scène active, en sortie. Le sélecteur de scène dit « Scène envoyée au live et à l'enregistrement », le multicam « Scène envoyée au stream et à l'enregistrement ».

**🟠 U3 — Pas de raccourci pour les actions d'antenne.** Le canevas en a une table complète et bien conçue (`CompositionShortcuts` : Tab, C, R, Ctrl + D, Page↑…), affichée en touches dans le menu. Côté antenne, seuls Pause (Ctrl + Maj + P), Quitter et Échap sont liés. Passer en direct, lancer et arrêter l'enregistrement, changer de scène à l'antenne n'ont pas de raccourci, alors que c'est l'usage attendu d'une régie.
*Recommandation :* raccourcis configurables, affichés dans les info-bulles et les menus.

**🟠 U4 — Onglets principaux sans sémantique d'onglet.** STUDIO / MULTICAM / SCÈNES sont des `Button` avec un trait dessous ; l'onglet actif n'est pas exposé comme sélectionné aux technologies d'assistance, contrairement à la navigation Paramètres (`RadioButton`). Le survol ne change que la couleur du texte.
*Recommandation :* `RadioButton` groupés ou `TabStrip`, même modèle que `settings-nav`.

**🟡 U5 — Libellé du bouton de direct.** DIFFUSER EN DIRECT ouvre un flyout au lieu de diffuser ; rien ne l'annonce (pas de « … ») et le titre du flyout change de verbe (« DÉMARRER LE STREAM »).

**🟡 U6 — Grille de mise en page irrégulière.** Colonnes latérales à 280 (barre de navigation), 283 (Scènes) et 259 px (Paramètres) ; colonne de libellés à 211 px ; marges de page 33 × 24. Les bords ne s'alignent pas d'une page à l'autre.

**🟡 U7 — Noms accessibles à vérifier.** 13 `AutomationProperties.Name` pour une trentaine de boutons à glyphe seul (✎, ✕ de ligne de source, ⋮ des scènes…). À vérifier au Narrateur Windows : une info-bulle ne fournit pas toujours le nom.

### Rédaction

**🟡 R1 — Anglicismes non arbitrés :** Spotlight, Canvas, Docks, Scan, Stream, Live, Agent.
**🟡 R2 — Typographie :** « Ex: », « 44.1 kHz », « 1920x1080 », flèches « → » et « › » pour le même chemin de menu.
**🟡 R3 — Casse des boutons :** CRÉER LA SCÈNE, RENOMMER, SUPPRIMER en capitales dans les flyouts des Scènes ; « Ajouter à la scène », « Annuler » en casse de phrase dans les dialogues.
**🟡 R4 — Texte relatif à une ancienne version :** « Suit les changements de scène, comme aujourd'hui ».

## Plan d'action

| Lot | Contenu | Constats | Effort |
| --- | --- | --- | --- |
| 1 — Antenne sûre | Contour visible des boutons Arrêter ; « Appliquer » dans les Paramètres ; lexique direct / antenne ; DÉMARRER en `AppGoLiveFill`. | C1, U1, U2, C4, U5 | Faible |
| 2 — Tokens | Échelles de fond et de texte resserrées ; `StatusLiveBrush` ; suppression des tokens morts ; dock et aperçu branchés sur les tokens ; test anti-hexadécimal. | C2, C3, C5, C6 | Moyen |
| 3 — Typographie | Six classes de texte ; plancher 11 px ; graisses par rôle. | T1, T2, T3 | Moyen |
| 4 — Composants | Boutons 4 intentions × 3 tailles ; en-tête de flyout ; icônes `Path` ; badge d'état unique. | K1–K7 | Élevé |
| 5 — Marque | Couleur de marque issue du logo ; cases et curseurs en accent. | I1, I2 | Faible, après décision |
| 6 — Clavier et accessibilité | Raccourcis d'antenne ; onglets principaux en groupe radio ; noms accessibles. | U3, U4, U7 | Moyen |
| 7 — Finitions | Grille 280 / 24 ; typographie française ; anglicismes ; casse. | U6, R1–R4 | Faible |
