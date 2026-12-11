using System;
using System.Linq;
using IAFoot.Learning;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace IAFoot.Editor
{
    public static class ObservationTools
    {
        [MenuItem("IA Foot/Observations/Bleus - 78 enrichies")]
        public static void BlueRich() => Configure(TeamId.Blue, true);
        [MenuItem("IA Foot/Observations/Bleus - 46 historiques")]
        public static void BlueLegacy() => Configure(TeamId.Blue, false);
        [MenuItem("IA Foot/Observations/Rouges - 78 enrichies")]
        public static void RedRich() => Configure(TeamId.Red, true);
        [MenuItem("IA Foot/Observations/Rouges - 46 historiques")]
        public static void RedLegacy() => Configure(TeamId.Red, false);

        static void Configure(TeamId team, bool rich)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Arreter Play.");
            var rep = UnityEngine.Object.FindFirstObjectByType<ArenaReplicator>();
            var match = rep ? rep.SceneArena : UnityEngine.Object.FindFirstObjectByType<MatchManager>();
            if (!match) throw new InvalidOperationException("Arena source avec MatchManager requise.");
            var agents = match.teams.Single(t => t.id == team).players
                .Select(p => p ? p.GetComponent<FootAgent>() : null).ToArray();
            if (agents.Length == 0 || agents.Any(a => !a)) throw new InvalidOperationException("Chaque joueur reference doit avoir un FootAgent.");
            foreach (var agent in agents)
            {
                var so = new SerializedObject(agent);
                so.FindProperty("richOtherObservations").boolValue = rich;
                so.FindProperty("maxTeammates").intValue = rich ? 2 : 1;
                so.FindProperty("maxOpponents").intValue = rich ? 3 : 2;
                so.ApplyModifiedProperties();
                PrefabUtility.RecordPrefabInstancePropertyModifications(agent);
            }
            if (rep)
            {
                var so = new SerializedObject(rep);
                so.FindProperty("cloneSceneArena").boolValue = true;
                so.ApplyModifiedProperties();
            }
            EditorSceneManager.MarkSceneDirty(match.gameObject.scene);
            Debug.Log($"[Observations] {team} : {(rich ? 78 : 46)} valeurs. Les controles et recompenses sont conserves.");
        }
    }
}
