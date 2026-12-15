using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using IAFoot.Learning;
using System.Threading;
using UnityEditor;
using UnityEditor.Recorder;
using UnityEditor.Recorder.Encoder;
using UnityEditor.Recorder.Input;
using UnityEditor.SceneManagement;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace IAFoot.EditorTools
{
    // Entraînement filmé
    [InitializeOnLoad]
    public static class TrainingVideoRunner
    {
        const string Key = "IAFoot.TrainingVideoRunner";
        const string ScenePath = "Assets/Lightning Poly/Football Essentials 3D/Demo Scene/Demo Scene.unity";

        static readonly Stopwatch Clock = Stopwatch.StartNew();
        static double lastTick;
        static double nextClip = -1;
        static double clipEnd;
        static RecorderController recorder;
        static float savedTimeScale = 1f;
        static bool started;

        static TrainingVideoRunner()
        {
            if (SessionState.GetBool(Key, false))
                EditorApplication.update += Tick;
        }

        // Arguments
        static string Arg(string name, string fallback)
        {
            string[] args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-" + name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
        }

        static int Int(string name) => SessionState.GetInt(Key + "." + name, 0);

        // Lancement
        public static void Run()
        {
            SessionState.SetInt(Key + ".arenas", int.Parse(Arg("arenas", "8")));
            SessionState.SetInt(Key + ".fps", int.Parse(Arg("fps", "30")));
            SessionState.SetInt(Key + ".clipEvery", int.Parse(Arg("clipEvery", "1200")));
            SessionState.SetInt(Key + ".clipSeconds", int.Parse(Arg("clipSeconds", "60")));
            SessionState.SetInt(Key + ".width", int.Parse(Arg("width", "1280")));
            SessionState.SetInt(Key + ".height", int.Parse(Arg("height", "720")));
            string videoDir = Path.GetFullPath(Arg("videoDir", "Recordings/training"));
            Directory.CreateDirectory(videoDir);
            File.Delete(Path.Combine(videoDir, "STOP"));
            SessionState.SetString(Key + ".videoDir", videoDir);

            EditorSceneManager.OpenScene(ScenePath);
            ArenaReplicator replicator = UnityEngine.Object.FindFirstObjectByType<ArenaReplicator>();
            if (replicator)
            {
                var settings = new SerializedObject(replicator);
                settings.FindProperty("arenaCount").intValue = Int("arenas");
                settings.ApplyModifiedPropertiesWithoutUndo();
            }

            string port = Arg("port", "");
            TrainingBridge bridge = UnityEngine.Object.FindFirstObjectByType<TrainingBridge>(FindObjectsInactive.Include);
            if (port != "" && bridge)
            {
                var bridgeSettings = new SerializedObject(bridge);
                bridgeSettings.FindProperty("port").intValue = int.Parse(port);
                bridgeSettings.ApplyModifiedPropertiesWithoutUndo();
            }

            int teamSize = int.Parse(Arg("teamSize", "1"));
            int addedPlayers = teamSize > 1 ? ExpandTeams(teamSize) : 0;

            var rewardArgs = new (string arg, string property)[]
            {
                ("distanceToBall", "rewards.distanceToBallPerSecond"), ("ballTouch", "rewards.ballTouch"),
                ("ballTowardGoal", "rewards.ballTowardGoalPerSecond"), ("timePerSecond", "rewards.timePerSecond"),
            };
            string opponent = Arg("opponent", "snapshot");
            bool recordSnapshot = Arg("recordSnapshot", "false") == "true";

            bool recordBot = Arg("recordBot", "false") == "true";
            int bots = 0, recorders = 0;
            foreach (FootAgent agent in UnityEngine.Object.FindObjectsByType<FootAgent>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var settings = new SerializedObject(agent);
                if (teamSize > 1)
                {
                    SerializedProperty mates = settings.FindProperty("maxTeammates");
                    SerializedProperty opps = settings.FindProperty("maxOpponents");
                    mates.intValue = Mathf.Max(mates.intValue, teamSize - 1);
                    opps.intValue = Mathf.Max(opps.intValue, teamSize);
                }
                foreach ((string arg, string property) in rewardArgs)
                {
                    string value = Arg(arg, "");
                    if (value != "")
                        settings.FindProperty(property).floatValue = float.Parse(value, CultureInfo.InvariantCulture);
                }
                bool snapshot = settings.FindProperty("behaviorName").stringValue != "Foot";

                if (snapshot && recordSnapshot && opponent != "bot")
                {
                    settings.FindProperty("recordExperience").boolValue = true;
                    recorders++;
                }
                bool demonstrate = opponent == "bot" && snapshot && recordBot && agent.GetComponent<SimpleBotInput>();
                if (demonstrate)
                {
                    settings.FindProperty("demonstrator").boolValue = true;
                    settings.FindProperty("recordExperience").boolValue = true;
                    settings.FindProperty("behaviorName").stringValue = "FootDemo";
                    recorders++;
                }
                settings.ApplyModifiedPropertiesWithoutUndo();

                if (opponent == "bot" && snapshot)
                {
                    agent.enabled = demonstrate;
                    SimpleBotInput bot = agent.GetComponent<SimpleBotInput>();
                    if (bot)
                    {
                        bot.enabled = true;
                        bots++;
                    }
                }
            }
            string rewards = string.Join(", ", Array.ConvertAll(rewardArgs, r => $"{r.arg}={(Arg(r.arg, "") == "" ? "scène" : Arg(r.arg, ""))}"));
            Debug.Log($"[TrainingVideoRunner] Récompenses : {rewards} | adversaire : " +
                      (opponent == "bot" ? $"bot scripté ({bots} joueur(s) de l'arène de scène)" : "réglage de la scène") +
                      (recorders > 0 ? (recordBot ? $" | le bot enregistre ses parties en démonstrateur 'FootDemo' ({recorders} joueur(s))"
                                                  : $" | l'adversaire figé enregistre ses parties ({recorders} joueur(s))") : "") +
                      (port != "" ? $" | port {port}" : "") +
                      (teamSize > 1 ? $" | {teamSize}v{teamSize} ({addedPlayers} joueur(s) ajouté(s) dans l'arène de scène)" : ""));

            SessionState.SetBool(Key, true);
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
            EditorApplication.EnterPlaymode();
            Debug.Log($"[TrainingVideoRunner] Play : {Int("arenas")} arène(s), {Int("fps")} i/s max, clip de {Int("clipSeconds")} s " +
                      $"toutes les {Int("clipEvery")} s dans {videoDir}");
        }

        // 2v2 et 3v3
        static int ExpandTeams(int size)
        {
            int added = 0;
            foreach (MatchManager match in UnityEngine.Object.FindObjectsByType<MatchManager>(FindObjectsSortMode.None))
            {
                foreach (TeamSetup team in match.teams)
                {
                    PlayerController template = team.players.Find(p => p);
                    if (!template)
                        continue;
                    team.players.RemoveAll(p => !p);
                    for (int i = team.players.Count; i < size; i++)
                    {
                        GameObject copy = UnityEngine.Object.Instantiate(template.gameObject, template.transform.parent);
                        copy.name = $"{template.name} ({i + 1})";
                        copy.transform.position += template.transform.right * (0.3f * i);
                        team.players.Add(copy.GetComponent<PlayerController>());
                        added++;
                    }
                }
                EditorUtility.SetDirty(match);
            }
            return added;
        }

        // Boucle et arrêt
        static void Tick()
        {
            double now = Clock.Elapsed.TotalSeconds;
            double frame = 1.0 / Math.Max(1, Int("fps"));
            double wait = frame - (now - lastTick);
            if (wait > 0)
                Thread.Sleep((int)(wait * 1000));
            lastTick = Clock.Elapsed.TotalSeconds;

            if (!EditorApplication.isPlaying)
                return;
            now = Clock.Elapsed.TotalSeconds;
            string videoDir = SessionState.GetString(Key + ".videoDir", "Recordings/training");

            if (!started)
            {
                started = true;
                nextClip = now + 30;
                SetCamera(false);
            }

            if (File.Exists(Path.Combine(videoDir, "STOP")))
            {
                StopClip();
                SessionState.SetBool(Key, false);
                EditorApplication.update -= Tick;
                Debug.Log("[TrainingVideoRunner] Fichier STOP trouvé : arrêt.");
                EditorApplication.ExitPlaymode();
                EditorApplication.delayCall += () => EditorApplication.Exit(0);
                return;
            }

            if (recorder == null && now >= nextClip)
                StartClip(videoDir);
            else if (recorder != null && now >= clipEnd)
            {
                StopClip();
                nextClip = now + Int("clipEvery");
            }
        }

        static Camera mainCamera;

        static void SetCamera(bool enabled)
        {
            if (!mainCamera)
                mainCamera = Camera.main;
            if (!mainCamera)
                return;
            mainCamera.enabled = enabled;
            if (!enabled)
                return;

            foreach (MonoBehaviour behaviour in mainCamera.GetComponents<MonoBehaviour>())
                behaviour.enabled = false;
            MatchManager arena = null;
            foreach (MatchManager match in UnityEngine.Object.FindObjectsByType<MatchManager>(FindObjectsSortMode.None))
                if (!arena || match.name == "Arena_00")
                    arena = match;
            if (!arena)
                return;
            Vector3 center = arena.transform.position;
            mainCamera.transform.position = center + arena.transform.rotation * new Vector3(0f, 3.4f, -3.3f);
            mainCamera.transform.LookAt(center + Vector3.down * 0.3f);
            mainCamera.fieldOfView = 55f;
        }

        // Clips vidéo
        static void StartClip(string videoDir)
        {
            SetCamera(true);
            savedTimeScale = Time.timeScale;
            Time.timeScale = 1f;
            string name = $"clip_{DateTime.Now:yyyyMMdd_HHmmss}";
            var movie = ScriptableObject.CreateInstance<MovieRecorderSettings>();
            movie.name = name;
            movie.Enabled = true;
            movie.EncoderSettings = new CoreEncoderSettings
            {
                Codec = CoreEncoderSettings.OutputCodec.MP4,
                EncodingQuality = CoreEncoderSettings.VideoEncodingQuality.Medium,
            };
            movie.ImageInputSettings = new CameraInputSettings
            {
                Source = ImageSource.MainCamera,
                OutputWidth = Int("width"),
                OutputHeight = Int("height"),
            };
            movie.OutputFile = Path.Combine(videoDir, name);
            var settings = ScriptableObject.CreateInstance<RecorderControllerSettings>();
            settings.AddRecorderSettings(movie);
            settings.SetRecordModeToManual();
            settings.FrameRate = Int("fps");
            settings.CapFrameRate = true;
            recorder = new RecorderController(settings);
            recorder.PrepareRecording();
            bool ok = recorder.StartRecording();
            clipEnd = Clock.Elapsed.TotalSeconds + Int("clipSeconds");
            Debug.Log($"[TrainingVideoRunner] Clip {(ok ? "démarré" : "NON démarré")} : {movie.OutputFile}.mp4");
            if (!ok)
            {
                recorder = null;
                Time.timeScale = savedTimeScale;
                SetCamera(false);
                nextClip = Clock.Elapsed.TotalSeconds + Int("clipEvery");
            }
        }

        static void StopClip()
        {
            if (recorder == null)
                return;
            recorder.StopRecording();
            recorder = null;
            Time.timeScale = savedTimeScale;
            SetCamera(false);
            Debug.Log("[TrainingVideoRunner] Clip terminé.");
        }
    }
}
