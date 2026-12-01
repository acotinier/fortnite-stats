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

**Tes chiffres en un coup d'œil.** La vue d'ensemble range tes chiffres en résultats, combat, butin et trajet : victoires, top 10, place moyenne, éliminations par mort, assistances, dégâts, précision et coffres par partie, avec la tendance de tes 10 dernières parties.

**Ta forme dans le temps.** Chaque partie reçoit une note sur 100 : ta place compte pour 30 %, tes éliminations, tes dégâts et tes coffres pour 20 % chacun, tes assistances pour 10 %, chaque critère comparé à tes autres parties. Une courbe suit cette note avec sa moyenne sur 5 parties. Dessous, le tableau de tes 12 dernières parties colore chaque chiffre par rapport à toutes tes parties : plus la case est claire, mieux c'est. Suivent tes armes les plus efficaces, tes records et tes résultats par mode.

**Tes coéquipiers.** Les joueurs avec qui tu joues le plus : nombre de parties ensemble en duo, trio ou escouade, part de victoires et de tops 10, place moyenne, ses éliminations par partie, coffres de l'équipe par partie et ta note moyenne avec chacun. Survoler un joueur affiche le détail.

![Tes coéquipiers](docs/mates.png)

**La page Coffres**, à la manière de [fortnite-chest-counter](https://github.com/Jose-AE/fortnite-chest-counter) :

- le total de tes coffres, ouverts ou cassés, avec ceux de tes coéquipiers, ton rythme de fouille et la chance d'obtenir le jeton de la boutique (1 sur 137 500 par coffre) ;
- ta dernière session, partie par partie : coffres ouverts, cassés et ceux de l'équipe ;
- tes coffres partie après partie et jour par jour ;
- la carte de toutes tes fouilles, pour voir où tu reviens le plus ;
- tes records : meilleure partie, meilleure journée, meilleur rythme, premier coffre moyen.

![La page Coffres](docs/chests.png)

**Ta carrière, en option.** Avec une clé gratuite de [fortnite-api.com](https://dash.fortnite-api.com), la page Carrière ajoute tes statistiques officielles : toutes tes parties, pas seulement celles dont tu as le replay. Saison en cours ou toute ta carrière, tous appareils ou clavier-souris, manette, tactile : parties, victoires, éliminations, élims par mort, temps de jeu, joueurs survécus, niveau du passe de combat, et le détail par mode avec le haut du classement. Une comparaison montre aussi si tes replays donnent une image fidèle de ta saison.

![La page Carrière](docs/career.png)

**Le détail de chaque partie.**

- Ta place, le mode de jeu, la date, la durée et la note de la partie.
- La carte de l'île avec ton trajet, les zones successives de la tempête, tes combats et tes coffres. Un filtre **Tout, Combats, Coffres** s'applique à la fois à la carte et au déroulé ; en mode Coffres, ils sont numérotés dans l'ordre de fouille. Survoler un repère affiche le détail.
- Tes chiffres de la partie, chacun avec l'écart à ta moyenne : éliminations, assistances, dégâts, précision, coffres, temps en jeu, et le reste en dessous.
- Le déroulé : adversaire (joueur ou bot), arme et rareté, distance du tir, coffres avec leur heure.
- Ton équipe, avec le niveau et les éliminations de chacun.
- Les boutons **Précédente** et **Suivante**, ou les flèches du clavier, passent d'une partie à l'autre.

![Détail d'une partie](docs/match.png)

**Pensée pour le plein écran.** Quand la fenêtre est large (agrandie sur un écran 1080p, par exemple), les pages passent sur plusieurs colonnes : dans une partie, la carte, tes chiffres, ton équipe et le déroulé tiennent sur un seul écran.

**Des nouvelles parties sans relancer l'app.** Le bouton **Chercher de nouvelles parties** (ou F5) lit les replays enregistrés depuis l'ouverture de l'app.

**Pendant que tu joues.** L'app détecte le lancement de Fortnite : tant que le jeu tourne, elle cherche un nouveau replay toutes les 5 minutes (et une dernière fois à sa fermeture), et affiche un petit overlay avec ta session du jour à côté de tes chiffres globaux (ceux de tous les replays lus). L'overlay laisse passer les clics et ne touche pas au jeu ; il demande le mode **plein écran fenêtré**. L'app doit rester ouverte. Le bouton **Afficher l'overlay**, en bas à gauche, permet aussi de l'essayer sans lancer le jeu.

| Raccourci | Effet |
| --- | --- |
| **Ctrl+Maj+O** | afficher ou masquer l'overlay |
| **Ctrl+Maj+C** | passer en mode compact, une colonne très fine collée au bord de l'écran, et en revenir |
| **Ctrl+Maj+P** | mode déplacement : glisse le panneau, règle l'opacité à la molette, puis refais le raccourci |

La position, la forme et l'opacité sont retenues. Les deux derniers raccourcis ne sont actifs que quand l'overlay est affiché.

**Toujours à jour.** Au démarrage, l'app regarde si une version plus récente est sortie. Si oui, un encart apparaît en bas à gauche : **Mettre à jour** télécharge la nouvelle version, remplace l'exe et relance l'app, sans toucher à ton historique.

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

L'app n'accède à internet que pour deux choses, sans rien envoyer qui te concerne :

- télécharger une fois l'image de l'île depuis [fortnite-api.com](https://fortnite-api.com) ; sans connexion, la carte s'affiche sur un simple quadrillage ;
- demander à GitHub, à chaque lancement, le numéro de la dernière version, puis télécharger la mise à jour si tu cliques sur **Mettre à jour**.

Si tu actives la page Carrière, l'app interroge aussi fortnite-api.com avec ton pseudo Epic et ta clé API, quand tu ouvres la page. La clé est enregistrée dans `%LOCALAPPDATA%\FortniteStats\settings.json` ; **Désactiver** l'efface.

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

L'élément 0 est la vue d'ensemble, 1 la page Coffres, 2 la page Carrière, les suivants les parties. Options : `--wide` pour une fenêtre agrandie, `--scroll=<pixels>` pour descendre dans la page, `--chests` pour filtrer une partie sur ses coffres, `--lifetime` pour la carrière au lieu de la saison, `--loading` pour l'écran de chargement, `--overlay` pour le panneau affiché par-dessus le jeu (avec `--compact` pour sa forme fine).

## Crédits

- [FortniteReplayDecompressor](https://github.com/Shiqan/FortniteReplayDecompressor) (MIT) lit les fichiers `.replay`.
- La méthode de comptage des coffres reprend celle de [fortnite-chest-counter](https://github.com/Jose-AE/fortnite-chest-counter) (AGPL-3.0).
- [Barlow](https://github.com/jpt/barlow) (SIL Open Font License, voir `Fonts/OFL.txt`) pour la typographie.
- [fortnite-api.com](https://fortnite-api.com) pour l'image de l'île.

## Licence

[AGPL-3.0](LICENSE), comme le projet dont s'inspire le comptage des coffres.

Ce projet n'est ni affilié à Epic Games ni approuvé par Epic Games. Fortnite est une marque d'Epic Games, Inc.
