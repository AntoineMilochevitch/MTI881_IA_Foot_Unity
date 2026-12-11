using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using IAFoot.Learning;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace IAFoot.Editor
{
    /// <summary>Tests sur la vraie scene copiee dans un projet isole. Ne pas lancer sur l'editeur utilisateur.</summary>
    [InitializeOnLoad]
    public static class GoalEscapeChecks
    {
        const string Key = "IAFoot.GoalEscapeChecks";
        const string Scene = "Assets/Lightning Poly/Football Essentials 3D/Demo Scene/Training_GoalEscape.unity";
        static int phase;
        static float since;
        static GoalEscapeExercise exercise;
        static BehaviorChannel channel;
        static BoxCollider expectedTarget;
        static int initialSuccesses;
        static int initialOwnGoals;
        static GoalEscapeChecks()
        {
            if (SessionState.GetBool(Key, false)) EditorApplication.update += Tick;
        }

        public static void RunBatch()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Batchmode dans une copie du projet uniquement.");
            try
            {
                CheckDiagnosticsMath();
                float time = 0f, paid = 0f;
                for (int i = 0; i < 50; i++) paid += GoalEscapeExercise.AdvanceBlock(true, .02f, 1f, .02f, .2f, ref time, paid);
                Require(paid < 1e-6f, "Pas de penalite pendant la grace");
                for (int i = 0; i < 1000; i++) paid += GoalEscapeExercise.AdvanceBlock(true, .02f, 1f, .02f, .2f, ref time, paid);
                Require(Mathf.Abs(paid - .2f) < 1e-5f, "Plafond de penalite");
                GoalEscapeExercise.AdvanceBlock(false, .02f, 1f, .02f, .2f, ref time, paid);
                Require(time == 0f, "Grace remise a zero apres degagement");
                EditorSceneManager.OpenScene(Scene);
                GoalEscapeTools.ConfigureScene();
                var bridge = Object.FindFirstObjectByType<TrainingBridge>();
                var so = new SerializedObject(bridge);
                so.FindProperty("connectOnStart").boolValue = false;
                so.FindProperty("batchSize").intValue = 65536;
                so.ApplyModifiedPropertiesWithoutUndo();
                var replicator = Object.FindFirstObjectByType<ArenaReplicator>();
                if (replicator)
                {
                    so = new SerializedObject(replicator);
                    so.FindProperty("arenaCount").intValue = 2;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene());
                EditorSceneManager.OpenScene(Scene); // Verification des overrides apres sauvegarde/rechargement.
                Require(Object.FindObjectsByType<FootAgent>(FindObjectsSortMode.None).Count(a => a.isActiveAndEnabled) == 1,
                    "Un seul apprenant actif apres rechargement de scene");
                SessionState.SetBool(Key, true);
                SessionState.SetFloat(Key + "deadline", (float)EditorApplication.timeSinceStartup + 120f);
                EditorApplication.update += Tick;
                EditorApplication.EnterPlaymode();
            }
            catch (Exception e) { Finish(e); }
        }

        static object Field(object instance, string name) => instance.GetType().GetField(name,
            BindingFlags.Instance | BindingFlags.NonPublic).GetValue(instance);

        static void Tick()
        {
            try
            {
                if (EditorApplication.timeSinceStartup > SessionState.GetFloat(Key + "deadline", 0))
                    throw new TimeoutException("GoalEscape timeout test.");
                if (!EditorApplication.isPlaying || Time.time < .2f) return;
                if (phase == 0)
                {
                    var all = Object.FindObjectsByType<GoalEscapeExercise>(FindObjectsSortMode.InstanceID);
                    Require(all.Length == 2, "Deux arenes independantes");
                    exercise = all[0];
                    foreach (var ex in all)
                    {
                        ex.writeDiagnosticsCsv = false; // Les tests ne polluent pas le dossier de diagnostics utilisateur.
                        Require(!ex.GetComponent<MatchManager>().Ball.UnstickFromWalls, "Anti-blocage automatique desactive");
                        Require(ex.scenarios.All(s => s.target.transform.IsChildOf(ex.transform)), "References des clones locales");
                        Require(ex.GetComponent<MatchManager>().goals.All(g => !g.enabled), "Buts ordinaires desactives");
                        Require(ex.GetComponent<MatchManager>().goals.All(g => !g.GetComponent<BoxCollider>().enabled),
                            "Triggers de score desactives, pas seulement les MonoBehaviours");
                        var current = (BehaviorChannel)Field(ex.agent, "channel");
                        var random = Policy.CreateRandom(current.Actions);
                        typeof(BehaviorChannel).GetProperty("Policy").SetValue(current, new Policy(42, random.Model, random.Decoder));
                    }
                    channel = (BehaviorChannel)Field(exercise.agent, "channel");
                    since = Time.time; phase = 1;
                }
                else if (phase == 1 && Time.time - since > .2f)
                {
                    var match = exercise.GetComponent<MatchManager>();
                    var cases = exercise.scenarios;
                    foreach (var scenario in cases)
                    {
                        exercise.scenarios = new[] { scenario };
                        for (int n = 0; n < 32; n++)
                        {
                            match.RestartRound();
                            Require(!(bool)Field(exercise, "placementFailed"), "Placement " + scenario.label);
                            Require(!GoalEscapeExercise.ContainsBall(scenario.target, match.Ball.Position, match.Ball.Radius), "Depart hors cible");
                        }
                        Debug.Log("GOAL_ESCAPE_SPAWN_PASS " + scenario.label);
                    }
                    exercise.scenarios = cases;
                    match.RestartRound();
                    initialSuccesses = exercise.Successes;
                    // Ecarter le joueur pour qu'une collision reelle fortuite ne contamine pas
                    // le test "sans contact". La politique aleatoire continue ses decisions.
                    var testPlayer = exercise.agent.GetComponent<PlayerController>();
                    testPlayer.ResetState(match.transform.position + Vector3.up * 2f, Quaternion.identity);
                    testPlayer.Body.useGravity = false;
                    testPlayer.SetFrozen(true);
                    // Sans contact du joueur, un ballon dans la cible ne constitue pas une reussite.
                    match.Ball.ResetBall(exercise.CurrentTarget.transform.TransformPoint(exercise.CurrentTarget.center));
                    Physics.SyncTransforms();
                    since = Time.time; phase = 2;
                }
                else if (phase == 2 && Time.time - since > .25f)
                {
                    Require(exercise.Successes == initialSuccesses, "Pas de reussite sans contact");
                    var ball = exercise.GetComponent<MatchManager>().Ball;
                    expectedTarget = exercise.CurrentTarget;
                    ball.Kick(Vector3.zero, Vector3.zero, exercise.agent.GetComponent<PlayerController>());
                    since = Time.time; phase = 3;
                }
                else if (phase == 3 && Time.time - since > .25f)
                {
                    Require(exercise.Successes == initialSuccesses + 1, "Une reussite apres contact + presence dans cible");
                    var buffer = Field(channel, "Buffer");
                    var terminal = (IList)Field(buffer, "terminated");
                    var ids = (IList)Field(buffer, "agentIds");
                    int final = Enumerable.Range(0, terminal.Count).Last(i => Convert.ToBoolean(terminal[i])
                        && Convert.ToInt32(ids[i]) == exercise.agent.AgentId);
                    var next = (IList)Field(buffer, "nextObservations");
                    int offset = final * channel.ObservationSize;
                    float scale = (float)Field(exercise.agent, "positionScale");
                    Vector3 localBall = new Vector3(Convert.ToSingle(next[offset + 18]),
                        Convert.ToSingle(next[offset + 19]), Convert.ToSingle(next[offset + 20])) * scale;
                    var match = exercise.GetComponent<MatchManager>();
                    Vector3 worldBall = match.transform.TransformPoint(localBall); // Joueur bleu dans ce test.
                    Require(GoalEscapeExercise.ContainsBall(expectedTarget, worldBall, match.Ball.Radius),
                        "next_obs terminale capture le ballon dans la cible AVANT replacement");
                    Require(Convert.ToSingle(((IList)Field(buffer, "rewards"))[final]) > .9f, "Bonus de reussite dans la transition terminale");
                    exercise.durationSeconds = .2f;
                    exercise.GetComponent<MatchManager>().RestartRound();
                    since = Time.time; phase = 4;
                }
                else if (phase == 4 && Time.time - since > .3f)
                {
                    Require(exercise.Timeouts > 0, "Timeout relance l'exercice");
                    var truncated = (IList)Field(Field(channel, "Buffer"), "truncated");
                    Require(truncated.Cast<object>().Any(v => Convert.ToBoolean(v)), "Timeout tronque avec bootstrap");
                    // Repartir dans sa propre cage ne doit pas creer de faux but.
                    exercise.durationSeconds = 20f;
                    exercise.timeRewardPerSecond = 0f; // Isoler la nouvelle penalite dans les transitions.
                    exercise.scenarios = exercise.scenarios.Where(s => s.label.StartsWith("Blue_Inside")).ToArray();
                    var match = exercise.GetComponent<MatchManager>();
                    match.RestartRound();
                    initialOwnGoals = exercise.OwnGoals;
                    IsolatePlayer();
                    // Le joueur est proche horizontalement mais en hauteur, sans collision :
                    // la residence doit se mesurer meme sans blocage physique/commande.
                    exercise.agent.GetComponent<PlayerController>().ResetState(match.Ball.Position + Vector3.up * 2f, Quaternion.identity);
                    exercise.agent.GetComponent<PlayerController>().SetFrozen(true);
                    match.Ball.Body.useGravity = false;
                    match.Ball.Body.linearVelocity = Vector3.zero;
                    since = Time.time; phase = 5;
                }
                else if (phase == 5 && Time.time - since > 3.4f)
                {
                    Require(exercise.OwnGoals == initialOwnGoals, "Spawn interieur sans CSC");
                    Require(exercise.Residence.Active && exercise.Residence.EnlisementSeconds > .2f, "Residence mesuree meme sans immobilite imposee");
                    Require(exercise.EpisodePenalty == 0f, "Pas de sanction de blocage physique sans contact");
                    Require(exercise.EpisodeEnlisementPenalty > .004f, "Enlisement sanctionne apres la grace");
                    var rewards = (IList)Field(Field(channel, "Buffer"), "rewards");
                    Require(rewards.Cast<object>().Any(v => { float r = Convert.ToSingle(v); return r < 0f && r > -.01f; }),
                        "Penalite dense transmise au buffer Unity");
                    MoveBallAcrossOwnMouth(true);
                    since = Time.time; phase = 6;
                }
                else if (phase == 6 && Time.time - since > .15f)
                {
                    Require(exercise.OwnGoals == initialOwnGoals, "Sortir de sa cage n'est pas un CSC");
                    MoveBallAcrossOwnMouth(false);
                    since = Time.time; phase = 7;
                }
                else if (phase == 7 && Time.time - since > .15f)
                {
                    Require(exercise.OwnGoals == initialOwnGoals + 1, "Entree par l'ouverture = un CSC");
                    var buffer = Field(channel, "Buffer");
                    var terminal = (IList)Field(buffer, "terminated");
                    var ids = (IList)Field(buffer, "agentIds");
                    int final = Enumerable.Range(0, terminal.Count).Last(i => Convert.ToBoolean(terminal[i])
                        && Convert.ToInt32(ids[i]) == exercise.agent.AgentId);
                    Require(Convert.ToSingle(((IList)Field(buffer, "rewards"))[final]) < -.9f, "Sanction CSC dans transition terminale");
                    var match = exercise.GetComponent<MatchManager>();
                    Require(match.GetScore(TeamId.Blue) == 0 && match.GetScore(TeamId.Red) == 0,
                        "Aucun but ordinaire ne doit interrompre cet exercice");
                    var next = (IList)Field(buffer, "nextObservations");
                    int offset = final * channel.ObservationSize;
                    float scale = (float)Field(exercise.agent, "positionScale");
                    Vector3 local = new Vector3(Convert.ToSingle(next[offset + 18]), Convert.ToSingle(next[offset + 19]), Convert.ToSingle(next[offset + 20])) * scale;
                    Require(GoalEscapeExercise.ContainsBall(match.GetGoalDefendedBy(TeamId.Blue).GetComponent<BoxCollider>(),
                        match.transform.TransformPoint(local), match.Ball.Radius), "next_obs CSC avant reset");
                    Require(exercise.EpisodeEnlisementPenalty == 0f, "Budget enlisement remis a zero au nouvel episode");
                    Debug.Log("GOAL_ESCAPE_CHECKS_PASS: 8x32 placements, 2 arenes, penalite residence avec grace et plafond, " +
                        "spawn interieur/entrees laterales sans faux CSC, vraie re-entree sanctionnee, transitions terminales avant reset, timeout.");
                    Finish(null);
                }
            }
            catch (Exception e) { Finish(e); }
        }

        static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        static void IsolatePlayer()
        {
            var player = exercise.agent.GetComponent<PlayerController>();
            player.ResetState(exercise.transform.position + Vector3.up * 2f, Quaternion.identity);
            player.Body.useGravity = false;
            player.SetFrozen(true);
        }

        static void MoveBallAcrossOwnMouth(bool outside)
        {
            var match = exercise.GetComponent<MatchManager>();
            var goal = match.GetGoalDefendedBy(TeamId.Blue);
            var box = goal.GetComponent<BoxCollider>();
            Vector3 local = box.center;
            int face = goal.MouthFace(), axis = face / 2;
            if (outside) local[axis] += (face % 2 == 1 ? 1f : -1f) *
                (box.size[axis] * .5f + .15f / Mathf.Abs(box.transform.lossyScale[axis]));
            match.Ball.ResetBall(box.transform.TransformPoint(local));
            Physics.SyncTransforms();
        }

        static void CheckDiagnosticsMath()
        {
            // Une seconde apres la grace coute .02, quel que soit le pas de simulation.
            foreach (float dt in new[] { 1f, .02f })
            {
                var meter = new CageResidenceTracker();
                float paid = 0f;
                for (int i = 0; i < Mathf.RoundToInt(4f / dt); i++)
                {
                    float before = meter.EnlisementSeconds;
                    meter.Advance(0, true, dt, 3f);
                    paid += CageResidenceTracker.PenaltyForInterval(before, meter.EnlisementSeconds, .02f, .2f, paid);
                }
                Require(Mathf.Abs(paid - .02f) < 1e-5f, "Grace et independance du pas physique");
            }
            Require(Mathf.Abs(CageResidenceTracker.PenaltyForInterval(1f, 100f, .02f, .2f, .19f) - .01f) < 1e-6f, "Plafond restant seulement");
            Require(CageResidenceTracker.PenaltyForInterval(1f, 2f, .02f, .2f, .2f) == 0f, "Plafond deja atteint");
            Require(CageResidenceTracker.PenaltyForInterval(1f, 2f, 0f, .2f, 0f) == 0f, "Mode diagnostic taux nul");
            Require(CageResidenceTracker.PenaltyForInterval(1f, 1f, .02f, .2f, 0f) == 0f, "Aucun cout hors zone");
            var tracker = new CageResidenceTracker();
            for (int i = 0; i < 4; i++) tracker.Advance(0, true, 1f, 3f);
            Require(tracker.Active && tracker.Sequences == 1 && tracker.EnlisementSeconds == 1f, "Enlisement apres 3 s");
            tracker.Advance(-1, true, 1f, 3f);
            Require(!tracker.Active && tracker.CurrentSeconds == 0f && tracker.LongestSeconds == 4f, "Sortie cage interrompt sequence");
            tracker.Advance(1, true, 2f, 3f);
            tracker.Advance(1, false, 1f, 3f);
            Require(!tracker.Active && tracker.Sequences == 1, "Joueur eloigne interrompt sequence");
            tracker.Reset();
            Require(tracker.NearCageSeconds == 0f && tracker.EnlisementSeconds == 0f && tracker.Sequences == 0, "Compteurs remis a zero");

            var obj = new GameObject("GoalEscapeGeometryCheck");
            try
            {
                var box = obj.AddComponent<BoxCollider>();
                box.size = Vector3.one;
                var goal = obj.AddComponent<GoalZone>();
                goal.SetMouthDirection(Vector3.right);
                obj.transform.SetPositionAndRotation(new Vector3(7f, 1f, -3f), Quaternion.Euler(0f, 63f, 0f));
                obj.transform.localScale = new Vector3(1.2f, 1f, .8f);
                var detector = new ExerciseGoalCrossing(goal);
                Vector3 inside = obj.transform.TransformPoint(Vector3.zero);
                Vector3 front = obj.transform.TransformPoint(Vector3.right * .8f);
                detector.Reset(inside);
                Require(!detector.Advance(inside, .05f), "Spawn dans but ignore");
                Require(!detector.Advance(front, .05f), "Sortie du but ignoree");
                Require(detector.Advance(inside, .05f), "Retour par ouverture compte");
                Require(!detector.Advance(inside, .05f), "Pas de double sanction");
                foreach (var origin in new[] { Vector3.left * .8f, Vector3.forward * .8f, Vector3.up * .8f })
                {
                    detector.Reset(obj.transform.TransformPoint(origin));
                    Require(!detector.Advance(inside, .05f), "Pas de but par cote/arriere/dessus");
                }
                detector.Reset(front);
                Require(!detector.Advance(obj.transform.TransformPoint(new Vector3(.49f, 0f, 0f)), .05f), "Ballon pas encore entierement dedans");
                Require(detector.Advance(inside, .05f), "Ballon entierement dedans apres franchissement");
                detector.Reset(obj.transform.TransformPoint(new Vector3(.8f, 0f, .8f)));
                Require(!detector.Advance(obj.transform.TransformPoint(new Vector3(0f, 0f, .8f)), .05f), "Franchissement hors ouverture");
                Require(!detector.Advance(inside, .05f), "Puis entree laterale toujours invalide");
                Require(ExerciseGoalCrossing.NearCage(goal, inside + Vector3.up * 2f, .25f), "Diagnostic horizontal independant des sauts");
                Require(!ExerciseGoalCrossing.NearCage(goal, inside + Vector3.right * 5f, .25f), "Ballon degage hors zone");
            }
            finally { Object.DestroyImmediate(obj); }
        }

        static void Finish(Exception error)
        {
            SessionState.SetBool(Key, false);
            EditorApplication.update -= Tick;
            if (error != null) Debug.LogException(error);
            if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
            EditorApplication.delayCall += () => EditorApplication.Exit(error == null ? 0 : 1);
        }
    }
}
