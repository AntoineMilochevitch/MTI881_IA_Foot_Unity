using System;
using System.Collections.Generic;
using IAFoot.Learning;
using UnityEngine;

namespace IAFoot.Game
{
    /// <summary>Une IA proposée dans le menu, avec un modèle par mode (fichiers .bytes exportés depuis Python).</summary>
    [Serializable]
    public class AIEntry
    {
        [Tooltip("Identifiant interne, sans espace. Il sert aussi de nom de comportement pour le TrainingBridge.")]
        public string id = "dqn";
        public string displayName = "DQN Rainbow";

        [Header("Modes où l'IA apparaît dans le menu")]
        public bool show1v1 = true;
        public bool show2v2 = true;
        public bool show3v3 = true;

        [Header("Modèles (vide = « Indisponible » dans le menu)")]
        public TextAsset model1v1;
        public TextAsset model2v2;
        public TextAsset model3v3;

        [Header("Observations attendues par ces modèles (celles de leur entraînement)")]
        public ObservationFormat observationFormat = ObservationFormat.Full;
        [Min(0)] public int teammateSlots = 2;
        [Min(0)] public int opponentSlots = 3;

        public bool IsShown(int teamSize) => teamSize == 1 ? show1v1 : teamSize == 2 ? show2v2 : show3v3;

        public TextAsset ModelFor(int teamSize) => teamSize == 1 ? model1v1 : teamSize == 2 ? model2v2 : model3v3;

        public bool IsAvailable(int teamSize) => IsShown(teamSize) && ModelFor(teamSize);
    }

    /// <summary>
    /// Liste des IA du jeu. Pour rendre une IA disponible, y glisser ses modèles et régler le format d'observation de
    /// leur entraînement : 78 valeurs pour le DQN (Full, 2 et 3 places), 46 pour PPO et MAPPO (Compact, 1 et 2 places).
    /// Un modèle qui ne correspond pas à ce réglage est refusé au lancement du match, avec une erreur dans la console.
    /// </summary>
    [CreateAssetMenu(menuName = "IA Foot/Catalogue d'IA", fileName = "AICatalog")]
    public class AICatalog : ScriptableObject
    {
        public List<AIEntry> entries = new List<AIEntry>();

        public AIEntry Find(string id) => entries.Find(e => e.id == id);

        public AIEntry FirstAvailable(int teamSize) => entries.Find(e => e.IsAvailable(teamSize));
    }
}
