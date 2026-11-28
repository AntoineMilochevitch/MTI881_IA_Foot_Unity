using IAFoot.Learning;
using UnityEngine;

namespace IAFoot
{
    /// <summary>
    /// Choix du cerveau d'un joueur dans les scènes de jeu (menu IA Foot > Jouer contre l'IA) :
    /// humain au clavier, IA entraînée (<see cref="FootAgent"/>, modèle chargé par le <see cref="TrainingBridge"/>)
    /// ou bot scripté. Appliqué au lancement, avant l'activation des autres composants du joueur.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    [RequireComponent(typeof(PlayerController))]
    public class PlayerControl : MonoBehaviour
    {
        public enum Control
        {
            [InspectorName("Humain (ZQSD / WASD + Espace, Maj, E, ou manette)")] HumanPlayer1,
            [InspectorName("Humain (flèches + Ctrl droit, Maj droit, Pavé 2)")] HumanPlayer2,
            [InspectorName("IA entraînée")] AI,
            [InspectorName("Bot scripté")] Bot,
        }

        [SerializeField] Control control = Control.AI;

        public Control Current => control;

        void Awake() => Apply(control);

        /// <summary>Active le cerveau choisi et désactive les autres (au lancement, ou par les outils de l'éditeur).</summary>
        public void Apply(Control value)
        {
            control = value;
            bool human = value == Control.HumanPlayer1 || value == Control.HumanPlayer2;

            HumanPlayerInput input = GetComponent<HumanPlayerInput>();
            if (input)
            {
                if (human)
                    input.Scheme = value == Control.HumanPlayer1
                        ? HumanPlayerInput.ControlScheme.Player1
                        : HumanPlayerInput.ControlScheme.Player2;
                input.enabled = human;
            }
            else if (human)
            {
                Debug.LogError($"[IA Foot] '{name}' n'a pas de HumanPlayerInput : impossible de le piloter au clavier.", this);
            }

            FootAgent agent = GetComponent<FootAgent>();
            if (agent)
                agent.enabled = value == Control.AI;
            else if (value == Control.AI)
                Debug.LogError($"[IA Foot] '{name}' n'a pas de FootAgent : impossible de le confier à l'IA.", this);

            SimpleBotInput bot = GetComponent<SimpleBotInput>();
            if (bot)
                bot.enabled = value == Control.Bot;
            else if (value == Control.Bot)
                Debug.LogError($"[IA Foot] '{name}' n'a pas de SimpleBotInput : impossible de le confier au bot.", this);
        }
    }
}
