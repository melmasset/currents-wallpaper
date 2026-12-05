# Currents Wallpaper

App Windows qui remplace le fond d'écran par un rendu **ASCII-art animé** de la pochette de l'album *Currents* de Tame Impala (lignes violettes, ligne rouge, sphère métallique, écoulement autour de la sphère).

## Objectifs
- Rendu ASCII dynamique fluide (24 fps par défaut) de la pochette ; seul le courant rouge (ligne, abords de la sphère, traînée) bouge, le reste ne change pas de caractère.
- S'affiche **derrière les icônes du bureau**, icônes cliquables, sur tous les écrans.
- Faible consommation : CPU < 1 % ; pause quand la session est verrouillée, sur batterie, ou quand la fenêtre active couvre l'écran.
- Démarrage avec Windows, icône dans la zone de notification (Pause, Démarrer avec Windows, Réglages, Quitter).

## Contraintes
- Cible : Windows 10/11 uniquement.
- Rendu = la pochette elle-même, couleurs exactes. L'image n'est jamais incluse dans le dépôt ni l'app : l'utilisateur fournit sa copie (`--cover=chemin`, sinon `assets/cover.jpg` en dev — ignoré par git —, sinon `%APPDATA%\CurrentsWallpaper\cover.jpg`).
- Aucune modification permanente du fond d'écran système : restaurer l'état d'origine à la fermeture.

## Conventions
- Langue du code et des commits : anglais. Échanges avec l'utilisateur : français.
- Paramètres (fps, police, taille, ramp de caractères, atténuation/boost, vitesse, pauses) dans `%APPDATA%\CurrentsWallpaper\settings.json` (`Settings.cs`), écrit avec les valeurs par défaut au premier lancement.
- Mettre à jour ce fichier quand la stack, les commandes de build ou l'architecture changent.

## Architecture
- `Program.cs` : arguments, `TrayContext` (une `WallpaperWindow` par écran, menu, pauses, reconstruction si Explorer redémarre — message `TaskbarCreated` — ou si les écrans changent, vérification de l'accrochage toutes les 5 s).
- `Desktop.cs` : accrochage au bureau. Mise en page « raised » (24H2+, `Progman` en `WS_EX_NOREDIRECTIONBITMAP`) : enfant **layered** de `Progman`, juste sous `SHELLDLL_DefView`, le `WorkerW` système repoussé en dessous. Mise en page classique : enfant du `WorkerW` de premier niveau.
- `WallpaperWindow.cs` : fenêtre WinForms accrochée, avec un enfant `WS_EX_NOREDIRECTIONBITMAP` affiché par DirectComposition.
- `DCompPresenter.cs` : Direct3D 11 + swap chain de composition (Vortice). Le CPU envoie une texture d'une texel par cellule (couleur + index de glyphe) ; un pixel shader dessine les glyphes depuis un atlas.
- `AsciiRenderer.cs` : calcule les cellules (advection par flow-map à deux phases) ; `Render(Graphics…)` sert encore au `--snapshot`.
- `FlowField.cs` : champ de vitesse (écoulement potentiel autour de la sphère, sillage qui suit la traînée), nul hors du courant rouge.
- `CoverImage.cs` : chargement, effacement des titres, rainures uniformes en amont, remplissage des côtés (point de fuite mesuré).
- `Installer.cs` : installation par utilisateur (`%LOCALAPPDATA%\Programs\CurrentsWallpaper`, clé `HKCU\…\Run`).

## Points connus
- Windows 11 24H2+/26H2 : le bureau n'affiche **pas** le contenu GDI ni DirectX « redirigé » d'une fenêtre étrangère accrochée à `Progman` — seul le contenu **DirectComposition** est composé (c'est ce que fait Lively via WebView2). WPF retire de lui-même `WS_EX_LAYERED` : ne pas l'utiliser pour la fenêtre accrochée.
- La fenêtre doit être attachée **après** `Show()` (sinon WinForms la reparente sous sa parking window) et sans `WS_CLIPSIBLINGS`.
- `SendMessageTimeout(0x052C)` et l'accrochage déclenchent des `DisplaySettingsChanged`/`TaskbarCreated` : ne reconstruire que si les écrans ou `Progman` ont réellement changé, sinon boucle.
- Les captures d'écran de l'outil computer-use ne montrent une app que si elle est dans la liste autorisée (`currentswallpaper.exe`).
- Smart App Control : désactivé par l'utilisateur sur la machine de dev. Ne jamais chercher à le contourner.

## Commandes
Solution : `CurrentsWallpaper.slnx`, projet : `src/CurrentsWallpaper/` (net10.0-windows).
- Build : `dotnet build`
- Lancer (dev) : `dotnet run --project src/CurrentsWallpaper` (`--mode=window` : fenêtre normale pour déboguer ; `--snapshot=f.png` : une image 1920×1080 ; `--noflow`)
- Publier : `dotnet publish src/CurrentsWallpaper -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish`
- Installer / désinstaller : `publish\CurrentsWallpaper.exe --install` / `--uninstall`
