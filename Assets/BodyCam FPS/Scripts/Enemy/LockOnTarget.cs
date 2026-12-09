using UnityEngine;

namespace PurgeFPS
{
    /// <summary>
    /// Base for anything the player can lock onto (SoulsEnemy, SoulsBoss).
    /// Lock-on aims at a child named "LockOnPoint" if there is one, otherwise at the collider.
    /// </summary>
    public abstract class LockOnTarget : MonoBehaviour
    {
        public abstract bool IsDead { get; }
    }
}
