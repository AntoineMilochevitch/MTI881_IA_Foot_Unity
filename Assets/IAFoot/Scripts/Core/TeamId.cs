using UnityEngine;

namespace IAFoot
{
    // Équipes
    public enum TeamId
    {
        Blue = 0,
        Red = 1,
    }

    // Extensions d'équipe
    public static class TeamIdExtensions
    {
        public const int Count = 2;

        public static TeamId Opponent(this TeamId team) => team == TeamId.Blue ? TeamId.Red : TeamId.Blue;

        // Sens d'attaque
        public static float AttackSign(this TeamId team) => team == TeamId.Blue ? 1f : -1f;

        public static Color DefaultColor(this TeamId team) =>
            team == TeamId.Blue ? new Color(0.2f, 0.45f, 1f) : new Color(1f, 0.25f, 0.2f);
    }
}
