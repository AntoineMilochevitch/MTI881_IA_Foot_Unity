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
        [Tooltip("Démonstrateur : un autre script (ex. SimpleBotInput) pilote le joueur. L'agent n'agit pas : il " +
                 "enregistre les actions réellement jouées (déplacement moyen, tir, tacle) pour l'apprentissage par imitation.")]
        [SerializeField] bool demonstrator;

        [Header("Observations")]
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

        public int AgentId { get; private set; } = -1;
        public string TeamName => player ? player.Team.ToString() : string.Empty;
        /// <summary>Nom de l'arène du joueur (plusieurs arènes en entraînement parallèle).</summary>
        public string ArenaName => player && player.Match ? player.Match.name : string.Empty;
        public bool EpisodeActive => episodeActive;
        public float EpisodeReturn => episodeReturn;
        public int ModelVersion => channel != null ? channel.Policy.Version : 0;

        PlayerController player;
        MatchManager match;
        TrainingBridge bridge;
        BehaviorChannel channel;
        System.Random random;

        ObservationFormat observationFormat = ObservationFormat.Full;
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

        // Démonstrateur : ce que le joueur a fait depuis la dernière décision.
        Vector3 demoMoveSum;
        int demoMoveCount;
        bool demoShot;
        float demoShotPower;
        bool demoTackle;

        void Awake() => player = GetComponent<PlayerController>();

        /// <summary>
        /// Agent qui joue sans s'entraîner (jeu compilé) : pas d'enregistrement, pas de manche coupée au bout de 60 s.
        /// À appeler avant la première activation, car l'agent s'inscrit alors auprès du <see cref="TrainingBridge"/>.
        /// </summary>
        public void ConfigureForPlay(string behavior, int teammates, int opponents, ObservationFormat format)
        {
            if (channel != null)
                throw new InvalidOperationException("ConfigureForPlay doit être appelé avant l'activation du FootAgent.");
            behaviorName = behavior;
            maxTeammates = teammates;
            maxOpponents = opponents;
            observationFormat = format;
            recordExperience = false;
            demonstrator = false;
            maxEpisodeSteps = 0;
        }

        /// <summary>Agent qui enregistre ses parties pour Python. Comme <see cref="ConfigureForPlay"/>, avant la première activation.</summary>
        public void ConfigureForTraining(string behavior, int teammates, int opponents, ObservationFormat format,
            int episodeSteps, RewardSettings rewardSettings)
        {
            ConfigureForPlay(behavior, teammates, opponents, format);
            recordExperience = true;
            maxEpisodeSteps = episodeSteps;
            rewards = rewardSettings;
        }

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

            int observationSize = FootObservation.Size(maxTeammates, maxOpponents, observationFormat);
            AgentId = bridge.RegisterAgent(this, behaviorName, observationSize,
                FootObservation.Names(maxTeammates, maxOpponents, observationFormat), FootActions.Spec, decisionPeriod,
                out channel);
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
            player.Kicked += OnKicked;
            player.TackleStarted += OnTackleStarted;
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
            if (episodeActive && match && bridge)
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
            {
                player.TackleHit -= OnTackleHit;
                player.Kicked -= OnKicked;
                player.TackleStarted -= OnTackleStarted;
            }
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
            if (!episodeActive)
                return;
            bool mine = scorer == player.Team;
            pendingReward += mine ? rewards.goalScored : rewards.goalConceded;
            EndEpisode(true, mine ? "goal_scored" : "goal_conceded");
        }

        void OnRoundEnding() => EndEpisode(false, "interrupted");

        void OnMatchEnded(TeamId? winner) => EndEpisode(false, "match_over");

        void OnBallTouched(SoccerBall ball, PlayerController toucher)
        {
            if (episodeActive && toucher == player)
                pendingReward += rewards.ballTouch;
        }

        void OnTackleHit(PlayerController tackler, PlayerController victim)
        {
            if (episodeActive)
                pendingReward += rewards.tackleHit;
        }

        void OnKicked(PlayerController kicker, float power, bool hitBall)
        {
            if (!demonstrator)
                return;
            demoShot = true;
            demoShotPower = Mathf.Max(demoShotPower, power);
        }

        void OnTackleStarted(PlayerController tackler)
        {
            if (demonstrator)
                demoTackle = true;
        }

        // ------------------------------------------------------------------ Boucle de décision

        void FixedUpdate()
        {
            if (!episodeActive)
                return;

            AccumulateShaping(Time.fixedDeltaTime);
            if (demonstrator)
            {
                demoMoveSum += player.MoveInput;
                demoMoveCount++;
            }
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

            if (demonstrator)
            {
                // Le joueur est piloté ailleurs : l'action de cette décision sera connue à la suivante.
                ResetDemonstration();
                Array.Copy(observation, lastObservation, observation.Length);
                lastActionIndex = -1;
                lastLogProbability = 0f;
                lastModelVersion = 0;
                hasPrevious = true;
                return;
            }

            Policy policy = channel.Policy;
            policy.Act(observation, random, action, out lastLogProbability, out lastActionIndex);
            FootActions.Apply(action, player, match);

            Array.Copy(observation, lastObservation, observation.Length);
            Array.Copy(action, lastAction, action.Length);
            lastModelVersion = policy.Version;
            hasPrevious = true;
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
                RecordTransition(terminated, !terminated);
            }
            FinishEpisode(outcome);
        }

        void FinishEpisode(string outcome)
        {
            if (recordExperience)
                bridge.ReportEpisode(channel, AgentId, episodeId, episodeReturn, step, outcome);
            episodeActive = false;
            hasPrevious = false;
            player.SetMoveInput(Vector3.zero);
        }

        /// <summary>Clôt la transition ouverte à la décision précédente ; `observation` contient l'observation suivante.</summary>
        void RecordTransition(bool terminated, bool truncated)
        {
            if (demonstrator)
                WriteDemonstrationAction();
            if (recordExperience)
            {
                bridge.Record(channel, AgentId, episodeId, step, lastObservation, lastAction, lastActionIndex,
                    lastLogProbability, pendingReward, observation, terminated, truncated, lastModelVersion);
            }

            episodeReturn += pendingReward;
            pendingReward = 0f;
            step++;
        }

        /// <summary>
        /// Action jouée depuis la décision précédente, dans le format de <see cref="FootActions"/> (repère d'équipe) :
        /// déplacement moyen, tir (intensité maximale) et tacle. Python la ramène à la ligne la plus proche de sa table.
        /// </summary>
        void WriteDemonstrationAction()
        {
            Vector3 move = demoMoveCount > 0 ? demoMoveSum / demoMoveCount : player.MoveInput;
            move = match.DirectionToTeamFrame(player.Team, move);
            Array.Clear(lastAction, 0, lastAction.Length);
            lastAction[FootActions.MoveX] = move.x;
            lastAction[FootActions.MoveZ] = move.z;
            lastAction[FootActions.Shoot] = demoShot ? 1f : 0f;
            lastAction[FootActions.ShootPower] = demoShot ? demoShotPower * 2f - 1f : 0f;
            lastAction[FootActions.Tackle] = demoTackle ? 1f : 0f;
        }

        void ResetDemonstration()
        {
            demoMoveSum = Vector3.zero;
            demoMoveCount = 0;
            demoShot = false;
            demoShotPower = 0f;
            demoTackle = false;
        }

        void WriteObservation() =>
            FootObservation.Write(observation, player, match, maxTeammates, maxOpponents, positionScale, velocityScale,
                observationFormat);
    }
}
