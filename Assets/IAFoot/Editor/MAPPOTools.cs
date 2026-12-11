using System;
using System.Linq;
using IAFoot.Learning;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace IAFoot.Editor
{
    public static class MAPPOTools
    {
        [MenuItem("IA Foot/MAPPO/Configurer 2v2 passes contre snapshot")]
        public static void ConfigurePassScene()
        {
            ConfigureScene();
            var rep = UnityEngine.Object.FindFirstObjectByType<ArenaReplicator>();
            var match = rep.SceneArena;
            var arena = match.GetComponent<MAPPOArena>();
            Undo.RecordObject(arena, "Activer passes et snapshot MAPPO");
            arena.trackForwardPasses = true;
            arena.allowFrozenOpponents = true;
            arena.frozenOpponentBehavior = "FootMAPPOFrozen";
            foreach (var player in match.teams.Single(t => t.id == TeamId.Red).players)
            {
                foreach (var input in player.GetComponents<Behaviour>())
                    if (input is SimpleBotInput || input is DefensiveBotInput || input is HumanPlayerInput)
                    { Undo.RecordObject(input, "Desactiver bot"); input.enabled = false; }
                var agent = player.GetComponent<FootAgent>();
                if (!agent) agent = Undo.AddComponent<FootAgent>(player.gameObject);
                var so = new SerializedObject(agent);
                so.FindProperty("centralizedTraining").boolValue = false;
                so.FindProperty("recordExperience").boolValue = false;
                so.FindProperty("behaviorName").stringValue = arena.frozenOpponentBehavior;
                so.FindProperty("decisionPeriod").intValue = 5;
                so.FindProperty("maxEpisodeSteps").intValue = 0;
                so.FindProperty("richOtherObservations").boolValue = false;
                so.FindProperty("maxTeammates").intValue = 1;
                so.FindProperty("maxOpponents").intValue = 2;
                so.FindProperty("positionScale").floatValue = 2.5f;
                so.FindProperty("velocityScale").floatValue = 6f;
                so.ApplyModifiedProperties(); agent.enabled = true;
            }
            foreach (var component in match.GetComponentsInChildren<Component>())
                if (component) PrefabUtility.RecordPrefabInstancePropertyModifications(component);
            EditorSceneManager.MarkSceneDirty(match.gameObject.scene);
            Debug.Log("[MAPPO] Passes avant suivies ; deux rouges FootMAPPOFrozen sans collecte. Sauvegarder une scene dediee, puis lancer mappo_unity avec la snapshot.");
        }

        [MenuItem("IA Foot/MAPPO/Configurer la scene 2v2 contre les bots")]
        public static void ConfigureScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Arreter Play.");
            var rep = UnityEngine.Object.FindFirstObjectByType<ArenaReplicator>();
            var match = rep ? rep.SceneArena : UnityEngine.Object.FindFirstObjectByType<MatchManager>();
            if (!match) throw new InvalidOperationException("Scene 2v2 avec MatchManager requise.");
            var blue = match.teams.Single(t => t.id == TeamId.Blue).players;
            var red = match.teams.Single(t => t.id == TeamId.Red).players;
            if (blue.Count != 2 || red.Count != 2 || blue.Concat(red).Any(p => !p))
                throw new InvalidOperationException("Configurer deux joueurs references dans chaque equipe avant MAPPO.");
            var bridge = UnityEngine.Object.FindFirstObjectByType<TrainingBridge>();
            if (!bridge) throw new InvalidOperationException("TrainingBridge requis.");
            if (!rep)
            {
                var root = new GameObject("ArenaReplicator");
                Undo.RegisterCreatedObjectUndo(root, "Creer terrains MAPPO");
                rep = Undo.AddComponent<ArenaReplicator>(root);
                rep.Configure(null, match, 2); // Demarrage leger ; augmenter ensuite dans l'Inspector.
            }
            if (rep)
            {
                var so = new SerializedObject(rep);
                so.FindProperty("cloneSceneArena").boolValue = true; so.ApplyModifiedProperties();
                var mix = rep.GetComponent<ArenaOpponentMix>();
                if (mix) { Undo.RecordObject(mix, "Desactiver mix 1v1"); mix.enabled = false; }
            }
            var arena = match.GetComponent<MAPPOArena>();
            if (!arena) arena = Undo.AddComponent<MAPPOArena>(match.gameObject);
            Undo.RecordObject(arena, "Configurer MAPPO"); arena.enabled = true; arena.maxTeamSteps = 600;
            arena.trackForwardPasses = false; arena.allowFrozenOpponents = false;
            for (int i = 0; i < 4; i++)
            {
                var p = i < 2 ? blue[i] : red[i - 2];
                Undo.RecordObject(p.gameObject, "Activer joueur"); p.gameObject.SetActive(true);
                foreach (var b in p.GetComponents<Behaviour>())
                    if (b is FootAgent || b is SimpleBotInput || b is DefensiveBotInput || b is HumanPlayerInput)
                    { Undo.RecordObject(b, "Selectionner controleur"); b.enabled = false; }
                if (i < 2)
                {
                    var agent = p.GetComponent<FootAgent>();
                    if (!agent) agent = Undo.AddComponent<FootAgent>(p.gameObject);
                    var so = new SerializedObject(agent);
                    so.FindProperty("centralizedTraining").boolValue = true;
                    so.FindProperty("behaviorName").stringValue = "FootMAPPO";
                    so.FindProperty("recordExperience").boolValue = true;
                    so.FindProperty("decisionPeriod").intValue = 5;
                    so.FindProperty("maxEpisodeSteps").intValue = 0; // limite commune geree par MAPPOArena
                    so.FindProperty("richOtherObservations").boolValue = false;
                    so.FindProperty("maxTeammates").intValue = 1;
                    so.FindProperty("maxOpponents").intValue = 2;
                    so.FindProperty("positionScale").floatValue = 2.5f;
                    so.FindProperty("velocityScale").floatValue = 6f;
                    foreach (var reward in new[] { "ballTowardGoalPerSecond", "ballTouch", "distanceToBallPerSecond", "tackleHit", "timePerSecond" })
                        so.FindProperty("rewards." + reward).floatValue = 0f;
                    so.FindProperty("rewards.goalScored").floatValue = 1f;
                    so.FindProperty("rewards.goalConceded").floatValue = -1f;
                    so.ApplyModifiedProperties(); agent.enabled = true;
                }
                else if (i == 2)
                {
                    var bot = p.GetComponent<SimpleBotInput>();
                    if (!bot) bot = Undo.AddComponent<SimpleBotInput>(p.gameObject);
                    bot.enabled = true;
                }
                else
                {
                    var bot = p.GetComponent<DefensiveBotInput>();
                    if (!bot) bot = Undo.AddComponent<DefensiveBotInput>(p.gameObject);
                    bot.enabled = true;
                }
            }
            var bs = new SerializedObject(bridge); bs.FindProperty("includeNextObservations").boolValue = true;
            bs.ApplyModifiedProperties();
            foreach (var component in match.GetComponentsInChildren<Component>())
                if (component) PrefabUtility.RecordPrefabInstancePropertyModifications(component);
            EditorSceneManager.MarkSceneDirty(match.gameObject.scene);
            Debug.Log("[MAPPO] Deux bleus FootMAPPO ; rouge SimpleBot + DefensiveBot ; buts +1/-1 ; limite collective 600 decisions. Sauvegarder une scene dediee.");
        }
    }
}
