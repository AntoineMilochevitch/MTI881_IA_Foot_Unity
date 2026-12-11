using System;
using UnityEngine;

namespace IAFoot.Learning
{
    /// <summary>
    /// Cerveau "IA" d'un joueur : à chaque décision il observe le terrain, demande une action à la politique
    /// de son comportement (fournie par Python via le <see cref="TrainingBridge"/>), l'applique au
    /// <see cref="PlayerController"/> et enregistre la transition (observation, action, récompense, suite).
    ///
    /// Un épisode = une manche : il commence au coup d'envoi et se termine sur un but ("terminated"),
    /// ou est coupé par la limite de pas, une remise en jeu ou la fin du match ("truncated").
    /// Tant qu'aucun modèle n'a été reçu, l'agent explore au hasard (modèle version 0).
    /// </summary>
    [DefaultExecutionOrder(-10)]
    [RequireComponent(typeof(PlayerController))]
    public class FootAgent : MonoBehaviour
    {
        [Serializable]
        public class RewardSettings
        {
            public float goalScored = 1f;
            public float goalConceded = -1f;
            [Tooltip("Par seconde, multiplié par la vitesse du ballon vers le but adverse (normalisée).")]
            public float ballTowardGoalPerSecond = 0.1f;
            [Tooltip("À chaque contact ou frappe du ballon par ce joueur.")]
            public float ballTouch = 0.02f;
            [Tooltip("Pénalité par seconde, multipliée par la distance au ballon (normalisée). 0 = désactivé.")]
            public float distanceToBallPerSecond = 0f;
            public float tackleHit = 0f;
            [Tooltip("Ajouté chaque seconde (négatif = pousse à marquer vite).")]
            public float timePerSecond = -0.005f;
        }

        [Header("Comportement")]
        [Tooltip("Les agents qui portent le même nom partagent le même modèle et le même enregistrement.")]
        [SerializeField] string behaviorName = "Foot";
        [Tooltip("Une décision tous les N pas de physique (5 = 10 décisions par seconde à 50 Hz).")]
        [SerializeField, Min(1)] int decisionPeriod = 5;
        [Tooltip("Nombre maximal de décisions par épisode avant remise en jeu (0 = illimité).")]
        [SerializeField, Min(0)] int maxEpisodeSteps = 600;
        [Tooltip("Envoie les transitions de cet agent au back-end. À décocher pour un adversaire qui ne s'entraîne pas.")]
        [SerializeField] bool recordExperience = true;
        [Tooltip("Graine du générateur aléatoire (0 = différente à chaque lancement).")]
        [SerializeField] int seed;

        [Header("Observations")]
        [Tooltip("Ajoute orientation, tacle et frappe des autres joueurs. Utiliser avec un checkpoint entraine avec ce schema (78 valeurs pour 2 partenaires et 3 adversaires).")]
        [SerializeField] bool richOtherObservations;
        [Tooltip("Nombre d'emplacements de coéquipiers dans le vecteur d'observations.")]
        [SerializeField, Min(0)] int maxTeammates = 1;
        [Tooltip("Nombre d'emplacements d'adversaires dans le vecteur d'observations.")]
        [SerializeField, Min(0)] int maxOpponents = 2;
        [Tooltip("Les positions sont divisées par cette valeur (≈ demi-longueur du terrain).")]
        [SerializeField, Min(0.01f)] float positionScale = 2.5f;
        [Tooltip("Les vitesses sont divisées par cette valeur (≈ vitesse maximale du ballon).")]
        [SerializeField, Min(0.01f)] float velocityScale = 6f;

        [Header("Récompenses")]
        [SerializeField] RewardSettings rewards = new RewardSettings();
        [Header("MAPPO (scene dediee uniquement)")]
        [SerializeField] bool centralizedTraining;
        MAPPOArena centralArena;
        float[] centralState, lastCentralState;
        public bool CentralizedTraining => centralizedTraining;
        public int DecisionPeriod => decisionPeriod;
        public int MaxEpisodeSteps => maxEpisodeSteps;
        public string BehaviorName => behaviorName;
        public float PositionScale => positionScale;
        public float VelocityScale => velocityScale;
        public int PlayerSlot => centralArena ? centralArena.Slot(player) : -1;

        public int AgentId { get; private set; } = -1;
        public string OpponentGroup { get; private set; } = string.Empty;
        public bool RecordsExperience => recordExperience;

        /// <summary>Configuration initiale uniquement, avant l'inscription au pont.
        /// Ne modifie ni le schéma d'observation, ni les actions, ni les récompenses.</summary>
        public void ConfigureTrainingRole(string behavior, bool record, string opponentGroup)
        {
            if (channel != null || AgentId >= 0)
                throw new InvalidOperationException("Configurer le rôle avant l'activation du FootAgent.");
            if (string.IsNullOrWhiteSpace(behavior) || behavior == "*")
                throw new ArgumentException("Nom de comportement invalide.", nameof(behavior));
            behaviorName = behavior;
            recordExperience = record;
            OpponentGroup = opponentGroup;
        }
        public string TeamName => player ? player.Team.ToString() : string.Empty;
        /// <summary>Nom de l'arène du joueur (plusieurs arènes en entraînement parallèle).</summary>
        public string ArenaName => player && player.Match ? player.Match.name : string.Empty;
        public bool EpisodeActive => episodeActive;
        public float EpisodeReturn => episodeReturn;
        public int ModelVersion => channel != null ? channel.Policy.Version : 0;

        /// <summary>Opt-in pour une scene d'exercice : aucune scene normale n'appelle cette API.
        /// L'exercice gere sa duree et ses recompenses, sans changer observations/actions.</summary>
        public void ConfigureExerciseRewards()
        {
            maxEpisodeSteps = 0;
            rewards = new RewardSettings { goalScored = 0f, goalConceded = 0f,
                ballTowardGoalPerSecond = 0f, ballTouch = 0f, distanceToBallPerSecond = 0f,
                tackleHit = 0f, timePerSecond = 0f };
        }

        public void AddExerciseReward(float reward)
        {
            if (float.IsNaN(reward) || float.IsInfinity(reward))
                throw new ArgumentException("Recompense non finie.", nameof(reward));
            if (episodeActive) pendingReward += reward;
        }

        /// <summary>Capture next_obs AVANT le reset. L'appelant relance ensuite la manche.
        /// Reussite = terminal ; limite de temps = troncature avec bootstrap.</summary>
        public void EndExerciseEpisode(bool terminated, string outcome) => EndEpisode(terminated, outcome);

        PlayerController player;
        MatchManager match;
        TrainingBridge bridge;
        BehaviorChannel channel;
        System.Random random;

        float[] observation;
        float[] lastObservation;
        float[] action;
        float[] lastAction;
        float lastLogProbability;
        int lastActionIndex;
        int lastModelVersion;
        bool hasPrevious;

        bool episodeActive;
        int episodeId;
        int step;
        int physicsSteps;
        float pendingReward;
        float episodeReturn;
        SoccerBall subscribedBall;

        void Awake() => player = GetComponent<PlayerController>();

        void OnEnable()
        {
            // Inscription à la première activation seulement (Awake tourne même sur un composant désactivé).
            if (channel != null)
                return;

            bridge = TrainingBridge.Find();
            if (!bridge)
            {
                Debug.LogError("[IA Foot] FootAgent a besoin d'un TrainingBridge dans la scène " +
                               "(menu IA Foot > Entraînement > Préparer la scène).", this);
                enabled = false;
                return;
            }

            if (centralizedTraining)
            {
                centralArena = GetComponentInParent<MAPPOArena>();
                if (!centralArena || !centralArena.enabled)
                    throw new InvalidOperationException("FootAgent MAPPO exige un MAPPOArena actif.");
                centralState = new float[centralArena.CollectiveStateSize];
                lastCentralState = new float[centralArena.CollectiveStateSize];
            }
            int observationSize = FootObservation.Size(maxTeammates, maxOpponents, richOtherObservations);
            AgentId = bridge.RegisterAgent(this, behaviorName, observationSize,
                FootObservation.Names(maxTeammates, maxOpponents, richOtherObservations), FootActions.Spec, decisionPeriod, out channel,
                centralizedTraining ? centralArena.CollectiveStateNames : null);
            if (channel == null)
            {
                enabled = false;
                return;
            }

            observation = new float[observationSize];
            lastObservation = new float[observationSize];
            action = new float[FootActions.Spec.Count];
            lastAction = new float[FootActions.Spec.Count];
            random = seed != 0 ? new System.Random(seed + AgentId) : new System.Random();
        }

        void Start()
        {
            match = player.Match;
            if (!match)
            {
                Debug.LogError("[IA Foot] Ce joueur n'est inscrit dans aucune équipe d'un MatchManager.", this);
                enabled = false;
                return;
            }

            match.PlayStarted += OnPlayStarted;
            match.GoalScored += OnGoalScored;
            match.RoundEnding += OnRoundEnding;
            match.MatchEnded += OnMatchEnded;
            player.TackleHit += OnTackleHit;
            if (match.Ball)
            {
                subscribedBall = match.Ball;
                subscribedBall.Touched += OnBallTouched;
            }

            // Le match peut déjà être lancé (le MatchManager démarre avant les agents).
            if (match.State == MatchState.Playing)
                BeginEpisode();
        }

        void OnDisable()
        {
            // À la fermeture de la scène, le match peut déjà être détruit : on ne clôt proprement que s'il existe encore.
            if (!centralizedTraining && episodeActive && match && bridge)
                EndEpisode(false, "disabled");
            episodeActive = false;
        }

        void OnDestroy()
        {
            if (match)
            {
                match.PlayStarted -= OnPlayStarted;
                match.GoalScored -= OnGoalScored;
                match.RoundEnding -= OnRoundEnding;
                match.MatchEnded -= OnMatchEnded;
            }
            if (player)
                player.TackleHit -= OnTackleHit;
            if (subscribedBall)
                subscribedBall.Touched -= OnBallTouched;
            if (bridge)
                bridge.UnregisterAgent(this, channel);
        }

        // ------------------------------------------------------------------ Événements du match

        void OnPlayStarted()
        {
            if (isActiveAndEnabled)
                BeginEpisode();
        }

        void OnGoalScored(TeamId scorer)
        {
            if (centralizedTraining) return; // L'arene clot les deux trajectoires ensemble.
            if (!episodeActive)
                return;
            bool mine = scorer == player.Team;
            pendingReward += mine ? rewards.goalScored : rewards.goalConceded;
            EndEpisode(true, mine ? "goal_scored" : "goal_conceded");
        }

        void OnRoundEnding() { if (!centralizedTraining) EndEpisode(false, "interrupted"); }

        void OnMatchEnded(TeamId? winner) { if (!centralizedTraining) EndEpisode(false, "match_over"); }

        void OnBallTouched(SoccerBall ball, PlayerController toucher)
        {
            if (!centralizedTraining && episodeActive && toucher == player)
                pendingReward += rewards.ballTouch;
        }

        void OnTackleHit(PlayerController tackler, PlayerController victim)
        {
            if (!centralizedTraining && episodeActive)
                pendingReward += rewards.tackleHit;
        }

        // ------------------------------------------------------------------ Boucle de décision

        void FixedUpdate()
        {
            if (centralizedTraining) return;
            if (!episodeActive)
                return;

            AccumulateShaping(Time.fixedDeltaTime);
            if (physicsSteps++ % decisionPeriod == 0)
                Decide();
        }

        void Decide()
        {
            WriteObservation();

            if (hasPrevious)
            {
                bool timedOut = maxEpisodeSteps > 0 && step + 1 >= maxEpisodeSteps;
                RecordTransition(false, timedOut);
                if (timedOut)
                {
                    FinishEpisode("timeout");
                    match.RestartRound(); // coupe aussi l'épisode des autres agents de l'arène (RoundEnding)
                    return;
                }
            }

            ApplyDecision();
        }

        void ApplyDecision()
        {
            Policy policy = channel.Policy;
            policy.Act(observation, random, action, out lastLogProbability, out lastActionIndex);
            FootActions.Apply(action, player, match);

            Array.Copy(observation, lastObservation, observation.Length);
            Array.Copy(action, lastAction, action.Length);
            lastModelVersion = policy.Version;
            if (centralizedTraining) Array.Copy(centralState, lastCentralState, centralState.Length);
            hasPrevious = true;
        }

        // Deux phases : observer/enregistrer TOUS les joueurs, puis appliquer leurs actions.
        // Une frappe du premier joueur ne modifie donc pas l'observation du second.
        public void PrepareCentralDecision(float[] state)
        {
            if (!centralizedTraining || !episodeActive) throw new InvalidOperationException("Episode MAPPO inactif.");
            Array.Copy(state, centralState, state.Length);
            WriteObservation();
            if (hasPrevious) RecordTransition(false, false);
        }
        public void ApplyCentralDecision() => ApplyDecision();
        public void FinishCentralEpisode(float[] state, float reward, bool terminal, string outcome)
        {
            if (!episodeActive) return;
            Array.Copy(state, centralState, state.Length);
            pendingReward = reward; // But collectif uniquement : pas de shaping individuel.
            EndEpisode(terminal, outcome);
        }

        void AccumulateShaping(float dt)
        {
            pendingReward += rewards.timePerSecond * dt;

            SoccerBall ball = match.Ball;
            if (!ball)
                return;

            if (rewards.ballTowardGoalPerSecond != 0f)
            {
                float towardGoal = match.DirectionToTeamFrame(player.Team, ball.Velocity).x / velocityScale;
                pendingReward += rewards.ballTowardGoalPerSecond * towardGoal * dt;
            }

            if (rewards.distanceToBallPerSecond != 0f)
            {
                float distance = Vector3.Distance(player.Position, ball.Position) / positionScale;
                pendingReward -= rewards.distanceToBallPerSecond * distance * dt;
            }
        }

        // ------------------------------------------------------------------ Épisodes

        void BeginEpisode()
        {
            episodeActive = true;
            hasPrevious = false;
            episodeId = bridge.NextEpisodeId();
            step = 0;
            physicsSteps = 0;
            pendingReward = 0f;
            episodeReturn = 0f;
        }

        void EndEpisode(bool terminated, string outcome)
        {
            if (!episodeActive)
                return;

            if (hasPrevious)
            {
                WriteObservation();
                RecordTransition(terminated, !terminated, outcome == "goal_scored" ? 1 : outcome == "goal_conceded" ? 2 : outcome == "timeout" ? 3 : 4);
            }
            FinishEpisode(outcome);
        }

        void FinishEpisode(string outcome)
        {
            if (recordExperience)
                bridge.ReportEpisode(channel, AgentId, episodeId, episodeReturn, step, outcome,
                    centralArena ? centralArena.GetInstanceID() : 0, centralArena ? centralArena.RoundId : 0,
                    centralizedTraining ? PlayerSlot : -1,
                    centralizedTraining ? centralArena.ForwardPasses : -1,
                    centralizedTraining ? centralArena.RewardedForwardPasses : -1);
            episodeActive = false;
            hasPrevious = false;
            player.SetMoveInput(Vector3.zero);
        }

        /// <summary>Clôt la transition ouverte à la décision précédente ; `observation` contient l'observation suivante.</summary>
        void RecordTransition(bool terminated, bool truncated, int endReason = 0)
        {
            if (recordExperience)
            {
                bridge.Record(channel, AgentId, episodeId, step, lastObservation, lastAction, lastActionIndex,
                    lastLogProbability, pendingReward, observation, terminated, truncated, lastModelVersion,
                    centralizedTraining ? lastCentralState : null, centralizedTraining ? centralState : null,
                    centralArena ? centralArena.GetInstanceID() : 0, centralArena ? centralArena.RoundId : 0,
                    centralizedTraining ? PlayerSlot : -1, endReason);
            }

            episodeReturn += pendingReward;
            pendingReward = 0f;
            step++;
        }

        void WriteObservation() =>
            FootObservation.Write(observation, player, match, maxTeammates, maxOpponents, positionScale, velocityScale, richOtherObservations);
    }
}
