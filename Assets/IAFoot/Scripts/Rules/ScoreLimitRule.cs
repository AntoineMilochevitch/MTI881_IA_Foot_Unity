using UnityEngine;

namespace IAFoot
{
    // Limite de buts
    [CreateAssetMenu(menuName = "IA Foot/Rules/Score Limit", fileName = "ScoreLimitRule")]
    public class ScoreLimitRule : MatchRule
    {
        // Réglage
        [Min(1)] public int goalsToWin = 5;

        // Fin du match
        public override void OnGoalScored(MatchManager match, TeamId scoringTeam)
        {
            if (match.GetScore(scoringTeam) >= goalsToWin)
                match.EndMatch(scoringTeam);
        }
    }
}
