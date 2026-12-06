using UnityEngine;

namespace LastBastion
{
    /// <summary>
    /// Hazard (Siege of the Bastion): the Storm Spire. Unique mechanic: a NEUTRAL turret. A ruined mage
    /// spire in the middle of the field charges for 11s, then aims for 1s at the creature with the most
    /// health within 6 units and strikes it with lightning: 220 magic damage and a 1s stun (which
    /// interrupts boss wind-ups). It doesn't take sides: if your hero has more health than any enemy in
    /// range, the bolt goes to the hero (70 damage). Lead bosses past it; keep your hero out of it.
    /// </summary>
    public class StormSpire : MonoBehaviour
    {
        const float AimTime = 1f;

        public Vector2 Position { get; private set; }
        public float Charge01 => aiming ? 1f : 1f - Mathf.Clamp01(timer / Balance.SpireInterval);
        public bool Aiming => aiming;
        public bool AimingAtHero => aiming && aimHero;
        public Vector2 AimPoint => aimHero ? (LevelManager.I != null && LevelManager.I.HeroUnit != null ? LevelManager.I.HeroUnit.Position : Position) : aimEnemy != null ? aimEnemy.Position : Position;

        float timer = Balance.SpireInterval, aimLeft;
        bool aiming, aimHero;
        Enemy aimEnemy;
        SpriteRenderer orb, orbGlow, range, aimLine;

        public static StormSpire Create(Transform parent, Vector2 pos)
        {
            var go = new GameObject("StormSpire");
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(pos.x, pos.y, 0f);
            var s = go.AddComponent<StormSpire>();
            s.Position = pos;
            s.Build();
            return s;
        }

        void Build()
        {
            range = Art.Make("spireRange", transform, Art.Ring, new Color(0.6f, 0.8f, 1f, 0.15f), Vector2.zero, Vector2.one * Balance.SpireRange * 2f, 5);
            Art.Make("spireShadow", transform, Art.Circle, new Color(0f, 0f, 0f, 0.4f), new Vector2(0.15f, -0.2f), new Vector2(1.8f, 1.2f), 8);
            Art.Make("spireBase", transform, Art.Circle, Palette.StoneDark, Vector2.zero, new Vector2(1.6f, 1.6f), 9);
            Art.Make("spireRing", transform, Art.Ring, Palette.Stone, Vector2.zero, new Vector2(1.5f, 1.5f), 10);
            Art.Make("rubble1", transform, Art.Square, Palette.Stone, new Vector2(-0.9f, -0.5f), new Vector2(0.4f, 0.3f), 9, 25f);
            Art.Make("rubble2", transform, Art.Square, Palette.Stone, new Vector2(0.8f, 0.7f), new Vector2(0.3f, 0.25f), 9, -15f);
            Art.Make("spire", transform, Art.Triangle, Palette.Hex("#6A6478"), new Vector2(0f, 0.2f), new Vector2(0.8f, 1.4f), 11);
            orbGlow = Art.Make("orbGlow", transform, Art.Glow, new Color(0.6f, 0.85f, 1f, 0.7f), new Vector2(0f, 0.95f), Vector2.one * 1.4f, 12);
            orb = Art.Make("orb", transform, Art.Circle, Palette.Hex("#DDF2FF"), new Vector2(0f, 0.95f), Vector2.one * 0.34f, 13);
            aimLine = Art.Make("aimLine", null, Art.Square, new Color(0.7f, 0.9f, 1f, 0.6f), Vector2.zero, Vector2.one, 34);
            aimLine.enabled = false;
        }

        void OnDestroy()
        {
            if (aimLine != null) Destroy(aimLine.gameObject);
        }

        void Update()
        {
            float dt = Time.deltaTime;
            var lm = LevelManager.I;
            if (dt <= 0f || lm == null) return;
            float c = Charge01;
            orbGlow.transform.localScale = Vector3.one * (0.8f + 1.2f * c + (aiming ? 0.3f * Mathf.Sin(Time.time * 30f) : 0f));
            orbGlow.color = new Color(0.6f, 0.85f, 1f, 0.3f + 0.5f * c);
            if (lm.State != GameState.Playing) return;

            if (aiming)
            {
                aimLeft -= dt;
                bool valid = aimHero ? (lm.HeroUnit != null && !lm.HeroUnit.Dead) : (aimEnemy != null && aimEnemy.Alive);
                if (!valid) { aiming = false; aimLine.enabled = false; timer = 1f; return; }
                Vector2 a = (Vector2)transform.position + new Vector2(0f, 0.95f), b = AimPoint, d = b - a;
                aimLine.enabled = true;
                aimLine.transform.position = (a + b) * 0.5f;
                aimLine.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
                aimLine.transform.localScale = new Vector3(d.magnitude, 0.04f + 0.06f * Mathf.Abs(Mathf.Sin(Time.time * 25f)), 1f);
                aimLine.color = aimHero ? new Color(1f, 0.5f, 0.4f, 0.7f) : new Color(0.7f, 0.9f, 1f, 0.7f);
                if (aimLeft <= 0f) Strike(lm);
                return;
            }

            timer -= dt;
            if (timer > 0f) return;
            ChooseTarget(lm);
            if (aimEnemy == null && !aimHero) { timer = 0.5f; return; }
            aiming = true;
            aimLeft = AimTime;
            AudioManager.Play(Sfx.Zap, 0.5f, 0.1f);
            if (aimHero) lm.OnSpireTargetsHero();
            else lm.OnSpire();
        }

        void ChooseTarget(LevelManager lm)
        {
            aimEnemy = null;
            aimHero = false;
            float best = 0f;
            float r2 = Balance.SpireRange * Balance.SpireRange;
            foreach (var e in lm.Enemies)
            {
                if (e == null || !e.Alive || e.Warded || (e.Position - Position).sqrMagnitude > r2) continue;
                if (e.Hp > best) { best = e.Hp; aimEnemy = e; }
            }
            var h = lm.HeroUnit;
            if (h != null && !h.Dead && (h.Position - Position).sqrMagnitude <= r2 && h.Hp > best)
            {
                aimHero = true;
                aimEnemy = null;
            }
        }

        void Strike(LevelManager lm)
        {
            aiming = false;
            aimLine.enabled = false;
            timer = Balance.SpireInterval;
            Vector2 from = (Vector2)transform.position + new Vector2(0f, 0.95f);
            Vector2 to = AimPoint;
            // Zig-zag bolt
            Vector2 prev = from;
            for (int i = 1; i <= 5; i++)
            {
                Vector2 next = Vector2.Lerp(from, to, i / 5f) + (i < 5 ? Random.insideUnitCircle * 0.45f : Vector2.zero);
                Fx.Line(prev, next, new Color(0.85f, 0.95f, 1f, 1f), 0.16f, 0.25f, 47);
                prev = next;
            }
            Fx.Burst(to, new Color(0.7f, 0.9f, 1f, 0.9f), 0.5f, 2.2f, 0.3f);
            Fx.Sparks(to, new Color(0.8f, 0.95f, 1f, 1f), 12, 4f, 0.4f);
            AudioManager.Play(Sfx.Zap, 1f);
            if (lm.CamCtl != null) lm.CamCtl.Shake(0.15f, 0.1f);
            if (aimHero)
            {
                if (lm.HeroUnit != null) lm.HeroUnit.TakeDamage(Balance.SpireHeroDamage);
                lm.AddPopup(to + Vector2.up * 1.2f, "Struck by the Storm Spire!", Palette.Bad);
            }
            else if (aimEnemy != null && aimEnemy.Alive)
            {
                aimEnemy.Reveal(3f);
                aimEnemy.Stun(Balance.SpireStun);
                aimEnemy.TakeDamage(Balance.SpireDamage, DamageKind.Magic);
            }
            aimEnemy = null;
            aimHero = false;
        }
    }
}
