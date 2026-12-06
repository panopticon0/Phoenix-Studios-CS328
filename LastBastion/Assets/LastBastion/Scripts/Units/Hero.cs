using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace LastBastion
{
    /// <summary>
    /// The player-controlled hero, driven by a <see cref="HeroDef"/>.
    ///  - Sir Aldric (melee): blocks up to 3 enemies and fights them. Q = Shield Slam (damage + stun around him).
    ///  - Kaela Swiftwind (ranged): doesn't block; shoots the enemy furthest down the road within range and reveals
    ///    invisible enemies in a wide radius. Q = Pinning Volley (damage + stun on a group she's aiming at).
    ///  - Archmage Thalor (ranged wizard): magic bolts that explode; Arcane Ward buffs nearby towers.
    ///    Q = Banishing Rift (throws a group back up the road; the jolt interrupts wind-ups).
    /// Right-click (or select, then left-click the ground) to move. Stuns INTERRUPT boss wind-ups.
    /// Heroes earn XP from every kill, level up to 10, and spend one hero point per level in a three-branch tree.
    /// </summary>
    public class Hero : Blocker
    {
        const float Regen = 14f;
        const float RespawnTime = 12f;
        const float RallyRadius = 5f;
        const float ContactRadius = 0.9f;     // ranged heroes get hit by enemies that walk into them
        const float ContactDamageMult = 0.5f;

        public HeroDef Def { get; private set; }
        public string Name => Def.ShortName;
        public bool Ranged => Def.Ranged;
        public bool Knight => Def.Class == HeroClass.Knight;
        public bool Ranger => Def.Class == HeroClass.Ranger;
        public bool Wizard => Def.Class == HeroClass.Wizard;

        // Progression
        public int Level { get; private set; }
        public int Xp { get; private set; }
        public int Points { get; private set; }
        public readonly int[] Tree = new int[3];

        bool Has(int branch, int tier) => Tree[branch] >= tier;

        public float MaxHp => Def.BaseHp * (Knight && Has(1, 1) ? 1.3f : Wizard && Has(1, 2) ? 1.4f : 1f);
        public float Damage => Def.Damage * (1f + (Has(0, 1) ? 0.25f : 0f) + (Has(0, 3) ? 0.25f : 0f));
        public DamageKind Kind => Wizard ? DamageKind.Magic : Has(0, 3) ? DamageKind.True : DamageKind.Physical;
        public float AttackInterval => Def.AttackInterval * (Ranger && Has(1, 1) ? 0.8f : 1f);
        public float Range => Def.Range * (Ranger && Has(1, 2) ? 1.2f : 1f);
        public float Speed => Def.Speed * (Ranger && Has(1, 2) ? 1.3f : 1f);
        public float RevealRadius => Def.RevealRadius;
        // Aldric
        public bool Cleave => Knight && Has(0, 2);
        public int MaxBlock => Ranged ? 0 : (Has(1, 2) ? Def.MaxBlock + 1 : Def.MaxBlock);
        public float DamageTakenMult => Knight && Has(1, 2) ? 0.75f : Wizard && Has(1, 2) ? 0.8f : 1f;
        public bool HasLastStand => Knight && Has(1, 3);
        public bool RallyCry => Knight && Has(2, 3);
        // Kaela
        public bool Piercing => Ranger && Has(0, 2);
        public bool TwinShot => Ranger && Has(1, 3);
        public bool HuntersMark => Ranger && Has(2, 3);
        // Thalor
        public float BoltSplash => Def.Splash * (Wizard && Has(0, 2) ? 1.6f : 1f);
        public bool BoltBurn => Wizard && Has(0, 2);
        public bool BoltChain => Wizard && Has(0, 3);
        public bool HasWard => Wizard && Has(1, 1);
        public float WardRadius => Has(1, 3) ? 6f : 4f;
        public float RiftPush => Has(2, 2) ? 6.5f : 4.5f;
        /// <summary>Arcane Ward: damage multiplier for a tower standing at p.</summary>
        public float WardDamageMult(Vector2 p) => HasWard && !Dead && (p - Position).sqrMagnitude <= WardRadius * WardRadius ? 1.15f : 1f;
        /// <summary>Leyline: attack-speed multiplier for a tower standing at p.</summary>
        public float WardSpeedMult(Vector2 p) => HasWard && Has(1, 3) && !Dead && (p - Position).sqrMagnitude <= WardRadius * WardRadius ? 1.2f : 1f;
        // Ability (all heroes)
        public float AbilityCooldown => Def.AbilityCooldown * (Has(2, 1) ? 0.75f : 1f);
        public float AbilityRadius => Def.AbilityRadius * (Has(2, 2) ? 1.4f : 1f);
        public float AbilityStun => Wizard ? (Has(2, 3) ? 2.5f : Def.AbilityStun) : Has(2, 2) ? Def.AbilityStun + 1f : Def.AbilityStun;
        public float AbilityDamage => Def.AbilityDamage;
        public float XpIntoLevel => Level >= HeroData.MaxLevel ? 1f : Mathf.InverseLerp(HeroData.LevelXp[Level - 1], HeroData.LevelXp[Level], Xp);
        public int XpToNext => Level >= HeroData.MaxLevel ? 0 : HeroData.LevelXp[Level] - Xp;

        public float Hp { get; private set; }
        public override bool Dead => respawnTimer > 0f;
        public float RespawnLeft => respawnTimer;
        public float RespawnFrac => 1f - respawnTimer / RespawnTime;
        public float AbilityLeft => Mathf.Max(0f, abilityTimer);
        public bool AbilityReady => abilityTimer <= 0f && !Dead;
        public int BlockingCount => blocked.Count;
        public bool Moving => moving;
        public bool Invulnerable => invulnTimer > 0f;
        public override Vector2 Position => transform.position;
        public Vector2 RespawnPoint => respawnPos;
        /// <summary>Ranged heroes: the enemy currently being shot at (null if none).</summary>
        public Enemy RangedTarget { get; private set; }

        readonly List<Enemy> blocked = new List<Enemy>();
        Vector2 respawnPos, moveTarget;
        bool moving, lastStandUsed;
        float attackTimer, regenDelay, respawnTimer, abilityTimer, flashTimer, invulnTimer, t;
        Transform visuals;
        bool usingArt;
        Sprite[][] dirFrames;                 // 0 = right (e), 1 = up (n), 2 = left (w), 3 = down (base)
        bool directional;
        int facing = 3;
        float animT;
        SpriteRenderer bodyRenderer, selectRing, moveMarker, halo, heroRing, slamPreview, rangePreview, readyGlow, respawnClock, respawnBase;
        HealthBar bar;
        SpriteRenderer wardRing;
        // Procedural animation: walk hop, attack lunge / bow recoil, cast pop, hurt squash, idle breathing.
        Vector3 visualBase = Vector3.one;
        float walkPhase, attackAnim, castAnim, hurtAnim;
        Vector2 attackDir = Vector2.right;

        public static Hero Create(Transform parent, Vector2 start, Vector2 respawn, HeroDef def)
        {
            var go = new GameObject("Hero - " + def.Name);
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(start.x, start.y, 0f);
            var h = go.AddComponent<Hero>();
            h.Def = def;
            h.respawnPos = respawn;
            h.Level = 1;
            h.Hp = def.BaseHp;
            h.Build();
            return h;
        }

        void Build()
        {
            Color g = Def.Glow;
            // Bigger, brighter and always marked so players can find the hero at a glance.
            halo = Art.Make("halo", transform, Art.Glow, new Color(g.r, g.g, g.b, 0.55f), Vector2.zero, Vector2.one * 2.4f, 17);
            heroRing = Art.Make("heroRing", transform, Art.Ring, g, Vector2.zero, Vector2.one * 1.35f, 19);
            selectRing = Art.Make("select", transform, Art.Ring, Palette.Good, Vector2.zero, Vector2.one * 1.75f, 19);
            selectRing.enabled = false;
            slamPreview = Art.Make("abilityPreview", transform, Art.Ring, new Color(g.r, g.g, g.b, 0.35f), Vector2.zero, Vector2.one, 12);
            slamPreview.enabled = false;
            rangePreview = Art.Make("rangePreview", transform, Art.Ring, new Color(1f, 1f, 1f, 0.22f), Vector2.zero, Vector2.one, 12);
            rangePreview.enabled = false;
            Art.Make("shadow", transform, Art.Circle, new Color(0f, 0f, 0f, 0.4f), new Vector2(0.06f, -0.17f), new Vector2(1.15f, 0.72f), 18);

            visuals = new GameObject("Visuals").transform;
            visuals.SetParent(transform, false);
            visuals.localScale = Vector3.one * 1.25f;

            string artName = "Heroes/" + Def.ShortName;      // Heroes/Kaela. Capitalization must match the file name
            string[] dirFiles = { artName + "_e", artName + "_n", artName + "_w", artName };   // right, up, left, down
            dirFrames = new Sprite[4][];
            bool dirArt = true;
            for (int i = 0; i < 4; i++)
            {
                dirFrames[i] = LoadSheet(dirFiles[i]);
                if (dirFrames[i].Length == 0) dirArt = false;
            }
            string idleName = dirArt ? artName : (Art.Load(artName) != null ? artName : null);

            if (idleName != null)
            {
                usingArt = true;
                directional = dirArt;
                visuals.localScale = Vector3.one * 0.6f;   // tune to taste
                bodyRenderer = Art.MakeArt("body", visuals, idleName, Art.Circle, Color.white,
                                           Vector2.zero, Vector2.one, 25);
                if (directional) bodyRenderer.sprite = dirFrames[3][0];
            }
            else if (Wizard)
            {
                Art.Make("robe", visuals, Art.Circle, Def.Cloak, new Vector2(-0.12f, 0f), new Vector2(0.8f, 0.84f), 24);
                bodyRenderer = Art.Make("body", visuals, Art.Circle, Def.Body, Vector2.zero, new Vector2(0.64f, 0.64f), 25);
                Art.Make("trim", visuals, Art.Ring, Def.Trim, Vector2.zero, new Vector2(0.68f, 0.68f), 26);
                Art.Make("hatBrim", visuals, Art.Circle, Palette.Hex("#2A1E52"), new Vector2(-0.02f, 0f), new Vector2(0.5f, 0.5f), 27);
                Art.Make("hat", visuals, Art.Triangle, Palette.Hex("#4A3A8E"), new Vector2(-0.2f, 0f), new Vector2(0.3f, 0.42f), 28, 90f);
                Art.Make("beard", visuals, Art.Circle, Palette.Hex("#E8E4DC"), new Vector2(0.2f, 0f), new Vector2(0.18f, 0.22f), 28);
                Art.Make("staff", visuals, Art.Square, Palette.Hex("#6A4A2A"), new Vector2(0.3f, -0.3f), new Vector2(0.75f, 0.06f), 27);
                Art.Make("staffOrb", visuals, Art.Glow, new Color(0.7f, 0.8f, 1f, 1f), new Vector2(0.68f, -0.3f), new Vector2(0.32f, 0.32f), 28);
            }
            else if (Ranged)
            {
                Art.Make("cloak", visuals, Art.Circle, Def.Cloak, new Vector2(-0.14f, 0f), new Vector2(0.74f, 0.78f), 24);
                Art.Make("quiver", visuals, Art.Square, Palette.Hex("#7A5232"), new Vector2(-0.22f, -0.16f), new Vector2(0.36f, 0.12f), 25, 30f);
                bodyRenderer = Art.Make("body", visuals, Art.Circle, Def.Body, Vector2.zero, new Vector2(0.62f, 0.62f), 25);
                Art.Make("trim", visuals, Art.Ring, Def.Trim, Vector2.zero, new Vector2(0.66f, 0.66f), 26);
                Art.Make("hood", visuals, Art.Circle, Def.Cloak, new Vector2(0.02f, 0f), new Vector2(0.36f, 0.36f), 27);
                Art.Make("face", visuals, Art.Circle, Palette.Hex("#E9C9A4"), new Vector2(0.1f, 0f), new Vector2(0.18f, 0.2f), 28);
                Art.Make("bow", visuals, Art.Ring, Palette.Hex("#C8A46A"), new Vector2(0.36f, 0f), new Vector2(0.34f, 0.8f), 27);
                Art.Make("string", visuals, Art.Square, new Color(1f, 1f, 1f, 0.8f), new Vector2(0.36f, 0f), new Vector2(0.03f, 0.72f), 28);
            }
            else
            {
                Art.Make("cape", visuals, Art.Circle, Def.Cloak, new Vector2(-0.16f, 0f), new Vector2(0.72f, 0.82f), 24);
                bodyRenderer = Art.Make("body", visuals, Art.Circle, Def.Body, Vector2.zero, new Vector2(0.72f, 0.72f), 25);
                Art.Make("trim", visuals, Art.Ring, Def.Trim, Vector2.zero, new Vector2(0.76f, 0.76f), 26);
                Art.Make("helm", visuals, Art.Circle, Palette.Hex("#D8D2CA"), new Vector2(0.04f, 0f), new Vector2(0.36f, 0.36f), 27);
                Art.Make("plume", visuals, Art.Triangle, Palette.Hex("#E8C547"), new Vector2(-0.18f, 0f), new Vector2(0.18f, 0.34f), 28, 90f);
                Art.Make("shield", visuals, Art.Circle, Palette.Hex("#D9C27A"), new Vector2(0.14f, 0.33f), new Vector2(0.34f, 0.24f), 27);
                Art.Make("sword", visuals, Art.Square, Palette.Hex("#F0ECE6"), new Vector2(0.4f, -0.26f), new Vector2(0.6f, 0.08f), 27);
            }
            visualBase = visuals.localScale;
            readyGlow = Art.Make("readyGlow", transform, Art.Ring, new Color(g.r, g.g, g.b, 0.9f), Vector2.zero, Vector2.one * 1.1f, 29);
            wardRing = Art.Make("arcaneWard", transform, Art.Ring, new Color(0.7f, 0.6f, 1f, 0.35f), Vector2.zero, Vector2.one, 11);
            wardRing.enabled = false;

            bar = new HealthBar(transform, 1.1f, 0.85f, Palette.Good);
            bar.AlwaysShow = true;
            bar.Set(1f);

            moveMarker = Art.Make("moveMarker", null, Art.Ring, Palette.WithAlpha(Palette.Good, 0.8f), Vector2.zero, Vector2.one * 0.7f, 6);
            moveMarker.enabled = false;

            // Respawn indicator at the gate: a clock that fills while the hero recovers.
            respawnBase = Art.Make("respawnBase", null, Art.Circle, new Color(0f, 0f, 0f, 0.55f), respawnPos, Vector2.one * 1.5f, 30);
            respawnClock = Art.Make("respawnClock", null, Art.Radial(0f), new Color(g.r, g.g, g.b, 0.85f), respawnPos, Vector2.one * 1.3f, 31);
            respawnBase.enabled = respawnClock.enabled = false;

          //UnityEngine.Debug.Log($"{Def.ShortName}: art={(idleName != null)} directional={directional} " +
          //$"frames e/n/w/down={dirFrames[0].Length}/{dirFrames[1].Length}/{dirFrames[2].Length}/{dirFrames[3].Length} " +
          //$"body size={bodyRenderer.bounds.size} sprite={(bodyRenderer.sprite != null ? bodyRenderer.sprite.name : "NONE")}");
        }


        static Sprite[] LoadSheet(string path)
        {
            var all = Resources.LoadAll<Sprite>("Art/" + path);
            System.Array.Sort(all, (a, b) => SuffixNum(a.name).CompareTo(SuffixNum(b.name)));
            return all;
        }

        static int SuffixNum(string n)
        {
            int i = n.LastIndexOf('_');
            return i >= 0 && int.TryParse(n.Substring(i + 1), out int v) ? v : 0;
        }

        void OnDestroy()
        {
            if (moveMarker != null) Destroy(moveMarker.gameObject);
            if (respawnBase != null) Destroy(respawnBase.gameObject);
            if (respawnClock != null) Destroy(respawnClock.gameObject);
        }

        public bool HitTest(Vector2 p) => !Dead && (p - Position).sqrMagnitude < 0.8f * 0.8f;

        public void SetSelected(bool selected)
        {
            if (selectRing != null) selectRing.enabled = selected && !Dead;
            if (slamPreview != null) slamPreview.enabled = selected && !Dead && !Ranged;
            if (rangePreview != null) rangePreview.enabled = selected && !Dead && Ranged;
        }

        public void MoveTo(Vector2 target)
        {
            if (Dead) return;
            moveTarget = target;
            moving = true;
            ReleaseAll();
            moveMarker.transform.position = new Vector3(target.x, target.y, 0f);
            moveMarker.enabled = true;
            Fx.Ring(target, Palette.Good, 0.6f, 0.15f, 0.3f);
        }

        // ------------------------------------------------------------------ Progression

        public void AddXp(int amount)
        {
            if (Level >= HeroData.MaxLevel || amount <= 0) return;
            Xp += amount;
            while (Level < HeroData.MaxLevel && Xp >= HeroData.LevelXp[Level])
            {
                Level++;
                Points++;
                Fx.Ring(Position, Def.Glow, 0.4f, 2.6f, 0.6f);
                Fx.Sparks(Position, Def.Glow, 18, 4f, 0.7f);
                AudioManager.Play(Sfx.LevelUp);
                var lm = LevelManager.I;
                if (lm != null)
                {
                    lm.AddPopup(Position + Vector2.up * 1.2f, "LEVEL " + Level + "!", Palette.HeroGlow);
                    lm.OnHeroLevelUp(this);
                }
            }
        }

        public bool CanLearn(int branch) => Points > 0 && Tree[branch] < 3;

        public bool Learn(int branch)
        {
            if (!CanLearn(branch)) return false;
            float hpFrac = Hp / MaxHp;
            Tree[branch]++;
            Points--;
            Hp = MaxHp * hpFrac;
            bar.Set(Hp / MaxHp);
            Fx.Ring(Position, Palette.Branch(branch), 0.4f, 1.8f, 0.4f);
            AudioManager.Play(Sfx.Upgrade);
            return true;
        }

        // ------------------------------------------------------------------ Combat

        /// <summary>Where the ability would land right now (ranged: the best target in range; melee: on the hero).</summary>
        public bool AbilityCenter(out Vector2 center)
        {
            center = Position;
            if (!Ranged) return true;
            var e = FindTarget(null);
            if (e == null) return false;
            center = e.Position;
            return true;
        }

        public bool UseAbility()
        {
            if (!AbilityReady) { if (!Dead) AudioManager.Play(Sfx.Error, 0.6f); return false; }
            var lm = LevelManager.I;
            if (!AbilityCenter(out Vector2 c))
            {
                AudioManager.Play(Sfx.Error, 0.6f);
                if (lm != null) lm.AddPopup(Position + Vector2.up * 1.2f, "No enemy in range", Palette.Muted);
                return false;
            }
            abilityTimer = AbilityCooldown;
            castAnim = 0.35f;
            float r = AbilityRadius;
            if (Wizard)
            {
                Fx.Ring(c, Def.Glow, r, 0.3f, 0.5f);
                Fx.Ring(c, new Color(0.6f, 0.9f, 1f, 0.7f), 0.3f, r, 0.4f);
                Fx.Burst(c, new Color(0.45f, 0.3f, 0.9f, 0.6f), r * 2.2f, 0.4f, 0.5f);
                Fx.Sparks(c, new Color(0.75f, 0.65f, 1f, 0.9f), 18, r * 2f, 0.5f);
                AudioManager.Play(Sfx.Zap, 0.9f); AudioManager.Play(Sfx.Wind, 0.6f);
            }
            else if (Ranged)
            {
                Fx.Ring(c, Def.Glow, 0.4f, r, 0.35f);
                Fx.Burst(c, new Color(0.85f, 1f, 0.6f, 0.5f), 0.6f, r * 2f, 0.3f);
                for (int i = 0; i < 10; i++)
                {
                    Vector2 p = c + Random.insideUnitCircle * r;
                    Fx.Line(p + new Vector2(-0.5f, 1.6f), p, new Color(0.95f, 0.9f, 0.75f, 0.9f), 0.06f, 0.18f);
                }
                Fx.Sparks(c, new Color(0.9f, 0.85f, 0.6f, 0.9f), 14, r * 2f, 0.45f);
                AudioManager.Play(Sfx.Arrow); AudioManager.Play(Sfx.Impact, 0.7f);
            }
            else
            {
                Fx.Ring(c, Palette.Gold, 0.4f, r, 0.35f);
                Fx.Ring(c, new Color(1f, 1f, 1f, 0.6f), 0.2f, r * 0.7f, 0.25f);
                Fx.Burst(c, new Color(1f, 0.9f, 0.6f, 0.6f), 1f, r * 2f, 0.3f);
                Fx.Sparks(c, new Color(0.8f, 0.7f, 0.5f, 0.9f), 16, r * 2.5f, 0.5f);
                AudioManager.Play(Sfx.Slam);
            }
            if (lm != null)
            {
                foreach (var e in lm.EnemiesInRadius(c, r))
                {
                    if (Wizard)
                    {
                        // Banishing Rift: damage, throw back up the road, slow, and a jolt that interrupts.
                        e.TakeDamage(AbilityDamage, Kind, null, true);
                        if (!e.Alive) continue;
                        e.PushBack(RiftPush);
                        e.ApplySlow(0.6f, 2f);
                        e.Stun(AbilityStun);
                        continue;
                    }
                    e.Stun(AbilityStun);
                    if (HuntersMark) { e.ApplyMark(6f); e.Reveal(8f); }
                    e.TakeDamage(AbilityDamage, Kind, null, true);
                }
                if (RallyCry)
                {
                    foreach (var tower in lm.Towers)
                        if (tower != null && Vector2.Distance(tower.Position, Position) <= RallyRadius) tower.ApplyRally(6f);
                    Fx.Ring(Position, Palette.HeroGlow, 0.5f, RallyRadius, 0.6f);
                }
                if (lm.CamCtl != null) lm.CamCtl.Shake(0.2f, 0.15f);
                lm.OnHeroSlam();
            }
            return true;
        }

        public override void TakeDamage(float amount)
        {
            if (Dead || amount <= 0f || invulnTimer > 0f) return;
            Hp -= amount * DamageTakenMult;
            regenDelay = 3f;
            if (amount >= 1f) { flashTimer = 0.08f; hurtAnim = 0.14f; }
            if (Hp <= 0f && HasLastStand && !lastStandUsed)
            {
                lastStandUsed = true;
                Hp = MaxHp * 0.3f;
                invulnTimer = 3f;
                Fx.Ring(Position, Palette.HeroGlow, 0.3f, 2f, 0.5f);
                AudioManager.Play(Sfx.LevelUp, 0.7f);
                if (LevelManager.I != null) LevelManager.I.AddPopup(Position + Vector2.up * 1.2f, "LAST STAND!", Palette.HeroGlow);
            }
            bar.Set(Hp / MaxHp);
            if (Hp <= 0f) Die();
        }

        public override void Release(Enemy e)
        {
            blocked.Remove(e);
            if (e != null && e.BlockedBy == this) e.BlockedBy = null;
        }

        void ReleaseAll()
        {
            foreach (var e in blocked)
                if (e != null && e.BlockedBy == this) e.BlockedBy = null;
            blocked.Clear();
        }

        void Die()
        {
            Hp = 0f;
            ReleaseAll();
            moving = false;
            RangedTarget = null;
            moveMarker.enabled = false;
            respawnTimer = RespawnTime;
            visuals.gameObject.SetActive(false);
            halo.enabled = heroRing.enabled = readyGlow.enabled = slamPreview.enabled = rangePreview.enabled = selectRing.enabled = wardRing.enabled = false;
            bar.Show(false);
            respawnBase.enabled = respawnClock.enabled = true;
            Fx.Burst(Position, new Color(0.6f, 0.75f, 1f, 0.8f), 0.6f, 2.2f, 0.5f);
            AudioManager.Play(Sfx.HeroDown);
            if (LevelManager.I != null)
            {
                LevelManager.I.AddPopup(Position + Vector2.up * 0.8f, Name + " has fallen!", Palette.Bad);
                LevelManager.I.OnHeroDied();
            }
        }

        void Respawn()
        {
            respawnTimer = 0f;
            Hp = MaxHp;
            lastStandUsed = false;
            transform.position = new Vector3(respawnPos.x, respawnPos.y, 0f);
            visuals.gameObject.SetActive(true);
            halo.enabled = heroRing.enabled = true;
            bar.Show(true);
            bar.Set(1f);
            respawnBase.enabled = respawnClock.enabled = false;
            Fx.Ring(Position, Def.Glow, 0.3f, 1.5f, 0.5f);
            AudioManager.Play(Sfx.LevelUp, 0.5f);
            if (LevelManager.I != null)
            {
                LevelManager.I.AddPopup(Position + Vector2.up * 0.8f, Name + " returns!", Palette.Good);
                SetSelected(LevelManager.I.HeroSelected);
            }
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            t += dt;
            if (abilityTimer > 0f) abilityTimer -= dt;
            if (invulnTimer > 0f) invulnTimer -= dt;

            if (Dead)
            {
                respawnTimer -= dt;
                respawnClock.sprite = Art.Radial(RespawnFrac);
                if (respawnTimer <= 0f) Respawn();
                return;
            }

            UpdateVisualCues();

            blocked.RemoveAll(e => e == null || !e.Alive || e.BlockedBy != this);
            var lm = LevelManager.I;

            if (moving)
            {
                Vector2 to = moveTarget - Position;
                float step = Speed * dt;
                if (to.magnitude <= step)
                {
                    transform.position = new Vector3(moveTarget.x, moveTarget.y, 0f);
                    moving = false;
                    moveMarker.enabled = false;
                }
                else
                {
                    Vector2 next = Position + to.normalized * step;
                    transform.position = new Vector3(next.x, next.y, 0f);
                    Face(to);
                }
            }

            bool fighting = Ranged ? UpdateRanged(lm, dt) : UpdateMelee(lm, dt);

            if (fighting) regenDelay = 3f;
            else
            {
                attackTimer = Mathf.Min(attackTimer, 0.2f);
                regenDelay -= dt;
                if (regenDelay <= 0f && Hp < MaxHp)
                {
                    Hp = Mathf.Min(MaxHp, Hp + Regen * dt);
                    bar.Set(Hp / MaxHp);
                }
            }

            if (flashTimer > 0f) flashTimer -= dt;

            if (directional)
            {
                var frames = dirFrames[facing];
                int idx = 0;
                if (moving && frames.Length > 1) { animT += dt * 8f; idx = (int)animT % frames.Length; }
                else animT = 0f;
                bodyRenderer.sprite = frames[idx];
            }

            Color bodyCol = usingArt ? Color.white : Def.Body;
            Color baseC = invulnTimer > 0f ? Color.Lerp(bodyCol, Def.Glow, 0.5f + 0.5f * Mathf.Sin(t * 20f)) : bodyCol;
            bodyRenderer.color = flashTimer > 0f ? Color.Lerp(baseC, Color.white, 0.7f) : baseC;
            bar.SetColor(Hp / MaxHp > 0.35f ? Palette.Good : Palette.Bad);
            AnimateBody(dt);
        }

        void AnimateBody(float dt)
        {
            if (attackAnim > 0f) attackAnim -= dt;
            if (castAnim > 0f) castAnim -= dt;
            if (hurtAnim > 0f) hurtAnim -= dt;
            float sx = 1f, sy = 1f;
            Vector2 off = Vector2.zero;
            if (moving)
            {
                walkPhase += dt * Speed * 4f;
                float hop = Mathf.Abs(Mathf.Sin(walkPhase));
                off.y += hop * (directional ? 0.04f : 0.08f);
                sy *= 1f - 0.04f * (1f - hop);
            }
            else sy *= 1f + 0.025f * Mathf.Sin(t * 2.6f);   // idle breathing
            if (attackAnim > 0f)
            {
                float k = Mathf.Sin(attackAnim / 0.2f * Mathf.PI);
                off += attackDir * (Ranged ? -0.08f : 0.22f) * k;   // sword lunge, or bow/staff recoil
            }
            if (castAnim > 0f)
            {
                float k = Mathf.Sin(castAnim / 0.35f * Mathf.PI);
                sx *= 1f + 0.18f * k;
                sy *= 1f + 0.18f * k;
            }
            if (hurtAnim > 0f)
            {
                float k = hurtAnim / 0.14f;
                sx *= 1f + 0.1f * k;
                sy *= 1f - 0.1f * k;
            }
            visuals.localPosition = new Vector3(off.x, off.y, 0f);
            visuals.localScale = new Vector3(visualBase.x * sx, visualBase.y * sy, visualBase.z);
        }

            bool UpdateMelee(LevelManager lm, float dt)
        {
            if (!moving && lm != null && blocked.Count < MaxBlock)
            {
                float r2 = Def.EngageRadius * Def.EngageRadius;
                foreach (var e in lm.Enemies)
                {
                    if (blocked.Count >= MaxBlock) break;
                    if (e == null || !e.Targetable || e.BlockedBy != null || !e.CanBeBlocked) continue;
                    if ((e.Position - Position).sqrMagnitude <= r2)
                    {
                        e.BlockedBy = this;
                        blocked.Add(e);
                    }
                }
            }
            if (moving || blocked.Count == 0) return false;

            Enemy target = blocked[0];
           
            Face(target.Position - Position);
            attackTimer -= dt;
            if (attackTimer <= 0f)
            {
                attackTimer = AttackInterval;
                attackAnim = 0.2f;
                attackDir = (target.Position - Position).normalized;
                var targets = Cleave ? new List<Enemy>(blocked) : new List<Enemy> { target };
                foreach (var e in targets)
                {
                    if (e == null || !e.Alive) continue;
                    Fx.Line(Position, e.Position, new Color(0.9f, 0.92f, 1f, 0.8f), 0.12f, 0.12f);
                    Fx.Burst(e.Position, new Color(1f, 1f, 1f, 0.7f), 0.3f, 0.8f, 0.18f);
                    e.TakeDamage(Damage, Kind, null, true);
                }
                AudioManager.Play(Sfx.Hit, 0.35f);
            }
            return true;
        }

        bool UpdateRanged(LevelManager lm, float dt)
        {
            if (lm == null) return false;
            bool hurt = false;
            // She doesn't block: enemies walking through her land glancing blows.
            float c2 = ContactRadius * ContactRadius;
            foreach (var e in lm.Enemies)
            {
                if (e == null || !e.Alive || e.Stunned) continue;
                if ((e.Position - Position).sqrMagnitude <= c2)
                {
                    TakeDamage(e.Def.HeroDps * ContactDamageMult * (1f + e.EnrageFrac) * dt);
                    hurt = true;
                    if (Dead) return false;
                }
            }

            RangedTarget = moving ? null : FindTarget(null);
            if (RangedTarget == null) return hurt;

            Face(RangedTarget.Position - Position);
            attackTimer -= dt;
            if (attackTimer <= 0f)
            {
                attackTimer = AttackInterval;
                attackAnim = 0.2f;
                attackDir = (RangedTarget.Position - Position).normalized;
                Shoot(RangedTarget);
                if (TwinShot)
                {
                    var second = FindTarget(RangedTarget);
                    Shoot(second != null ? second : RangedTarget);
                }
                AudioManager.Play(Wizard ? Sfx.Zap : Sfx.Arrow, 0.4f);
            }
            return true;
        }

        /// <summary>The visible enemy furthest down the road within range.</summary>
        Enemy FindTarget(Enemy exclude)
        {
            var lm = LevelManager.I;
            if (lm == null) return null;
            Enemy best = null;
            float r2 = Range * Range;
            foreach (var e in lm.Enemies)
            {
                if (e == null || !e.Targetable || e == exclude || e.IsHidden) continue;
                if ((e.Position - Position).sqrMagnitude > r2) continue;
                if (best == null || e.Distance > best.Distance) best = e;
            }
            return best;
        }

        void Shoot(Enemy target)
        {
            if (Wizard) { CastBolt(target); return; }
            float dmg = Damage;
            var kind = Kind;
            bool pierce = Piercing;
            Projectile.Homing(transform.position, target, 18f, Art.Square, Def.Trim, new Vector2(0.44f, 0.07f), e =>
            {
                if (e == null || !e.Alive) return;
                Vector2 hitPos = e.Position;
                e.TakeDamage(dmg, kind, null, true);
                Fx.Burst(hitPos, new Color(1f, 1f, 0.85f, 0.6f), 0.2f, 0.6f, 0.15f);
                if (!pierce || LevelManager.I == null) return;
                Enemy next = null;
                float bestD = 1.6f * 1.6f;
                foreach (var o in LevelManager.I.Enemies)
                {
                    if (o == null || o == e || !o.Alive) continue;
                    float d = (o.Position - hitPos).sqrMagnitude;
                    if (d < bestD) { bestD = d; next = o; }
                }
                if (next != null)
                {
                    Fx.Line(hitPos, next.Position, new Color(1f, 1f, 0.85f, 0.7f), 0.05f, 0.12f);
                    next.TakeDamage(dmg * 0.6f, kind, null, true);
                }
            });
        }

        /// <summary>Thalor's arcane bolt: explodes on impact (magic), can burn and chain.</summary>
        void CastBolt(Enemy target)
        {
            float dmg = Damage, splash = BoltSplash;
            bool burn = BoltBurn, chain = BoltChain;
            Projectile.Homing(transform.position, target, 12f, Art.Glow, new Color(0.7f, 0.6f, 1f, 1f), new Vector2(0.5f, 0.5f), e =>
            {
                var lm = LevelManager.I;
                if (e == null || lm == null) return;
                Vector2 hitPos = e.Position;
                Fx.Burst(hitPos, burn ? new Color(1f, 0.55f, 0.25f, 0.8f) : new Color(0.7f, 0.6f, 1f, 0.8f), 0.3f, splash * 2f, 0.3f);
                foreach (var o in lm.EnemiesInRadius(hitPos, splash))
                {
                    o.TakeDamage(o == e ? dmg : dmg * 0.6f, DamageKind.Magic, null, true);
                    if (burn && o.Alive) o.ApplyBurn(8f, 3f);
                }
                if (!chain) return;
                Vector2 last = hitPos;
                var hit = new List<Enemy> { e };
                for (int i = 0; i < 2; i++)
                {
                    Enemy next = null;
                    float best = 2.6f * 2.6f;
                    foreach (var o in lm.Enemies)
                    {
                        if (o == null || !o.Targetable || hit.Contains(o) || o.IsHidden) continue;
                        float d = (o.Position - last).sqrMagnitude;
                        if (d < best) { best = d; next = o; }
                    }
                    if (next == null) break;
                    Fx.Line(last, next.Position, new Color(0.8f, 0.7f, 1f, 0.9f), 0.08f, 0.2f);
                    hit.Add(next);
                    last = next.Position;
                    next.TakeDamage(dmg * 0.6f, DamageKind.Magic, null, true);
                }
            });
        }

        void UpdateVisualCues()
        {
            float pulse = 0.5f + 0.5f * Mathf.Sin(t * 3f);
            Color g = Def.Glow;
            halo.color = new Color(g.r, g.g, g.b, 0.35f + 0.25f * pulse);
            halo.transform.localScale = Vector3.one * (2.2f + 0.3f * pulse);
            heroRing.transform.localRotation = Quaternion.Euler(0f, 0f, t * 40f);
            // Ability ready: bright pulsing ring. On cooldown: hidden.
            readyGlow.enabled = AbilityReady;
            if (readyGlow.enabled)
            {
                float k = (t * 1.2f) % 1f;
                readyGlow.transform.localScale = Vector3.one * Mathf.Lerp(1.1f, 2.1f, k);
                readyGlow.color = new Color(g.r, g.g, g.b, 0.8f * (1f - k));
            }
            if (slamPreview.enabled) slamPreview.transform.localScale = Vector3.one * AbilityRadius * 2f;
            if (rangePreview.enabled) rangePreview.transform.localScale = Vector3.one * Range * 2f;
            wardRing.enabled = HasWard;
            if (wardRing.enabled)
            {
                wardRing.transform.localScale = Vector3.one * WardRadius * 2f;
                wardRing.color = new Color(0.7f, 0.6f, 1f, 0.22f + 0.12f * pulse);
            }
        }

        void Face(Vector2 dir)
        {
            if (dir.sqrMagnitude < 0.0001f) return;
            if (directional)
            {
                facing = Mathf.Abs(dir.x) > Mathf.Abs(dir.y) ? (dir.x > 0f ? 0 : 2) : (dir.y > 0f ? 1 : 3);
                return;
            }
            visuals.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg);
        }
    }
}
