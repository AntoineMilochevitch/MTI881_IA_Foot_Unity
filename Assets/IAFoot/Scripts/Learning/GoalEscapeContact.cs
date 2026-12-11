using System.Collections.Generic;
using UnityEngine;

namespace IAFoot.Learning
{
    /// <summary>Capteur ajoute uniquement au joueur de l'exercice. Les triggers ne sont pas des obstacles.</summary>
    public sealed class GoalEscapeContact : MonoBehaviour
    {
        readonly HashSet<Collider> cages = new HashSet<Collider>();
        readonly Dictionary<Collider, float> contacts = new Dictionary<Collider, float>();

        public void Configure(IEnumerable<Collider> obstacles)
        {
            cages.Clear();
            foreach (var shape in obstacles) if (shape && !shape.isTrigger) cages.Add(shape);
            Clear();
        }

        public void Clear() => contacts.Clear();

        public bool TouchingCage
        {
            get
            {
                // Un contact ancien apres teleportation ne doit jamais compter.
                foreach (var pair in contacts)
                    if (pair.Key && pair.Key.enabled && Time.fixedTime - pair.Value <= 2.5f * Time.fixedDeltaTime)
                        return true;
                return false;
            }
        }

        void OnCollisionEnter(Collision collision) => Remember(collision);
        void OnCollisionStay(Collision collision) => Remember(collision);
        void OnCollisionExit(Collision collision) => contacts.Remove(collision.collider);
        void Remember(Collision collision)
        {
            if (cages.Contains(collision.collider)) contacts[collision.collider] = Time.fixedTime;
        }
    }
}
