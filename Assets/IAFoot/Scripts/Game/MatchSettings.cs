namespace IAFoot.Game
{
    /// <summary>Choix du menu. Statiques : ils passent de la scène du menu à celle du match, et restent pour « Rejouer ».</summary>
    public static class MatchSettings
    {
        public const string MenuScene = "Menu";
        public const string MatchScene = "Match";
        public const int MaxTeamSize = 3;

        public static readonly int[] DurationsInMinutes = { 1, 2, 3, 5 };

        public static int TeamSize = 1;
        public static int DurationInMinutes = 3;
        public static string Opponent;
        /// <summary>IA des coéquipiers : seules les TeamSize - 1 premières cases servent.</summary>
        public static readonly string[] Teammates = new string[MaxTeamSize - 1];

        /// <summary>Remplace les choix vides ou indisponibles dans ce mode par la première IA disponible.</summary>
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
