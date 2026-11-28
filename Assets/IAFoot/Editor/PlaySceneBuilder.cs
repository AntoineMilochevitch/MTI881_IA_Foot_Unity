using System.Collections.Generic;
using System.IO;
using IAFoot.Learning;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace IAFoot.EditorTools
{
    /// <summary>
    /// Scènes « Jouer contre l'IA » : une par mode (1v1, 2v2, 3v3), construites à partir de la scène d'entraînement.
    /// Une seule arène, vitesse normale, IA chargée depuis Assets/IAFoot/Models/IA_{n}v{n}.bytes (sans Python),
    /// le premier joueur bleu au clavier, tous les autres joueurs à l'IA. Le cerveau de chaque joueur se change
    /// dans son composant PlayerControl.
    ///
    /// Modèles : python -m football_rl.export_unity --checkpoint ... --out ../Assets/IAFoot/Models/IA_1v1.bytes
    /// </summary>
    public static class PlaySceneBuilder
    {
        const string SourceScene = "Assets/Lightning Poly/Football Essentials 3D/Demo Scene/Demo Scene.unity";
        const string ScenesFolder = "Assets/IAFoot/Scenes";
        const string ModelsFolder = "Assets/IAFoot/Models";

        public static string ScenePath(int size) => $"{ScenesFolder}/Jouer_{size}v{size}.unity";
        public static string ModelPath(int size) => $"{ModelsFolder}/IA_{size}v{size}.bytes";

        [MenuItem("IA Foot/Jouer contre l'IA/Créer les scènes (modes qui ont un modèle)")]
        static void BuildFromMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            string previous = EditorSceneManager.GetActiveScene().path;
            List<string> built = BuildScenes();
            if (!string.IsNullOrEmpty(previous) && File.Exists(previous))
                EditorSceneManager.OpenScene(previous);
            EditorUtility.DisplayDialog("IA Foot", built.Count > 0
                ? "Scènes créées :\n" + string.Join("\n", built) + "\n\nOuvrez-en une et appuyez sur Play."
                : "Aucune scène créée (voir la console).", "OK");
        }

        [MenuItem("IA Foot/Jouer contre l'IA/Ouvrir la scène 1v1")]
        static void Open1v1() => OpenPlayScene(1);

        [MenuItem("IA Foot/Jouer contre l'IA/Ouvrir la scène 2v2")]
        static void Open2v2() => OpenPlayScene(2);

        [MenuItem("IA Foot/Jouer contre l'IA/Ouvrir la scène 3v3")]
        static void Open3v3() => OpenPlayScene(3);

        static void OpenPlayScene(int size)
        {
            if (!File.Exists(ScenePath(size)))
            {
                EditorUtility.DisplayDialog("IA Foot", $"{ScenePath(size)} n'existe pas encore : menu IA Foot > Jouer contre l'IA > " +
                                                       "Créer les scènes.", "OK");
                return;
            }
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                EditorSceneManager.OpenScene(ScenePath(size));
        }

        /// <summary>Ligne de commande : Unity -batchmode -projectPath . -executeMethod IAFoot.EditorTools.PlaySceneBuilder.BuildAll -quit</summary>
        public static void BuildAll()
        {
            List<string> built = BuildScenes();
            if (Application.isBatchMode && built.Count == 0)
                EditorApplication.Exit(1);
        }

        static List<string> BuildScenes()
        {
            var built = new List<string>();
            Directory.CreateDirectory(ScenesFolder);
            for (int size = 1; size <= 3; size++)
            {
                var model = AssetDatabase.LoadAssetAtPath<TextAsset>(ModelPath(size));
                if (!model)
                {
                    Debug.Log($"[IA Foot] Pas de modèle {ModelPath(size)} : scène {size}v{size} non créée.");
                    continue;
                }
                Build(size, model);
                built.Add(ScenePath(size));
            }
            AssetDatabase.Refresh();
            return built;
        }

        static void Build(int size, TextAsset model)
        {
            var scene = EditorSceneManager.OpenScene(SourceScene, OpenSceneMode.Single);

            // Une seule arène : pas de copies pour l'entraînement parallèle.
            foreach (ArenaReplicator replicator in Object.FindObjectsByType<ArenaReplicator>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (replicator.GetComponents<Component>().Length <= 2)
                    Object.DestroyImmediate(replicator.gameObject);
                else
                    Object.DestroyImmediate(replicator);
            }

            MatchManager[] matches = Object.FindObjectsByType<MatchManager>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (MatchManager match in matches)
            {
                // La scène de jeu ne suit plus le prefab de l'arène d'entraînement (joueurs ajoutés, cerveaux, noms).
                GameObject root = PrefabUtility.GetOutermostPrefabInstanceRoot(match.gameObject);
                if (root)
                    PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

                match.kickoffFreezeDuration = 1f;
                match.goalCelebrationDuration = 2.5f;
                match.matchOverDuration = 4f;
                SetupTeams(match, size);
                EditorUtility.SetDirty(match);
            }

            TrainingBridge bridge = Object.FindFirstObjectByType<TrainingBridge>(FindObjectsInactive.Include);
            if (!bridge)
                bridge = new GameObject("TrainingBridge").AddComponent<TrainingBridge>();
            bridge.gameObject.SetActive(true);
            bridge.gameObject.name = "IA (modèle chargé sans Python)";
            var settings = new SerializedObject(bridge);
            settings.FindProperty("connectOnStart").boolValue = false;
            settings.FindProperty("timeScale").floatValue = 1f;
            settings.FindProperty("showOverlay").boolValue = false;
            settings.FindProperty("saveReceivedModels").boolValue = false;
            settings.FindProperty("statusLogInterval").floatValue = 0f;
            SerializedProperty models = settings.FindProperty("initialModels");
            models.arraySize = 1;
            models.GetArrayElementAtIndex(0).objectReferenceValue = model;
            settings.ApplyModifiedPropertiesWithoutUndo();

            SetupCamera(matches.Length > 0 ? matches[0] : null);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath(size));
            Debug.Log($"[IA Foot] Scène {ScenePath(size)} créée : {size}v{size}, modèle {model.name}.");
        }

        static void SetupTeams(MatchManager match, int size)
        {
            foreach (TeamSetup team in match.teams)
            {
                team.players.RemoveAll(p => !p);
                PlayerController template = team.players.Count > 0 ? team.players[0] : null;
                if (!template)
                    continue;
                // Le mode visé : on complète avec des copies du premier joueur, ou on retire les joueurs en trop.
                for (int i = team.players.Count; i < size; i++)
                {
                    GameObject copy = Object.Instantiate(template.gameObject, template.transform.parent);
                    copy.transform.position += template.transform.right * (0.3f * i);
                    team.players.Add(copy.GetComponent<PlayerController>());
                }
                while (team.players.Count > size)
                {
                    PlayerController extra = team.players[team.players.Count - 1];
                    team.players.RemoveAt(team.players.Count - 1);
                    Object.DestroyImmediate(extra.gameObject);
                }

                bool blue = team.id == TeamId.Blue;
                string color = blue ? "Bleu" : "Rouge";
                for (int i = 0; i < team.players.Count; i++)
                {
                    PlayerController player = team.players[i];
                    bool human = blue && i == 0;
                    player.gameObject.name = human ? $"{color} - Toi (clavier)" : $"{color} - IA {i + 1}";
                    SetupPlayer(player, human ? PlayerControl.Control.HumanPlayer1 : PlayerControl.Control.AI);
                }
            }
        }

        static void SetupPlayer(PlayerController player, PlayerControl.Control control)
        {
            GameObject go = player.gameObject;
            if (!go.GetComponent<HumanPlayerInput>())
                go.AddComponent<HumanPlayerInput>();
            if (!go.GetComponent<SimpleBotInput>())
                go.AddComponent<SimpleBotInput>();
            FootAgent agent = go.GetComponent<FootAgent>();
            if (!agent)
                agent = go.AddComponent<FootAgent>();

            // Même format que pendant l'entraînement (2 coéquipiers + 3 adversaires, emplacements vides à 0),
            // pas d'enregistrement, pas de remise en jeu forcée au bout de 60 s.
            var settings = new SerializedObject(agent);
            settings.FindProperty("behaviorName").stringValue = "Foot";
            settings.FindProperty("recordExperience").boolValue = false;
            settings.FindProperty("demonstrator").boolValue = false;
            settings.FindProperty("maxTeammates").intValue = 2;
            settings.FindProperty("maxOpponents").intValue = 3;
            settings.FindProperty("maxEpisodeSteps").intValue = 0;
            settings.ApplyModifiedPropertiesWithoutUndo();

            PlayerControl brain = go.GetComponent<PlayerControl>();
            if (!brain)
                brain = go.AddComponent<PlayerControl>();
            brain.Apply(control);   // cerveaux cohérents dès l'éditeur ; réappliqué au lancement
            EditorUtility.SetDirty(brain);
            EditorUtility.SetDirty(agent);
            EditorUtility.SetDirty(go);
        }

        static void SetupCamera(MatchManager arena)
        {
            Camera camera = Camera.main;
            if (!camera || !arena)
                return;
            // Vue fixe de tout le terrain (celle des vidéos) : la caméra du pack suit un joueur et coupe le terrain.
            foreach (MonoBehaviour behaviour in camera.GetComponents<MonoBehaviour>())
            {
                if (behaviour.GetType().Name == "CameraMovement")
                    behaviour.enabled = false;
            }
            Vector3 center = arena.transform.position;
            camera.transform.position = center + arena.transform.rotation * new Vector3(0f, 3.4f, -3.3f);
            camera.transform.LookAt(center + Vector3.down * 0.3f);
            camera.fieldOfView = 55f;
            EditorUtility.SetDirty(camera.transform);
            EditorUtility.SetDirty(camera);
        }
    }
}
