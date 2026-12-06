using UnityEngine;

namespace LastBastion
{
    /// <summary>
    /// Corpse Hurler (Siege of the Bastion). Unique mechanic: Plague Shot. Every 9s it stops, locks onto
    /// the nearest attacking tower within 6 units (sickly line) and winds up for 1.3s, then lobs a plague
    /// corpse: the tower deals half damage for 8s, and after 2s the plague SPREADS to the nearest tower
    /// (up to 2 hops). Interruptible: stun it during the wind-up. Warded towers (Bannerhall) are immune.
    /// </summary>
    public class EnemyCorpseHurler : Enemy
    {
        float timer = 3f, wind;
        Tower target;
        SpriteRenderer line, ring;

        public override bool WindingUp => wind > 0f;
        public override string WindUpName => wind > 0f ? "PLAGUE SHOT" : "";
        public override float WindUpProgress => wind > 0f ? 1f - wind / Balance.HurlerWindUp : 0f;
        protected override bool CanMove => wind <= 0f;

        protected override void Setup(EnemyType type, PathRoute route, int wave)
        {
            base.Setup(type, route, wave);
            line = Art.Make("plagueLine", null, Art.Square, new Color(0.55f, 0.9f, 0.35f, 0.55f), Vector2.zero, Vector2.one, 30);
            ring = Art.Make("plagueRing", transform, Art.Ring, new Color(0.55f, 0.9f, 0.35f, 0.9f), Vector2.zero, Vector2.one, 32);
            line.enabled = ring.enabled = false;
        }

        protected override void Update()
        {
            base.Update();
            if (!Alive || Stunned || Collapsed) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            if (wind > 0f)
            {
                if (target == null) { Cancel(2f); return; }
                wind -= dt;
                float k = 1f - wind / Balance.HurlerWindUp;
                Vector2 a = Position, b = target.Position, d = b - a;
                line.transform.position = (a + b) * 0.5f;
                line.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
                line.transform.localScale = new Vector3(d.magnitude, 0.05f + 0.08f * k, 1f);
                ring.transform.localScale = Vector3.one * Mathf.Lerp(0.8f, 2.6f, k);
                ring.color = new Color(0.55f, 0.9f, 0.35f, 0.9f * (1f - k) + 0.1f);
                Face(d);
                if (wind <= 0f) Hurl();
                return;
            }

            timer -= dt;
            if (timer > 0f) return;
            var lm = LevelManager.I;
            target = lm != null ? lm.NearestTower(Position, Balance.HurlerRange, true) : null;
            if (target == null) { timer = 1f; return; }
            wind = Balance.HurlerWindUp;
            line.enabled = ring.enabled = true;
            AudioManager.Play(Sfx.Warn, 0.45f);
        }

        void Hurl()
        {
            line.enabled = ring.enabled = false;
            timer = Balance.HurlerInterval;
            var t = target;
            target = null;
            if (t == null) return;
            AudioManager.Play(Sfx.Catapult, 0.6f);
            Projectile.Lob(transform.position, t.Position, 0.9f, 1.8f, Art.Circle, Palette.Hex("#8FBF6A"), new Vector2(0.45f, 0.45f), 240f, land =>
            {
                Fx.Burst(land, new Color(0.55f, 0.9f, 0.35f, 0.8f), 0.6f, 2.2f, 0.5f);
                AudioManager.Play(Sfx.Impact, 0.5f);
                if (t == null) return;
                bool hit = t.Plague(Balance.PlagueDuration, Balance.PlagueHops);
                if (LevelManager.I != null)
                    LevelManager.I.AddPopup(t.Position + Vector2.up * 0.9f, hit ? "PLAGUED! -50% damage" : "Warded!", hit ? Palette.Undead : Palette.Good);
            });
        }

        void Cancel(float retry)
        {
            wind = 0f;
            target = null;
            timer = retry;
            if (line != null) line.enabled = false;
            if (ring != null) ring.enabled = false;
        }

        protected override void OnInterrupted()
        {
            Cancel(Balance.HurlerInterval);
            if (LevelManager.I != null) LevelManager.I.AddPopup(Position + Vector2.up * 0.9f, "PLAGUE SHOT INTERRUPTED!", Palette.Interrupt);
        }

        void OnDestroy()
        {
            if (line != null) Destroy(line.gameObject);
        }
    }
}
