namespace IAFoot.Game
{
    // Choix du menu
    public static class MatchSettings
    {
        public const string MenuScene = "Menu";
        public const string MatchScene = "Match";
        public const int MaxTeamSize = 3;

        public static readonly int[] DurationsInMinutes = { 1, 2, 3, 5 };

        // Valeurs par défaut
        public static int TeamSize = 1;
        public static int DurationInMinutes = 3;
        public static string Opponent;

        public static readonly string[] Teammates = new string[MaxTeamSize - 1];

        // Validation
        public static void Validate(AICatalog catalog)
        {
            Opponent = Validated(catalog, Opponent);
            for (int i = 0; i < Teammates.Length; i++)
                Teammates[i] = Validated(catalog, Teammates[i]);
        }

        static string Validated(AICatalog catalog, string id)
        {
            AIEntry entry = catalog.Find(id);
            if (entry == null || !entry.IsAvailable(TeamSize))
                entry = catalog.FirstAvailable(TeamSize);
            return entry?.id;
        }
    }
}
