using System;

namespace IAFoot.Learning
{
    /// <summary>
    /// Chronometre par terrain, en secondes simulees, jamais en batchs Python.
    /// Pas de recompense ici : on transmet le cumul au critique et a Python.
    /// </summary>
    public sealed class TeamCrowdingTracker
    {
        public const double GraceSeconds = 1.0;
        public bool Active { get; private set; }
        public double Duration { get; private set; }
        public double PenalizedSeconds { get; private set; }
        double lastTime;

        public void Reset(double now)
        {
            Active = false; Duration = PenalizedSeconds = 0; lastTime = now;
        }

        public void Sample(float spacing, float farFromBall, double now)
        {
            if (double.IsNaN(now) || double.IsInfinity(now) || now < lastTime)
                throw new ArgumentException("Horloge simulee de regroupement invalide.");
            // Integrer l'intervalle depuis la precedente mesure physique.
            // Des captures multiples au meme instant n'ajoutent aucun cout.
            if (Active)
            {
                double before = Math.Max(0, Duration - GraceSeconds);
                Duration += now - lastTime;
                PenalizedSeconds += Math.Max(0, Duration - GraceSeconds) - before;
            }
            lastTime = now;
            // Hysteresis : une oscillation autour de 0.35 ne rend pas a chaque
            // instant une nouvelle seconde gratuite. La sortie est a 0.45.
            if (Active && (spacing >= .45f || farFromBall >= 1.1f))
            {
                Active = false; Duration = 0;
            }
            else if (!Active && spacing < .35f && farFromBall < 1f)
            {
                Active = true; Duration = 0;
            }
        }

        public void WriteState(float[] output, ref int offset)
        {
            output[offset++] = Active ? 1f : 0f;
            output[offset++] = (float)Duration;
            output[offset++] = (float)PenalizedSeconds;
        }
    }
}
