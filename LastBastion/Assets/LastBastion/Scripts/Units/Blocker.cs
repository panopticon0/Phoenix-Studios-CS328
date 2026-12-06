using UnityEngine;

namespace LastBastion
{
    /// <summary>
    /// Anything that can stand in the road and hold enemies: the hero, and the footmen from the
    /// Royal Reinforcements power-up. Blocked enemies stop and attack their blocker.
    /// </summary>
    public abstract class Blocker : MonoBehaviour
    {
        public abstract Vector2 Position { get; }
        public abstract bool Dead { get; }
        public abstract void TakeDamage(float amount);
        public abstract void Release(Enemy e);
    }
}
