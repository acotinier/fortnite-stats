<p align="center">
  <img src="docs/banner.png" alt="Fortnite Stats" width="100%">
</p>

<p align="center">
  <a href="../../releases/latest"><b>Télécharger FortniteStats.exe</b></a>
  &nbsp;·&nbsp; Windows 10 et 11 (64 bits) &nbsp;·&nbsp; rien à installer
</p>

Fortnite enregistre chacune de tes parties dans un fichier `.replay`, mais le jeu n'en montre presque rien. **Fortnite Stats** lit ces fichiers au démarrage et en tire tout ce qu'ils contiennent : ta place, tes combats avec l'arme et la distance, ton trajet sur l'île, les zones de tempête et les coffres que tu as ouverts.

![Vue d'ensemble](docs/overview.png)

## Ce que l'app affiche

**Ta forme dans le temps.** Une barre par partie, de la plus ancienne à la plus récente : plus elle est haute, mieux tu as fini. Les victoires sont en or. Un clic ouvre la partie.

**Le détail de chaque partie.**

- Ta place, le mode de jeu, la date et la durée.
- La carte de l'île avec ton trajet, les zones successives de la tempête, tes éliminations, l'endroit où tu es tombé et les coffres que tu as ouverts ou cassés. Survoler un repère affiche le détail.
- Tes statistiques de fin de partie : éliminations, dégâts infligés et subis, précision, assistances, réanimations, distance parcourue, temps en jeu.
- Le déroulé de tes combats : adversaire (joueur ou bot), arme et rareté, distance du tir.
- Ton équipe, avec le niveau et les éliminations de chacun.

![Détail d'une partie](docs/match.png)

**Tes chiffres et tes records.** Victoires, top 10, place moyenne, éliminations par mort, coffres par partie, armes les plus efficaces, plus long tir, meilleure précision, résultats par mode.

**Un historique qui ne s'efface pas.** Fortnite supprime les anciens replays au fil des parties. L'app garde chaque partie lue, même quand son fichier a disparu.

<p align="center">
  <img src="docs/win.png" alt="Une victoire royale" width="49%">
  <img src="docs/loading.png" alt="Lecture des nouveaux replays" width="49%">
</p>

## Démarrer

1. Dans Fortnite, ouvre les **réglages**, onglet **Jeu**, et active **Enregistrer les replays**.
2. Joue une partie jusqu'à ton élimination ou la victoire. Un replay coupé en cours de partie ne contient pas de statistiques.
3. Télécharge [`FortniteStats.exe`](../../releases/latest) et lance-le.

L'exe contient tout ce qu'il faut, runtime .NET compris. Comme il n'est pas signé, Windows SmartScreen peut afficher un avertissement au premier lancement : clique sur **Informations complémentaires**, puis **Exécuter quand même**.

Au premier lancement, l'app lit tous tes replays (environ 10 secondes pour 40 parties). Ensuite, elle ne lit que les nouveaux.

## Tes données

Tout se passe sur ton ordinateur. L'app lit les replays dans `%LOCALAPPDATA%\FortniteGame\Saved\Demos` et range son historique dans `%LOCALAPPDATA%\FortniteStats`. Supprimer ce dossier remet l'app à zéro.

Le seul accès à internet sert à télécharger une fois l'image de l'île depuis [fortnite-api.com](https://fortnite-api.com). Sans connexion, la carte s'affiche sur un simple quadrillage.

## Limites connues

- **La carte est calée sur l'île de la saison 43.** Pour les parties d'une autre saison, le trajet s'affiche sans l'image de l'île.
- **Les coffres sont comptés à partir des données réseau du replay.** Quand un bâtiment s'effondre, ses coffres sont attribués au membre de l'escouade qui donnait des coups de pioche juste avant : c'est une déduction, pas une donnée du jeu.
- **Les noms des joueurs** sont ceux du replay : un joueur en mode anonyme ou streamer apparaît comme tel.
- Les formats de replay changent avec les mises à jour du jeu. Si une mise à jour casse la lecture, une nouvelle version de la bibliothèque de lecture la corrige en général.

## Compiler

Il faut le [SDK .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0) sur Windows.

```sh
dotnet publish -c Release -o dist
```

Le résultat est un `.exe` autonome dans `dist/`. Pour générer les captures de ce README sans montrer de vrais pseudos :

```sh
dist/FortniteStats.exe --anonymize --shot capture.png <élément de la liste> <hauteur de fenêtre>
```

## Crédits

- [FortniteReplayDecompressor](https://github.com/Shiqan/FortniteReplayDecompressor) (MIT) lit les fichiers `.replay`.
- La méthode de comptage des coffres reprend celle de [fortnite-chest-counter](https://github.com/Jose-AE/fortnite-chest-counter) (AGPL-3.0).
- [Barlow](https://github.com/jpt/barlow) (SIL Open Font License, voir `Fonts/OFL.txt`) pour la typographie.
- [fortnite-api.com](https://fortnite-api.com) pour l'image de l'île.

## Licence

[AGPL-3.0](LICENSE), comme le projet dont s'inspire le comptage des coffres.

Ce projet n'est ni affilié à Epic Games ni approuvé par Epic Games. Fortnite est une marque d'Epic Games, Inc.
