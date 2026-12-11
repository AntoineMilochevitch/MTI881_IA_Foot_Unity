using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace IAFoot.Learning
{
    /// <summary>
    /// Collecte CTDE 2v2, opt-in par scene. Deux acteurs bleus, une recompense
    /// d'equipe, un etat commun capture AVANT les deux actions. Aucun changement physique.
    /// Les rouges sont des bots fixes ; le PPO 1v1 n'utilise pas ce composant.
    /// </summary>
    [DefaultExecutionOrder(-5)]
    [RequireComponent(typeof(MatchManager))]
    public sealed class MAPPOArena : MonoBehaviour
    {
        [Min(1)] public int maxTeamSteps = 600;
        public const int StateSize = 71;
        public static readonly List<string> StateNames = MakeNames();
        [Tooltip("Opt-in : ajoute au critique l'historique des passes avant. Ne modifie pas les observations de l'acteur.")]
        public bool trackForwardPasses;
        [Tooltip("Opt-in : mesure le regroupement prolonge des bleus et ajoute 3 valeurs au critique. Cout calcule dans Python.")]
        public bool trackCrowding;
        [Tooltip("Les deux rouges peuvent utiliser une meme snapshot sans Record Experience.")]
        public bool allowFrozenOpponents;
        public string frozenOpponentBehavior = "FootMAPPOFrozen";
        static readonly List<string> PassStateNames = StateNames.Concat(new[] {
            "pass_completed_count", "pass_rewarded_count", "pass_sender_blue0", "pass_sender_blue1",
            "pass_origin_x", "pass_origin_z", "pass_age_over_3", "pass_frontier_x" }).ToList();
        static readonly string[] CrowdingNames = {
            "crowding_active", "crowding_duration_seconds", "crowding_penalized_seconds" };
        static readonly List<string> CrowdStateNames = StateNames.Concat(CrowdingNames).ToList();
        static readonly List<string> PassCrowdStateNames = PassStateNames.Concat(CrowdingNames).ToList();
        public List<string> CollectiveStateNames => trackCrowding
            ? (trackForwardPasses ? PassCrowdStateNames : CrowdStateNames)
            : (trackForwardPasses ? PassStateNames : StateNames);
        public int CollectiveStateSize => CollectiveStateNames.Count;
        public int ForwardPasses => trackForwardPasses ? passes.Completed : -1;
        public int RewardedForwardPasses => trackForwardPasses ? passes.Rewarded : -1;
        readonly ForwardPassTracker passes = new ForwardPassTracker();
        readonly TeamCrowdingTracker crowding = new TeamCrowdingTracker();
        public int RoundId { get; private set; }
        public int TeamSteps => decisions;
        public FootAgent[] Learners => learners;
        MatchManager match;
        FootAgent[] learners;
        PlayerController[] players;
        int physicsSteps, decisions, period;
        bool active;
        float[] state;

        public int Slot(PlayerController p)
        {
            var manager = match ? match : GetComponent<MatchManager>();
            return manager.teams.Single(t => t.id == TeamId.Blue).players.IndexOf(p);
        }

        void Start()
        {
            match = GetComponent<MatchManager>();
            var blue = match.teams.Single(t => t.id == TeamId.Blue).players;
            var red = match.teams.Single(t => t.id == TeamId.Red).players;
            if (blue.Count != 2 || red.Count != 2 || blue.Concat(red).Any(p => !p || !p.isActiveAndEnabled))
                throw new InvalidOperationException("MAPPOArena exige deux joueurs actifs par equipe.");
            players = blue.Concat(red).ToArray(); // Ordre SERIE, jamais trie selon la distance.
            learners = blue.Select(p => p.GetComponent<FootAgent>()).ToArray();
            if (learners.Any(a => !a || !a.isActiveAndEnabled || !a.CentralizedTraining || !a.RecordsExperience))
                throw new InvalidOperationException("Les deux bleus doivent etre des FootAgent MAPPO enregistres.");
            var opponents = red.Select(p => p.GetComponent<FootAgent>()).ToArray();
            if (allowFrozenOpponents)
            {
                if (opponents.Any(a => !a || !a.isActiveAndEnabled || a.CentralizedTraining || a.RecordsExperience ||
                    a.BehaviorName != frozenOpponentBehavior || a.MaxEpisodeSteps != 0 || a.DecisionPeriod != learners[0].DecisionPeriod))
                    throw new InvalidOperationException("Deux rouges snapshot actifs, meme comportement, sans Record Experience/Centralized Training/limite individuelle requis.");
            }
            else if (opponents.Any(a => a && a.enabled))
                throw new InvalidOperationException("Activer Allow Frozen Opponents pour utiliser deux snapshots rouges.");
            period = learners[0].DecisionPeriod;
            if (learners.Any(a => a.DecisionPeriod != period || a.PositionScale != 2.5f || a.VelocityScale != 6f))
                throw new InvalidOperationException("MAPPO : meme periode, positionScale=2.5 et velocityScale=6 requis.");
            state = new float[CollectiveStateSize];
            if (trackForwardPasses)
            {
                foreach (var p in blue) p.Kicked += OnKick;
                match.Ball.Touched += OnTouch;
            }
            match.PlayStarted += Begin;
            match.GoalScored += Goal;
            match.RoundEnding += Interrupt;
            match.MatchEnded += MatchEnd;
            if (match.State == MatchState.Playing) Begin();
        }

        Vector2 BallPoint()
        {
            Vector3 point = match.ToTeamFrame(TeamId.Blue, match.Ball.Position);
            return new Vector2(point.x, point.z);
        }
        void Begin()
        {
            RoundId++; active = true; physicsSteps = decisions = 0;
            passes.Reset(BallPoint());
            crowding.Reset(Time.fixedTimeAsDouble);
        }
        void OnKick(PlayerController player, float power, bool hitBall)
        {
            if (!active || !trackForwardPasses) return;
            int slot = Array.IndexOf(players, player);
            if (slot < 0 || slot > 1) return;
            Vector3 mate = match.ToTeamFrame(TeamId.Blue, players[1 - slot].Position);
            passes.Kick(slot, hitBall, BallPoint(), new Vector2(mate.x, mate.z), Time.time);
        }
        void OnTouch(SoccerBall ball, PlayerController player)
        {
            if (!active || !trackForwardPasses) return;
            int slot = Array.IndexOf(players, player);
            passes.Touch(slot >= 0 && slot < 2 ? slot : -1, BallPoint(), Time.time);
        }
        void Goal(TeamId team) => Finish(team == TeamId.Blue ? 1f : -1f, true,
            team == TeamId.Blue ? "goal_scored" : "goal_conceded");
        void Interrupt() => Finish(0f, false, "interrupted");
        void MatchEnd(TeamId? winner) => Finish(0f, false, "match_over");

        void FixedUpdate()
        {
            if (!active || match.State != MatchState.Playing) return;
            // Mesurer a chaque pas physique, meme entre deux decisions des acteurs.
            SampleCrowding();
            if (physicsSteps++ % period != 0) return;
            if (decisions >= maxTeamSteps)
            {
                // Le dernier couple d'actions a ete execute. Capturer sa suite
                // pour LES DEUX joueurs avant toute remise en jeu.
                Finish(0f, false, "timeout"); match.RestartRound(); return;
            }
            Capture(state);
            foreach (var agent in learners) agent.PrepareCentralDecision(state);
            foreach (var agent in learners) agent.ApplyCentralDecision();
            decisions++;
        }

        void Finish(float reward, bool terminal, string outcome)
        {
            if (!active || learners == null) return;
            SampleCrowding(); // dernier intervalle, avant le reset et la capture terminale
            active = false;
            Capture(state);
            foreach (var agent in learners) agent.FinishCentralEpisode(state, reward, terminal, outcome);
        }

        void SampleCrowding()
        {
            if (!trackCrowding) return;
            Vector2 ball = BallPoint();
            Vector3 p0 = match.ToTeamFrame(TeamId.Blue, players[0].Position);
            Vector3 p1 = match.ToTeamFrame(TeamId.Blue, players[1].Position);
            Vector2 a = new Vector2(p0.x, p0.z), b = new Vector2(p1.x, p1.z);
            crowding.Sample(Vector2.Distance(a, b),
                Mathf.Max(Vector2.Distance(a, ball), Vector2.Distance(b, ball)), Time.fixedTimeAsDouble);
        }

        void OnDisable() { if (match) Finish(0f, false, "disabled"); }
        void OnDestroy()
        {
            if (!match) return;
            if (players != null)
                foreach (var p in players.Take(2)) if (p) p.Kicked -= OnKick;
            if (match.Ball) match.Ball.Touched -= OnTouch;
            match.PlayStarted -= Begin; match.GoalScored -= Goal;
            match.RoundEnding -= Interrupt; match.MatchEnded -= MatchEnd;
        }

        public void Capture(float[] output)
        {
            if (output.Length != CollectiveStateSize) throw new ArgumentException("Taille d'etat MAPPO incompatible.");
            int k = 0;
            Write3(output, ref k, match.ToTeamFrame(TeamId.Blue, match.Ball.Position) / 2.5f);
            Write3(output, ref k, match.DirectionToTeamFrame(TeamId.Blue, match.Ball.Velocity) / 6f);
            foreach (var p in players)
            {
                Write3(output, ref k, match.ToTeamFrame(TeamId.Blue, p.Position) / 2.5f);
                Write3(output, ref k, match.DirectionToTeamFrame(TeamId.Blue, p.Velocity) / 6f);
                Vector3 f = match.DirectionToTeamFrame(TeamId.Blue, p.Forward);
                output[k++] = f.x; output[k++] = f.z;
                output[k++] = p.ChargeAmount; output[k++] = p.ShotCooldown01; output[k++] = p.TackleCooldown01;
                output[k++] = p.IsGrounded ? 1f : 0f; output[k++] = p.IsStunned ? 1f : 0f;
                output[k++] = p.IsTackling ? 1f : 0f; output[k++] = p.CanKickBall() ? 1f : 0f;
            }
            foreach (var team in new[] { TeamId.Blue, TeamId.Red })
            {
                Vector3 g = match.ToTeamFrame(TeamId.Blue, match.GetGoalDefendedBy(team).Center) / 2.5f;
                output[k++] = g.x; output[k++] = g.z;
            }
            // Temps ecoule normalise ; la limite de collecte est une troncature,
            // pas une defaite. Le critique bootstrappe sur cet etat avant reset.
            output[k++] = match.RoundTime / 60f;
            // Le critique voit la tentative en cours et le budget de bonus restant.
            // La recompense de passe sera ajoutee dans Python, une fois par equipe.
            if (trackForwardPasses) passes.WriteState(output, ref k, Time.time);
            if (trackCrowding) crowding.WriteState(output, ref k);
        }
        static void Write3(float[] a, ref int k, Vector3 v) { a[k++] = v.x; a[k++] = v.y; a[k++] = v.z; }
        static List<string> MakeNames()
        {
            var names = new List<string>();
            foreach (var prefix in new[] { "ball_pos", "ball_vel" })
                foreach (var axis in new[] { "x", "y", "z" }) names.Add(prefix + "_" + axis);
            foreach (var player in new[] { "blue0", "blue1", "red0", "red1" })
                foreach (var feature in new[] { "pos_x", "pos_y", "pos_z", "vel_x", "vel_y", "vel_z",
                    "forward_x", "forward_z", "charge", "shot_cooldown", "tackle_cooldown", "grounded", "stunned", "tackling", "can_kick" })
                    names.Add(player + "_" + feature);
            names.AddRange(new[] { "blue_goal_x", "blue_goal_z", "red_goal_x", "red_goal_z", "round_time_over_60" });
            return names;
        }
    }
}
