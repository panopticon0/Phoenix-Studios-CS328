using System.Collections.Generic;
using UnityEngine;

namespace LastBastion
{
    /// <summary>
    /// Malgrath, the Hollow King (Siege of the Bastion, wave 30). Two unique mechanics:
    ///  1. Phylactery Ward: at 2/3 and 1/3 health he raises a ward and three Phylactery crystals
    ///     beside the road. While any crystal stands he can't be damaged (he keeps marching at 45% speed).
    ///     Shatter the crystals to drop the ward. Mage Towers deal 1.5x to them (spectral).
    ///  2. Soul Chains: every 22s (while unwarded) he winds up for 2s, then chains the two strongest
    ///     towers within 7 units. A chained tower can't attack until you CLICK it three times to break
    ///     the chains (or 8s pass). Interruptible: stun him during the wind-up. Warded towers resist.
    /// </summary>
    public class BossMalgrath : Enemy
    {
        const float ChainInterval = 22f;
        const float ChainWindUp = 2f;
        const float ChainRange = 7f;
        const float ChainTime = 8f;
        static readonly float[] WardAt = { 2f / 3f, 1f / 3f };

        float chainTimer = 12f, wind;
        int wardsRaised;
        bool warded;
        readonly List<Enemy> crystals = new List<Enemy>();
        readonly List<Tower> chainTargets = new List<Tower>();
        readonly List<SpriteRenderer> chainLines = new List<SpriteRenderer>();
        SpriteRenderer wardBubble, chainRing;

        public override bool Warded => warded;
        public override bool WindingUp => wind > 0f;
        public override string WindUpName => wind > 0f ? "SOUL CHAINS" : "";
        public override float WindUpProgress => wind > 0f ? 1f - wind / ChainWindUp : 0f;
        protected override bool CanMove => wind <= 0f;
        protected override float SpeedMultiplier => warded ? 0.45f : 1f;
        public int CrystalsLeft { get { int n = 0; foreach (var c in crystals) if (c != null && c.Alive) n++; return n; } }

        protected override void Setup(EnemyType type, PathRoute route, int wave)
        {
            base.Setup(type, route, wave);
            wardBubble = Art.Make("ward", transform, Art.Ring, new Color(0.45f, 1f, 0.8f, 0.9f), Vector2.zero, Vector2.one * 3.2f, 33);
            wardBubble.enabled = false;
            chainRing = Art.Make("chainRing", transform, Art.Ring, new Color(0.5f, 1f, 0.85f, 0.9f), Vector2.zero, Vector2.one * 2f, 32);
            chainRing.enabled = false;
            for (int i = 0; i < 2; i++)
            {
                var l = Art.Make("chainLine", null, Art.Square, new Color(0.5f, 1f, 0.85f, 0.6f), Vector2.zero, Vector2.one, 30);
                l.enabled = false;
                chainLines.Add(l);
            }
        }

        protected override void Update()
        {
            base.Update();
            if (!Alive) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            UpdateWard();
            if (Stunned) return;

            if (wind > 0f)
            {
                wind -= dt;
                float k = 1f - wind / ChainWindUp;
                chainRing.transform.localScale = Vector3.one * Mathf.Lerp(4f, 1.8f, k);
                chainRing.color = new Color(0.5f, 1f, 0.85f, 0.4f + 0.5f * Mathf.Abs(Mathf.Sin(Time.time * (6f + 10f * k))));
                for (int i = 0; i < chainLines.Count; i++)
                {
                    var l = chainLines[i];
                    var t = i < chainTargets.Count ? chainTargets[i] : null;
                    l.enabled = t != null;
                    if (t == null) continue;
                    Vector2 a = Position, b = t.Position, d = b - a;
                    l.transform.position = (a + b) * 0.5f;
                    l.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
                    l.transform.localScale = new Vector3(d.magnitude, 0.05f + 0.1f * k, 1f);
                }
                if (wind <= 0f) CastChains();
                return;
            }

            if (warded) return;
            chainTimer -= dt;
            if (chainTimer > 0f) return;
            PickChainTargets();
            if (chainTargets.Count == 0) { chainTimer = 2f; return; }
            wind = ChainWindUp;
            chainRing.enabled = true;
            AudioManager.Play(Sfx.Warn, 0.7f);
        }

        void UpdateWard()
        {
            if (warded)
            {
                wardBubble.transform.localScale = Vector3.one * (3.2f + 0.2f * Mathf.Sin(Time.time * 4f));
                if (CrystalsLeft == 0)
                {
                    warded = false;
                    wardBubble.enabled = false;
                    crystals.Clear();
                    Fx.Burst(Position, new Color(0.45f, 1f, 0.8f, 0.8f), 1f, 4f, 0.5f);
                    AudioManager.Play(Sfx.Interrupt);
                    var lm = LevelManager.I;
                    if (lm != null) lm.Announce("The ward is broken!", "Malgrath can be hurt again. Pour it on!", "Captain Brand", Palette.Good, 5f);
                }
                return;
            }
            if (wardsRaised < WardAt.Length && Hp / MaxHp <= WardAt[wardsRaised]) RaiseWard();
        }

        void RaiseWard()
        {
            var lm = LevelManager.I;
            if (lm == null) return;
            wardsRaised++;
            warded = true;
            wardBubble.enabled = true;
            if (wind > 0f) CancelChains(4f);
            AudioManager.Play(Sfx.Raise);
            Fx.Ring(Position, new Color(0.45f, 1f, 0.8f, 0.9f), 0.5f, 4f, 0.6f);
            crystals.Clear();
            for (int i = 0; i < 3; i++)
            {
                float d = Mathf.Clamp(Distance + 1.5f + i * 2.2f, 0f, path.Length - 1f);
                var c = lm.SpawnAt(EnemyType.Phylactery, d, SpawnWave, false, path);
                if (c == null) continue;
                Vector2 dir = path.DirectionAt(d);
                Vector2 side = new Vector2(-dir.y, dir.x) * (i % 2 == 0 ? 1.9f : -1.9f);
                c.PinAt(path.PositionAt(d) + side);
                Fx.Burst(c.Position, new Color(0.45f, 1f, 0.8f, 0.8f), 0.3f, 1.8f, 0.5f);
                crystals.Add(c);
            }
            lm.Announce("Phylactery Ward!", "Malgrath can't be hurt while his three crystals stand. Shatter them: Mage Towers deal 1.5x, and your hero can hit them too.", "Captain Brand", Palette.Undead, 7f);
        }

        void PickChainTargets()
        {
            chainTargets.Clear();
            var lm = LevelManager.I;
            if (lm == null) return;
            var pool = new List<Tower>();
            foreach (var t in lm.Towers)
                if (t != null && !t.Def.Support && !t.Chained && Vector2.Distance(t.Position, Position) <= ChainRange) pool.Add(t);
            pool.Sort((a, b) => (b.Damage / b.Interval).CompareTo(a.Damage / a.Interval));
            for (int i = 0; i < pool.Count && i < 2; i++) chainTargets.Add(pool[i]);
        }

        void CastChains()
        {
            chainRing.enabled = false;
            foreach (var l in chainLines) l.enabled = false;
            chainTimer = ChainInterval;
            AudioManager.Play(Sfx.Bones, 0.9f);
            var lm = LevelManager.I;
            foreach (var t in chainTargets)
            {
                if (t == null) continue;
                bool hit = t.Chain(ChainTime);
                Fx.Line(Position, t.Position, new Color(0.5f, 1f, 0.85f, 0.9f), 0.18f, 0.4f);
                if (lm != null) lm.AddPopup(t.Position + Vector2.up * 0.9f, hit ? "CHAINED! Click to break" : "Warded!", hit ? Palette.Undead : Palette.Good);
                if (hit && lm != null) lm.OnTowerChained();
            }
            chainTargets.Clear();
        }

        void CancelChains(float retry)
        {
            wind = 0f;
            chainTimer = retry;
            chainTargets.Clear();
            if (chainRing != null) chainRing.enabled = false;
            foreach (var l in chainLines) if (l != null) l.enabled = false;
        }

        protected override void OnInterrupted()
        {
            CancelChains(ChainInterval * 0.6f);
            if (LevelManager.I != null) LevelManager.I.AddPopup(Position + Vector2.up * 1.3f, "SOUL CHAINS INTERRUPTED!", Palette.Interrupt);
        }

        protected override void Die()
        {
            // The crystals crumble with their king.
            foreach (var c in crystals.ToArray())
                if (c != null && c.Alive) c.TakeDamage(99999f, DamageKind.True);
            crystals.Clear();
            base.Die();
        }

        void OnDestroy()
        {
            foreach (var l in chainLines) if (l != null) Destroy(l.gameObject);
        }
    }
}
