# Currents Wallpaper

Fond d'écran animé pour Windows : la pochette de l'album *Currents* (Tame Impala) convertie en **ASCII-art en couleurs**, avec la ligne rouge qui s'écoule autour de la sphère métallique. Il s'affiche **derrière les icônes du bureau** (qui restent cliquables), sur tous les écrans.

- Seul le courant rouge bouge (la ligne, l'abord de la sphère, la traînée) ; le reste de l'image ne change pas.
- Très léger : environ 0,5 % de processeur ; le dessin des caractères est fait par la carte graphique.
- Pause automatique : session verrouillée, PC sur batterie, ou fenêtre active en plein écran / agrandie.
- Démarre avec Windows ; icône dans la zone de notification (Pause, Démarrer avec Windows, Réglages, Quitter).
- Fonctionne sur Windows 10 et Windows 11, y compris 24H2 / 25H2 / 26H2 (nouveau bureau « raised »).

> **La pochette n'est pas fournie.** Elle est protégée par le droit d'auteur : tu dois utiliser ta propre copie de l'image (voir étape 2).

---

## Guide d'installation

### 1. Prérequis

- Windows 10 ou 11 (64 bits).
- **.NET 10 Desktop Runtime** (x64) : <https://dotnet.microsoft.com/download/dotnet/10.0> → *.NET Desktop Runtime* → *Windows x64*.
  Ou en une commande :
  ```powershell
  winget install Microsoft.DotNet.DesktopRuntime.10
  ```
- Une carte graphique compatible Direct3D 11 (toutes les cartes récentes, y compris intégrées).

### 2. Préparer la pochette

Récupère une image carrée de la pochette de *Currents* (JPG ou PNG, idéalement 1200×1200 ou plus) et enregistre-la sous :

```
%APPDATA%\CurrentsWallpaper\cover.jpg
```

Pour ouvrir ce dossier : `Win + R`, tape `%APPDATA%`, crée le dossier `CurrentsWallpaper` s'il n'existe pas, et mets-y `cover.jpg` (ou `cover.png`).

### 3. Installer l'application

#### Option A : télécharger l'exécutable (le plus simple)

1. Va dans l'onglet **[Releases](../../releases)** et télécharge `CurrentsWallpaper.exe`.
2. Ouvre un terminal PowerShell dans le dossier du téléchargement et lance :
   ```powershell
   .\CurrentsWallpaper.exe --install
   ```
   L'application est copiée dans `%LOCALAPPDATA%\Programs\CurrentsWallpaper`, ajoutée au démarrage de Windows, puis lancée.

> L'exécutable n'est pas signé : Windows SmartScreen peut afficher « Windows a protégé votre ordinateur ». Clique sur *Informations complémentaires* → *Exécuter quand même*. Si **Smart App Control** est activé, il peut bloquer l'exécutable ; dans ce cas, compile toi-même l'application (option B) ou décide toi-même de désactiver Smart App Control dans *Sécurité Windows*.

#### Option B : compiler depuis les sources

1. Installe le **SDK .NET 10** : `winget install Microsoft.DotNet.SDK.10`
2. Clone le dépôt et publie :
   ```powershell
   git clone https://github.com/melmasset/currents-wallpaper.git
   cd currents-wallpaper
   dotnet publish src/CurrentsWallpaper -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
   ```
3. (Facultatif) Place ta pochette dans `assets/cover.jpg` à la racine du dépôt : elle sera copiée automatiquement à l'installation. Le dossier `assets/` est ignoré par git.
4. Installe :
   ```powershell
   .\publish\CurrentsWallpaper.exe --install
   ```

### 4. Vérifier

Réduis tes fenêtres (`Win + D`) : la pochette animée apparaît derrière les icônes. Une icône *Currents Wallpaper* est dans la zone de notification (à côté de l'horloge, éventuellement dans la flèche `^`).

Si la pochette est introuvable, une notification l'indique : vérifie l'étape 2 puis relance l'application.

---

## Utilisation

Clic droit sur l'icône de la zone de notification :

| Menu | Effet |
|---|---|
| Pause | Fige l'animation |
| Démarrer avec Windows | Active / désactive le lancement automatique |
| Réglages… | Ouvre `settings.json` |
| Quitter | Ferme l'application et remet ton fond d'écran habituel |

### Réglages

Fichier `%APPDATA%\CurrentsWallpaper\settings.json` (créé au premier lancement). Relance l'application après modification.

| Clé | Défaut | Rôle |
|---|---|---|
| `Fps` | `24` | Images par seconde (1–60) |
| `FontName` | `"Consolas"` | Police à chasse fixe des caractères |
| `FontSize` | `6` | Taille de police : plus petit = plus de caractères = image plus fine |
| `Ramp` | `" .'`^\",:;Il!i><~+_-?][}{1)(\|\\/tfjrxnuvczXYUJCLQ0OZmwqpdbkhao*#MW&8%B@$"` | Caractères du plus clair au plus dense |
| `BackgroundDim` | `0.5` | Luminosité du fond de chaque case (0–1) |
| `GlyphBoost` | `1.35` | Luminosité des caractères |
| `FlowSpeed` | `1` | Vitesse de l'écoulement |
| `PauseOnBattery` | `true` | Pause sur batterie |
| `PauseWhenCovered` | `true` | Pause quand la fenêtre active couvre l'écran |

### Options en ligne de commande

| Option | Effet |
|---|---|
| `--install` / `--uninstall` | Installe (copie + démarrage automatique) / désinstalle |
| `--cover=chemin` | Utilise une autre image de pochette |
| `--mode=window` | Affiche dans une fenêtre normale (débogage) |
| `--snapshot=image.png` | Enregistre une image 1920×1080 et quitte |
| `--noflow` | Image fixe, sans écoulement |

---

## Désinstaller

```powershell
& "$env:LOCALAPPDATA\Programs\CurrentsWallpaper\CurrentsWallpaper.exe" --uninstall
```

Cela retire le démarrage automatique, ferme l'application et supprime le dossier du programme. Tes réglages et ta pochette restent dans `%APPDATA%\CurrentsWallpaper` (supprime-le à la main si tu veux tout effacer). Ton fond d'écran Windows n'est jamais modifié.

---

## Dépannage

- **Rien ne s'affiche derrière les icônes** : vérifie que l'icône est dans la zone de notification et que *Pause* n'est pas cochée. Une autre app de fond d'écran animé (Lively, Wallpaper Engine…) peut se placer au même endroit : ferme-la.
- **L'animation est figée** : c'est la pause automatique (fenêtre active en plein écran, batterie, session verrouillée). Désactive `PauseOnBattery` / `PauseWhenCovered` si besoin.
- **Après un redémarrage de l'Explorateur** ou un changement d'écran, le fond se reconstruit tout seul en quelques secondes.
- **Journal d'erreurs** : `%TEMP%\currents.log`.

---

## Fonctionnement technique

- **Accrochage au bureau** (`Desktop.cs`) : sur Windows 11 24H2+, l'icône du bureau (`SHELLDLL_DefView`) et le fond d'écran (`WorkerW`) sont des enfants de `Progman`, qui n'a plus de surface de redirection. La fenêtre de l'app devient un enfant *layered* de `Progman`, placé juste sous les icônes. Sur les versions précédentes, elle devient enfant du `WorkerW` créé par le message `0x052C`.
- **Affichage** (`DCompPresenter.cs`) : sur le nouveau bureau, seul le contenu **DirectComposition** des fenêtres étrangères est composé (ni GDI, ni DirectX classique). L'image passe donc par une swap chain de composition Direct3D 11 ; le CPU n'envoie qu'une valeur par case (couleur + caractère) et un pixel shader dessine les caractères à partir d'un atlas.
- **Animation** (`AsciiRenderer.cs`, `FlowField.cs`) : advection par *flow-map* à deux phases, sur un champ de vitesse = écoulement potentiel autour de la sphère + sillage qui suit la traînée, nul en dehors du courant rouge.
- **Image** (`CoverImage.cs`) : effacement des titres, rainures homogènes en amont, prolongement des côtés pour les écrans 16:9 selon le point de fuite mesuré sur la pochette.

Stack : C# / .NET 10, WinForms, [Vortice.Windows](https://github.com/amerkoleci/Vortice.Windows) (Direct3D 11, DXGI, DirectComposition).
