using System;
using System.Linq;
using IAFoot.Learning;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace IAFoot.Editor
{
    public static class DQNMatchTools
    {
        [MenuItem("IA Foot/Evaluation/PPO contre DQN (1v1)")]
        public static void ConfigureSolo() => Configure(false);

        [MenuItem("IA Foot/Evaluation/MAPPO contre DQN (2v2, critique 79)")]
        public static void ConfigureTeam() => Configure(true);

        static void Configure(bool team)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Arreter Play avant de configurer la scene.");
            var rep = UnityEngine.Object.FindFirstObjectByType<ArenaReplicator>();
            var match = rep ? rep.SceneArena : UnityEngine.Object.FindFirstObjectByType<MatchManager>();
            var bridge = UnityEngine.Object.FindFirstObjectByType<TrainingBridge>();
            if (!match || !bridge) throw new InvalidOperationException("MatchManager et TrainingBridge requis.");
            var blue = match.teams.Single(t => t.id == TeamId.Blue).players;
            var red = match.teams.Single(t => t.id == TeamId.Red).players;
            int count = team ? 2 : 1;
            if (blue.Count != count || red.Count != count || blue.Concat(red).Any(p => !p))
                throw new InvalidOperationException($"Configurer {count} joueur(s) par equipe dans MatchManager.");
            var arena = match.GetComponent<MAPPOArena>();
            if (team && !arena) arena = Undo.AddComponent<MAPPOArena>(match.gameObject);
            if (arena)
            {
                Undo.RecordObject(arena, "Configurer evaluation DQN");
                arena.enabled = team;
                if (team)
                {
                    arena.maxTeamSteps = 600;
                    arena.trackForwardPasses = true;
                    arena.trackCrowding = false; // Critique du checkpoint MAPPO de reference : 79 entrees.
                    arena.allowFrozenOpponents = true;
                    arena.frozenOpponentBehavior = "FootMAPPOFrozen";
                }
            }
            foreach (var p in blue.Concat(red))
            {
                bool dqn = red.Contains(p);
                Undo.RecordObject(p.gameObject, "Activer joueur");
                p.gameObject.SetActive(true);
                foreach (var input in p.GetComponents<Behaviour>())
                    if (input is SimpleBotInput || input is DefensiveBotInput || input is HumanPlayerInput)
                    { Undo.RecordObject(input, "Desactiver controleur"); input.enabled = false; }
                var agent = p.GetComponent<FootAgent>();
                if (!agent) agent = Undo.AddComponent<FootAgent>(p.gameObject);
                var so = new SerializedObject(agent);
                so.FindProperty("behaviorName").stringValue = dqn ? (team ? "FootMAPPOFrozen" : "FootDQN") : (team ? "FootMAPPO" : "Foot");
                so.FindProperty("recordExperience").boolValue = !dqn;
                so.FindProperty("centralizedTraining").boolValue = team && !dqn;
                so.FindProperty("richOtherObservations").boolValue = dqn;
                so.FindProperty("maxTeammates").intValue = dqn ? 2 : 1;
                so.FindProperty("maxOpponents").intValue = dqn ? 3 : 2;
                so.FindProperty("positionScale").floatValue = 2.5f;
                so.FindProperty("velocityScale").floatValue = 6f;
                so.FindProperty("decisionPeriod").intValue = 5;
                so.FindProperty("maxEpisodeSteps").intValue = team || dqn ? 0 : 600;
                so.ApplyModifiedProperties();
                Undo.RecordObject(agent, "Activer agent"); agent.enabled = true;
            }
            if (rep)
            {
                var so = new SerializedObject(rep);
                so.FindProperty("cloneSceneArena").boolValue = true; so.ApplyModifiedProperties();
                var mix = rep.GetComponent<ArenaOpponentMix>();
                if (mix) { Undo.RecordObject(mix, "Desactiver mix"); mix.enabled = false; }
            }
            var bs = new SerializedObject(bridge);
            bs.FindProperty("includeNextObservations").boolValue = true; bs.ApplyModifiedProperties();
            foreach (var c in match.GetComponentsInChildren<Component>(true))
                if (c) PrefabUtility.RecordPrefabInstancePropertyModifications(c);
            EditorSceneManager.MarkSceneDirty(match.gameObject.scene);
            Debug.Log("[Evaluation] Bleus PPO/MAPPO (46 obs), rouges DQN (78 obs). Sauvegarder une copie de la scene puis lancer evaluate_dqn.");
        }
    }
}
