using UnityEngine;

namespace PurgeFPS
{
    /// <summary>
    /// Anything an EnemyHitbox can report contacts to (SoulsEnemy, SoulsBoss).
    /// The hitbox finds it in its parents automatically.
    /// </summary>
    public interface IEnemyHitboxOwner
    {
        Transform transform { get; }

        void OnHitboxContact(Collider other, EnemyHitbox hitbox);
    }
}
