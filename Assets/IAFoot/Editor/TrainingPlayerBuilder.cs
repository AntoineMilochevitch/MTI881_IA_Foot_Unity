using System.IO;
using IAFoot.Game;
using IAFoot.Learning;
using IAFoot.Training;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace IAFoot.EditorTools
{
    // Programme d'entraînement
    public static class TrainingPlayerBuilder
    {
        const string MatchScene = "Assets/IAFoot/Scenes/" + MatchSettings.MatchScene + ".unity";
        const string TrainingScene = "Assets/IAFoot/Scenes/Training.unity";
        const string ExePath = "Builds/IA_Foot_Train/IA_Foot_Train.exe";

        // Menu et batch
        [MenuItem("IA Foot/Entraînement/Compiler le programme d'entraînement (.exe)")]
        public static void Build() => BuildAll();

        public static void BuildBatch() => EditorApplication.Exit(BuildAll() ? 0 : 1);

        // Compilation IL2CPP
        static bool BuildAll()
        {
            BuildScene();
            NamedBuildTarget target = NamedBuildTarget.Standalone;
            ScriptingImplementation backend = PlayerSettings.GetScriptingBackend(target);
            BuildReport report;
            try
            {
                PlayerSettings.SetScriptingBackend(target, ScriptingImplementation.IL2CPP);
                report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { TrainingScene },
                    locationPathName = ExePath,
                    target = BuildTarget.StandaloneWindows64,
                    targetGroup = BuildTargetGroup.Standalone,
                    options = BuildOptions.None,
                });
            }
            finally
            {
                PlayerSettings.SetScriptingBackend(target, backend);
                AssetDatabase.SaveAssets();
            }
            bool ok = report.summary.result == BuildResult.Succeeded;
            if (ok)
                Debug.Log($"[IA Foot] Programme d'entraînement compilé : {Path.GetFullPath(ExePath)}");
            else
                Debug.LogError($"[IA Foot] Compilation de l'entraînement : {report.summary.result}, {report.summary.totalErrors} erreur(s).");
            return ok;
        }

        // Scène d'entraînement
        static void BuildScene()
        {
            var scene = EditorSceneManager.OpenScene(MatchScene, OpenSceneMode.Single);
            MatchManager arena = Object.FindFirstObjectByType<MatchManager>(FindObjectsInactive.Include);
            TrainingBridge bridge = Object.FindFirstObjectByType<TrainingBridge>(FindObjectsInactive.Include);
            foreach (MonoBehaviour script in new MonoBehaviour[]
                     { Object.FindFirstObjectByType<MatchLauncher>(), Object.FindFirstObjectByType<MatchScreen>() })
            {
                if (script)
                    Object.DestroyImmediate(script.gameObject);
            }

            arena.gameObject.name = "Arena (modèle)";
            bridge.gameObject.name = "TrainingBridge";
            var settings = new SerializedObject(bridge);
            settings.FindProperty("connectOnStart").boolValue = false;
            settings.FindProperty("statusLogInterval").floatValue = 60f;
            settings.FindProperty("minEventLogGap").floatValue = 60f;
            settings.ApplyModifiedPropertiesWithoutUndo();

            new GameObject("LeagueRunner").AddComponent<LeagueRunner>().Configure(arena, bridge);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, TrainingScene);
        }
    }
}
