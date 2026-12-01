using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using IAFoot.Learning;
using UnityEngine;

namespace IAFoot.Training
{
    /// <summary>
    /// Programme d'entraînement compilé, sans éditeur ni affichage (scène Training, menu IA Foot > Entraînement).
    /// Tout se règle en ligne de commande. Les chemins de modèles sont des fichiers .bytes (export_unity).
    ///
    /// Entraînement en ligue : chaque arène affronte un type d'adversaire, annoncé à Python par son nom
    /// (« Arena_03|ppo ») :
    ///   -league "self:4,snapshot0:3,snapshot1:2,ppo:4,bot:3" -models "ppo=C:/PPO.bytes" -teamSize 1 -port 5005
    ///   - self : les deux équipes sont jouées et enregistrées par le réseau qui apprend (comportement Foot) ;
    ///   - snapshotN : adversaire figé envoyé par Python (comportement FootSnapshotN) ;
    ///   - bot : SimpleBotInput ; tout autre nom : modèle de -models, jamais entraîné.
    ///
    /// Évaluation en vraies manches : -eval A.bytes -against bot|B.bytes -rounds 500 -out resultat.json
    ///   Chaque arène joue le même nombre de manches (sinon les manches courtes compteraient plus),
    ///   et A joue en bleu dans une arène sur deux.
    /// Film : -record dossier_images -seconds 60, avec -eval et -against (les images sont assemblées par ffmpeg).
    /// Arrêt propre : créer le fichier donné par -stop.
    /// </summary>
    [DefaultExecutionOrder(-200)]
    public class LeagueRunner : MonoBehaviour
    {
        const string Learner = "Foot";
        const float RoundLimit = 60f;       // comme l'entraînement : 600 décisions de 5 pas de 0,02 s
        const float ShortLimit = 30f;       // second seuil rapporté dans le résultat
        const int MaxTeamSize = 3;

        [SerializeField] MatchManager template;
        [SerializeField] TrainingBridge bridge;
        [SerializeField] Vector2 spacing = new Vector2(14f, 12f);

        sealed class Round
        {
            public MatchManager match;
            public TeamId side;
            public int wins, losses, draws, shortWins, shortLosses, quota;
            public float goalSeconds;
            public int Played => wins + losses + draws;
        }

        readonly Dictionary<string, byte[]> models = new Dictionary<string, byte[]>();
        readonly List<Round> rounds = new List<Round>();
        int teamSize;
        string stopFile;
        bool finished;

        public void Configure(MatchManager arena, TrainingBridge trainingBridge)
        {
            template = arena;
            bridge = trainingBridge;
        }

        static string Arg(string name, string fallback = "")
        {
            string[] args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-" + name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
        }

        static float Number(string name, float fallback) =>
            float.TryParse(Arg(name), NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ? value : fallback;

        void Start()
        {
            Application.runInBackground = true;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = (int)Number("fps", 60);
            teamSize = Mathf.Clamp((int)Number("teamSize", 1), 1, MaxTeamSize);
            stopFile = Arg("stop");
            try
            {
                if (Arg("eval") != "")
                    StartEvaluation();
                else if (Arg("league") != "")
                    StartLeague();
                else
                    throw new ArgumentException("préciser -league ou -eval.");
            }
            catch (Exception e)
            {
                Fail(e.Message);
            }
            if (stopFile != "")
                StartCoroutine(WatchStopFile());
        }

        static void Fail(string message)
        {
            Debug.LogError($"[LeagueRunner] {message}");
            Application.Quit(1);
        }

        IEnumerator WatchStopFile()
        {
            var wait = new WaitForSecondsRealtime(1f);
            while (!File.Exists(stopFile))
                yield return wait;
            Debug.Log("[LeagueRunner] Fichier STOP trouvé : arrêt.");
            Application.Quit(0);
        }

        // ------------------------------------------------------------------ Entraînement

        void StartLeague()
        {
            foreach (string pair in Arg("models").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int cut = pair.IndexOf('=');
                models[pair.Substring(0, cut).Trim()] = File.ReadAllBytes(pair.Substring(cut + 1).Trim());
            }

            var opponents = new List<string>();
            foreach (string part in Arg("league").Split(','))
            {
                string[] item = part.Split(':');
                for (int i = 0; i < int.Parse(item[1]); i++)
                    opponents.Add(item[0].Trim());
            }

            bridge.gameObject.SetActive(true);
            for (int i = 0; i < opponents.Count; i++)
            {
                string opponent = opponents[i];
                MatchManager match = CreateArena(i, opponents.Count, $"Arena_{i:00}|{opponent}", true);
                foreach (PlayerController player in match.GetTeam(TeamId.Blue).players)
                    SetupLearner(player);
                foreach (PlayerController player in match.GetTeam(TeamId.Red).players)
                {
                    if (opponent == "self")
                        SetupLearner(player);
                    else if (opponent.StartsWith("snapshot", StringComparison.Ordinal))
                        SetupPlayer(player, "FootSnapshot" + opponent.Substring("snapshot".Length), null);
                    else
                        SetupOpponent(player, opponent);
                }
                match.gameObject.SetActive(true);
            }
            LoadModels();
            bridge.Connect((int)Number("port", 5005));
            Debug.Log($"[LeagueRunner] Ligue {teamSize}v{teamSize} : {Arg("league")}.");
        }

        static void SetupLearner(PlayerController player)
        {
            var agent = player.GetComponent<FootAgent>();
            // Seulement les buts et le temps : le façonnage par potentiel est ajouté par Python.
            agent.ConfigureForTraining(Learner, MaxTeamSize - 1, MaxTeamSize, ObservationFormat.Full,
                (int)(RoundLimit / (5 * 0.02f) + 0.5f),
                new FootAgent.RewardSettings { ballTowardGoalPerSecond = 0f, ballTouch = 0f });
            agent.enabled = true;
        }

        void SetupOpponent(PlayerController player, string opponent)
        {
            if (opponent == "bot")
            {
                player.gameObject.AddComponent<SimpleBotInput>();
                return;
            }
            if (!models.TryGetValue(opponent, out byte[] model))
                throw new ArgumentException($"aucun modèle pour l'adversaire '{opponent}' (-models {opponent}=fichier.bytes).");
            SetupPlayer(player, opponent, model);
        }

        /// <summary>Agent qui joue sans enregistrer. Le format d'observation est déduit du modèle (78 ou 46 valeurs).</summary>
        static void SetupPlayer(PlayerController player, string behavior, byte[] model)
        {
            var agent = player.GetComponent<FootAgent>();
            if (model != null && InputSize(model) == FootObservation.Size(1, 2, ObservationFormat.Compact))
                agent.ConfigureForPlay(behavior, 1, 2, ObservationFormat.Compact);
            else
                agent.ConfigureForPlay(behavior, MaxTeamSize - 1, MaxTeamSize, ObservationFormat.Full);
            agent.enabled = true;
        }

        static int InputSize(byte[] model)
        {
            Message message = Message.FromBytes(model);
            return message.Header.Require("model", "set_model").AsObject("model").GetInt("input_size", -1);
        }

        void LoadModels()
        {
            foreach (KeyValuePair<string, byte[]> pair in models)
            {
                if (!bridge.HasBehavior(pair.Key))
                    continue; // modèle fourni mais absent de cette ligue
                if (!bridge.LoadModel(pair.Value, pair.Key, pair.Key))
                    throw new InvalidOperationException($"le modèle '{pair.Key}' n'a pas pu être chargé.");
            }
        }

        // ------------------------------------------------------------------ Arènes

        MatchManager CreateArena(int index, int count, string arenaName, bool headless)
        {
            int columns = Mathf.CeilToInt(Mathf.Sqrt(count));
            Vector3 offset = new Vector3(index % columns * spacing.x, 0f, index / columns * spacing.y);
            MatchManager match = Instantiate(template, template.transform.position + offset, template.transform.rotation);
            match.name = arenaName;
            match.kickoffFreezeDuration = 0f;
            match.goalCelebrationDuration = 0f;
            match.matchOverDuration = 0f;
            // Pas de score ni de durée de match : chaque manche est un épisode. Seul le ballon sorti est remis en jeu.
            match.rules.RemoveAll(rule => rule is ScoreLimitRule || rule is TimeLimitRule);
            foreach (TeamSetup team in match.teams)
            {
                for (int i = team.players.Count - 1; i >= teamSize; i--)
                {
                    GameObject extra = team.players[i].gameObject;
                    team.players.RemoveAt(i);
                    DestroyImmediate(extra);
                }
            }
            if (headless)
            {
                foreach (Renderer r in match.GetComponentsInChildren<Renderer>(true))
                    r.enabled = false;
                foreach (Canvas canvas in match.GetComponentsInChildren<Canvas>(true))
                    canvas.gameObject.SetActive(false);
                foreach (PlayerVisuals visuals in match.GetComponentsInChildren<PlayerVisuals>(true))
                    visuals.enabled = false;
            }
            return match;
        }

        // ------------------------------------------------------------------ Évaluation et film

        void StartEvaluation()
        {
            string against = Arg("against", "bot");
            models["A"] = File.ReadAllBytes(Arg("eval"));
            if (against != "bot")
                models["B"] = File.ReadAllBytes(against);

            bool record = Arg("record") != "";
            int arenas = record ? 1 : Mathf.Max(2, (int)Number("arenas", 16));
            int quota = record ? int.MaxValue : Mathf.CeilToInt(Number("rounds", 500) / arenas);

            bridge.gameObject.SetActive(true);
            for (int i = 0; i < arenas; i++)
            {
                var round = new Round { side = i % 2 == 0 ? TeamId.Blue : TeamId.Red, quota = quota };
                MatchManager match = round.match = CreateArena(i, arenas, $"Arena_{i:00}", !record);
                foreach (TeamSetup team in match.teams)
                {
                    foreach (PlayerController player in team.players)
                    {
                        if (team.id == round.side)
                            SetupPlayer(player, "A", models["A"]);
                        else
                            SetupOpponent(player, against == "bot" ? "bot" : "B");
                    }
                }
                match.GoalScored += scorer => OnGoal(round, scorer);
                rounds.Add(round);
                if (record)
                {
                    match.kickoffFreezeDuration = 0.5f;
                    match.goalCelebrationDuration = 1.5f;
                }
                match.gameObject.SetActive(true);
            }
            LoadModels();
            if (record)
                StartCoroutine(RecordFrames());
            else
                Time.timeScale = Number("timeScale", 20f);
        }

        static void OnGoal(Round round, TeamId scorer)
        {
            float seconds = round.match.RoundTime;
            bool early = seconds < ShortLimit;
            round.goalSeconds += seconds;
            if (scorer == round.side)
            {
                round.wins++;
                if (early)
                    round.shortWins++;
            }
            else
            {
                round.losses++;
                if (early)
                    round.shortLosses++;
            }
        }

        void FixedUpdate()
        {
            if (rounds.Count == 0 || finished)
                return;
            bool done = true;
            foreach (Round round in rounds)
            {
                if (!round.match.gameObject.activeSelf)
                    continue;
                if (round.match.State == MatchState.Playing && round.match.RoundTime >= RoundLimit)
                {
                    round.draws++;
                    if (round.Played < round.quota)
                        round.match.RestartRound();
                }
                if (round.Played >= round.quota)
                    round.match.gameObject.SetActive(false);
                else
                    done = false;
            }
            if (!done)
                return;
            finished = true;
            WriteResult();
            Application.Quit(0);
        }

        void WriteResult()
        {
            int wins = 0, losses = 0, draws = 0, shortWins = 0, shortLosses = 0;
            float goalSeconds = 0f;
            var sides = new Dictionary<TeamId, int[]> { [TeamId.Blue] = new int[3], [TeamId.Red] = new int[3] };
            foreach (Round r in rounds)
            {
                wins += r.wins;
                losses += r.losses;
                draws += r.draws;
                shortWins += r.shortWins;
                shortLosses += r.shortLosses;
                goalSeconds += r.goalSeconds;
                sides[r.side][0] += r.wins;
                sides[r.side][1] += r.losses;
                sides[r.side][2] += r.draws;
            }
            int total = wins + losses + draws;
            var result = new Dictionary<string, object>
            {
                ["candidate"] = Arg("eval"),
                ["against"] = Arg("against", "bot"),
                ["team_size"] = teamSize,
                ["rounds"] = total,
                ["wins"] = wins,
                ["losses"] = losses,
                ["draws"] = draws,
                ["win_rate"] = (double)wins / total,
                ["loss_rate"] = (double)losses / total,
                ["draw_rate"] = (double)draws / total,
                // Mêmes manches, en comptant « aucun but » dès 30 s.
                ["win_rate_30s"] = (double)shortWins / total,
                ["loss_rate_30s"] = (double)shortLosses / total,
                ["draw_rate_30s"] = 1.0 - (double)(shortWins + shortLosses) / total,
                ["mean_goal_seconds"] = (double)(goalSeconds / Mathf.Max(1, wins + losses)),
                ["as_blue"] = new List<object> { sides[TeamId.Blue][0], sides[TeamId.Blue][1], sides[TeamId.Blue][2] },
                ["as_red"] = new List<object> { sides[TeamId.Red][0], sides[TeamId.Red][1], sides[TeamId.Red][2] },
            };
            string path = Arg("out", "resultat.json");
            string temporary = path + ".tmp";
            File.WriteAllText(temporary, Json.Serialize(result), new UTF8Encoding(false));
            if (File.Exists(path))
                File.Delete(path);
            File.Move(temporary, path);
            Debug.Log($"[LeagueRunner] {wins} / {losses} / {draws} sur {total} manches → {path}");
        }

        IEnumerator RecordFrames()
        {
            const int width = 1280, height = 720, fps = 30;
            string folder = Arg("record");
            Directory.CreateDirectory(folder);
            Camera cam = Camera.main;
            var target = new RenderTexture(width, height, 24) { antiAliasing = 4 };
            var image = new Texture2D(width, height, TextureFormat.RGB24, false);
            cam.targetTexture = target;
            foreach (Canvas canvas in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
            {
                if (!canvas.isRootCanvas)
                    continue;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = cam;
                canvas.planeDistance = 0.5f;
            }
            Time.captureFramerate = fps; // film à vitesse réelle, quel que soit le temps de rendu
            int frames = (int)(Number("seconds", 60f) * fps);
            var endOfFrame = new WaitForEndOfFrame();
            for (int i = 0; i < frames; i++)
            {
                // En batchmode, WaitForEndOfFrame n'est jamais repris.
                if (Application.isBatchMode)
                    yield return null;
                else
                    yield return endOfFrame;
                cam.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                RenderTexture.active = null;
                File.WriteAllBytes(Path.Combine(folder, $"image_{i:00000}.jpg"), image.EncodeToJPG(92));
            }
            finished = true;
            File.WriteAllText(Path.Combine(folder, "FINI.txt"), $"{rounds[0].wins}-{rounds[0].losses}");
            Application.Quit(0);
        }
    }
}
