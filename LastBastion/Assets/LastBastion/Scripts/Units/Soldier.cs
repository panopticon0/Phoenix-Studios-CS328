using System.Collections.Generic;
using UnityEngine;

namespace LastBastion
{
    /// <summary>
    /// A Bastion footman from the Royal Reinforcements power-up. Stands in the road for 15s, blocks up to
    /// two enemies and fights them. Blocked enemies attack the footman instead of marching on.
    /// </summary>
    public class Soldier : Blocker
    {
        const int MaxBlock = 2;
        const float EngageRadius = 1.0f;

        float hp, life, attackTimer, flash;
        bool dead;
        readonly List<Enemy> blocked = new List<Enemy>();
        SpriteRenderer body;
        HealthBar bar;
        Transform visuals;

        public override Vector2 Position => transform.position;
        public override bool Dead => dead;

        public static Soldier Create(Transform parent, Vector2 pos)
        {
            var go = new GameObject("Footman");
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(pos.x, pos.y, 0f);
            var s = go.AddComponent<Soldier>();
            s.hp = Balance.SoldierHp;
            s.life = Balance.SoldierDuration;
            s.Build();
            return s;
        }

        void Build()
        {
            Art.Make("shadow", transform, Art.Circle, new Color(0f, 0f, 0f, 0.35f), new Vector2(0.05f, -0.12f), new Vector2(0.75f, 0.5f), 18);
            Art.Make("glow", transform, Art.Glow, new Color(0.5f, 0.7f, 1f, 0.35f), Vector2.zero, Vector2.one * 1.3f, 17);
            visuals = new GameObject("Visuals").transform;
            visuals.SetParent(transform, false);
            Art.Make("tabard", visuals, Art.Circle, Palette.Hex("#B0301E"), new Vector2(-0.08f, 0f), new Vector2(0.46f, 0.52f), 24);
            body = Art.Make("body", visuals, Art.Circle, Palette.HeroBlue, Vector2.zero, new Vector2(0.46f, 0.46f), 25);
            Art.Make("helm", visuals, Art.Circle, Palette.Hex("#C8C2BA"), new Vector2(0.03f, 0f), new Vector2(0.24f, 0.24f), 26);
            Art.Make("spear", visuals, Art.Square, Palette.Hex("#D8D2CA"), new Vector2(0.28f, -0.18f), new Vector2(0.6f, 0.05f), 26);
            Art.Make("shield", visuals, Art.Circle, Palette.Gold, new Vector2(0.1f, 0.22f), new Vector2(0.22f, 0.16f), 26);
            bar = new HealthBar(transform, 0.6f, 0.5f, Palette.Good);
            bar.AlwaysShow = true;
            bar.Set(1f);
            Fx.Burst(transform.position, new Color(0.6f, 0.8f, 1f, 0.8f), 0.3f, 1.6f, 0.4f);
        }

        void Update()
        {
            if (dead) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            life -= dt;
            if (life <= 0f) { Leave(false); return; }

            var lm = LevelManager.I;
            blocked.RemoveAll(e => e == null || !e.Alive || e.BlockedBy != this);
            if (lm != null && blocked.Count < MaxBlock)
            {
                float r2 = EngageRadius * EngageRadius;
                foreach (var e in lm.Enemies)
                {
                    if (blocked.Count >= MaxBlock) break;
                    if (e == null || !e.Targetable || e.BlockedBy != null || !e.CanBeBlocked || e.Def.Stationary) continue;
                    if ((e.Position - Position).sqrMagnitude <= r2)
                    {
                        e.BlockedBy = this;
                        blocked.Add(e);
                    }
                }
            }

            if (blocked.Count > 0)
            {
                var target = blocked[0];
                Vector2 d = target.Position - Position;
                if (d.sqrMagnitude > 0.0001f) visuals.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
                attackTimer -= dt;
                if (attackTimer <= 0f)
                {
                    attackTimer = Balance.SoldierInterval;
                    Fx.Line(Position, target.Position, new Color(0.9f, 0.92f, 1f, 0.7f), 0.08f, 0.1f);
                    target.TakeDamage(Balance.SoldierDamage, DamageKind.Physical);
                }
            }

            if (flash > 0f) flash -= dt;
            float fade = Mathf.Clamp01(life / 1.5f);
            Color c = flash > 0f ? Color.Lerp(Palette.HeroBlue, Color.white, 0.6f) : Palette.HeroBlue;
            c.a = fade;
            body.color = c;
        }

        public override void TakeDamage(float amount)
        {
            if (dead || amount <= 0f) return;
            hp -= amount;
            if (amount >= 1f) flash = 0.08f;
            bar.Set(Mathf.Max(0f, hp) / Balance.SoldierHp);
            if (hp <= 0f) Leave(true);
        }

        public override void Release(Enemy e)
        {
            blocked.Remove(e);
            if (e != null && e.BlockedBy == this) e.BlockedBy = null;
        }

        void Leave(bool killed)
        {
            dead = true;
            foreach (var e in blocked)
                if (e != null && e.BlockedBy == this) e.BlockedBy = null;
            blocked.Clear();
            Fx.Burst(transform.position, killed ? new Color(0.9f, 0.4f, 0.3f, 0.8f) : new Color(0.6f, 0.8f, 1f, 0.7f), 0.4f, 1.4f, 0.4f);
            if (killed) AudioManager.Play(Sfx.Hurt, 0.4f);
            Destroy(gameObject);
        }
    }
}
