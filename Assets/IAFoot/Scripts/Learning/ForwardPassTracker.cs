using UnityEngine;

namespace IAFoot.Learning
{
    /// <summary>
    /// Mesure uniquement : aucune action/physique/recompense Unity n'est modifiee.
    /// Une vraie frappe ouvre une tentative, le premier contact suivant la ferme.
    /// Le repere est celui des bleus (+X vers le but adverse), en unites Unity.
    /// Reception signifie ici contact du partenaire, pas possession garantie.
    /// </summary>
    public sealed class ForwardPassTracker
    {
        // Accepter les passes courtes, sans compter les simples contacts au corps.
        // Meme seuil de progression pour la passe et pour la frontiere anti aller-retour.
        public const float MinDistance = .4f, MinProgress = .15f, MaxSeconds = 3f;
        public const int MaxRewarded = 3;
        public int Completed { get; private set; }
        public int Rewarded { get; private set; }
        public int Sender { get; private set; } = -1;
        public Vector2 Origin { get; private set; }
        public float StartedAt { get; private set; }
        public float Frontier { get; private set; }

        public void Reset(Vector2 ball)
        {
            Completed = Rewarded = 0;
            Sender = -1; Origin = Vector2.zero; StartedAt = 0;
            Frontier = ball.x;
        }

        public void Expire(float now)
        {
            if (Sender >= 0 && now - StartedAt > MaxSeconds) Sender = -1;
        }

        public void Kick(int sender, bool hitBall, Vector2 ball, Vector2 teammate, float now)
        {
            // Shoot() emet Kicked APRES SoccerBall.Touched : le contact initial
            // du tireur n'annule donc pas la nouvelle tentative.
            if (!hitBall) return;
            Sender = -1;
            if (sender < 0 || sender > 1 || Vector2.Distance(ball, teammate) < MinDistance) return;
            Sender = sender; Origin = ball; StartedAt = now;
        }

        public void Touch(int playerSlot, Vector2 ball, float now)
        {
            Expire(now);
            if (Sender < 0) return;
            int sender = Sender;
            Sender = -1; // adversaire (-1), reprise du tireur ou contact trop court : tentative annulee
            if (playerSlot != 1 - sender || now < StartedAt ||
                Vector2.Distance(ball, Origin) < MinDistance || ball.x - Origin.x < MinProgress) return;
            Completed++;
            // Une remise en arriere puis la meme passe avant ne rapporte pas a nouveau.
            // Le plafond borne aussi les gains si les adversaires rendent souvent le ballon.
            if (Rewarded < MaxRewarded && ball.x >= Frontier + MinProgress)
            {
                Rewarded++;
                Frontier = ball.x;
            }
        }

        public void WriteState(float[] output, ref int offset, float now)
        {
            Expire(now);
            output[offset++] = Completed;
            output[offset++] = Rewarded;
            output[offset++] = Sender == 0 ? 1f : 0f;
            output[offset++] = Sender == 1 ? 1f : 0f;
            output[offset++] = Sender >= 0 ? Origin.x / 2.5f : 0f;
            output[offset++] = Sender >= 0 ? Origin.y / 2.5f : 0f;
            output[offset++] = Sender >= 0 ? Mathf.Clamp01((now - StartedAt) / MaxSeconds) : 0f;
            output[offset++] = Frontier / 2.5f;
        }
    }
}
