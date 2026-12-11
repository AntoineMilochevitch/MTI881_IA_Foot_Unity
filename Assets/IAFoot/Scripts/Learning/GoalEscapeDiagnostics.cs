using System;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace IAFoot.Learning
{
    /// <summary>
    /// Mesure une residence improductive pres d'une cage, pas une immobilite physique.
    /// Tourner, sauter et tacler ne remettent pas ce compteur a zero. Aucune recompense ici.
    /// </summary>
    public sealed class CageResidenceTracker
    {
        public int CurrentCage { get; private set; } = -1;
        public float CurrentSeconds { get; private set; }
        public float LongestSeconds { get; private set; }
        public float NearCageSeconds { get; private set; }
        public float EnlisementSeconds { get; private set; }
        public int Sequences { get; private set; }
        public bool Active { get; private set; }

        // Le compteur cumule exclut deja la grace. Sortir de la zone ne rembourse rien.
        // Le plafond porte sur tout l'episode, pas sur chaque sequence d'enlisement.
        public static float PenaltyForInterval(float before, float after, float rate, float cap, float paid)
        {
            return Mathf.Min(Mathf.Max(0f, cap - paid), Mathf.Max(0f, after - before) * Mathf.Max(0f, rate));
        }

        public void Reset()
        {
            CurrentCage = -1;
            CurrentSeconds = LongestSeconds = NearCageSeconds = EnlisementSeconds = 0f;
            Sequences = 0;
            Active = false;
        }

        public void Advance(int cage, bool playerNearby, float dt, float grace)
        {
            if (cage < 0 || !playerNearby)
            {
                CurrentCage = -1;
                CurrentSeconds = 0f;
                Active = false;
                return;
            }
            if (cage != CurrentCage)
            {
                CurrentCage = cage;
                CurrentSeconds = 0f;
                Active = false;
            }
            float previous = CurrentSeconds;
            CurrentSeconds += dt;
            NearCageSeconds += dt;
            LongestSeconds = Mathf.Max(LongestSeconds, CurrentSeconds);
            bool nowActive = CurrentSeconds >= grace;
            if (nowActive && !Active) Sequences++;
            Active = nowActive;
            // Ne compte que la partie APRES le delai, independamment du pas de simulation.
            EnlisementSeconds += Mathf.Max(0f, CurrentSeconds - grace) - Mathf.Max(0f, previous - grace);
        }
    }

    /// <summary>
    /// But de l'exercice : entree par l'ouverture puis ballon entier dans la cage.
    /// Les GoalZone ordinaires restent desactives. Un spawn dedans n'est jamais un but :
    /// le centre du ballon doit franchir le plan depuis le terrain APRES le reset.
    /// </summary>
    public sealed class ExerciseGoalCrossing
    {
        readonly GoalZone goal;
        readonly BoxCollider box;
        Vector3 previous;
        bool enteredThroughMouth;

        public ExerciseGoalCrossing(GoalZone goal)
        {
            this.goal = goal;
            box = goal.GetComponent<BoxCollider>();
        }

        public void Reset(Vector3 ballPosition)
        {
            previous = Local(ballPosition);
            enteredThroughMouth = false;
        }

        Vector3 Local(Vector3 position) => box.transform.InverseTransformPoint(position) - box.center;

        public bool Advance(Vector3 ballPosition, float radius)
        {
            Vector3 current = Local(ballPosition), half = box.size * .5f;
            Vector3 scale = box.transform.lossyScale;
            int face = goal.MouthFace(), axis = face / 2;
            float sign = face % 2 == 1 ? 1f : -1f;
            float from = sign * previous[axis] - half[axis];
            float to = sign * current[axis] - half[axis];

            if (to >= 0f) enteredThroughMouth = false;
            if (from >= 0f && to < 0f)
            {
                float fraction = from / (from - to);
                Vector3 crossing = Vector3.Lerp(previous, current, fraction);
                enteredThroughMouth = true;
                for (int a = 0; a < 3; a++)
                    if (a != axis && Mathf.Abs(crossing[a]) + radius / Mathf.Max(Mathf.Abs(scale[a]), .0001f) > half[a])
                        enteredThroughMouth = false; // Cote, dessus ou trajectoire hors de l'ouverture.
            }

            // Sortir de la boite par une autre face invalide l'entree memorisee.
            for (int a = 0; a < 3; a++)
                if (Mathf.Abs(current[a]) > half[a] + radius / Mathf.Max(Mathf.Abs(scale[a]), .0001f))
                    enteredThroughMouth = false;
            previous = current;
            bool scored = enteredThroughMouth && GoalEscapeExercise.ContainsBall(box, ballPosition, radius);
            if (scored) enteredThroughMouth = false; // Une seule sanction par entree.
            return scored;
        }

        /// <summary>Proximite horizontale de la cage ; independante des sauts et de la rotation de l'arene.</summary>
        public static bool NearCage(GoalZone goal, Vector3 position, float margin)
        {
            var box = goal.GetComponent<BoxCollider>();
            Vector3 local = box.transform.InverseTransformPoint(position) - box.center;
            Vector3 half = box.size * .5f, scale = box.transform.lossyScale;
            Vector3 up = box.transform.InverseTransformDirection(Vector3.up);
            int vertical = Mathf.Abs(up.x) >= Mathf.Abs(up.y) && Mathf.Abs(up.x) >= Mathf.Abs(up.z) ? 0
                : Mathf.Abs(up.y) >= Mathf.Abs(up.z) ? 1 : 2;
            for (int a = 0; a < 3; a++)
                if (a != vertical && Mathf.Abs(local[a]) > half[a] + margin / Mathf.Max(Mathf.Abs(scale[a]), .0001f)) return false;
            return true;
        }
    }

    /// <summary>Journal commun aux arenes : une ligne par episode, jamais une ligne par frame.
    /// Aucun changement du protocole du pont. Les chiffres sont en culture invariante (point decimal).</summary>
    internal static class GoalEscapeCsv
    {
        static string path;
        static bool failed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetSession() { path = null; failed = false; }

        public static void Write(string arena, string scenario, int version, string outcome, float seconds,
            float blockedSeconds, float blockedPenalty, float ownGoalPenalty, CageResidenceTracker residence, float enlisementPenalty)
        {
            if (failed) return;
            try
            {
                if (path == null)
                {
                    string directory = Path.Combine(Application.persistentDataPath, "GoalEscapeDiagnostics");
                    Directory.CreateDirectory(directory);
                    path = Path.Combine(directory, DateTime.UtcNow.ToString("yyyyMMdd_HHmmss") + "_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".csv");
                    File.WriteAllText(path, "utc,arena,scenario,model_version,outcome,duration_s,blocked_s,blocked_penalty,own_goal_penalty,near_cage_s,enlisement_s,max_residence_s,enlisement_sequences,enlisement_penalty\n");
                    Debug.Log("[GoalEscape] Diagnostic CSV (toutes les arenes) : " + path);
                }
                File.AppendAllText(path, string.Join(",", DateTime.UtcNow.ToString("o"), Quote(arena), Quote(scenario),
                    version.ToString(CultureInfo.InvariantCulture), outcome, Number(seconds), Number(blockedSeconds),
                    Number(blockedPenalty), Number(ownGoalPenalty), Number(residence.NearCageSeconds),
                    Number(residence.EnlisementSeconds), Number(residence.LongestSeconds),
                    residence.Sequences.ToString(CultureInfo.InvariantCulture), Number(enlisementPenalty)) + "\n");
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                failed = true;
                Debug.LogWarning("[GoalEscape] CSV indisponible pour cette session ; la Console reste active. " + error.Message);
            }
        }

        static string Number(float value) => value.ToString("F4", CultureInfo.InvariantCulture);
        static string Quote(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
