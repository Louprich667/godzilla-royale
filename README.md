# 🦖 Godzilla Royale — jeu en réalité augmentée projeté sur une maquette

Un jeu de plateau **physique + numérique**. La maquette reproduit fidèlement le vrai quartier de la **Rue Royale** à Bruxelles et la **HE2B ISIB**, l'école où je suis étudiant. La carte est **projetée sur la maquette 3D**, une IA cherche son chemin dans les rues jusqu'à l'ISIB, et le joueur la bloque en posant **une vraie figurine de Godzilla** sur la maquette. Une webcam voit la figurine en temps réel.

Projet réalisé seul pour **Brotaru**, rendez-vous mensuel du jeu vidéo à Bruxelles, accueilli ce mois-ci par la **HE2B ISIB**.

<p align="center">
  <img src="docs/media/godzilla_royale_carre.jpg" width="49%" alt="La maquette, la carte projetée, Godzilla et la victoire">
  <img src="docs/media/demo.gif" width="49%" alt="Partie en accéléré : Godzilla bloque l'IA, la ville brûle">
</p>

---

## Principe du jeu

- L'IA part d'un point aléatoire et veut atteindre l'**ISIB** par les rues.
- Tour par tour : l'IA avance, puis le joueur déplace Godzilla pour **bloquer une rue**. Godzilla laisse des **décombres** qui restent bloquants.
- **Victoire de Godzilla** : l'IA n'a plus aucun chemin → la ville prend feu 🔥.
- **Victoire de l'IA** : elle atteint l'ISIB (ou le chrono de 3 min est écoulé).

## Comment ça marche

```
 Projecteur (plafond) ──► Maquette 3D ◄── Webcam C270 (en haut)
        ▲                     │                    │
        │                     ▼                    ▼
   Unity : carte + IA    Figurine Godzilla   Détection par logique floue
        ▲                                          │
        └──────────── position de Godzilla ◄───────┘
```

| Brique | Technique |
|---|---|
| **Calage projecteur → maquette** | Caméra Unity en perspective placée comme le projecteur + **homographie** sur les 4 coins du socle (`ProjectionCalibrator.cs`) |
| **Réseau de rues** | Grille de cases extraite au lancement du maillage de la route du modèle 3D, sans les cases sous les bâtiments (`StreetGrid.cs`) |
| **IA** | **A\*** 8 directions (heuristique octile, tas binaire), recalcul dès qu'une rue est bloquée (`AStar.cs`, `EscapeAI.cs`) |
| **Calibration webcam automatique** | Le jeu projette 12 pastilles l'une après l'autre, les retrouve par différence d'images → homographie webcam → carte aux moindres carrés avec rejet des points aberrants |
| **Détection de Godzilla** | **Logique floue** (Mamdani) sur chaque pixel : teinte, saturation, luminosité, différence avec le fond. Les taches sont notées en flou (taille, intensité), avec hystérésis et apprentissage en ligne de la teinte (`GodzillaDetectorFuzzy.cs`) |
| **Boucle projecteur → figurine** | Ce qui est projeté sur la figurine change sa couleur vue par la webcam → le jeu projette un **disque blanc** sous Godzilla (éclairage constant) |
| **Webcam** | Lue via **ffmpeg** (DirectShow, MJPEG 1280×720) dans un thread, car `WebCamTexture` perd le flux dans le Build (`WebcamSource.cs`) |
| **Ambiance** | Voix d'annonceur, musique 8-bit générée en Python, feu / confettis en particules, lapins, voitures et arbres animés (`CityLife.cs`) |

## Matériel

- PC Windows + **projecteur** (fixé au plafond, oblique)
- **Webcam Logitech C270** au-dessus de la maquette
- Maquette 3D du quartier + figurine Godzilla imprimée en 3D (couleur vive, mate)

## Lancer le projet

1. Ouvrir le dossier avec **Unity 2022.3.62f3**, scène `Assets/Scenes/SampleScene.unity`.
2. Installer **ffmpeg** (`winget install Gyan.FFmpeg`) pour la webcam.
3. Calibrer le projecteur (touche **Y**, puis caler les 4 coins, **Entrée**).
4. Au lancement, **retirer Godzilla** pendant la calibration automatique de la webcam.
5. **Espace** pour démarrer une partie.

### Touches

| Touche | Action |
|---|---|
| Espace | Démarrer / finir son tour |
| O | Réglages (durées, vitesse IA, détection, son…) |
| K | Recalibrer la webcam |
| F | Mode test (le cercle suit la figurine) |
| H | Cacher le chemin de l'IA |
| F12 | Images de diagnostic de la webcam |
| F1 / F2 | Aperçu des fins (feu / confettis) |

## Arborescence

```
Assets/Scripts/ProjectionCalibrator.cs   calage projecteur
Assets/Scripts/Jeu/                      jeu, IA, détection, effets
Assets/Resources/                        voix, sons, shaders
Outils/                                  génération des voix et de la musique (Python)
```

## Crédits

- Figurine : modèle « Godzilla (Easy Print) » sur Thangs (CC BY-NC-ND), **non inclus** dans ce dépôt.
- Voix : synthèse neurale (edge-tts). Musique et bruitages : générés par code (`Outils/generer_sons.py`).
- Godzilla est une marque de Toho Co., Ltd. Projet étudiant non commercial.
