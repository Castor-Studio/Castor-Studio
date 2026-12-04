# Charte graphique — Castor Studio

![Logo Castor Studio](../Castor.Studio/Assets/Brand/castor-logo.png)

> Version 1 — 4 décembre 2026. Tirée des styles du dépôt (`Castor.Studio/Styles/Colors.axaml`, `Controls.axaml`, `DockTheme.axaml`). Les écarts entre cette charte et le code actuel sont listés dans [audit-ui-ux.md](audit-ui-ux.md).

Castor Studio est une régie de production vidéo pour Windows : composer des scènes, réaliser en multicam, diffuser en direct et enregistrer. L'interface est un poste de travail sombre, dense et calme, où seules les actions d'antenne ont le droit d'être fortes. Cette charte fixe les règles à suivre pour toute nouvelle vue, tout nouveau composant et tout texte de l'application. Les écarts constatés dans le code actuel sont listés dans [audit-ui-ux.md](audit-ui-ux.md).

## Principes

1. **L'image d'abord.** L'aperçu et les tuiles vidéo sont le contenu ; le chrome reste neutre (`AppBg`, `AppSurface`, `AppBorder`) et ne rivalise jamais avec l'image.
2. **Une seule couleur forte par intention.** Vert plein (`AppGoLiveFill`) = passer en direct, rouge plein (`AppRecFill`) = enregistrer, bleu (`AppAccentFill`) = sélection, focus et action principale hors antenne. Rien d'autre n'est peint en aplat saturé.
3. **L'état se lit sans survol.** Un direct, un enregistrement, une pause se voient à la couleur, au mot et au point (`Ellipse.session-state`), jamais à la couleur seule.
4. **Rien d'irréversible sans un second geste.** Supprimer un fichier ou une scène passe par une confirmation qui nomme ce qui sera perdu ; on ne valide pas une suppression avec Entrée.
5. **Le thème sombre est la référence.** Concevez en `dark`, vérifiez en `light` : chaque couleur passe par un token `DynamicResource`, jamais par un hexadécimal en dur.

## Contenu et rédaction

- **Langue :** l'interface est en français ; les commentaires de code sont en anglais.
- **Adresse :** vouvoiement à l'impératif pour guider (« Choisissez au moins une scène à enregistrer. », « Double-cliquez pour renommer »). Pas de « je », pas de « nous » dans l'interface.
- **Ton :** factuel, court, sans point d'exclamation ni emoji. Une info-bulle dit ce que fait le bouton et, si utile, sa conséquence : « Arrêter ce live ; les autres continuent ».
- **Capitales :** réservées à trois usages — les surtitres de section (`section-title` : « GÉNÉRAL », « SOURCES »), les onglets principaux (`nav-tab` : « STUDIO »), les grands boutons d'antenne du Studio (« DIFFUSER EN DIRECT », « ENREGISTRER »). Partout ailleurs, y compris les boutons de flyout et de dialogue : casse de phrase (« Créer la scène », « Ajouter à la scène »).
- **Points de suspension :** un libellé se termine par « … » quand l'action ouvre une étape de plus avant d'agir (« Importer des scènes… », « Supprimer… »).
- **Vocabulaire :** suivez le lexique de la section [Rédaction et lexique](#rédaction-et-lexique). En particulier, « Enregistrer » désigne uniquement la capture vidéo ; pour conserver des réglages, écrivez « Appliquer ».
- **Typographie française :** espace insécable avant « : ; ? ! » (« Scène active : Plateau »), virgule décimale (« 44,1 kHz »), signe × pour les dimensions (« 1920 × 1080 »), « › » pour un chemin de menu (« Paramètres › Comptes »).
- **États vides :** un titre qui constate (« Aucune scène pour l'instant »), une phrase qui explique, un bouton qui résout (« Créer une scène »), avec la mascotte quand la place le permet.

## Couleur

### Surfaces
Empilez au plus trois niveaux visibles à la fois :

| Rôle | Token | Où |
| --- | --- | --- |
| Sol de fenêtre | `AppBg` | Fenêtre, pages Paramètres et Scènes |
| Chrome | `AppChromeBg` | Barre de titre, barre de navigation, champs |
| Carte | `AppSurface` | Panneaux du dock, flyouts, menus, dialogues |
| Élément dans une carte | `AppSurface2` | Lignes de liste, boutons neutres, champs de flyout, survol de menu |
| Encart discret | `AppSurface3` | Carte À propos, touches |

N'utilisez pas `AppPanelBg`, `AppSidebarBg` ni `AppVeryDarkBg` dans une nouvelle vue : en sombre ils sont à moins de 1,05:1 d'`AppBg` et ne se voient pas. Délimitez par un filet `AppBorder`, pas par un écart de fond.

### Texte
- `AppFg1` : contenu, titres, valeurs.
- `AppFg2` : texte secondaire et icônes au repos. Traitez `AppFg3` comme le même niveau.
- `AppFg4` : métadonnées (compte, détail, état hors ligne).
- `AppFg5` : le plus discret autorisé (descriptions d'état vide, infos techniques). N'allez jamais plus clair en sombre / plus pâle en clair.
- Sur l'image vidéo, quel que soit le thème : `VideoFgBrush`, `VideoFgMutedBrush`, `VideoErrorBrush`.

Toutes ces paires sont vérifiées à 4,5:1 minimum par `Castor.Studio.Tests/ColorContrastTests.cs` ; ajoutez toute nouvelle paire à ce test.

### Accent
- `AppAccentFill` pour un aplat ou un trait : bouton `primary`, soulignement de l'onglet actif, barre de la navigation Paramètres, anneau de focus. Texte dessus : `AppOnAccentFg`.
- `AppAccentFg` pour un texte ou une icône d'accent, notamment sur la teinte `AppAccentBg` (état coché, segment choisi, bouton `add`). Survol de la teinte : `AppAccentBg2`.
- `AppBrandRed` peint les cases cochées et les curseurs. Référencez le token au lieu de répéter `#e5231b` / `#b3201a` dans les clés Fluent.

### Antenne et états
| Intention | Aplat | Teinte (fond + contour) | Texte |
| --- | --- | --- | --- |
| Passer en direct | `AppGoLiveFill` / `AppGoLiveFillHover` | — | `AppGoLiveFg` |
| Enregistrer | `AppRecFill` / `AppRecFillHover` | `AppRecBg` + `AppRecBorder` (badge REC) | `AppRecFillFg`, `StatusRecBrush` |
| Arrêter | — | `AppStopBg` + `AppStopBorder` | `StatusErrorBrush` |
| Pause | — | `AppPauseBg` + `AppPauseBorder` | `StatusWarningBrush` |
| Prêt | `AppChipBg` + `AppChipBorder` | — | `AppChipFg`, `AppReadyFg`, `StatusOkBrush` |
| Erreur | — | `AppErrorBg` + `AppErrorBorder` | `StatusErrorBrush` |

- Un état se montre avec la classe `session-state` sur l'`Ellipse` et le `TextBlock`, et les classes `ready`, `live`, `paused` ; ne calculez pas de couleur dans un ViewModel.
- Un vert et un rouge ne se distinguent pas seulement par la teinte : ajoutez toujours le mot (« EN DIRECT », « REC », « Prête ») ou une forme.
- Une action destructrice (Supprimer, Arrêter, Annuler les enregistrements) se lit en `StatusErrorBrush`, icône comprise (classe `danger`).

## Typographie

- **Inter** (paquet `Avalonia.Fonts.Inter`, activé par `WithInterFont()`) pour toute l'interface ; **JetBrains Mono Medium** (`AppMonoFont`) uniquement pour les chronomètres et les valeurs qui défilent, afin que les chiffres ne bougent pas.
- Utilisez les styles de la section Typographie, pas une taille libre. Échelle de travail : 11 · 12 · 13 · 15 · 17 px pour le texte, 14 px pour les boutons larges.
- Ne descendez pas sous 11 px pour un texte à lire (nom de compte, détail de session). 10 px est toléré seulement pour un badge en capitales (REC).
- Graisses : 400 pour le texte, 600 (SemiBold) pour un libellé de bouton ou un élément sélectionné, 700 (Bold) pour un titre. N'utilisez pas Bold sur un bouton.
- Interlettrage `0.5px` uniquement avec les capitales (`nav-tab`, `section-title`) ; `0.6px` sur le chronomètre.

## Espacement et mise en page

- Pas de base de 2 px, paliers `space-1` à `space-10` (2 · 4 · 6 · 8 · 10 · 12 · 14 · 16 · 24 · 28). Écart par défaut d'une pile : `space-4` (8 px) ; entre blocs d'un flyout : `space-6` (12 px) ; entre sections d'une page : `space-10` (28 px).
- Coque : barre de titre `titlebar-h` (37 px, menu intégré, zone de glissement), barre de navigation `navbar-h` (56 px) avec trois colonnes `sidebar-w` · étoile · `sidebar-w`, puis la page bord à bord.
- Les espaces de travail en dock (Studio, Multicam) présentent chaque panneau comme une carte `AppSurface` à coins `radius-md`, titre en haut fourni par le dock, contour `AppBorder`.
- Les Paramètres : navigation latérale à gauche, libellés en colonne fixe, contrôles à `MaxWidth` 260, bouton d'application à droite dans un pied de page séparé par un filet.

## Formes, bordures et profondeur

- Rayons : `radius-sm` (5 px) pour les éléments dans une carte, `radius-md` (6 px) pour les boutons et champs autonomes, `radius-xl` (10 px) pour ce qui flotte (flyout, dialogue). `radius-pill` est réservé à la pastille d'état globale.
- Pas d'ombre portée : la profondeur se dit par la surface (`AppSurface` → `AppSurface2`) et le filet (`AppBorder2` autour de ce qui flotte).
- Un contrôle qui attend une saisie a un contour `AppBorderStrong` (3:1 minimum) ; `AppBorder` est décoratif.
- Aucun dégradé.

## États interactifs

- **Survol :** fond `AppNavHoverBg` (boutons transparents) ou `AppSurface2` (lignes de menu) et texte qui monte d'un niveau vers `AppFg1`. Pour les aplats colorés, un token `…Hover` dédié plutôt qu'une opacité.
- **Pressé :** retour à l'aplat de repos, jamais le gris Fluent.
- **Coché / sélectionné :** `AppAccentBg` + `AppAccentFg`, SemiBold. Un segment déjà choisi ne réagit plus au clic.
- **Désactivé :** opacité `0.5`, et une info-bulle qui explique pourquoi (`ToolTip.ShowOnDisabled="True"`).
- **Focus clavier :** contour 1 px `AppAccentFill` visible seulement en `:focus-visible`, distinct du survol.
- **Transition :** `BrushTransition` de 0,15 s sur les fonds de navigation ; aucune autre animation dans le chrome.

## Iconographie

- Icônes au trait de type Tabler : grille 24 × 24, trait 1,8 à 2 px, extrémités et jointures arrondies, dessinées en `Path` dans un `Viewbox` de 18 à 20 px. La couleur vient du style du bouton (`Button.tool Path` → `AppFg2`, puis `AppFg1` au survol, `AppAccentFg` coché).
- Les glyphes Unicode (✕ ⋯ ⋮ ▾ ✎ ⟳ ⠿ ▶ ›) sont un état transitoire : remplacez-les par des `Path` du même jeu. « Plus d'actions » s'écrit avec une seule icône dans toute l'application.
- Tout bouton sans texte porte `AutomationProperties.Name` et une info-bulle au même libellé.

## Logo, mascotte et plateformes

- Le logo est la tête de castor polygonale (`assets/Logos/castor-logo.png`), affichée à 38 px à gauche du mot-symbole « CASTOR » (`wordmark`), et dans la carte À propos. Ne le recolorez pas, ne le détourez pas, ne le posez pas sur l'image vidéo.
- La mascotte n'apparaît que dans les états vides, dans la variante du thème courant (`-dark` / `-light`), et s'efface la première quand la place manque (`EmptyState.MascotHeight`).
- Les logos Twitch, YouTube et Facebook ne servent qu'à identifier une destination, à 20 ou 24 px dans un carré `radius-xs`.
- Signature : « Libérez le flot de vos événements », dans la carte À propos uniquement.

## Accessibilité

- Contraste : 4,5:1 pour tout texte, 3:1 pour un contour de contrôle, une icône porteuse de sens et l'anneau de focus, dans les deux thèmes.
- Cibles : 24 × 24 px au minimum, 32 px pour un bouton de barre d'outils.
- Les messages d'état passent par `MessageBar`, région live `Polite`, `Assertive` pour une erreur.
- Un choix exclusif est un groupe de `RadioButton` (`Border.segmented` + `RadioButton.segment`), pas des boutons qui se cachent.
- Toute action d'antenne doit être atteignable au clavier, et son raccourci affiché dans l'info-bulle.

## Tokens de référence

### Couleurs

Clés de `Castor.Studio/Styles/Colors.axaml`, à employer en `{DynamicResource …}`. Une seule valeur = identique dans les deux thèmes.

| Token | Sombre | Clair | Usage |
| --- | --- | --- | --- |
| `AppVeryDarkBg` | `#07090e` | `#d9dde9` | Fond le plus profond. Déclaré mais référencé nulle part dans les vues : candidat à la suppression. |
| `AppBg` | `#0a0c12` | `#f6f7fb` | Fond de fenêtre (MainWindow) et des pages Paramètres / Scènes. Sol de la pastille d'état globale de la barre de navigation. |
| `AppSidebarBg` | `#0b0d13` | `#eef0f6` | Barre latérale des Paramètres. 1,02:1 avec AppBg en sombre : la séparation tient au filet AppBorder, pas au fond. |
| `AppPanelBg` | `#0e1017` | `#f1f3f9` | Fond de panneau. En clair, plus sombre qu'AppBg alors que le commentaire source annonce un ordre du plus clair au plus foncé. |
| `AppSurface3` | `#0f1119` | `#fafbfd` | Encarts discrets : carte « À propos », touches (keycap), boutons tertiaires dans les listes de sessions. |
| `AppChromeBg` | `#101320` | `#ffffff` | Barre de titre et barre de navigation ; fond des ComboBox, des groupes segmentés et des champs ayant le focus. |
| `AppSurface` | `#151925` | `#ffffff` | Corps des panneaux du dock (cartes), flyouts, menus contextuels, boîtes de dialogue. Sol de référence des tests de contraste. |
| `AppNavHoverBg` | `#171a26` | `#e6e9f2` | Survol des boutons outil, de la roue Paramètres et de la navigation Paramètres. Même valeur qu'AppBadgeBg. |
| `AppBadgeBg` | `#171a26` | `#e6e9f2` | Survol des pastilles « Sélection IA » (multicam). Doublon d'AppNavHoverBg. |
| `AppSurface2` | `#1b2030` | `#eef0f6` | Surface surélevée dans une surface : boutons ctrl-btn neutres, lignes de liste dans les flyouts, champs de saisie des flyouts, survol des lignes de menu, MessageBar neutre. |
| `AppAccentBg2` | `#14203d` | `#e6eeff` | Teinte d'accent légère : survol des boutons « add » et « platform-connect », entrée active de la navigation Paramètres. |
| `AppAccentBg` | `#16224a` | `#dbe6ff` | Teinte d'accent : fond des boutons « add », état coché des boutons outil et des segments, roue Paramètres active. Porte AppAccentFg. |
| `AppNavBadgeBg` | `#242a3b` | `#d9dde9` | Pastilles de compteur dans les navigations. |
| `AppPreviewEmptyBg` | `#000000` | `#e6e9f2` | Sous un écran d'aperçu vide : noir comme l'image qu'il remplace (sombre). |
| `AppFg1` | `#e7e9f0` | `#141824` | Texte principal : titres, noms, valeurs, libellés de boutons neutres. Sur AppBg, AppSurface, AppSurface2, AppChromeBg. |
| `AppFg2` | `#c9cddb` | `#2a3040` | Texte secondaire : icônes des boutons outil, lignes de menu, MessageBar neutre. Sur AppSurface et AppSurface2. |
| `AppFg3` | `#c2c7d6` | `#2a3040` | Libellés de réglages, titres de section, navigation au repos. 1,06:1 avec AppFg2 en sombre, identique en clair : niveau non perceptible, à fusionner avec AppFg2. |
| `AppFg4` | `#b4bacb` | `#394057` | Texte tertiaire : nom de compte, détail d'une session, état « hors ligne ». Sur AppSurface et AppSurface2. |
| `AppFg5` | `#a3a9bd` | `#4a5168` | Texte le plus discret encore lisible : descriptions d'états vides, infos de sortie, « sans vidéo ». 7,49:1 sur AppSurface (sombre), 7,87:1 (clair). |
| `AppFg6` | `#a3a9bd` | `#4a5168` | Doublon exact d'AppFg5, référencé nulle part : à supprimer. |
| `AppAccentFg` | `#8fabff` | `#1d4ed8` | Accent en texte ou icône : libellés sur AppAccentBg, segment choisi, ligne de menu active, coche de menu. 6,93:1 sur AppAccentBg (sombre). |
| `AppAccentFill` | `#5b7cf5` | `#2f5de0` | Accent en aplat ou en trait : bouton primary, soulignement de l'onglet actif, barre de la navigation Paramètres, anneau de focus, poignée de séparateur en glissement. Porte AppOnAccentFg. |
| `AppOnAccentFg` | `#0a0c12` | `#ffffff` | Texte sur AppAccentFill. 5,26:1 en sombre, 5,58:1 en clair. |
| `AppBrandRed` | `#e5231b` | `#b3201a` | Rouge « de marque » des cases cochées et des curseurs. Les surcharges Fluent répètent la valeur au lieu de référencer ce token, qui n'est donc lu nulle part. 3,83:1 sur AppSurface (sombre) : correct pour un contrôle, insuffisant pour du texte. Absent du logo. |
| `AppSaveBg` | `#16224a` | `#2f5de0` | Fond du bouton Enregistrer des Paramètres : teinte en sombre, plein en clair. |
| `AppSaveFg` | `#8fabff` | `#ffffff` | Texte du bouton Enregistrer des Paramètres, sur AppSaveBg. |
| `AppBorder` | `#2d3347` | `#cfd4e3` | Filets décoratifs et séparateurs : bas des barres, contour des cartes de panneau, séparateurs de menu. 1,40:1 sur AppSurface : ne doit jamais délimiter seul un contrôle. |
| `AppBorder2` | `#363d54` | `#c3c9db` | Contour des flyouts, menus, lignes de liste, groupes segmentés ; couleur des points du canvas de composition. |
| `AppBorderStrong` | `#6b7392` | `#6b7392` | Contour d'un champ ou d'un contrôle (ComboBox, bouton outline, pastille Sélection IA). 3,75:1 sur AppSurface (sombre), 4,67:1 (clair). |
| `StatusOkBrush` | `#2ecc8f` | `#0b6b46` | État « prêt » (texte et pastille), fond du bouton DÉMARRER du flyout de direct avec AppOnStatusFg. |
| `StatusWarningBrush` | `#fbbf24` | `#92400e` | Pause d'enregistrement, avertissements de charge. Sur AppPauseBg : 9,51:1 (sombre). |
| `StatusErrorBrush` | `#f87171` | `#b3201a` | Erreurs, actions destructrices (Supprimer, Arrêter) et, aujourd'hui, l'état « à l'antenne » de la classe session-state.live. |
| `StatusRecBrush` | `#f87171` | `#b3201a` | Badge REC des scènes en cours d'enregistrement. Même valeur que StatusErrorBrush. |
| `AppOnStatusFg` | `#07090e` | `#ffffff` | Texte sur un aplat d'état : DÉMARRER, badge EN DIRECT, bouton de confirmation de suppression. |
| `AppChipBg` | `#0f2a22` | `#0b6b46` | Pastille « Prête » et pastille d'antenne des tuiles multicam : teinte en sombre, plein en clair. |
| `AppChipBorder` | `#1c4a3a` | `#8fd3b5` | Contour d'AppChipBg. |
| `AppChipFg` | `#3ddc9a` | `#e3f6ed` | Texte sur AppChipBg. |
| `AppReadyFg` | `#2ecc8f` | `#e3f6ed` | « Prête » dans le panneau Scène active : texte vert en sombre, clair sur pilule verte en clair. |
| `AppReadyPillBg` | `transparent` | `#0b6b46` | Pilule de « Prête » : transparente en sombre, verte en clair. |
| `AppReadyPillBorder` | `transparent` | `#8fd3b5` | Contour de la pilule « Prête » (clair seulement). |
| `AppLiveBg` | `#0f2a22` | `#d6f3e6` | Fond « direct » vert. Référencé nulle part : à supprimer ou à réserver au futur badge d'antenne. |
| `AppLiveBorder` | `#1c4a3a` | `#8fd3b5` | Contour d'AppLiveBg. Référencé nulle part. |
| `AppStopBg` | `#251218` | `#fce8e8` | Fond des boutons Arrêter (live, enregistrement, ligne de session). 1,02:1 avec AppSurface en sombre : le bouton ne se distingue que par son texte rouge. |
| `AppStopBorder` | `#2f1820` | `#e8a9a5` | Contour des boutons Arrêter. Quasi invisible en sombre. |
| `AppRecBg` | `#2d1212` | `#fce8e8` | Fond du badge REC d'une scène dans la liste. |
| `AppRecBorder` | `#3d1a1a` | `#e8a9a5` | Contour du badge REC. |
| `AppPauseBg` | `#2a2110` | `#fdf3dc` | Fond des boutons Pause / Reprendre, avec StatusWarningBrush. |
| `AppPauseBorder` | `#3a2e14` | `#f2c46d` | Contour des boutons Pause. |
| `AppErrorBg` | `#3b1219` | `#fde8e8` | Fond de la MessageBar d'erreur, avec StatusErrorBrush. |
| `AppErrorBorder` | `#7f1d1d` | `#e8a9a5` | Contour de la MessageBar d'erreur ; survol de son bouton ✕. |
| `AppGoLiveFill` | `#0b6b46` | `#0b6b46` | Grand bouton DIFFUSER EN DIRECT, identique dans les deux thèmes. Porte AppGoLiveFg (5,82:1). |
| `AppGoLiveFillHover` | `#0f7a51` | `#0f7a51` | Survol du bouton DIFFUSER EN DIRECT. |
| `AppGoLiveFg` | `#e3f6ed` | `#e3f6ed` | Texte et icône sur AppGoLiveFill. |
| `AppRecFill` | `#b3201a` | `#b3201a` | Grand bouton ENREGISTRER et sa flèche de choix des scènes, identiques dans les deux thèmes. Porte AppRecFillFg (5,85:1). |
| `AppRecFillHover` | `#c4261f` | `#c4261f` | Survol du bouton ENREGISTRER. |
| `AppRecFillFg` | `#fdeceb` | `#fdeceb` | Texte et pastille sur AppRecFill. |
| `VideoFgBrush` | `#c9cddb` | `#c9cddb` | Texte posé sur l'image vidéo (aperçus, tuiles multicam) : fond noir dans les deux thèmes. |
| `VideoFgMutedBrush` | `#a3a9bd` | `#a3a9bd` | Texte secondaire sur l'image vidéo. |
| `VideoErrorBrush` | `#f87171` | `#f87171` | Erreur affichée sur l'image vidéo. |

### Typographie

Familles : **Inter** (interface, `Inter, "Segoe UI", system-ui, sans-serif`) et **JetBrains Mono Medium** (chiffres, `AppMonoFont`, fichier `Castor.Studio/Assets/Fonts/JetBrainsMono-Medium.ttf`, licence OFL).

| Groupe | Style | Taille | Graisse | Interlettrage | Exemple | Usage |
| --- | --- | --- | --- | --- | --- | --- |
| Marque et titres | `wordmark` | 17px | 700 | — | CASTOR | Le mot-symbole à côté du logo, barre de navigation uniquement. |
| Marque et titres | `empty-title` | 16px | 700 | — | Aucune scène pour l'instant | Titre d'un état vide (EmptyState). |
| Marque et titres | `about-title` | 15px | 700 | — | Castor Studio | Nom du produit dans la carte À propos. |
| Marque et titres | `flyout-title` | 13px | 700 | — | DÉMARRER LE STREAM | En-tête d'un flyout, en capitales, suivi d'un filet AppBorder2. |
| Marque et titres | `dialog-title` | 12px | 700 | — | Annuler l'enregistrement | Titre d'une boîte de dialogue (en-tête déplaçable de 46 px). |
| Navigation et étiquettes | `nav-tab` | 13px | 600 | 0.5px | STUDIO | Onglets principaux Studio / Multicam / Scènes, en capitales. |
| Navigation et étiquettes | `section-title` | 12.5px | 600 | 0.5px | GÉNÉRAL | Surtitre de section (Paramètres, barres latérales), en capitales, AppFg3. |
| Navigation et étiquettes | `settings-nav` | 15px | 400 | — | Streaming | Entrée de la navigation Paramètres ; 600 quand elle est ouverte. |
| Navigation et étiquettes | `setting-label` | 15px | 400 | — | Résolution de sortie | Libellé à gauche d'un réglage (colonne de 211 px). |
| Texte courant | `body-lg` | 13.5px | 400 | — | Ajoutez une caméra, un écran ou un média. | Description d'un état vide ; libellé des segments. |
| Texte courant | `body` | 13px | 400 | — | Débit stream (kbps) | Texte courant, cases à cocher des Paramètres, info de sortie. |
| Texte courant | `body-sm` | 12px | 400 | — | Scène active | Taille la plus employée (49 occurrences) : lignes de menu, listes des flyouts, champs des flyouts. |
| Texte courant | `caption` | 11px | 400 | — | Titre du live | Libellés au-dessus d'un champ de flyout, MessageBar, aides. 48 occurrences. |
| Texte courant | `micro` | 10px | 400 | — | compte@exemple | Nom de compte, détail de session, badges REC. 20 occurrences (et 3 à 9 px) : trop petit pour du texte à lire, à remonter à 11 px. |
| Actions | `button-lg` | 14px | 600 | — | Créer une scène | Boutons primary, save, ai-pick. |
| Actions | `button` | 13px | 600 | — | Ajouter | Boutons add, outline. |
| Actions | `button-sm` | 12px | 600 | — | DIFFUSER EN DIRECT | Boutons ctrl-btn (Studio) et platform-connect. Les dlg-btn et flyout-start utilisent 700 pour le même rôle. |
| Actions | `keycap` | 10.5px | 600 | — | Suppr | Touche dessinée dans le menu contextuel du canvas. |
| Chiffres | `timer` | 15px | 500 | 0.6px | 01:24:07 | Chronomètre de direct et d'enregistrement (panneau Statut). |
| Chiffres | `timer-sm` | 12px | 500 | — | 00:12:45 | Chronomètre d'une session dans la liste des enregistrements. |

### Espacements

| Token | Valeur | Usage |
| --- | --- | --- |
| `space-1` | 2px | Entre un titre et sa sous-ligne (nom / compte). |
| `space-2` | 4px | Entre un libellé de flyout et son champ ; marge interne des flyouts. |
| `space-3` | 6px | Entre petits boutons d'une ligne ; pastille et texte d'un badge. |
| `space-4` | 8px | Écart par défaut d'une pile (21 occurrences) ; padding vertical des lignes. |
| `space-5` | 10px | Écart entre blocs d'un flyout ; padding horizontal des lignes de liste. |
| `space-6` | 12px | Écart entre blocs principaux d'un flyout ; padding des flyouts (FlyoutPresenter). |
| `space-7` | 14px | Padding des panneaux du dock et des réglages groupés. |
| `space-8` | 16px | Marge des barres et des boîtes de dialogue. |
| `space-9` | 24px | Marge de page (Paramètres, pied de page). |
| `space-10` | 28px | Écart entre sections d'une page de Paramètres. |

### Rayons

| Token | Valeur | Usage |
| --- | --- | --- |
| `radius-xs` | 4px | Touches (keycap), logos de plateforme, bouton ✕ de la MessageBar. |
| `radius-sm` | 5px | Le plus fréquent (29) : lignes de menu, ctrl-btn, MessageBar, cartes de liste, bouton save, outline. |
| `radius-md` | 6px | Boutons primary, add, tool, dlg-btn ; champs ; bas des cartes de panneau. |
| `radius-lg` | 8px | Menu contextuel, roue Paramètres, badge d'état du panneau Statut. |
| `radius-xl` | 10px | Flyouts, boîtes de dialogue, carte À propos. |
| `radius-pill` | 18px | Pastille d'état globale (36 px de haut) de la barre de navigation. |

### Dimensions

| Token | Valeur | Usage |
| --- | --- | --- |
| `control-xs` | 24px | Cible minimale d'un bouton icône (✕ de MessageBar). |
| `control-sm` | 28px | Bouton outline de la barre du canvas. |
| `control-md` | 32px | Boutons tool et dlg-btn. |
| `control-lg` | 34px | Boutons add, save, ctrl-btn, ai-pick. |
| `control-xl` | 36px | Bouton primary, DÉMARRER, roue Paramètres, pastille d'état. |
| `field-h` | 38px | Hauteur minimale des ComboBox. |
| `titlebar-h` | 37px | Barre de titre avec le menu intégré. |
| `navbar-h` | 56px | Barre de navigation (logo, onglets, état). |
| `sidebar-w` | 280px | Colonnes latérales de la barre de navigation. Les Paramètres utilisent 259 px et les Scènes 283 px : à aligner sur cette valeur. |

## Composants

### Button

Les boutons de l'application, définis dans `Castor.Studio/Styles/Controls.axaml`.

#### Variantes actuelles

| Classe | Hauteur | Rayon | Fond / texte | Usage |
| --- | --- | --- | --- | --- |
| `primary` | 36 | `radius-md` | `AppAccentFill` / `AppOnAccentFg` | Action principale d'un écran vide (« Créer une scène »). |
| `add` | 34 | `radius-md` | `AppAccentBg` / `AppAccentFg` | Ajouter une scène, une source. |
| `outline` | 28 | `radius-sm` | transparent, contour `AppBorderStrong` | Barre du canevas (Ajuster, 100 %). |
| `tool` | 32 | `radius-md` | transparent / `AppFg2` | Barre d'outils de la source sélectionnée ; existe en `ToggleButton` (coché : `AppAccentBg`). |
| `save` | 34 | `radius-sm` | `AppSaveBg` / `AppSaveFg` | Pied de page des Paramètres. |
| `dlg-btn` | 32 | `radius-md` | fixés par la vue | Boutons de pied de dialogue. |

#### Règles

- Un seul `primary` visible par zone. Les boutons de dialogue : l'action sûre à gauche en neutre, l'action demandée à droite ; si elle détruit, `StatusErrorBrush` + `AppOnStatusFg` et un verbe explicite.
- Bouton sans texte : `AutomationProperties.Name` + `ToolTip.Tip` au même libellé ; cible de 32 px.
- Désactivé : opacité 0,5 et `ToolTip.ShowOnDisabled="True"` avec la raison.
- Ne stylez pas un bouton en ligne (`Background=`, `Foreground=`) : ajoutez une classe. La cible est quatre intentions (`primary`, `secondary`, `ghost`, `danger`) en trois tailles (28 · 34 · 40), voir l'audit, constat K1.

### BroadcastControls

Les deux actions d'antenne du Studio, empilées dans le panneau Contrôles : passer en direct et enregistrer, puis leurs états Arrêter et Pause.

- **Au repos :** `ctrl-btn go-live` (`AppGoLiveFill`, `AppGoLiveFg`, icône d'ondes 18 px) et `ctrl-btn rec` (`AppRecFill`, `AppRecFillFg`, point de 10 px). Mêmes couleurs dans les deux thèmes ; survol `…FillHover`, pressé = repos. Seuls boutons en capitales de l'application.
- **Passer en direct** ouvre un flyout (destination, titre, description et visibilité YouTube) dont le bouton de confirmation est en `AppGoLiveFill` ; c'est lui qui démarre.
- **Enregistrer** démarre tout de suite la scène à l'antenne ; la flèche voisine ouvre le choix des scènes enregistrées chacune dans son fichier.
- **En cours :** le bouton laisse sa place à Arrêter (`AppStopBg`, `AppStopBorder`, `StatusErrorBrush`) et, pour l'enregistrement, à Pause (`AppPauseBg`, `StatusWarningBrush`), plus ✕ (annuler et supprimer, avec confirmation) et ⋯ (sessions une par une).
- **À corriger :** le contour d'Arrêter est à 1,02:1 de la carte en sombre (audit C1) ; les deux « ARRÊTER » doivent nommer leur objet.
- La vue fournit les commandes, `IsStreaming`, `IsRecording` et les transitions (`IsStreamingTransition` désactive le bouton pendant la connexion).

### MessageBar

La ligne d'état ou d'erreur de toute l'application : neutre pour une confirmation, rouge pour une erreur.

- Neutre : `AppSurface2`, contour `AppBorder2`, texte `AppFg2`. Erreur (pseudo-classe `:error`) : `AppErrorBg`, `AppErrorBorder`, `StatusErrorBrush`.
- 11 px, padding 10 × 7, `radius-sm`. Le texte est une région live `Polite`, `Assertive` en erreur : le lecteur d'écran l'annonce sans déplacer le focus.
- Le ✕ (`:dismissable`) fait 24 × 24 px et s'appelle « Masquer le message ».
- La vue fournit `Text` et, si le message se ferme, `DismissCommand`. Elle se cache seule quand `Text` est vide.
- N'écrivez pas d'erreur dans un `TextBlock` coloré à la main : utilisez ce contrôle.

### Segmented

Le choix exclusif entre deux à quatre options courtes (mode de l'IA, disposition multicam) : une gorge, l'option choisie en relief.

- Gorge `Border.segmented` : `AppChromeBg`, contour `AppBorder2`, `radius-md`. Options `RadioButton.segment` : 13,5 px, padding 16 × 8, `AppFg3` ; choisie : `AppAccentBg`, `AppAccentFg`, SemiBold.
- L'option déjà choisie ne réagit plus au clic (relancer sa commande redémarrerait une session IA).
- Focus clavier : contour 1 px `AppAccentFill`, en `:focus-visible` seulement.
- Utilisez des `RadioButton` partageant un `GroupName`, jamais des boutons qu'on cache et montre. Au-delà de quatre options, un `ComboBox`.

### SessionState

L'état global de la session (hors ligne, prêt, en direct, en pause) et la scène à l'antenne, lisibles depuis n'importe quel espace de travail.

- Pastille de la barre de navigation : 36 px, `radius-pill`, `AppBg`, contour `AppBorder2`, point de 8 px + mot en 12,5 px SemiBold, filet `AppBorderStrong`, nom de scène en `AppFg1` (tronqué à 220 px, nom complet en info-bulle).
- Couleur par classes sur l'`Ellipse` et le `TextBlock` : `session-state` (`AppFg4`), `.ready` (`StatusOkBrush`), `.live` (`StatusErrorBrush`), `.paused` (`StatusWarningBrush`, déclaré après `.live` pour l'emporter).
- Le chronomètre du panneau Statut utilise les mêmes classes, en JetBrains Mono 15 px.
- La vue fournit `IsOnAir`, `IsSessionPaused`, `GlobalStatusText` et la scène. Ne calculez jamais la couleur dans le ViewModel.
- À corriger : `.live` emprunte la couleur d'erreur (audit C4) et le badge du panneau Statut change d'aspect selon l'orientation (K4).

### EmptyState

Ce qu'affiche une zone qui n'a encore rien à montrer : la mascotte, ce qui manque, et le bouton qui y remédie.

- Titre 16 px Bold `AppFg1`, description 13,5 px `AppFg5` centrée, action (souvent un `Button.primary`) 18 px dessous.
- La vue fournit `Title`, `Description`, `Action` (facultatif) et la mascotte du thème courant ; `MascotHeight` borne l'image, qui disparaît la première quand la zone rétrécit.
- Deux mascottes existent : « pas de scène » et « pas de source », chacune en `-dark` et `-light`.
- Le titre constate, la description explique, le bouton agit. Pas de point d'exclamation.

### ContextMenu

Le menu contextuel du canevas et, par extension, le modèle de tout menu de l'application : lignes arrondies, raccourcis en touches dessinées.

- Conteneur `AppSurface`, contour `AppBorder2`, `radius-lg`, padding 4. Lignes 12 px `AppFg2`, padding 8 × 6, `radius-sm`, survol `AppSurface2` + `AppFg1`. Titre (la source visée) 11 px `AppFg4`.
- Séparateur 1 px `AppBorder`, marges 8 × 4. Désactivé : opacité 0,4 (à aligner sur 0,5, audit K5).
- Ligne active d'un mode maintenu (`.active`) : `AppAccentFg`. Action destructrice (`.danger`) : `StatusErrorBrush`, icône comprise. Bascule : coche `AppAccentFg` à droite.
- Touche (`Border.keycap`) : `AppSurface3`, contour `AppBorder2` épaissi en bas (relief), `radius-xs`, 10,5 px SemiBold `AppFg3`.
- Les touches viennent de `CompositionShortcuts` (une seule table pour le clavier, la barre d'outils et le menu) : ne les écrivez jamais en dur dans une vue.

## Ressources graphiques

### Logos — `Castor.Studio/Assets/Brand`

Le logo de Castor Studio : une tête de castor polygonale en ambre, crème et brun, sur fond transparent.

- `castor-logo.png` : barre de navigation (38 px, à gauche du mot-symbole « CASTOR ») et carte À propos. Ne pas recolorer, détourer ni poser sur l'image vidéo.
- `castor-icon.png` : icône de fenêtre et de barre des tâches (déclinée en `castor-icon.ico` dans le dépôt).
- Couleurs dominantes du logo (échantillonnées, au pas de 16) : ambre `#d08020`, crème `#f0e0a0`, roux `#a05010`, brun `#201000`. Elles ne figurent pas dans les tokens de l'interface.
- Aucune version vectorielle n'existe dans le dépôt.

### Mascotte — `Castor.Studio/Assets/Mascot`

La mascotte, le castor polygonal en pied, réservée aux états vides (`Controls/EmptyState.axaml`).

- `mascot-no-scene-*` : aucune scène ; le castor montre le haut, vers l'action de création.
- `mascot-no-source-*` : aucune source vidéo dans la scène.
- Suffixe `-dark` pour le thème sombre (castor gris clair), `-light` pour le thème clair. Toujours la variante du thème courant.

### Plateformes — `Castor.Studio/Assets/Platforms`

Logos des destinations de diffusion, utilisés pour identifier une plateforme dans Paramètres › Comptes, le flyout de passage en direct et la liste des directs en cours.

- Affichés à 20 ou 24 px dans un carré `radius-xs`, toujours à côté du nom de la plateforme.
- Marques de tiers : respecter les règles d'usage de Twitch, YouTube et Meta ; ne pas les recolorer ni les employer comme bouton d'action.

## Rédaction et lexique

Un même concept porte un seul nom dans toute l'interface : bouton, info-bulle, titre de flyout, message d'erreur. Ce lexique tranche les cas où l'application en emploie plusieurs aujourd'hui.

### Termes de référence

| Concept | Terme retenu | À ne plus écrire | Exemples actuels à corriger |
| --- | --- | --- | --- |
| Capturer la vidéo dans un fichier | **enregistrer**, **enregistrement** | — | — |
| Conserver des réglages | **appliquer** | enregistrer, sauvegarder | Bouton « Enregistrer » des Paramètres |
| Conserver des scènes modifiées | **conserver les modifications** | enregistrer | « Enregistrer » / « Ne pas enregistrer » du dialogue de scènes non sauvegardées |
| Diffusion vers une plateforme | **direct** (nom), **en direct** | stream, live, diffusion | « DÉMARRER LE STREAM », « ARRÊTER LE LIVE », « Lives en cours », « Titre du live », « Débit stream » |
| La scène qui part en sortie | **scène à l'antenne** | scène active, scène en sortie, scène envoyée au stream / au live | Info-bulles du sélecteur (« au live ») et du multicam (« au stream ») qui divergent |
| Rendre une scène visible en sortie | **mettre à l'antenne** | — | déjà juste (« Mettre à l'antenne ») |
| Plateforme de diffusion | **destination** | plateforme (dans les libellés) | — |
| Élément d'une scène | **source** | calque | — |
| Zone de composition | **canevas** | canvas | « Canvas 1920 × 1080 », « Centrer dans le canvas » |
| Partie de l'espace de travail | **panneau** | dock | Réglage « Docks » / « Afficher le nom des docks » |
| Disposition multicam | **Grille**, **Vedette** | Spotlight | Segment « Spotlight » |

Les termes techniques consacrés restent tels quels : clé de stream (le terme des plateformes), RTMP, kbps, fps, MP4, MKV, WebM, CPU, GPU, IA.

### Libellés d'action

| Avant | Après | Pourquoi |
| --- | --- | --- |
| DIFFUSER EN DIRECT | PASSER EN DIRECT… | Le bouton ouvre une étape de confirmation : « … » l'annonce. |
| DÉMARRER LE STREAM (titre du flyout) | Passer en direct | Même verbe que le bouton qui l'ouvre. |
| DÉMARRER | Démarrer le direct | Un bouton de confirmation dit ce qu'il déclenche. |
| ARRÊTER LE LIVE | ARRÊTER LE DIRECT | Lexique. |
| ARRÊTER (enregistrement) | ARRÊTER L'ENREGISTREMENT | Deux « ARRÊTER » coexistent dans le même panneau. |
| Enregistrer (Paramètres) | Appliquer | Lève l'homonymie avec l'enregistrement vidéo. |
| CRÉER LA SCÈNE, RENOMMER, SUPPRIMER (flyouts) | Créer la scène, Renommer, Supprimer | Capitales réservées aux actions d'antenne. |
| +   Ajouter une source | Ajouter une source (icône `Path` à gauche) | L'écart icône-texte vient d'un `Spacing`, pas d'espaces. |
| Suit les changements de scène, comme aujourd'hui | Suit les changements de scène à l'antenne | « comme aujourd'hui » n'a de sens que pour qui connaît l'ancienne version. |

### Typographie française

| Avant | Après |
| --- | --- |
| Ex: Match Live | Ex. : Match en direct |
| 44.1 kHz | 44,1 kHz |
| 1920x1080 (Full HD) | 1920 × 1080 (Full HD) |
| Paramètres → Comptes | Paramètres › Comptes |
| Scène active : {0} | Scène à l'antenne : {0} (espace insécable avant « : ») |

### Gabarits de messages

- **Info-bulle d'action :** verbe à l'infinitif + objet, puis la conséquence après un point-virgule. « Arrêter ce direct ; les autres continuent ».
- **Info-bulle d'un bouton désactivé :** la raison, puis comment la lever. « La pause n'est pas disponible avec ce format. Changez-le dans Paramètres › Sortie. »
- **Erreur :** ce qui a échoué, puis ce qu'on peut faire. Jamais de code d'exception seul.
- **Confirmation destructrice :** nommer ce qui sera perdu, et le bouton de confirmation reprend le verbe (« Supprimer les fichiers »), jamais « OK » ni « Oui ».
- **Raccourci :** entre parenthèses en fin d'info-bulle, touches séparées par « + » : « Mettre en pause (Ctrl + Maj + P) ».
