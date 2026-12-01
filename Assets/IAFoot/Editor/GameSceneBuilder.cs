using System.Collections.Generic;
using System.IO;
using System.Linq;
using IAFoot.Game;
using IAFoot.Learning;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace IAFoot.EditorTools
{
    /// <summary>
    /// Jeu compilé (menu + match), construit à partir de la scène d'entraînement et de son arène (Arena.prefab).
    /// - « Créer les scènes du jeu » régénère Menu.unity et Match.unity : à relancer après un changement d'arène.
    /// - « Compiler le jeu » crée Builds/IA_Foot/IA_Foot.exe.
    /// Les IA et leurs modèles se règlent dans le catalogue (Assets/IAFoot/Game/AICatalog.asset), conservé entre deux créations.
    /// </summary>
    public static class GameSceneBuilder
    {
        const string SourceScene = "Assets/Lightning Poly/Football Essentials 3D/Demo Scene/Demo Scene.unity";
        const string GameFolder = "Assets/IAFoot/Game";
        const string ModelsFolder = "Assets/IAFoot/Models";
        const string CatalogPath = GameFolder + "/AICatalog.asset";
        const string MenuPath = "Assets/IAFoot/Scenes/" + MatchSettings.MenuScene + ".unity";
        const string MatchPath = "Assets/IAFoot/Scenes/" + MatchSettings.MatchScene + ".unity";
        const string ExePath = "Builds/IA_Foot/IA_Foot.exe";

        [MenuItem("IA Foot/Jeu/1. Créer les scènes du jeu (menu + match)")]
        static void BuildScenesFromMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            BuildScenes();
            EditorSceneManager.OpenScene(MenuPath);
            EditorUtility.DisplayDialog("IA Foot", "Scènes créées. Appuyez sur Play pour essayer le jeu depuis le menu.", "OK");
        }

        [MenuItem("IA Foot/Jeu/2. Compiler le jeu (.exe Windows)")]
        static void BuildPlayerFromMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            if (BuildPlayer())
                EditorUtility.RevealInFinder(Path.GetFullPath(ExePath));
            else
                EditorUtility.DisplayDialog("IA Foot", "La compilation a échoué : voir la console.", "OK");
        }

        /// <summary>Ligne de commande : -executeMethod IAFoot.EditorTools.GameSceneBuilder.BuildAll (scènes + .exe).</summary>
        public static void BuildAll()
        {
            BuildScenes();
            if (!BuildPlayer() && Application.isBatchMode)
                EditorApplication.Exit(1);
        }

        public static bool BuildPlayer()
        {
            if (!File.Exists(MenuPath) || !File.Exists(MatchPath))
                BuildScenes();
            SetupProject();
            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { MenuPath, MatchPath },
                locationPathName = ExePath,
                target = BuildTarget.StandaloneWindows64,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.None,
            });
            bool ok = report.summary.result == BuildResult.Succeeded;
            if (ok)
                Debug.Log($"[IA Foot] Jeu compilé : {Path.GetFullPath(ExePath)} ({report.summary.totalSize / (1024 * 1024)} Mo).");
            else
                Debug.LogError($"[IA Foot] Compilation du jeu : {report.summary.result}, {report.summary.totalErrors} erreur(s).");
            return ok;
        }

        // ------------------------------------------------------------------ Scènes

        public static void BuildScenes()
        {
            Directory.CreateDirectory(GameFolder);
            AICatalog catalog = LoadOrCreateCatalog();
            GameUITheme theme = CreateTheme();
            Material indicator = UnlitMaterial("PlayerIndicator", new Color(1f, 0.87f, 0.1f));
            Material marker = UnlitMaterial("TeamMarker", Color.white);

            BuildScene(catalog, theme, indicator, marker, true);
            BuildScene(catalog, theme, indicator, marker, false);
            SetupProject();
            AssetDatabase.SaveAssets();
        }

        static void BuildScene(AICatalog catalog, GameUITheme theme, Material indicator, Material marker, bool menu)
        {
            var scene = EditorSceneManager.OpenScene(SourceScene, OpenSceneMode.Single);

            foreach (ArenaReplicator replicator in Object.FindObjectsByType<ArenaReplicator>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                Object.DestroyImmediate(replicator.gameObject);

            MatchManager match = Object.FindFirstObjectByType<MatchManager>(FindObjectsInactive.Include);
            GameObject prefabRoot = PrefabUtility.GetOutermostPrefabInstanceRoot(match.gameObject);
            if (prefabRoot)
                PrefabUtility.UnpackPrefabInstance(prefabRoot, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

            match.kickoffFreezeDuration = 1f;
            match.goalCelebrationDuration = 2.5f;
            match.matchOverDuration = 4f;
            foreach (TeamSetup team in match.teams)
                SetupTeam(team, marker);
            if (menu) // le match derrière le menu n'affiche ni score ni messages
            {
                foreach (ScoreboardUI scoreboard in match.GetComponentsInChildren<ScoreboardUI>(true))
                    scoreboard.gameObject.SetActive(false);
            }

            TrainingBridge bridge = Object.FindFirstObjectByType<TrainingBridge>(FindObjectsInactive.Include);
            if (!bridge)
                bridge = new GameObject("TrainingBridge").AddComponent<TrainingBridge>();
            SetupBridge(bridge);

            // Inactifs dans la scène : MatchLauncher les configure avant de les activer.
            match.gameObject.SetActive(false);
            bridge.gameObject.SetActive(false);

            var launcher = new GameObject("MatchLauncher").AddComponent<MatchLauncher>();
            launcher.Configure(catalog, match, bridge, menu, indicator);
            if (menu)
                new GameObject("MenuScreen").AddComponent<MenuScreen>().Configure(catalog, theme);
            else
                new GameObject("MatchScreen").AddComponent<MatchScreen>().Configure(launcher, theme);

            SetupCamera(match.transform, menu);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, menu ? MenuPath : MatchPath);
            Debug.Log($"[IA Foot] Scène {(menu ? MenuPath : MatchPath)} créée.");
        }

        /// <summary>3 joueurs par équipe : MatchLauncher retire ceux en trop selon le mode choisi.</summary>
        static void SetupTeam(TeamSetup team, Material marker)
        {
            team.players.RemoveAll(p => !p);
            PlayerController template = team.players[0];
            for (int i = team.players.Count; i < MatchSettings.MaxTeamSize; i++)
            {
                GameObject copy = Object.Instantiate(template.gameObject, template.transform.parent);
                copy.transform.position += template.transform.right * (0.3f * i);
                team.players.Add(copy.GetComponent<PlayerController>());
            }
            for (int i = 0; i < team.players.Count; i++)
                SetupPlayer(team.players[i], $"{(team.id == TeamId.Blue ? "Bleu" : "Rouge")} {i + 1}", marker);
        }

        static void SetupPlayer(PlayerController player, string name, Material marker)
        {
            GameObject go = player.gameObject;
            go.name = name;
            // Cerveaux des autres scènes : le jeu utilise GamePlayerInput (humain) et FootAgent (IA).
            Object.DestroyImmediate(go.GetComponent<PlayerControl>());
            Object.DestroyImmediate(go.GetComponent<HumanPlayerInput>());
            Object.DestroyImmediate(go.GetComponent<SimpleBotInput>());
            if (!go.GetComponent<FootAgent>())
                go.AddComponent<FootAgent>();
            if (!go.GetComponent<GamePlayerInput>())
                go.AddComponent<GamePlayerInput>();
            go.GetComponent<FootAgent>().enabled = false;
            go.GetComponent<GamePlayerInput>().enabled = false;

            var visuals = new SerializedObject(go.GetComponent<PlayerVisuals>());
            visuals.FindProperty("markerMaterial").objectReferenceValue = marker;
            visuals.ApplyModifiedPropertiesWithoutUndo();
        }

        static void SetupBridge(TrainingBridge bridge)
        {
            bridge.gameObject.name = "IA (modèles chargés sans Python)";
            var settings = new SerializedObject(bridge);
            settings.FindProperty("connectOnStart").boolValue = false;
            settings.FindProperty("timeScale").floatValue = 1f;
            settings.FindProperty("showOverlay").boolValue = false;
            settings.FindProperty("saveReceivedModels").boolValue = false;
            settings.FindProperty("statusLogInterval").floatValue = 0f;
            settings.FindProperty("initialModels").arraySize = 0; // chargés par MatchLauncher
            settings.ApplyModifiedPropertiesWithoutUndo();
        }

        static void SetupCamera(Transform arena, bool menu)
        {
            Camera camera = Camera.main;
            foreach (MonoBehaviour behaviour in camera.GetComponents<MonoBehaviour>())
            {
                if (behaviour.GetType().Name == "CameraMovement")
                    behaviour.enabled = false;
            }
            Transform t = camera.transform;
            t.position = arena.position + new Vector3(0f, 3.4f, -3.3f);
            t.LookAt(arena.position + Vector3.down * 0.3f);
            t.Rotate(-4f, 0f, 0f, Space.Self);
            camera.fieldOfView = 47f;
            if (menu)
            {
                // Même angle, de plus loin, puis image décalée : l'arène tient à droite du panneau, au-dessus des commandes.
                t.position = arena.position + (t.position - arena.position) * 1.95f;
                t.LookAt(arena.position);
                t.Rotate(9f, -22f, 0f, Space.Self);
            }
        }

        // ------------------------------------------------------------------ Ressources

        static AICatalog LoadOrCreateCatalog()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<AICatalog>(CatalogPath);
            if (catalog)
                return catalog; // jamais écrasé : il contient les réglages de l'équipe

            catalog = ScriptableObject.CreateInstance<AICatalog>();
            catalog.entries = new List<AIEntry>
            {
                new AIEntry
                {
                    id = "dqn", displayName = "DQN Rainbow",
                    model1v1 = Model("IA_1v1"), model2v2 = Model("IA_2v2"), model3v3 = Model("IA_3v3"),
                },
                // Modèles d'Antoine : 46 observations (format court). Pas de modèle 3v3.
                new AIEntry
                {
                    id = "ppo", displayName = "PPO", show2v2 = false, show3v3 = false, model1v1 = Model("PPO_1v1"),
                    observationFormat = ObservationFormat.Compact, teammateSlots = 1, opponentSlots = 2,
                },
                new AIEntry
                {
                    id = "mappo", displayName = "MAPPO", show1v1 = false, model2v2 = Model("MAPPO_2v2"),
                    observationFormat = ObservationFormat.Compact, teammateSlots = 1, opponentSlots = 2,
                },
            };
            AssetDatabase.CreateAsset(catalog, CatalogPath);
            return catalog;
        }

        static TextAsset Model(string name) => AssetDatabase.LoadAssetAtPath<TextAsset>($"{ModelsFolder}/{name}.bytes");

        static GameUITheme CreateTheme() => new GameUITheme
        {
            titleFont = AssetDatabase.LoadAssetAtPath<Font>(GameFolder + "/Fonts/Anton-Regular.ttf"),
            textFont = AssetDatabase.LoadAssetAtPath<Font>(GameFolder + "/Fonts/Barlow-SemiBold.ttf"),
        };

        static Material UnlitMaterial(string name, Color color)
        {
            string path = $"{GameFolder}/{name}.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material)
                return material;
            material = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = name };
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off); // formes plates visibles des deux côtés
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        /// <summary>Scènes du build (le menu en premier), nom du jeu et plein écran.</summary>
        static void SetupProject()
        {
            string[] gameScenes = { MenuPath, MatchPath };
            List<EditorBuildSettingsScene> scenes = gameScenes.Select(path => new EditorBuildSettingsScene(path, true)).ToList();
            foreach (EditorBuildSettingsScene other in EditorBuildSettings.scenes)
            {
                if (!gameScenes.Contains(other.path))
                    scenes.Add(new EditorBuildSettingsScene(other.path, false)); // gardée dans la liste, mais pas compilée
            }
            EditorBuildSettings.scenes = scenes.ToArray();

            PlayerSettings.productName = "IA Foot";
            PlayerSettings.companyName = "MTI881";
            PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
            PlayerSettings.resizableWindow = true;
        }
    }
}
