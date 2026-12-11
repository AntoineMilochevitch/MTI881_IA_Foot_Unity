using System.Collections.Generic;

namespace IAFoot.Learning
{
    /// <summary>
    /// Accumule les transitions (observation, action, récompense, observation suivante, fin d'épisode...)
    /// de tous les agents d'un même comportement, puis les emballe dans un message "batch".
    /// Les transitions sont rangées dans l'ordre chronologique, tous agents mélangés : côté Python,
    /// on reconstitue les trajectoires en regroupant par (agent_id, episode_id) puis en triant par step.
    /// </summary>
    public sealed class ExperienceBuffer
    {
        readonly string behavior;
        readonly int observationSize;
        readonly int actionSize;
        readonly bool storeNextObservations;
        readonly int stateSize;
        readonly List<float> states = new List<float>(), nextStates = new List<float>();
        readonly List<int> arenaIds = new List<int>(), teamEpisodes = new List<int>(), slots = new List<int>();
        readonly List<int> endReasons = new List<int>();

        readonly List<float> observations = new List<float>();
        readonly List<float> nextObservations = new List<float>();
        readonly List<float> actions = new List<float>();
        readonly List<float> rewards = new List<float>();
        readonly List<float> logProbabilities = new List<float>();
        readonly List<int> terminated = new List<int>();
        readonly List<int> truncated = new List<int>();
        readonly List<int> actionIndices = new List<int>();
        readonly List<int> agentIds = new List<int>();
        readonly List<int> episodeIds = new List<int>();
        readonly List<int> steps = new List<int>();
        readonly List<int> modelVersions = new List<int>();
        readonly List<object> episodes = new List<object>();

        public ExperienceBuffer(string behavior, int observationSize, int actionSize, bool storeNextObservations, int stateSize = 0)
        {
            this.behavior = behavior;
            this.observationSize = observationSize;
            this.actionSize = actionSize;
            this.storeNextObservations = storeNextObservations;
            this.stateSize = stateSize;
        }

        /// <summary>Nombre de transitions en attente.</summary>
        public int Count => rewards.Count;

        /// <param name="isTerminated">L'épisode s'est réellement terminé (but) : pas de valeur future.</param>
        /// <param name="isTruncated">L'épisode a été coupé (temps limite, remise en jeu) : la valeur future existe encore.</param>
        public void Add(int agentId, int episodeId, int step, float[] observation, float[] action, int actionIndex,
            float logProbability, float reward, float[] nextObservation, bool isTerminated, bool isTruncated, int modelVersion,
            float[] state = null, float[] nextState = null, int arenaId = 0, int teamEpisode = 0, int slot = -1, int endReason = 0)
        {
            if (stateSize > 0)
            {
                if (state == null || nextState == null || state.Length != stateSize || nextState.Length != stateSize || slot < 0 || slot > 1)
                    throw new System.ArgumentException("Transition centralisee incomplete.");
                states.AddRange(state); nextStates.AddRange(nextState);
                arenaIds.Add(arenaId); teamEpisodes.Add(teamEpisode); slots.Add(slot);
                endReasons.Add(endReason);
            }
            observations.AddRange(observation);
            actions.AddRange(action);
            if (storeNextObservations)
                nextObservations.AddRange(nextObservation);
            rewards.Add(reward);
            logProbabilities.Add(logProbability);
            terminated.Add(isTerminated ? 1 : 0);
            truncated.Add(isTruncated ? 1 : 0);
            actionIndices.Add(actionIndex);
            agentIds.Add(agentId);
            episodeIds.Add(episodeId);
            steps.Add(step);
            modelVersions.Add(modelVersion);
        }

        /// <summary>Résumé d'un épisode terminé, joint au prochain batch.</summary>
        public void AddEpisode(int agentId, int episodeId, float totalReward, int length, string outcome,
            int arenaId = 0, int teamEpisode = 0, int slot = -1, int forwardPasses = -1, int rewardedPasses = -1)
        {
            var summary = new Dictionary<string, object>
            {
                ["agent_id"] = agentId,
                ["episode_id"] = episodeId,
                ["return"] = totalReward,
                ["length"] = length,
                ["outcome"] = outcome,
                ["arena_id"] = arenaId,
                ["team_episode_id"] = teamEpisode,
                ["player_slot"] = slot,
            };
            if (forwardPasses >= 0)
            {
                summary["forward_passes"] = forwardPasses;
                summary["rewarded_forward_passes"] = rewardedPasses;
            }
            episodes.Add(summary);
        }

        public Message BuildBatchAndClear(int batchId)
        {
            int count = Count;
            var message = new Message("batch");
            message.Header["behavior"] = behavior;
            message.Header["batch_id"] = batchId;
            message.Header["count"] = count;
            message.Header["obs_size"] = observationSize;
            message.Header["action_size"] = actionSize;
            message.Header["episodes"] = new List<object>(episodes);

            message.Tensors["obs"] = new Tensor(observations.ToArray(), count, observationSize);
            message.Tensors["actions"] = new Tensor(actions.ToArray(), count, actionSize);
            message.Tensors["rewards"] = new Tensor(rewards.ToArray(), count);
            if (storeNextObservations)
                message.Tensors["next_obs"] = new Tensor(nextObservations.ToArray(), count, observationSize);
            message.Tensors["terminated"] = new Tensor(terminated.ToArray(), count);
            message.Tensors["truncated"] = new Tensor(truncated.ToArray(), count);
            message.Tensors["log_probs"] = new Tensor(logProbabilities.ToArray(), count);
            message.Tensors["action_index"] = new Tensor(actionIndices.ToArray(), count);
            message.Tensors["agent_id"] = new Tensor(agentIds.ToArray(), count);
            message.Tensors["episode_id"] = new Tensor(episodeIds.ToArray(), count);
            message.Tensors["step"] = new Tensor(steps.ToArray(), count);
            message.Tensors["model_version"] = new Tensor(modelVersions.ToArray(), count);
            if (stateSize > 0)
            {
                message.Tensors["state"] = new Tensor(states.ToArray(), count, stateSize);
                message.Tensors["next_state"] = new Tensor(nextStates.ToArray(), count, stateSize);
                message.Tensors["arena_id"] = new Tensor(arenaIds.ToArray(), count);
                message.Tensors["team_episode_id"] = new Tensor(teamEpisodes.ToArray(), count);
                message.Tensors["player_slot"] = new Tensor(slots.ToArray(), count);
                message.Tensors["end_reason"] = new Tensor(endReasons.ToArray(), count);
                endReasons.Clear();
                states.Clear(); nextStates.Clear(); arenaIds.Clear(); teamEpisodes.Clear(); slots.Clear();
            }

            observations.Clear();
            nextObservations.Clear();
            actions.Clear();
            rewards.Clear();
            logProbabilities.Clear();
            terminated.Clear();
            truncated.Clear();
            actionIndices.Clear();
            agentIds.Clear();
            episodeIds.Clear();
            steps.Clear();
            modelVersions.Clear();
            episodes.Clear();
            return message;
        }
    }
}
