using System.Collections.Generic;
using UnityEngine;

namespace LastBastion
{
    /// <summary>
    /// Hazard (Siege of the Bastion): the Siege Barrage. Unique mechanic: the enemy's trebuchets beyond
    /// the walls target YOUR DEFENSES. Every ~32s during a wave, three flaming stones are called in: two
    /// on random towers and one on the hero (or the road). Red target rings count down for 2.5s, then
    /// each impact knocks towers out for 4s, burns the hero, and also crushes any enemies standing there.
    /// Warded towers (Bannerhall: Warding Sigil) shrug it off. Move the hero out; lure enemies in.
    /// </summary>
    public class SiegeBarrage : MonoBehaviour
    {
        class Strike
        {
            public Vector2 Point;
            public float Left;
            public SpriteRenderer Ring, Fill;
        }

        readonly List<Strike> strikes = new List<Strike>();
        float timer = Balance.BarrageInterval * 0.6f;

        public int Incoming => strikes.Count;
        public float NextIn => timer;
        public IEnumerable<Vector2> TargetPoints { get { foreach (var s in strikes) yield return s.Point; } }
        public float WarningLeft => strikes.Count > 0 ? strikes[0].Left : 0f;

        public static SiegeBarrage Create(Transform parent)
        {
            var go = new GameObject("SiegeBarrage");
            go.transform.SetParent(parent, false);
            return go.AddComponent<SiegeBarrage>();
        }

        void Update()
        {
            float dt = Time.deltaTime;
            var lm = LevelManager.I;
            if (dt <= 0f || lm == null || lm.State != GameState.Playing) return;

            for (int i = strikes.Count - 1; i >= 0; i--)
            {
                var s = strikes[i];
                s.Left -= dt;
                float k = 1f - Mathf.Clamp01(s.Left / Balance.BarrageWarning);
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * (8f + 14f * k));
                s.Ring.color = new Color(1f, 0.25f, 0.15f, 0.5f + 0.4f * pulse);
                s.Ring.transform.localScale = Vector3.one * Balance.BarrageRadius * 2f * (1.15f - 0.15f * k);
                s.Fill.transform.localScale = Vector3.one * Balance.BarrageRadius * 2f * k;
                if (s.Left <= 0f)
                {
                    Impact(s.Point);
                    Destroy(s.Ring.gameObject);
                    Destroy(s.Fill.gameObject);
                    strikes.RemoveAt(i);
                }
            }

            if (lm.WaveNumber < 2 || !lm.WaveActive) return;
            timer -= dt;
            if (timer <= 0f)
            {
                timer = Balance.BarrageInterval;
                Volley(lm);
            }
        }

        void Volley(LevelManager lm)
        {
            var pool = new List<Tower>();
            foreach (var t in lm.Towers) if (t != null) pool.Add(t);
            for (int i = 0; i < 2 && pool.Count > 0; i++)
            {
                int idx = Random.Range(0, pool.Count);
                Call(pool[idx].Position + Random.insideUnitCircle * 0.3f);
                pool.RemoveAt(idx);
            }
            var h = lm.HeroUnit;
            if (h != null && !h.Dead) Call(h.Position);
            else
            {
                Vector2 dir;
                Call(lm.NearestRoadPoint(new Vector2(Random.Range(-12f, 12f), Random.Range(-6f, 6f)), out dir));
            }
            AudioManager.Play(Sfx.Warn, 0.8f);
            lm.OnBarrage();
        }

        void Call(Vector2 p)
        {
            var ring = Art.Make("barrageMark", transform, Art.Ring, new Color(1f, 0.25f, 0.15f, 0.9f), p, Vector2.one * Balance.BarrageRadius * 2f, 34);
            var fill = Art.Make("barrageFill", transform, Art.Circle, new Color(1f, 0.3f, 0.15f, 0.25f), p, Vector2.zero, 33);
            strikes.Add(new Strike { Point = p, Left = Balance.BarrageWarning, Ring = ring, Fill = fill });
            // The stone is already in the air: it lands as the warning runs out.
            Vector3 from = new Vector3(p.x - 10f, p.y + 9f, 0f);
            Projectile.Lob(from, p, Balance.BarrageWarning, 3f, Art.Circle, Palette.Hex("#C86A2A"), new Vector2(0.6f, 0.6f), 300f, null);
        }

        void Impact(Vector2 p)
        {
            var lm = LevelManager.I;
            Fx.Burst(p, new Color(1f, 0.55f, 0.2f, 0.9f), 0.8f, Balance.BarrageRadius * 3f, 0.45f);
            Fx.Ring(p, new Color(1f, 0.8f, 0.5f, 0.8f), 0.3f, Balance.BarrageRadius * 1.3f, 0.35f);
            Fx.Sparks(p, new Color(1f, 0.7f, 0.3f, 1f), 12, 4f, 0.5f);
            AudioManager.Play(Sfx.Eruption, 0.7f);
            if (lm == null) return;
            if (lm.CamCtl != null) lm.CamCtl.Shake(0.3f, 0.15f);
            float r2 = Balance.BarrageRadius * Balance.BarrageRadius;
            foreach (var t in lm.Towers)
            {
                if (t == null || (t.Position - p).sqrMagnitude > r2 + 0.5f) continue;
                bool hit = t.Disable(Balance.BarrageTowerKO);
                lm.AddPopup(t.Position + Vector2.up * 0.9f, hit ? "Hit by the barrage!" : "Warded!", hit ? Palette.Bad : Palette.Good);
            }
            var h = lm.HeroUnit;
            if (h != null && !h.Dead && (h.Position - p).sqrMagnitude <= r2) h.TakeDamage(Balance.BarrageHeroDamage);
            foreach (var e in lm.EnemiesInRadius(p, Balance.BarrageRadius))
                e.TakeDamage(Balance.BarrageEnemyDamage, DamageKind.True);
        }
    }
}
