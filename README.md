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

**Ta forme dans le temps.** Chaque partie reçoit une note sur 100 qui mélange ta place, tes éliminations, tes assistances, tes dégâts et tes coffres, chacun comparé à tes autres parties. Une courbe suit cette note avec sa moyenne sur 5 parties. Dessous, le tableau de tes 12 dernières parties donne place, éliminations, assistances, dégâts, coffres et note, chaque chiffre coloré par rapport à toutes tes parties : plus la case est claire, mieux c'est. Un clic sur un point ou une ligne ouvre la partie.

**Le mode coffres.** Un interrupteur en haut à gauche met les coffres au premier plan, à la manière de [fortnite-chest-counter](https://github.com/Jose-AE/fortnite-chest-counter) :

- ta session du jour : un anneau qui se remplit vers ton objectif de coffres (réglable, 50 par défaut), le détail partie par partie (ouverts, cassés, coéquipiers) et ton rythme ;
- un grand compteur de tous tes coffres, ouverts ou cassés, avec ceux de ton équipe et la chance d'obtenir le jeton de la boutique (1 sur 137 500 par coffre) ;
- la carte de toutes tes fouilles, pour voir où tu reviens le plus ;
- les coffres par jour, en clair les jours où l'objectif est atteint, et tes records (meilleure partie, meilleure journée, meilleur rythme, premier coffre moyen) ;
- dans chaque partie, les coffres numérotés sur la carte dans l'ordre de fouille, et le déroulé qui mêle fouilles et combats ;
- la note et la courbe donnent alors plus de poids aux coffres.

![Le mode coffres](docs/chests.png)

Le mode et l'objectif sont gardés d'un lancement à l'autre.

**Le détail de chaque partie.**

- Ta place, le mode de jeu, la date et la durée.
- La carte de l'île avec ton trajet, les zones successives de la tempête, tes éliminations, l'endroit où tu es tombé et les coffres que tu as ouverts ou cassés. Survoler un repère affiche le détail.
- Sa note sur 100, et pour chaque chiffre clé l'écart à ta moyenne.
- Tes statistiques de fin de partie : éliminations, dégâts infligés et subis, précision, assistances, réanimations, distance parcourue, temps en jeu.
- Le déroulé de tes combats : adversaire (joueur ou bot), arme et rareté, distance du tir.
- Ton équipe, avec le niveau et les éliminations de chacun.

![Détail d'une partie](docs/match.png)

**Tes chiffres et tes records.** Rangés en résultats, combat, butin et trajet : victoires, top 10, place moyenne, éliminations par mort, assistances, dégâts et coffres par partie, avec la tendance de tes 10 dernières parties. Puis tes armes les plus efficaces, tes records et tes résultats par mode.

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

Le résultat est un `.exe` autonome dans `dist/`. Depuis Linux ou macOS, ajoute `-p:EnableWindowsTargeting=true`. Pour générer les captures de ce README sans montrer de vrais pseudos :

```sh
dist/FortniteStats.exe --anonymize --shot capture.png <élément de la liste> <hauteur de fenêtre>
```

Ajoute `--chests` pour une capture en mode coffres.

## Crédits

- [FortniteReplayDecompressor](https://github.com/Shiqan/FortniteReplayDecompressor) (MIT) lit les fichiers `.replay`.
- La méthode de comptage des coffres reprend celle de [fortnite-chest-counter](https://github.com/Jose-AE/fortnite-chest-counter) (AGPL-3.0).
- [Barlow](https://github.com/jpt/barlow) (SIL Open Font License, voir `Fonts/OFL.txt`) pour la typographie.
- [fortnite-api.com](https://fortnite-api.com) pour l'image de l'île.

## Licence

[AGPL-3.0](LICENSE), comme le projet dont s'inspire le comptage des coffres.

Ce projet n'est ni affilié à Epic Games ni approuvé par Epic Games. Fortnite est une marque d'Epic Games, Inc.
