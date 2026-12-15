using UnityEngine;

namespace IAFoot
{
    // Règle de match
    public abstract class MatchRule : ScriptableObject
    {
        // Événements
        public virtual void OnMatchStart(MatchManager match) { }

        public virtual void OnRoundStart(MatchManager match) { }

        public virtual void OnGoalScored(MatchManager match, TeamId scoringTeam) { }

        public virtual void OnPlayingTick(MatchManager match, float deltaTime) { }

        // Texte affiché
        public virtual string GetStatusText(MatchManager match) => null;
    }
}
