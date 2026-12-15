using System.Collections.Generic;
using IAFoot.Learning;
using UnityEngine;

namespace IAFoot.Game
{
    // Lancement du match
    public class MatchLauncher : MonoBehaviour
    {
        [SerializeField] AICatalog catalog;
        [SerializeField] MatchManager arena;
        [SerializeField] TrainingBridge bridge;
        [Tooltip("Match de démonstration derrière le menu : 1v1 entre IA, sans joueur humain, relancé en boucle.")]
        [SerializeField] bool demo;
        [SerializeField] Material indicatorMaterial;

        public MatchManager Match => arena;
        public AICatalog Catalog => catalog;

        public PlayerController Human { get; private set; }

        public void Configure(AICatalog aiCatalog, MatchManager match, TrainingBridge trainingBridge, bool isDemo, Material indicator)
        {
            catalog = aiCatalog;
            arena = match;
            bridge = trainingBridge;
            demo = isDemo;
            indicatorMaterial = indicator;
        }

        // Préparation
        void Awake()
        {
            QualitySettings.vSyncCount = 1;
            Time.timeScale = 1f;

            if (!demo)
                MatchSettings.Validate(catalog);
            int teamSize = demo ? 1 : MatchSettings.TeamSize;

            var models = new Dictionary<string, TextAsset>();
            foreach (TeamSetup team in arena.teams)
            {
                RemoveExtraPlayers(team, teamSize);
                for (int i = 0; i < team.players.Count; i++)
                    SetupPlayer(team.players[i], team.id, i, teamSize, models);
            }
            SetupRules();

            bridge.gameObject.SetActive(true);
            arena.gameObject.SetActive(true);

            foreach (KeyValuePair<string, TextAsset> pair in models)
            {
                if (!bridge.LoadModel(pair.Value, pair.Key))
                    Debug.LogError($"[IA Foot] L'IA '{pair.Key}' n'a pas pu être chargée : elle jouera au hasard.", this);
            }
        }

        // Joueurs
        static void RemoveExtraPlayers(TeamSetup team, int teamSize)
        {
            for (int i = team.players.Count - 1; i >= teamSize; i--)
            {
                GameObject extra = team.players[i].gameObject;
                team.players.RemoveAt(i);
                extra.SetActive(false);
                Destroy(extra);
            }
        }

        void SetupPlayer(PlayerController player, TeamId team, int index, int teamSize, Dictionary<string, TextAsset> models)
        {
            bool human = !demo && team == TeamId.Blue && index == 0;
            FootAgent agent = player.GetComponent<FootAgent>();
            agent.enabled = !human;
            player.GetComponent<GamePlayerInput>().enabled = human;

            if (human)
            {
                Human = player;
                player.gameObject.AddComponent<HumanIndicator>().Configure(indicatorMaterial);
                return;
            }

            AIEntry entry = demo ? catalog.FirstAvailable(teamSize)
                : catalog.Find(team == TeamId.Red ? MatchSettings.Opponent : MatchSettings.Teammates[index - 1]);
            if (entry == null)
            {
                Debug.LogError($"[IA Foot] Aucune IA disponible en {teamSize}v{teamSize} pour '{player.name}'.", this);
                agent.enabled = false;
                return;
            }

            agent.ConfigureForPlay(entry.id, entry.teammateSlots, entry.opponentSlots, entry.observationFormat);
            models[entry.id] = entry.ModelFor(teamSize);
        }

        // Durée du match
        void SetupRules()
        {
            arena.rules.RemoveAll(rule => rule is ScoreLimitRule);
            for (int i = 0; i < arena.rules.Count; i++)
            {
                if (!(arena.rules[i] is TimeLimitRule shared))
                    continue;

                TimeLimitRule rule = Instantiate(shared);
                rule.matchDuration = (demo ? MatchSettings.DurationsInMinutes[0] : MatchSettings.DurationInMinutes) * 60f;
                rule.goldenGoalOnDraw = false;
                arena.rules[i] = rule;
            }
            arena.autoRestartMatch = demo;
            if (!demo)
                arena.matchOverDuration = MatchScreen.EndScreenDelay;
        }
    }
}
