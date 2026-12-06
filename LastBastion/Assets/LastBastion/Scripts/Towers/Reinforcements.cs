using UnityEngine;

namespace LastBastion
{
    /// <summary>
    /// Power-up 2: Royal Reinforcements. Drag the banner card onto a road: three Bastion footmen arrive
    /// with a horn call and block it for 15 seconds. Charges (max 2) are earned by INTERRUPTING enemy
    /// wind-ups and by clearing every fifth wave.
    /// </summary>
    public static class Reinforcements
    {
        public static void Cast(Vector2 p, Transform parent)
        {
            var lm = LevelManager.I;
            if (lm == null) return;
            Vector2 dir;
            Vector2 road = lm.NearestRoadPoint(p, out dir);
            AudioManager.Play(Sfx.Horn, 0.8f);
            Fx.Ring(road, new Color(0.6f, 0.8f, 1f, 0.9f), 0.3f, 2.2f, 0.5f);
            Fx.Burst(road, new Color(1f, 0.9f, 0.6f, 0.6f), 0.5f, 2.6f, 0.4f);
            for (int i = 0; i < Balance.ReinforceSoldiers; i++)
            {
                float k = (i - (Balance.ReinforceSoldiers - 1) * 0.5f) * 0.65f;
                Soldier.Create(parent, road + dir * k);
            }
            lm.AddPopup(road + Vector2.up * 1.2f, "Hold the line!", Palette.Frost);
        }
    }
}
