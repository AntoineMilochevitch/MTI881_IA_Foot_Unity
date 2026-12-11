using System;
using System.Collections.Generic;
using System.Linq;
using IAFoot.Learning;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace IAFoot.Editor
{
    public static class GoalEscapeTools
    {
        [MenuItem("IA Foot/Exercice cages/Configurer Training_GoalEscape")]
        public static void ConfigureScene()
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode || scene.name != "Training_GoalEscape")
                throw new InvalidOperationException("Ouvrir Training_GoalEscape hors Play. Aucune autre scene n'est modifiee.");
            var matches = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MatchManager>(true)).ToArray();
            if (matches.Length != 1) throw new InvalidOperationException("La scene doit contenir une arene source unique.");
            var match = matches[0];
            if (match.GetComponent<GoalEscapeExercise>())
            {
                Selection.activeGameObject = match.gameObject;
                Debug.Log("[GoalEscape] Deja configure : les zones et reglages existants sont conserves.");
                return;
            }
            var blue = match.teams.Single(t => t.id == TeamId.Blue).players.FirstOrDefault(p => p);
            if (!blue || !blue.GetComponent<FootAgent>() || !match.Ball || match.goals.Count != 2)
                throw new InvalidOperationException("Il faut deux cages, un ballon et un joueur bleu avec FootAgent.");

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Configurer exercice de sortie de cage");
            Undo.RegisterFullObjectHierarchyUndo(match.gameObject, "Exercice cages");
            foreach (var team in match.teams)
                foreach (var player in team.players)
                    if (player) player.gameObject.SetActive(player == blue);
            blue.enabled = true;
            foreach (var human in blue.GetComponents<HumanPlayerInput>()) human.enabled = false;
            foreach (var bot in blue.GetComponents<SimpleBotInput>()) bot.enabled = false;
            var agent = blue.GetComponent<FootAgent>();
            agent.enabled = true;
            var a = new SerializedObject(agent);
            a.FindProperty("behaviorName").stringValue = "Foot";
            a.FindProperty("recordExperience").boolValue = true;
            a.FindProperty("maxEpisodeSteps").intValue = 0;
            foreach (string key in new[] { "goalScored", "goalConceded", "ballTowardGoalPerSecond", "ballTouch",
                "distanceToBallPerSecond", "tackleHit", "timePerSecond" })
                a.FindProperty("rewards." + key).floatValue = 0f;
            a.ApplyModifiedProperties();
            match.randomSpawns.enabled = false;
            match.kickoffFreezeDuration = 0f;
            match.startOnPlay = true;
            match.rules.Clear(); // Liste de cette instance ; aucun asset de regle n'est edite.
            var b = new SerializedObject(match.Ball);
            b.FindProperty("unstickFromWalls").boolValue = false;
            b.ApplyModifiedProperties();

            var exercise = Undo.AddComponent<GoalEscapeExercise>(match.gameObject);
            exercise.agent = agent;
            var obstacles = new List<Collider>();
            var cases = new List<GoalEscapeExercise.Scenario>();
            var volumes = new GameObject("GoalEscape_Zones");
            Undo.RegisterCreatedObjectUndo(volumes, "Zones exercice");
            volumes.transform.SetParent(match.transform, false);
            Physics.SyncTransforms();
            foreach (var goal in match.goals)
            {
                Transform root = goal.transform;
                while (root.parent && root.parent != match.transform) root = root.parent;
                if (root == match.transform) throw new InvalidOperationException("Cage sans racine distincte sous Arena.");
                var solid = root.GetComponentsInChildren<Collider>().Where(c => c.enabled && !c.isTrigger).ToArray();
                if (solid.Length == 0) throw new InvalidOperationException("La cage " + root.name + " n'a pas de colliders physiques.");
                obstacles.AddRange(solid);
                BoxCollider box = goal.GetComponent<BoxCollider>();
                int face = goal.MouthFace(), axis = face / 2;
                Vector3 direction = Vector3.zero; direction[axis] = face % 2 == 1 ? 1f : -1f;
                Vector3 forward = Vector3.ProjectOnPlane(goal.transform.TransformDirection(direction), Vector3.up).normalized;
                Vector3 localMouth = box.center + Vector3.Scale(direction, box.size * 0.5f);
                Vector3 mouth = goal.transform.TransformPoint(localMouth);
                var frame = new GameObject(goal.DefendingTeam + "_EscapeZones").transform;
                frame.SetParent(volumes.transform, false);
                frame.SetPositionAndRotation(mouth, Quaternion.LookRotation(forward, Vector3.up));
                // Le repere a +Z vers le terrain, X gauche/droite ; tailles deduites de la zone de but.
                Bounds bounds = new Bounds(frame.InverseTransformPoint(goal.Center), Vector3.zero);
                for (int x = -1; x <= 1; x += 2)
                    for (int y = -1; y <= 1; y += 2)
                        for (int z = -1; z <= 1; z += 2)
                            bounds.Encapsulate(frame.InverseTransformPoint(goal.transform.TransformPoint(
                                box.center + Vector3.Scale(box.size * 0.5f, new Vector3(x, y, z)))));
                float halfWidth = bounds.size.x * 0.5f, depth = bounds.size.z;
                float floor = FindFloor(mouth + forward * 0.4f, match);
                frame.position = new Vector3(mouth.x, floor, mouth.z);
                float radius = match.Ball.Radius;
                // Le bas descend sous le sol : les tolerances de contact du Rigidbody ne doivent
                // pas invalider un ballon pose. Le haut limite les simples survols de la cible.
                var target = Volume(frame, "Target_Green", new Vector3(0f, 0.1f, 0.55f),
                    new Vector3(2f * halfWidth + 0.2f, 0.4f, 0.45f));
                var playerSpawn = Volume(frame, "Player_Cyan", new Vector3(0f, 0.15f, 0.6f),
                    new Vector3(2f * halfWidth + 0.5f, 0.3f, 0.6f));
                // Deux coins interieurs et deux cotes exterieurs pour chaque cage.
                // Les tirages sont rejetes s'ils chevauchent un montant, un filet ou une bordure.
                foreach (bool inside in new[] { true, false })
                    foreach (int side in new[] { -1, 1 })
                    {
                        float x = inside ? Mathf.Max(0f, halfWidth - radius - 0.07f) : halfWidth + radius + 0.08f;
                        float z = -depth * 0.55f;
                        string label = goal.DefendingTeam + "_" + (inside ? "Inside" : "Outside") + "_" + (side < 0 ? "Left" : "Right");
                        var patch = Volume(frame, label + "_Orange", new Vector3(side * x, 0.15f, z),
                            new Vector3(0.1f, 0.3f, Mathf.Max(0.04f, depth * 0.35f)));
                        cases.Add(new GoalEscapeExercise.Scenario { label = label, ballSpawn = patch,
                            playerSpawn = playerSpawn, target = target });
                    }
                goal.enabled = false; // Le ballon peut commencer DANS le but sans marquer ni relancer le match.
            }
            exercise.scenarios = cases.ToArray();
            exercise.cageColliders = obstacles.Distinct().ToArray();
            EditorUtility.SetDirty(exercise);
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var replicator in root.GetComponentsInChildren<ArenaReplicator>(true))
                {
                    Undo.RecordObject(replicator, "Un terrain pour verifier l'exercice");
                    var settings = new SerializedObject(replicator);
                    settings.FindProperty("sceneArena").objectReferenceValue = match;
                    settings.FindProperty("cloneSceneArena").boolValue = true;
                    settings.FindProperty("arenaCount").intValue = 1;
                    settings.ApplyModifiedProperties();
                    var mix = replicator.GetComponent<ArenaOpponentMix>();
                    if (mix) { Undo.RecordObject(mix, "Desactiver melange"); mix.enabled = false; }
                }
                foreach (var bridge in root.GetComponentsInChildren<TrainingBridge>(true))
                {
                    var settings = new SerializedObject(bridge);
                    settings.FindProperty("includeNextObservations").boolValue = true;
                    settings.ApplyModifiedProperties();
                }
            }
            PrefabUtility.RecordPrefabInstancePropertyModifications(match);
            PrefabUtility.RecordPrefabInstancePropertyModifications(agent);
            PrefabUtility.RecordPrefabInstancePropertyModifications(match.Ball);
            foreach (var goal in match.goals) PrefabUtility.RecordPrefabInstancePropertyModifications(goal);
            EditorSceneManager.MarkSceneDirty(scene);
            Selection.activeGameObject = match.gameObject;
            Debug.Log("[GoalEscape] 8 situations creees. Orange=ballon, cyan=joueur, vert=cible. " +
                "Sauvegarder cette scene uniquement, sans Apply au prefab. Verifier en Play sur 1 terrain avant duplication.");
        }

        static BoxCollider Volume(Transform parent, string name, Vector3 center, Vector3 size)
        {
            var item = new GameObject(name);
            item.transform.SetParent(parent, false);
            item.transform.localPosition = center;
            var box = item.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = size;
            return box;
        }

        static float FindFloor(Vector3 around, MatchManager match)
        {
            foreach (var hit in Physics.RaycastAll(around + Vector3.up, Vector3.down, 3f, ~0, QueryTriggerInteraction.Ignore)
                .OrderBy(h => h.distance))
                if (!hit.collider.attachedRigidbody && Vector3.Dot(hit.normal, Vector3.up) > 0.9f) return hit.point.y;
            throw new InvalidOperationException("Sol introuvable devant une cage : verifier les colliders du terrain.");
        }
    }
}
