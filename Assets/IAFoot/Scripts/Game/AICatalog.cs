using System;
using System.Collections.Generic;
using IAFoot.Learning;
using UnityEngine;

namespace IAFoot.Game
{
    // Une IA du menu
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

        // Format d'observation
        [Header("Observations attendues par ces modèles (celles de leur entraînement)")]
        public ObservationFormat observationFormat = ObservationFormat.Full;
        [Min(0)] public int teammateSlots = 2;
        [Min(0)] public int opponentSlots = 3;

        // Disponibilité par mode
        public bool IsShown(int teamSize) => teamSize == 1 ? show1v1 : teamSize == 2 ? show2v2 : show3v3;

        public TextAsset ModelFor(int teamSize) => teamSize == 1 ? model1v1 : teamSize == 2 ? model2v2 : model3v3;

        public bool IsAvailable(int teamSize) => IsShown(teamSize) && ModelFor(teamSize);
    }

    // Catalogue
    [CreateAssetMenu(menuName = "IA Foot/Catalogue d'IA", fileName = "AICatalog")]
    public class AICatalog : ScriptableObject
    {
        public List<AIEntry> entries = new List<AIEntry>();

        public AIEntry Find(string id) => entries.Find(e => e.id == id);

        public AIEntry FirstAvailable(int teamSize) => entries.Find(e => e.IsAvailable(teamSize));
    }
}
