# IA Foot : gameplay

## Mise en place
- **Option A (décor du pack)** : dupliquer `Lightning Poly/.../Demo Scene`, l'ouvrir, puis menu **IA Foot > Configurer le match dans la scène ouverte**.
- **Option B (scène minimale)** : menu **IA Foot > Créer une nouvelle scène de match** (terrain, buts, murs invisibles, caméra). Elle est sauvegardée dans `Assets/IAFoot/Scenes/`.

Ensuite, vérifier la taille des zones de but (boîtes colorées dans la vue Scene, objet `GoalTrigger`) et lancer Play.

## Positions de départ aléatoires

Dans `Arena > Match Manager`, ouvrir `Random Spawns` sous **Apparitions aléatoires**.
Le tirage est activé par défaut, pour les joueurs actifs et le ballon, quel que soit leur contrôleur
(humain, bot ou modèle). Il a lieu au début du match et à chaque nouvelle manche : but, timeout
d'un agent, sortie du ballon ou appel à `RestartRound`.

| Réglage | Valeur initiale | Effet |
|---|---|---|
| `Enabled` | coché | Décocher pour réutiliser exactement `BallSpawn` et les points des équipes. |
| `Area Center` | `(0, 0)` | Centre X/Z dans le repère local de l'arène. |
| `Area Size` | `(2.6, 1.4)` | Dimensions X/Z de la zone ; rectangle cyan dans la vue Scene. |
| `Minimum Distance` | `0.4` | Distance horizontale minimale entre les centres de tous les objets. |
| `Clearance` | `0.05` | Marge supplémentaire entre leurs empreintes et au bord de la zone. |
| `Seed` | `0` | Nouvelle séquence à chaque lancement. Une graine positive reproduit la séquence des placements. |

Les positions sont tirées dans toute la zone, sans réserver une moitié à chaque équipe.
La zone initiale reste à l'intérieur du terrain de démonstration, à distance des cages.
Pour un autre terrain, ajuster son centre et ses dimensions dans l'Inspector.

### Placement autour du ballon

`Mode = Around Ball` conserve le ballon aléatoire dans toute la zone jouable et tire les joueurs
autour de lui. Le bleu commence à gauche du rouge dans le repère **local du terrain** ; le ballon
peut être entre eux ou du même côté des deux joueurs. Ce réglage est activé dans la scène Demo
et le prefab Arena. `Mode = Free` retrouve les positions indépendantes précédentes.

| Réglage | Valeur initiale | Sens |
| --- | --- | --- |
| `Near Goal Distance` | `(0.4, 0.55)` | intervalle joueur–ballon près de son propre but |
| `Far Goal Distance` | `(0.55, 0.8)` | intervalle joueur–ballon loin de son propre but |
| `Angle Degrees` | `(-180, 180)` | cercle complet ; `0` pointe vers son camp |

Les distances sont horizontales, en unités monde. Les deux bornes sont interpolées selon la distance
ballon–but défendu, divisée par la distance entre les buts et bornée à 1. Le joueur près de son but
est donc placé plus près **en moyenne**, pas nécessairement plus près que son adversaire à chaque tirage.
`Minimum Distance` et la taille des colliders imposent toujours une séparation minimale.

On tire le ballon, puis une configuration entière de joueurs. Une configuration hors terrain,
inversant bleu/rouge ou heurtant un obstacle est rejetée, sans rabattre les positions contre les murs.
Si les essais échouent, une nouvelle position du ballon est tirée ; après un nombre borné de tentatives, les points fixes
servent de repli avec un avertissement. Les contraintes peuvent donc biaiser la distribution près des
bordures ; ce n'est pas un tirage uniforme de toutes les configurations possibles.
Les orientations initiales restent dirigées vers le but adverse. Le mode fonctionne aussi en solo.

Les hauteurs des points fixes sont conservées, les joueurs regardent vers leur but adverse,
et les vitesses et états de jeu sont réinitialisés comme lors d'un coup d'envoi habituel.

Le placement vérifie la présence d'un sol, l'absence de pénétration des colliders dans les obstacles
ou les zones de but, et l'espacement des objets. Il est calculé entièrement avant d'être appliqué,
avant les événements qui démarrent les épisodes. Si la zone est trop petite ou encombrée, les points
fixes sont conservés et un avertissement apparaît dans la Console. Il faut alors corriger les réglages.
Les joueurs inactifs au lancement sont ignorés, notamment dans une scène solo.

Le générateur aléatoire est propre aux apparitions : il ne change pas celui des politiques ou du bot.
Une graine fixe reproduit les placements avec la même scène, les mêmes objets actifs et les mêmes
réglages, mais ne rend pas les actions ni la physique du match entièrement déterministes.
Pour comparer des checkpoints, garder la même configuration d'apparitions et relancer Play entre
les évaluations avec la même graine positive. Les observations, récompenses et messages du pont
restent identiques ; aucun changement Python n'est nécessaire.

Vérifications : hors Play, menu **IA Foot > Tests > Vérifier les apparitions aléatoires**.
Elles couvrent le 2v2, le solo, les obstacles et buts, les seeds, les remises à zéro, l'ordre
des événements, le repère de l'arène et les configurations impossibles.
La vérification en ligne de commande ajoute un vrai passage en Play avec `FootAgent` et
`SimpleBotInput` : inscription des équipes avant `Start`, démarrage des épisodes et déplacement
des deux joueurs après une remise en jeu aléatoire puis fixe. Le pont ne se connecte pas à Python.
Exécuter cette commande dans une copie de test du projet : elle crée une scène temporaire.

```powershell
& 'C:\Program Files\Unity\Hub\Editor\6000.3.10f1\Editor\Unity.exe' -batchmode -nographics -projectPath . -executeMethod IAFoot.Editor.RandomSpawnChecks.RunPlayModeBatch -logFile random-spawn-checks.log
```

## Contrôles
| Action | Joueur 1 | Joueur 2 | Manette |
|---|---|---|---|
| Déplacement | ZQSD (WASD) | Flèches | Stick gauche |
| Tir (maintenir = plus fort) | Espace | Ctrl droit / Pavé 0 | A / Gâchette droite |
| Tacle | Maj gauche | Maj droit / Pavé 1 | B |
| Saut | E | Pavé 2 / Entrée du pavé | Y |

## Le jeu (menu + match, `.exe` Windows)

Scènes `Scenes/Menu.unity` et `Scenes/Match.unity`, scripts dans `Scripts/Game/`. Le menu règle le mode (1v1, 2v2, 3v3),
l'IA adverse, l'IA de chaque coéquipier et la durée (1, 2, 3 ou 5 min). Les IA jouent sans Python.

- **Essayer** : ouvrir `Scenes/Menu.unity`, puis Play.
- **Compiler** : menu *IA Foot > Jeu > 2. Compiler le jeu*, qui crée `Builds/IA_Foot/IA_Foot.exe`.
- **Après un changement d'arène** : *IA Foot > Jeu > 1. Créer les scènes du jeu*. Cette commande remplace les deux scènes,
  donc les retouches faites à la main y sont perdues. Le catalogue d'IA, lui, est conservé.
- **Modèles** : `Game/AICatalog.asset`. Une IA sans modèle pour un mode y est affichée « Indisponible » (MAPPO en 3v3).
  Pour chaque IA, régler aussi les observations de son entraînement :

  | IA | Modes | Observations | Format | Places (coéquipiers, adversaires) | Décodeur |
  |---|---|---|---|---|---|
  | DQN Rainbow | 1v1, 2v2, 3v3 | 78 | `Full` (10 valeurs par autre joueur) | 2, 3 | `discrete` |
  | PPO | 1v1 | 46 | `Compact` (6 valeurs par autre joueur) | 1, 2 | `direct_logits` (tirage aléatoire) |
  | MAPPO | 2v2 | 46 | `Compact` | 1, 2 | `direct_logits` (tirage aléatoire) |

Les modèles DQN (`IA_1v1`, `IA_2v2`, `IA_3v3`) viennent de l'entraînement en ligue : un réseau par mode (51, 61 et 71 M
de transitions). Méthode et scores : `README_DQN.md` du dépôt Python.

Commandes du jeu : ZQSD ou flèches pour bouger, souris pour s'orienter, clic gauche pour tirer (maintenir pour charger),
clic droit ou Maj pour tacler, Espace pour sauter, Échap pour la pause. À la manette : stick gauche pour bouger, stick
droit pour s'orienter, RT ou A pour tirer, B pour tacler, Y pour sauter, Start pour la pause.

Polices Anton et Barlow sous licence SIL OFL (`Game/Fonts/`).

## Architecture
```
Arena (MatchManager)          score, manches, règles, événements ; pas de singleton, donc duplicable
├── Ball (SoccerBall)         traînée de l'air, effet Magnus, roulement
├── Goal_Blue / Goal_Red
│   └── GoalTrigger (GoalZone)  but validé quand le ballon est entièrement dedans ET entré par l'ouverture
│                               (face verte dans la vue Scene ; côté, arrière et dessus refusés), puis animation
├── Blue_Player_0 (PlayerController + PlayerVisuals + HumanPlayerInput)
├── Red_Player_0  (PlayerController + PlayerVisuals + SimpleBotInput)
├── SpawnPoints / BallSpawn
└── MatchUI (ScoreboardUI)
```

- **PlayerController** ne lit aucune entrée. Un "cerveau" le pilote via :
  `SetMoveInput(Vector3)`, `StartCharge()` / `ReleaseCharge()`, `Shoot(power01, curve)`, `Tackle()`, `Jump()`.
- **Cerveaux** : `HumanPlayerInput`, `SimpleBotInput` ou `FootAgent` (IA, voir plus bas). Un seul cerveau actif par joueur.
- **2v2** : ajouter des personnages dans `MatchManager > teams > players` ; les points `*_1` sont déjà créés.
- **Règles** : assets `MatchRule` dans `Assets/IAFoot/Settings` (score limite, temps limite + but en or,
  ballon sorti). Pour une nouvelle règle : hériter de `MatchRule`, créer l'asset, l'ajouter à `rules`.

## Entraînement (remplace ML-Agents)
Chaîne maison : Unity enregistre les parties et les envoie par batchs à un back-end Python, qui renvoie des
modèles installés à chaud sur les agents. Détails du protocole et des formats : [`python/README.md`](../../python/README.md).

Mise en route :
1. Menu **IA Foot > Entraînement > Préparer la scène** : chaque joueur reçoit un `FootAgent`, un objet
   `TrainingBridge` est créé, les temps morts entre manches sont mis à zéro.
2. Dans `python/` : `python train.py`.
3. Play. Pour rejouer soi-même : **IA Foot > Entraînement > Revenir au mode jeu**.

| Script | Rôle |
|---|---|
| `Learning/FootAgent` | cerveau IA d'un joueur : observe, demande une action à la politique, l'applique, calcule les récompenses, enregistre la transition |
| `Learning/TrainingBridge` | un par scène : regroupe les transitions, envoie un batch au seuil `Batch Size`, reçoit et installe les modèles |
| `Learning/FootSpaces` | définition des observations (28 + 10 par autre joueur : 58 en 1v1 avec les réglages par défaut, repère d'équipe) et des actions (7 valeurs) |
| `Learning/Core/` | C# pur sans dépendance Unity : protocole, modèles, décodeurs d'actions, buffer, client TCP |

À savoir :
- **Épisode** = une manche. Fin sur un but (`terminated`) ou coupure après `Max Episode Steps` décisions (`truncated`).
- **Sans modèle reçu**, les agents explorent au hasard (modèle version 0) et l'enregistrement fonctionne déjà.
- **Récompenses** réglables sur chaque `FootAgent` : but marqué / encaissé, ballon qui va vers le but adverse,
  contact avec le ballon, temps qui passe.
- **Comportement** (`Behavior Name`) : les agents de même nom partagent modèle et enregistrement. Donner
  deux noms différents aux deux équipes permet de les entraîner séparément.
- **Adversaire fixe** : décocher `Record Experience` sur un agent, ou lui laisser le `SimpleBotInput`.
- **Jouer sans Python** : cocher `Save Received Models` sur le `TrainingBridge`, puis glisser le fichier
  `.bytes` obtenu dans `Initial Models`.
- **Entraînement parallèle** : voir ci-dessous (N arènes à partir d'un prefab, un seul `TrainingBridge`).

## Entraînement parallèle (N arènes)
L'arène est dupliquée N fois au lancement. Chaque copie est un match
indépendant, mais tous les agents parlent au même `TrainingBridge` :
- les transitions des N arènes remplissent **le même batch** (le gain réel dépend du coût de simulation) ;
- chaque modèle reçu de Python est installé **en une fois sur les agents de toutes les arènes**.

Rien ne change côté Python : les trajectoires restent séparées par `agent_id` / `episode_id`, uniques
dans toute la scène. Le message `hello` indique l'arène de chaque agent (`arena`) et `train.py` affiche
le nombre d'arènes connectées.

Mise en route (après **Préparer la scène**) :
1. **IA Foot > Entraînement parallèle > 1. Enregistrer l'arène en prefab** → `Assets/IAFoot/Prefabs/Arena.prefab`.
   L'arène de la scène devient une instance de ce prefab.
2. **IA Foot > Entraînement parallèle > 2. Dupliquer l'arène** → crée l'objet `ArenaReplicator`.
3. Régler `Arena Count` sur l'`ArenaReplicator`, puis Play.

| Réglage (`ArenaReplicator`) | Défaut | Effet |
|---|---|---|
| `Arena Prefab` / `Scene Arena` | remplis par le menu | prefab de secours ; arène de la scène (n°0, origine de la grille) |
| `Clone Scene Arena` | coché | copie les réglages de l'arène de scène, y compris ses modifications non appliquées au prefab ; décoché = copies du prefab |
| `Arena Count` | 32 | nombre total d'arènes, celle de la scène comprise (32 arènes = 64 agents) |
| `Columns` | 0 | colonnes de la grille (0 = la plus carrée possible) |
| `Auto Spacing` / `Margin` | coché / 2 | espacement = emprise de l'arène n°0 (colliders + rendus) + marge |
| `Spacing` | (8, 6) | pas X/Z utilisé si l'espacement automatique est décoché |
| `Render Copies` | décoché | copies invisibles : le GPU ne dessine que l'arène n°0 (physique et entraînement inchangés) |
| `Show Copies UI` | décoché | seul le tableau de score de l'arène n°0 est affiché |
| `Offset Spawn Seeds` | coché | avec une graine d'apparition positive, chaque copie reçoit une graine différente |

À savoir :
- **Par défaut, les copies viennent de l'arène de la scène**, avant le démarrage des matchs. Un changement
  de comportement, de bot, de récompenses ou d'apparitions concerne donc toutes les copies. Le prefab sert
  quand aucune arène de scène n'est indiquée. Avec `Clone Scene Arena` décoché, appliquer les changements
  au prefab via **Entraînement parallèle > Appliquer les modifications de l'arène au prefab** ; sinon
  un avertissement signale les divergences. Les références aux joueurs, ballon et buts doivent rester
  internes à l'arène.
- Les copies sont créées dans l'`Awake` de l'`ArenaReplicator` et nommées `Arena_00`, `Arena_01`...
- `python train.py` accélère la simulation x10 par défaut (`--time-scale 1` pour regarder en temps réel).
  Le coût CPU augmente avec N : surveiller les FPS, et masquer les copies si le rendu devient limitant.

Vérification (Play réel en batchmode, dans une copie de test du projet ; pour tester aussi les vrais batchs
et modèles, définir `IAFOOT_CHECK_PYTHON=1` et lancer avant `python train.py --resend-every 2`) :
```powershell
& 'C:\Program Files\Unity\Hub\Editor\6000.3.10f1\Editor\Unity.exe' -batchmode -nographics -projectPath . -executeMethod IAFoot.Editor.ArenaReplicatorChecks.RunPlayModeBatch -logFile arena-checks.log
```

`IAFOOT_CHECK_ARENAS=32` teste 32 terrains. `IAFOOT_CHECK_SNAPSHOT=1` teste deux comportements :
`Foot` enregistre, `FootSnapshot` joue sans enregistrer. Le prefab de test reste volontairement en
self-play pour vérifier que les copies suivent bien les réglages de la scène. `IAFOOT_CHECK_PORT`
permet d'utiliser un serveur de test distinct. Les tests vérifient aussi qu'un reset n'affecte pas
un autre terrain. Le serveur utilisé dans ce cas doit charger les deux politiques.

## Entraînement sans surveillance et vidéo (`TrainingVideoRunner`)
`Assets/IAFoot/Editor/TrainingVideoRunner.cs` lance la Demo Scene en Play en **batchmode** (sans fenêtre), pour
entraîner pendant des heures sans faire chauffer la machine :
- plafond de 30 images/s (`-fps`) : sans lui, Unity tourne à pleine vitesse en batchmode ;
- caméra coupée hors des clips, et un clip MP4 à vitesse réelle toutes les `-clipEvery` secondes (Unity Recorder),
  filmé d'en haut sur l'arène n°0, dans `-videoDir` (par défaut `Recordings/`, ignoré par git) ;
- réglages appliqués à l'arène de la scène avant Play (les copies en héritent), **sans modifier la scène** :
  nombre d'arènes, récompenses, adversaire, port.

```powershell
& 'C:\Program Files\Unity\Hub\Editor\6000.3.10f1\Editor\Unity.exe' -batchmode -projectPath . `
  -executeMethod IAFoot.EditorTools.TrainingVideoRunner.Run -arenas 16 -fps 30 `
  -clipEvery 1200 -clipSeconds 60 -videoDir Recordings\mon_run -opponent snapshot -recordSnapshot true `
  -distanceToBall 0.02 -ballTouch 0 -logFile Logs\mon_run.log
```

| Option | Effet |
| --- | --- |
| `-opponent snapshot` / `bot` | Rouge = adversaire figé envoyé par Python (`FootSnapshot`), ou bot scripté (`SimpleBotInput`) |
| `-recordSnapshot true` | l'adversaire figé enregistre aussi ses parties : deux fois plus de données pour un DQN (hors politique) |
| `-recordBot true` | avec `-opponent bot` : le `FootAgent` du bot reste actif en **démonstrateur** (comportement `FootDemo`, case *Demonstrator*). Il n'agit pas, il enregistre ce que le bot joue (déplacement moyen, tir, tacle) pour l'apprentissage par imitation (Python `--demo-ratio`) |
| `-distanceToBall`, `-ballTouch`, `-ballTowardGoal`, `-timePerSecond` | récompenses des `FootAgent` (absent = valeur de la scène) |
| `-port` | port du serveur Python (ex. une évaluation sur 5006 pendant un entraînement sur 5005) |

Arrêt propre : créer le fichier `<videoDir>/STOP`. Unity quitte Play, et Python sauvegarde son checkpoint.

**Plus vite** : le thread principal d'Unity plafonne vers 16 arènes. Au-delà, on lance **plusieurs instances** sur des
copies du projet (Assets, Packages, ProjectSettings copiés dans un dossier **au chemin court**, sinon Windows casse le
cache de paquets), toutes connectées au même serveur Python.

**Filmer à la main** : Window > General > Recorder > Recorder Window, Add Recorder > Movie (source Game View, MP4),
puis Start Recording pendant Play. En x10, la vidéo est accélérée x10 (cadence d'images fixe).
