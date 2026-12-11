using System;
using System.Collections.Generic;
using UnityEngine;

namespace IAFoot.Learning
{
    /// <summary>
    /// Exercice SOLO, opt-in dans Training_GoalEscape : recuperer un ballon dans/contre une cage
    /// et le faire arriver dans la zone verte referencee par le scenario (modifiable vers le but adverse).
    /// Aucun changement de moteur ni
    /// d'observations. Le composant est place sous Arena pour etre remappe par ArenaReplicator.
    /// </summary>
    [DefaultExecutionOrder(-20)] // MatchManager (-50), exercice, puis FootAgent (-10).
    [RequireComponent(typeof(MatchManager))]
    public sealed class GoalEscapeExercise : MonoBehaviour
    {
        [Serializable]
        public sealed class Scenario
        {
            public string label;
            public BoxCollider ballSpawn;
            public BoxCollider playerSpawn;
            public BoxCollider target;
        }

        [Header("References locales a cette arene")]
        public FootAgent agent;
        public Scenario[] scenarios = Array.Empty<Scenario>();
        public Collider[] cageColliders = Array.Empty<Collider>();

        [Header("Episode")]
        [Min(1f)] public float durationSeconds = 20f;
        [Min(0f)] public float successReward = 1f;
        [Min(0f)] public float successHoldSeconds = 0.1f;
        [Tooltip("Petite penalite temporelle constante. Les autres rewards FootAgent sont neutralisees dans cette scene.")]
        public float timeRewardPerSecond = -0.005f;
        [Min(0)] public int seed;

        [Header("But contre son camp : echec de l'exercice")]
        public bool detectOwnGoals = true;
        [Min(0f)] public float ownGoalPenalty = 1f;

        [Header("Enlisement : penalite apres un delai de grace")]
        [Tooltip("Marge horizontale autour de chaque zone de but, en unites monde.")]
        [Min(0f)] public float cageDiagnosticMargin = 0.25f;
        [Tooltip("Le joueur doit rester a proximite du ballon ; sauter/tacler/tourner n'interrompt pas le compteur.")]
        [Min(0f)] public float playerNearBallDistance = 0.6f;
        [Tooltip("Petite hysteresis pour ne pas perdre la sequence sur une oscillation a la limite.")]
        [Min(0f)] public float diagnosticExitMargin = 0.1f;
        [Min(0.1f)] public float enlisementDelaySeconds = 3f;
        [Tooltip("Cout par seconde APRES la grace. Mettre 0 pour conserver seulement le diagnostic.")]
        [Min(0f)] public float enlisementPenaltyPerSecond = 0.02f;
        [Tooltip("Budget total par episode, conserve meme si le joueur quitte puis rejoint la cage.")]
        [Min(0f)] public float maximumEpisodeEnlisementPenalty = 0.2f;

        [Header("Blocage : contact cage + commande + faible progression")]
        [Range(0f, 1f)] public float minimumMoveInput = 0.25f;
        [Min(0f)] public float maximumBlockedSpeed = 0.08f;
        [Min(0.01f)] public float motionWindowSeconds = 0.5f;
        [Min(0f)] public float blockedGraceSeconds = 1f;
        [Min(0f)] public float blockedPenaltyPerSecond = 0.02f;
        [Min(0f)] public float maximumEpisodeBlockedPenalty = 0.2f;

        [Header("Diagnostic")]
        public bool showOverlay = true;
        public bool showTargetOutline = true;
        public bool logEpisodes = true;
        [Tooltip("Un CSV par session Play rassemble les episodes de toutes les arenes dans persistentDataPath/GoalEscapeDiagnostics.")]
        public bool writeDiagnosticsCsv = true;
        public int Completed { get; private set; }
        public int Successes { get; private set; }
        public int Timeouts { get; private set; }
        public int OwnGoals { get; private set; }
        public CageResidenceTracker Residence { get; } = new CageResidenceTracker();
        public string CurrentScenario => selected == null ? "en attente" : selected.label;
        public float EpisodeBlockedSeconds { get; private set; }
        public float EpisodePenalty { get; private set; }
        public float EpisodeEnlisementPenalty { get; private set; }
        public float ElapsedSeconds => elapsed;
        public BoxCollider CurrentTarget => selected?.target;

        MatchManager match;
        PlayerController player;
        SoccerBall ball;
        GoalEscapeContact contact;
        System.Random random;
        Scenario selected;
        Collider[] playerShapes;
        Collider[] ballShapes;
        readonly HashSet<Collider> movingShapes = new HashSet<Collider>();
        readonly Queue<Vector3> motion = new Queue<Vector3>();
        float elapsed, blockedFor, targetFor;
        bool touched, ready, placementFailed;
        LineRenderer targetOutline;
        Material outlineMaterial;
        ExerciseGoalCrossing ownGoalCrossing;

        void Awake()
        {
            if (!enabled) return;
            match = GetComponent<MatchManager>();
            if (!agent || scenarios.Length == 0 || cageColliders.Length == 0)
                throw new InvalidOperationException("Configurer GoalEscape avec le menu IA Foot avant Play.");
            player = agent.GetComponent<PlayerController>();
            ball = match.Ball;
            if (!ball || match.AllPlayers.Count != 1 || match.AllPlayers[0] != player)
                throw new InvalidOperationException("GoalEscape exige un seul joueur actif dans cette arene.");
            foreach (var item in scenarios)
                if (item == null || !item.ballSpawn || !item.playerSpawn || !item.target)
                    throw new InvalidOperationException("Zone manquante dans GoalEscape.");

            // Exclusivement sur les instances de cette scene, jamais sur les prefabs ni les ScriptableObjects.
            match.randomSpawns.enabled = false;
            match.rules = new List<MatchRule>();
            match.kickoffFreezeDuration = 0f;
            foreach (var goal in match.goals)
                if (goal)
                {
                    goal.enabled = false;
                    // Unity peut envoyer OnTriggerStay a un MonoBehaviour desactive !
                    // Desactiver aussi le trigger de SCORE (pas les colliders physiques de la cage).
                    // Sa geometrie reste lisible pour nos mesures et notre detection du CSC.
                    goal.GetComponent<BoxCollider>().enabled = false;
                }
            // Le score ordinaire reste desactive : ici nous detectons seulement une vraie
            // re-entree dans SON but. Un ballon initialise dans la cage n'est pas sanctionne.
            var ownGoal = match.GetGoalDefendedBy(player.Team);
            if (!ownGoal) throw new InvalidOperationException("GoalEscape exige la cage defendue par le joueur.");
            ownGoalCrossing = new ExerciseGoalCrossing(ownGoal);
            ball.UnstickFromWalls = false; // Le moteur ne doit pas degager le ballon a la place du joueur.
            agent.ConfigureExerciseRewards();
            playerShapes = player.GetComponentsInChildren<Collider>();
            ballShapes = ball.GetComponentsInChildren<Collider>();
            foreach (var c in playerShapes) movingShapes.Add(c);
            foreach (var c in ballShapes) movingShapes.Add(c);
            contact = player.GetComponent<GoalEscapeContact>();
            if (!contact) contact = player.gameObject.AddComponent<GoalEscapeContact>();
            contact.Configure(cageColliders);
            // Une graine fixe + position d'arene donne des suites distinctes et reproductibles en parallele.
            int offset = Mathf.RoundToInt(transform.position.x * 100f) * 397 ^ Mathf.RoundToInt(transform.position.z * 100f);
            random = new System.Random(seed == 0 ? Guid.NewGuid().GetHashCode() : seed ^ offset);
            match.RoundStarted += PlaceEpisode;
            ball.Touched += OnTouched;
            // Les copies paralleles n'empilent pas leur panneau sur celui du terrain filme.
            bool replicatedArena = transform.parent && transform.parent.GetComponent<ArenaReplicator>();
            if (replicatedArena) showOverlay = false;
            if (showTargetOutline && !replicatedArena)
            {
                var marker = new GameObject("GoalEscape_CurrentTarget");
                marker.transform.SetParent(transform, false);
                targetOutline = marker.AddComponent<LineRenderer>();
                targetOutline.useWorldSpace = true;
                targetOutline.loop = true;
                targetOutline.positionCount = 4;
                targetOutline.startWidth = targetOutline.endWidth = 0.012f;
                targetOutline.startColor = targetOutline.endColor = Color.green;
                Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
                if (shader)
                {
                    outlineMaterial = new Material(shader);
                    outlineMaterial.color = Color.green;
                    targetOutline.sharedMaterial = outlineMaterial;
                }
            }
        }

        void OnDestroy()
        {
            if (match) match.RoundStarted -= PlaceEpisode;
            if (ball) ball.Touched -= OnTouched;
            if (outlineMaterial) Destroy(outlineMaterial);
        }

        void OnTouched(SoccerBall source, PlayerController who)
        {
            if (ready && who == player && agent.EpisodeActive) touched = true;
        }

        void PlaceEpisode()
        {
            elapsed = blockedFor = targetFor = EpisodeBlockedSeconds = EpisodePenalty = 0f;
            Residence.Reset();
            EpisodeEnlisementPenalty = 0f;
            touched = false;
            motion.Clear();
            contact.Clear();
            placementFailed = false;
            selected = scenarios[random.Next(scenarios.Length)]; // 8 cas equiprobables, sans biais de fallback.
            if (targetOutline)
            {
                var box = selected.target;
                for (int i = 0; i < 4; i++)
                {
                    float x = i == 0 || i == 3 ? -0.5f : 0.5f;
                    float z = i < 2 ? -0.5f : 0.5f;
                    Vector3 corner = box.transform.TransformPoint(box.center + new Vector3(x * box.size.x, 0f, z * box.size.z));
                    corner.y = box.transform.parent.position.y + 0.012f;
                    targetOutline.SetPosition(i, corner);
                }
            }
            Physics.SyncTransforms();
            for (int attempt = 0; attempt < 256; attempt++)
            {
                if (!TryGroundedPosition(selected.ballSpawn, ball.transform, ballShapes, out Vector3 b)
                    || ContainsBall(selected.target, b, ball.Radius)) continue;
                if (!TryGroundedPosition(selected.playerSpawn, player.transform, playerShapes, out Vector3 p)
                    || FlatDistance(p, b) < 0.3f) continue;
                ball.ResetBall(b);
                player.ResetState(p, match.GetAttackRotation(player.Team));
                Physics.SyncTransforms();
                ownGoalCrossing.Reset(ball.Position);
                return;
            }
            // Pas de repli silencieux vers un depart facile : corriger le volume orange/bleu indique.
            placementFailed = true;
            Debug.LogError($"[GoalEscape] Placement impossible : {selected.label}, arene {name}. Ajuster les zones sans collider solide.", this);
        }

        bool TryGroundedPosition(BoxCollider volume, Transform body, Collider[] shapes, out Vector3 position)
        {
            Vector3 local = volume.center + new Vector3(
                ((float)random.NextDouble() - 0.5f) * volume.size.x, 0f,
                ((float)random.NextDouble() - 0.5f) * volume.size.z);
            position = volume.transform.TransformPoint(local);
            // On garde le sol reel, pas la hauteur du volume de tirage.
            RaycastHit[] hits = Physics.RaycastAll(position + Vector3.up, Vector3.down, 3f, ~0, QueryTriggerInteraction.Ignore);
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            bool grounded = false;
            foreach (var hit in hits)
            {
                if (movingShapes.Contains(hit.collider) || Array.IndexOf(cageColliders, hit.collider) >= 0) continue;
                if (Vector3.Dot(hit.normal, Vector3.up) < 0.9f) continue;
                float bottom = float.PositiveInfinity;
                foreach (var shape in shapes)
                    if (shape.enabled && !shape.isTrigger) bottom = Mathf.Min(bottom, shape.bounds.min.y);
                position.y = hit.point.y + (body.position.y - bottom) + 0.003f;
                grounded = true;
                break;
            }
            if (!grounded) return false;
            Vector3 delta = position - body.position;
            foreach (var shape in shapes)
            {
                if (!shape.enabled || shape.isTrigger) continue;
                foreach (var other in Physics.OverlapSphere(shape.bounds.center + delta,
                    shape.bounds.extents.magnitude + 0.01f, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (movingShapes.Contains(other)) continue;
                    if (Physics.ComputePenetration(shape, shape.transform.position + delta, shape.transform.rotation,
                        other, other.transform.position, other.transform.rotation, out _, out float depth) && depth > 0.0001f)
                        return false;
                }
            }
            return true;
        }

        void FixedUpdate()
        {
            if (placementFailed) { player.SetFrozen(true); return; }
            if (agent.ModelVersion <= 0) { player.SetFrozen(true); return; }
            if (!ready)
            {
                ready = true;
                match.RestartRound(); // Termine les transitions v0 AVANT le nouveau placement.
                return;
            }
            if (!agent.EpisodeActive || match.State != MatchState.Playing) return;
            float dt = Time.fixedDeltaTime;
            elapsed += dt;
            agent.AddExerciseReward(timeRewardPerSecond * dt);

            UpdateResidence(dt);
            // Prioritaire sur la cible et le timeout ; derniere observation encore dans la cage.
            if (detectOwnGoals && ownGoalCrossing.Advance(ball.Position, ball.Radius))
            {
                Finish(false, true);
                return;
            }

            motion.Enqueue(player.Position);
            int samples = Mathf.Max(2, Mathf.CeilToInt(motionWindowSeconds / dt) + 1);
            while (motion.Count > samples) motion.Dequeue();
            float speed = motion.Count == samples ? FlatDistance(player.Position, motion.Peek()) / ((samples - 1) * dt)
                : float.PositiveInfinity;
            bool blocked = contact.TouchingCage && player.IsGrounded && !player.IsFrozen
                && !player.IsStunned && !player.IsTackling && player.MoveInput.magnitude >= minimumMoveInput
                && speed <= maximumBlockedSpeed;
            float penalty = AdvanceBlock(blocked, dt, blockedGraceSeconds, blockedPenaltyPerSecond,
                maximumEpisodeBlockedPenalty, ref blockedFor, EpisodePenalty);
            if (blocked) EpisodeBlockedSeconds += dt;
            EpisodePenalty += penalty;
            agent.AddExerciseReward(-penalty);

            // La sphere entiere doit rester dans la zone quelques pas : pas un simple survol rapide.
            targetFor = touched && ContainsBall(selected.target, ball.Position, ball.Radius) ? targetFor + dt : 0f;
            if (touched && targetFor >= Mathf.Max(dt, successHoldSeconds)) Finish(true);
            else if (elapsed >= durationSeconds) Finish(false);
        }

        public static float AdvanceBlock(bool blocked, float dt, float grace, float rate, float cap,
            ref float consecutiveSeconds, float alreadyPaid)
        {
            if (!blocked) { consecutiveSeconds = 0f; return 0f; }
            float previous = consecutiveSeconds;
            consecutiveSeconds += dt;
            float chargeable = Mathf.Max(0f, consecutiveSeconds - grace) - Mathf.Max(0f, previous - grace);
            return Mathf.Min(Mathf.Max(0f, cap - alreadyPaid), chargeable * rate);
        }

        void UpdateResidence(float dt)
        {
            int cage = -1;
            // Garder la cage courante avec une petite marge de sortie evite les faux resets.
            int previous = Residence.CurrentCage;
            if (previous >= 0 && previous < match.goals.Count && match.goals[previous]
                && ExerciseGoalCrossing.NearCage(match.goals[previous], ball.Position, cageDiagnosticMargin + diagnosticExitMargin))
                cage = previous;
            else
                for (int i = 0; i < match.goals.Count; i++)
                    if (match.goals[i] && ExerciseGoalCrossing.NearCage(match.goals[i], ball.Position, cageDiagnosticMargin))
                    { cage = i; break; }
            float distanceLimit = playerNearBallDistance + (cage == previous && previous >= 0 ? diagnosticExitMargin : 0f);
            float before = Residence.EnlisementSeconds;
            Residence.Advance(cage, FlatDistance(player.Position, ball.Position) <= distanceLimit, dt, enlisementDelaySeconds);
            // Facturer seulement le nouveau temps APRES la grace, pas tout le temps cumule.
            // Le taux est constant : c'est le cout cumule qui augmente, jusqu'au plafond.
            float penalty = CageResidenceTracker.PenaltyForInterval(before, Residence.EnlisementSeconds,
                enlisementPenaltyPerSecond, maximumEpisodeEnlisementPenalty, EpisodeEnlisementPenalty);
            EpisodeEnlisementPenalty += penalty;
            agent.AddExerciseReward(-penalty);
        }

        public static bool ContainsBall(BoxCollider box, Vector3 worldCenter, float radius)
        {
            Vector3 local = box.transform.InverseTransformPoint(worldCenter) - box.center;
            Vector3 half = box.size * 0.5f, scale = box.transform.lossyScale;
            for (int axis = 0; axis < 3; axis++)
                if (Mathf.Abs(local[axis]) + radius / Mathf.Max(Mathf.Abs(scale[axis]), 0.0001f) > half[axis]) return false;
            return true;
        }

        void Finish(bool success, bool ownGoal = false)
        {
            Completed++;
            if (success) Successes++; else if (ownGoal) OwnGoals++; else Timeouts++;
            if (success) agent.AddExerciseReward(successReward);
            if (ownGoal) agent.AddExerciseReward(-ownGoalPenalty);
            string outcome = success ? "goal_escape_success" : ownGoal ? "goal_escape_own_goal" : "timeout";
            if (logEpisodes) Debug.Log($"[GoalEscape] {name} {selected.label}: {outcome}, duree={elapsed:F2}s, " +
                $"blocage={EpisodeBlockedSeconds:F2}s, penalite={EpisodePenalty:F3}, reussites={Successes}/{Completed}, " +
                $"enlisement={Residence.EnlisementSeconds:F2}s, penalite_enlisement={EpisodeEnlisementPenalty:F3}, residence_max={Residence.LongestSeconds:F2}s, " +
                $"sequences={Residence.Sequences}, csc={OwnGoals}, sanction_csc={(ownGoal ? ownGoalPenalty : 0f):F2}.", this);
            if (writeDiagnosticsCsv) GoalEscapeCsv.Write(name, selected.label, agent.ModelVersion, outcome, elapsed,
                EpisodeBlockedSeconds, EpisodePenalty, ownGoal ? ownGoalPenalty : 0f, Residence, EpisodeEnlisementPenalty);
            agent.EndExerciseEpisode(success || ownGoal, outcome);
            match.RestartRound();
        }

        static float FlatDistance(Vector3 a, Vector3 b)
        {
            Vector3 d = a - b; d.y = 0f; return d.magnitude;
        }

        void OnGUI()
        {
            if (!showOverlay) return;
            GUI.Box(new Rect(12, 12, 560, 130), $"GoalEscape | {CurrentScenario}\n" +
                $"Reussites {Successes}/{Completed} | timeouts {Timeouts} | CSC {OwnGoals} | temps {elapsed:F1}/{durationSeconds:F0}s\n" +
                $"Blocage {EpisodeBlockedSeconds:F1}s | penalite -{EpisodePenalty:F3}\n" +
                $"Residence actuelle {Residence.CurrentSeconds:F1}s | enlisement cumule {Residence.EnlisementSeconds:F1}s\n" +
                $"Enlisement {(Residence.Active ? "ACTIF" : "inactif")} | penalite -{EpisodeEnlisementPenalty:F3}" +
                (placementFailed ? "\nPLACEMENT IMPOSSIBLE : voir Console" : !ready ? "\nAttente de la politique Python" : ""));
        }

        void OnDrawGizmosSelected()
        {
            foreach (var item in scenarios)
            {
                if (item == null) continue;
                Draw(item.ballSpawn, new Color(1f, 0.5f, 0f));
                Draw(item.playerSpawn, Color.cyan);
                Draw(item.target, Color.green);
            }
            Gizmos.matrix = Matrix4x4.identity;
        }

        static void Draw(BoxCollider box, Color color)
        {
            if (!box) return;
            Gizmos.matrix = box.transform.localToWorldMatrix;
            Gizmos.color = color;
            Gizmos.DrawWireCube(box.center, box.size);
        }
    }
}
