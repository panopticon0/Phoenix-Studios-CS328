using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace LastBastion
{
    /// <summary>
    /// Towers auto-target orcs in range using a player-chosen priority (First / Last / Strong / Close,
    /// like Bloons). Every tower has a 3-branch x 3-tier upgrade tree (Power / Speed / Utility):
    /// one branch can reach Tier 3 and a second Tier 2.
    /// Beta: kill counts, sight (invisible enemies), Ash Storm range loss, Rally Cry buff,
    /// ability charge rings and sound.
    /// Final: the counter system (1.5x / 0.6x by enemy class), the Bannerhall support tower (aura buffs,
    /// gold income, ward), and enemy debuffs on towers: Speared, Plagued, Taunted, Soul-Chained.
    /// </summary>
    public class Tower : MonoBehaviour
    {
        public TowerType Type { get; private set; }
        public TowerDef Def { get; private set; }
        public BuildPlot Plot { get; private set; }
        public readonly int[] Levels = new int[3];
        public int Invested { get; private set; }
        public int Kills { get; private set; }
        public TargetPriority Priority = TargetPriority.First;

        // Computed stats
        public float Damage { get; private set; }
        public float Interval { get; private set; }
        public float Range { get; private set; }
        public float Splash { get; private set; }
        public DamageKind Kind { get; private set; }
        public bool SeesInvisible { get; private set; }
        public bool Disabled => disabledTimer > 0f || chainTimer > 0f;
        public bool Frozen => frozen && disabledTimer > 0f;
        public float DisabledLeft => disabledTimer;
        public bool SlowedByDrummer { get; private set; }
        public bool InAshStorm { get; private set; }
        public bool Rallied => rallyTimer > 0f;
        public bool Overcharged => overchargeTimer > 0f;
        public float EffectiveRange => Range * (InAshStorm ? Balance.AshStormRangeMult : 1f) * (1f + auraRange);

        // Enemy debuffs (final build). Warded towers (Bannerhall: Warding Sigil) ignore all of them.
        public bool Speared => spearTimer > 0f;
        public bool Plagued => plagueTimer > 0f;
        public bool Taunted => tauntTimer > 0f && tauntTarget != null && tauntTarget.Alive;
        public bool Chained => chainTimer > 0f;
        public int ChainHitsLeft => chainHits;
        public float ChainLeft => chainTimer;
        public bool Warded { get; private set; }
        public bool Inspired => inspiredTimer > 0f;
        /// <summary>Aura bonuses currently applied by Bannerhalls / Arcane Ward (for the HUD).</summary>
        public float AuraDamage => auraDmg;
        public float AuraSpeed => auraSpeed;
        public bool AuraSight => auraSight;

        // Support tower (Bannerhall) stats
        public float AuraRadius => Def.Support ? Balance.BannerRadius * (Levels[2] >= 1 ? 1.3f : 1f) : 0f;
        public float BannerDamageBonus => Levels[0] >= 2 ? 0.30f : Balance.BannerDamageBuff;
        public float BannerSpeedBonus => Levels[0] >= 1 ? 0.15f : 0f;
        public float BannerRangeBonus => Levels[0] >= 2 ? 0.10f : 0f;
        public bool BannerSight => Levels[2] >= 2;
        public bool BannerWard => Levels[2] >= 3;
        public bool BannerInspire => Levels[0] >= 3;
        public bool RoyalMint => Def.Support && Levels[1] >= 3;
        public int BannerIncome => Mathf.RoundToInt(Balance.BannerIncome * (Levels[1] >= 1 ? 1.5f : 1f) * (Levels[1] >= 3 ? 2f : 1f));
        public int GoldEarned { get; private set; }
        public Vector2 Position => transform.position;
        public int SellValue => Mathf.RoundToInt(Invested * Balance.SellRefund);
        public bool HasAbility => arrowStorm || meteor || overcharge;
        public float AbilityCharge => HasAbility ? 1f - Mathf.Clamp01(abilityTimer / Mathf.Max(0.01f, abilityInterval)) : 0f;

        // Upgrade effects
        bool pierce, markOnHit, dispelOnHit, arrowStorm, meteor, overcharge;
        float burnDps, slowMult = 1f, slowDuration, stunOnHit, abilityInterval;
        int chain, shots = 1;

        float cooldown, disabledTimer, abilityTimer, overchargeTimer, rallyTimer, t;
        bool frozen;
        float spearTimer, plagueTimer, spreadTimer, tauntTimer, chainTimer, inspiredTimer, debuffFx, incomeTimer, inspireTimer = 15f;
        int plagueHops, chainHits;
        Enemy tauntTarget;
        float auraDmg, auraSpeed, auraRange;
        bool auraSight;
        SpriteRenderer plagueGlow, chainMark, wardMark, spearMark, auraRing, bannerFlag;
        const float PopTime = 0.3f;
        float popTimer;
        Transform head;
        SpriteRenderer rangeRing, disabledMark1, disabledMark2, slowRing, glow, chargeRing, chargeBack, rallyGlow;
        readonly List<SpriteRenderer> tint = new List<SpriteRenderer>();
        readonly List<Color> tintBase = new List<Color>();
        readonly SpriteRenderer[] upgradeArt = new SpriteRenderer[3];
        SpriteRenderer towerBaseRenderer;

        LevelManager LM => LevelManager.I;

        public static Tower Create(TowerType type, BuildPlot plot, Transform parent)
        {
            var go = new GameObject(TowerData.Get(type).Name);
            go.transform.SetParent(parent, false);
            go.transform.position = plot.transform.position;
            var tower = go.AddComponent<Tower>();
            tower.Type = type;
            tower.Def = TowerData.Get(type);
            tower.Plot = plot;
            tower.Invested = tower.Def.Cost;
            tower.BuildVisuals();
            tower.Recalculate();
            tower.cooldown = 0.3f;
            tower.transform.localScale = Vector3.one * 0.05f;
            return tower;
        }

        SpriteRenderer Part(string name, Sprite s, Color c, Vector2 pos, Vector2 size, int order, float rot = 0f, Transform parent = null)
        {
            var sr = Art.Make(name, parent != null ? parent : transform, s, c, pos, size, order, rot);
            tint.Add(sr);
            tintBase.Add(c);
            return sr;
        }

        // Load tower artwork
        void BuildTowerArt()
        {
            string folder = Type == TowerType.Support
                ? "Bannerhall"
                : Type.ToString();

            string path = "Towers/" + folder + "/";

            Sprite baseSprite = Art.Load(path + "base");

            if (baseSprite == null)
                return;

            foreach (var sr in tint)
                sr.enabled = false;

            Vector2 position = new Vector2(0f, 0.2f);
            Vector2 size = Vector2.one * 1.0f;

            // Group tower artwork for Y-based sorting
            Transform artwork = new GameObject("TowerArtwork").transform;
            artwork.SetParent(transform, false);

            SortingGroup sorting = artwork.gameObject.AddComponent<SortingGroup>();
            sorting.sortingOrder = 24;

            towerBaseRenderer = Part("TowerBase", baseSprite, Color.white, position, size, 24);

            upgradeArt[0] = Part("PowerArt", null, Color.white,
                position, size, 25);

            upgradeArt[1] = Part("SpeedArt", null, Color.white,
                position, size, 26);

            upgradeArt[2] = Part("UtilityArt", null, Color.white,
                position, size, 27);
            ApplyTowerSorting();
        }

        // Update artwork based on purchased upgrades
        void UpdateTowerArt()
        {
            string folder = Type == TowerType.Support
                ? "Bannerhall"
                : Type.ToString();

            string[] branches = { "power", "speed", "utility" };

            for (int i = 0; i < 3; i++)
            {
                if (upgradeArt[i] == null)
                    continue;

                if (Levels[i] == 0)
                {
                    upgradeArt[i].sprite = null;
                    continue;
                }

                string path = "Towers/" + folder + "/"
                    + branches[i] + "_" + Levels[i];

                upgradeArt[i].sprite = Art.Load(path);
            }
        }

        void ApplyTowerSorting()
        {
            int sortBase = 10000 - Mathf.RoundToInt(transform.position.y * 100f);

            if (towerBaseRenderer != null) towerBaseRenderer.sortingOrder = sortBase + 24;
            if (upgradeArt[0] != null) upgradeArt[0].sortingOrder = sortBase + 25;
            if (upgradeArt[1] != null) upgradeArt[1].sortingOrder = sortBase + 26;
            if (upgradeArt[2] != null) upgradeArt[2].sortingOrder = sortBase + 27;
        }

        void LateUpdate()
        {
            ApplyTowerSorting();
        }

        void BuildVisuals()
        {
            rangeRing = Art.Make("range", transform, Art.Ring, new Color(1f, 1f, 1f, 0.35f), Vector2.zero, Vector2.one, 11);
            Art.Make("rangeFill", rangeRing.transform, Art.Circle, new Color(1f, 1f, 1f, 0.05f), Vector2.zero, Vector2.one, 10);
            rangeRing.enabled = false;
            rangeRing.transform.GetChild(0).gameObject.SetActive(false);

            slowRing = Art.Make("drummerSlow", transform, Art.Ring, new Color(0.85f, 0.3f, 0.2f, 0.9f), Vector2.zero, Vector2.one * 1.5f, 12);
            slowRing.enabled = false;
            rallyGlow = Art.Make("rally", transform, Art.Glow, new Color(1f, 0.85f, 0.4f, 0.6f), Vector2.zero, Vector2.one * 2f, 11);
            rallyGlow.enabled = false;

            Part("base", Art.Square, Palette.StoneDark, Vector2.zero, new Vector2(1.2f, 1.2f), 12);
            Part("wall", Art.Square, Palette.Stone, Vector2.zero, new Vector2(1.0f, 1.0f), 13);
            for (int i = 0; i < 4; i++)
            {
                float x = (i % 2 == 0 ? -1f : 1f) * 0.42f, y = (i < 2 ? -1f : 1f) * 0.42f;
                Part("merlon", Art.Square, Palette.StoneDark, new Vector2(x, y), new Vector2(0.22f, 0.22f), 14);
            }

            head = new GameObject("Head").transform;
            head.SetParent(transform, false);

            switch (Type)
            {
                case TowerType.Archer:
                    Part("roof", Art.Circle, Def.Roof, Vector2.zero, new Vector2(0.7f, 0.7f), 15);
                    Part("bow", Art.Circle, Palette.Hex("#C9A46A"), new Vector2(0.18f, 0f), new Vector2(0.18f, 0.62f), 16, 0f, head);
                    Part("arrow", Art.Square, Palette.Hex("#E8DCC0"), new Vector2(0.25f, 0f), new Vector2(0.5f, 0.05f), 17, 0f, head);
                    break;
                case TowerType.Catapult:
                    Part("frame", Art.Square, Def.Roof, Vector2.zero, new Vector2(0.72f, 0.5f), 15);
                    Part("arm", Art.Square, Palette.Hex("#5E3E22"), new Vector2(0.2f, 0f), new Vector2(0.75f, 0.12f), 16, 0f, head);
                    Part("bucket", Art.Circle, Palette.Hex("#6B6058"), new Vector2(0.55f, 0f), new Vector2(0.26f, 0.26f), 17, 0f, head);
                    break;
                case TowerType.Mage:
                    Part("roof", Art.Circle, Def.Roof, Vector2.zero, new Vector2(0.75f, 0.75f), 15);
                    glow = Art.Make("orbGlow", transform, Art.Glow, new Color(0.7f, 0.55f, 1f, 0.8f), Vector2.zero, Vector2.one * 1.1f, 16);
                    Part("orb", Art.Circle, Palette.Hex("#D8C8FF"), Vector2.zero, new Vector2(0.28f, 0.28f), 17);
                    break;
                case TowerType.Support:
                    auraRing = Art.Make("aura", transform, Art.Ring, new Color(0.45f, 0.65f, 1f, 0.28f), Vector2.zero, Vector2.one, 10);
                    Art.Make("auraFill", auraRing.transform, Art.Circle, new Color(0.45f, 0.65f, 1f, 0.05f), Vector2.zero, Vector2.one, 9);
                    Part("hall", Art.Square, Def.Roof, Vector2.zero, new Vector2(0.7f, 0.7f), 15);
                    Part("pole", Art.Square, Palette.Hex("#5A3A22"), new Vector2(0f, 0.1f), new Vector2(0.06f, 0.9f), 16);
                    bannerFlag = Part("flag", Art.Triangle, Palette.Gold, new Vector2(0.2f, 0.42f), new Vector2(0.32f, 0.3f), 17, -90f);
                    Part("coin", Art.Circle, Palette.Gold, new Vector2(-0.22f, -0.22f), new Vector2(0.2f, 0.2f), 17);
                    break;
            }

            BuildTowerArt();

            // Debuff and ward marks
            plagueGlow = Art.Make("plague", transform, Art.Glow, new Color(0.55f, 0.9f, 0.35f, 0.7f), Vector2.zero, Vector2.one * 1.8f, 19);
            chainMark = Art.Make("chains", transform, Art.Ring, new Color(0.5f, 1f, 0.85f, 1f), Vector2.zero, Vector2.one * 1.35f, 20);
            wardMark = Art.Make("ward", transform, Art.Ring, new Color(0.55f, 0.75f, 1f, 0.8f), Vector2.zero, Vector2.one * 1.55f, 18);
            spearMark = Art.Make("spear", transform, Art.Square, Palette.Hex("#C8C2BA"), new Vector2(0.2f, 0.3f), new Vector2(0.7f, 0.07f), 20, 35f);
            plagueGlow.enabled = chainMark.enabled = wardMark.enabled = spearMark.enabled = false;

           
            // Tier-3 ability charge clock (top-right corner)
            chargeBack = Art.Make("chargeBack", transform, Art.Circle, new Color(0f, 0f, 0f, 0.6f), new Vector2(0.62f, 0.62f), Vector2.one * 0.42f, 18);
            chargeRing = Art.Make("charge", transform, Art.Radial(0f), Palette.HeroGlow, new Vector2(0.62f, 0.62f), Vector2.one * 0.36f, 19);
            chargeBack.enabled = chargeRing.enabled = false;

            disabledMark1 = Art.Make("ko1", transform, Art.Square, Palette.Bad, Vector2.zero, new Vector2(1.1f, 0.16f), 19, 45f);
            disabledMark2 = Art.Make("ko2", transform, Art.Square, Palette.Bad, Vector2.zero, new Vector2(1.1f, 0.16f), 19, -45f);
            disabledMark1.enabled = disabledMark2.enabled = false;
        }

        public void SetSelected(bool selected)
        {
            rangeRing.enabled = selected;
            rangeRing.transform.GetChild(0).gameObject.SetActive(selected);
        }

        public void CyclePriority(int dir)
        {
            int n = 4;
            Priority = (TargetPriority)((((int)Priority + dir) % n + n) % n);
        }

        /// <summary>Upgrade rule: one branch to Tier 3, a second branch to Tier 2, the third stays locked.</summary>
        public bool CanUpgrade(int branch, out string reason)
        {
            if (Levels[branch] >= 3) { reason = "Maxed"; return false; }
            var test = new int[] { Levels[0], Levels[1], Levels[2] };
            test[branch]++;
            System.Array.Sort(test);
            if (test[2] > 3 || test[1] > 2 || test[0] > 0)
            {
                reason = "Path closed";
                return false;
            }
            reason = "";
            return true;
        }

        public int NextCost(int branch) => TowerData.UpgradeCost(Type, Levels[branch] + 1);

        public void ApplyUpgrade(int branch, int cost)
        {
            Levels[branch]++;
            Invested += cost;
            Recalculate();
            Fx.Ring(Position, Palette.Branch(branch), 0.4f, 1.4f, 0.4f);
            Fx.Sparks(Position, Palette.Branch(branch), 10, 3f, 0.5f);
            AudioManager.Play(Sfx.Upgrade);
        }

        public void AddKill() { Kills++; }

        public void ApplyRally(float duration)
        {
            rallyTimer = Mathf.Max(rallyTimer, duration);
        }

        void Recalculate()
        {
            int p = Levels[0], s = Levels[1], u = Levels[2];
            float dmgMult = 1f, rangeMult = 1f;
            float speedBonus = s >= 2 ? 0.4f : s >= 1 ? 0.2f : 0f;
            Kind = Def.Kind;
            Splash = Def.Splash;
            pierce = markOnHit = dispelOnHit = arrowStorm = meteor = overcharge = false;
            burnDps = 0f; slowMult = 1f; slowDuration = 0f; stunOnHit = 0f; chain = 0; shots = 1;
            SeesInvisible = false;

            switch (Type)
            {
                case TowerType.Archer:
                    if (p >= 1) dmgMult += 0.2f;
                    if (p >= 2) pierce = true;
                    if (p >= 3) { dmgMult += 0.3f; Kind = DamageKind.True; }
                    if (s >= 3) arrowStorm = true;
                    if (u >= 1) { rangeMult += 0.2f; SeesInvisible = true; }
                    if (u >= 2) markOnHit = true;
                    if (u >= 3) burnDps = 6f;
                    break;
                case TowerType.Catapult:
                    if (p >= 1) dmgMult += 0.25f;
                    if (p >= 2) Splash *= 1.4f;
                    if (p >= 3) stunOnHit = Balance.EarthshakerStun;
                    if (s >= 3) shots = 3;
                    if (u >= 1) { slowMult = 0.7f; slowDuration = 2f; }
                    if (u >= 2) burnDps = 8f;
                    if (u >= 3) { rangeMult += 0.3f; SeesInvisible = true; }
                    break;
                case TowerType.Support:
                    break;
                case TowerType.Mage:
                    if (p >= 1) dmgMult += 0.2f;
                    if (p >= 2) chain = 2;
                    if (p >= 3) meteor = true;
                    if (s >= 3) overcharge = true;
                    if (u >= 1) { slowMult = 0.75f; slowDuration = 2f; }
                    if (u >= 2) { rangeMult += 0.2f; SeesInvisible = true; }
                    if (u >= 3) dispelOnHit = true;
                    break;
            }

            abilityInterval = arrowStorm ? 8f : meteor ? 10f : overcharge ? 12f : 0f;
            Damage = Def.Damage * dmgMult;
            Interval = Def.Interval / (1f + speedBonus);
            Range = Def.Support ? AuraRadius : Def.Range * rangeMult;

            // Update tower artwork
            UpdateTowerArt();
        }

        /// <summary>Text lines for the HUD tower panel.</summary>
        public List<string> SpecialLines()
        {
            var lines = new List<string>();
            if (Def.Support)
            {
                lines.Add("Aura +" + Mathf.RoundToInt(BannerDamageBonus * 100f) + "% damage");
                if (BannerSpeedBonus > 0f) lines.Add("+" + Mathf.RoundToInt(BannerSpeedBonus * 100f) + "% speed");
                if (BannerRangeBonus > 0f) lines.Add("+10% range");
                lines.Add(BannerIncome + "g / " + Balance.BannerIncomeInterval.ToString("0") + "s in waves");
                if (Levels[1] >= 2) lines.Add("+30g per wave");
                if (RoyalMint) lines.Add("Kills in aura +1g");
                if (BannerSight) lines.Add("Gives sight");
                if (BannerWard) lines.Add("Wards towers");
                if (BannerInspire) lines.Add("Inspire");
                lines.Add("Earned " + GoldEarned + "g");
                return lines;
            }
            if (SeesInvisible) lines.Add("Sees invisible");
            if (Type == TowerType.Catapult) lines.Add("Splash " + Splash.ToString("0.0"));
            if (pierce) lines.Add("Pierces");
            if (Kind == DamageKind.True && Type == TowerType.Archer) lines.Add("Ignores armor");
            if (markOnHit) lines.Add("Marks targets");
            if (burnDps > 0f) lines.Add("Burns " + burnDps.ToString("0") + "/s");
            if (slowDuration > 0f) lines.Add("Slows " + Mathf.RoundToInt((1f - slowMult) * 100f) + "%");
            if (stunOnHit > 0f) lines.Add("Stuns (interrupts)");
            if (chain > 0) lines.Add("Chains x" + chain);
            if (dispelOnHit) lines.Add("Dispels");
            if (shots > 1) lines.Add(shots + " stones");
            if (arrowStorm) lines.Add("Arrow Storm");
            if (meteor) lines.Add("Meteor");
            if (overcharge) lines.Add("Overcharge");
            return lines;
        }

        /// <summary>Knock the tower out (Gorruk's axe) or freeze it (Banshee's wail).</summary>
        public bool Disable(float duration, bool freeze = false)
        {
            if (Warded) { WardBlock(); return false; }
            disabledTimer = Mathf.Max(disabledTimer, duration);
            frozen = freeze;
            if (freeze)
            {
                Fx.Burst(Position, new Color(0.6f, 0.85f, 1f, 0.9f), 0.8f, 2.2f, 0.45f);
                Fx.Sparks(Position, new Color(0.8f, 0.95f, 1f, 1f), 10, 2.5f, 0.6f);
            }
            else Fx.Burst(Position, new Color(1f, 0.3f, 0.2f, 0.8f), 0.8f, 2f, 0.4f);
            return true;
        }

        void WardBlock()
        {
            Fx.Ring(Position, new Color(0.55f, 0.75f, 1f, 0.9f), 0.5f, 1.6f, 0.35f);
        }

        /// <summary>Wolf Rider spear: -40% attack speed.</summary>
        public bool Spear(float duration)
        {
            if (Warded) { WardBlock(); return false; }
            spearTimer = Mathf.Max(spearTimer, duration);
            Fx.Sparks(Position, new Color(0.9f, 0.85f, 0.8f, 1f), 6, 2f, 0.3f);
            return true;
        }

        /// <summary>Corpse Hurler plague: half damage; spreads to a neighbour after 2s.</summary>
        public bool Plague(float duration, int hops)
        {
            if (Warded) { WardBlock(); return false; }
            if (plagueTimer <= 0f) spreadTimer = 2f;
            plagueTimer = Mathf.Max(plagueTimer, duration);
            plagueHops = Mathf.Max(plagueHops, hops);
            return true;
        }

        /// <summary>Bone Golem taunt: this tower must shoot the golem while it is in range.</summary>
        public bool Taunt(Enemy by, float duration)
        {
            if (Warded || Def.Support) return false;
            tauntTarget = by;
            tauntTimer = duration;
            return true;
        }

        /// <summary>Malgrath's Soul Chains: the tower can't act until clicked 3 times (or the time runs out).</summary>
        public bool Chain(float duration)
        {
            if (Warded) { WardBlock(); return false; }
            chainTimer = duration;
            chainHits = 3;
            return true;
        }

        /// <summary>Player clicks a chained tower: break a link.</summary>
        public void HitChain()
        {
            if (chainTimer <= 0f) return;
            chainHits--;
            Fx.Sparks(Position, new Color(0.5f, 1f, 0.85f, 1f), 8, 3f, 0.35f);
            AudioManager.Play(Sfx.Hit, 0.6f);
            if (chainHits <= 0)
            {
                chainTimer = 0f;
                Fx.Ring(Position, new Color(0.5f, 1f, 0.85f, 0.9f), 0.4f, 1.8f, 0.4f);
                AudioManager.Play(Sfx.Interrupt, 0.6f);
                if (LM != null) LM.AddPopup(Position + Vector2.up * 0.9f, "Chains broken!", Palette.Good);
            }
            else if (LM != null) LM.AddPopup(Position + Vector2.up * 0.9f, chainHits + " more", Palette.Undead);
        }

        /// <summary>Bannerhall: Merchant Guild pays out when a wave starts.</summary>
        public void OnWaveStarted()
        {
            if (!Def.Support || Levels[1] < 2 || LM == null) return;
            PayOut(30);
        }

        void PayOut(int gold)
        {
            GoldEarned += gold;
            LM.AddGold(gold);
            LM.AddPopup(Position + Vector2.up * 0.8f, "+" + gold, Palette.Gold);
            var lm = LM;
            FlyToHud.Spawn(Position, Palette.Gold, Palette.Hex("#A87A12"), 0.32f, () => lm.GoldIconGui, () => { AudioManager.Play(Sfx.Coin, 0.3f); });
        }

        /// <summary>Recompute aura buffs from Bannerhalls and the wizard's Arcane Ward (best of each, no stacking).</summary>
        void ReadAuras()
        {
            auraDmg = auraSpeed = auraRange = 0f;
            auraSight = false;
            bool ward = false;
            if (!Def.Support)
            {
                foreach (var b in LM.Towers)
                {
                    if (b == null || b == this || !b.Def.Support) continue;
                    if ((b.Position - Position).sqrMagnitude > b.AuraRadius * b.AuraRadius) continue;
                    auraDmg = Mathf.Max(auraDmg, b.BannerDamageBonus);
                    auraSpeed = Mathf.Max(auraSpeed, b.BannerSpeedBonus);
                    auraRange = Mathf.Max(auraRange, b.BannerRangeBonus);
                    auraSight |= b.BannerSight;
                    ward |= b.BannerWard;
                }
                var h = LM.HeroUnit;
                if (h != null)
                {
                    auraDmg = Mathf.Max(auraDmg, h.WardDamageMult(Position) - 1f);
                    auraSpeed = Mathf.Max(auraSpeed, h.WardSpeedMult(Position) - 1f);
                }
            }
            if (ward && !Warded)
            {
                // Warding Sigil cleanses on entry.
                spearTimer = plagueTimer = tauntTimer = chainTimer = 0f;
                if (!frozen) disabledTimer = 0f;
            }
            Warded = ward;
        }

        void UpdateDebuffs(float dt)
        {
            if (spearTimer > 0f) spearTimer -= dt;
            if (tauntTimer > 0f) tauntTimer -= dt;
            if (inspiredTimer > 0f) inspiredTimer -= dt;
            if (chainTimer > 0f)
            {
                chainTimer -= dt;
                if (chainTimer <= 0f) chainHits = 0;
            }
            if (plagueTimer > 0f)
            {
                plagueTimer -= dt;
                if (plagueHops > 0)
                {
                    spreadTimer -= dt;
                    if (spreadTimer <= 0f)
                    {
                        Tower next = null;
                        float best = Balance.PlagueSpreadRadius * Balance.PlagueSpreadRadius;
                        foreach (var o in LM.Towers)
                        {
                            if (o == null || o == this || o.Plagued || o.Warded) continue;
                            float d = (o.Position - Position).sqrMagnitude;
                            if (d < best) { best = d; next = o; }
                        }
                        if (next != null)
                        {
                            Fx.Line(Position, next.Position, new Color(0.55f, 0.9f, 0.35f, 0.8f), 0.12f, 0.35f);
                            next.Plague(Balance.PlagueDuration, plagueHops - 1);
                            LM.AddPopup(next.Position + Vector2.up * 0.9f, "The plague spreads!", Palette.Undead);
                        }
                        plagueHops = 0;
                    }
                }
            }

            plagueGlow.enabled = Plagued;
            if (plagueGlow.enabled) plagueGlow.color = new Color(0.55f, 0.9f, 0.35f, 0.35f + 0.25f * Mathf.Sin(t * 6f));
            chainMark.enabled = Chained;
            if (chainMark.enabled) chainMark.transform.localRotation = Quaternion.Euler(0f, 0f, t * 90f);
            wardMark.enabled = Warded;
            if (wardMark.enabled) wardMark.color = new Color(0.55f, 0.75f, 1f, 0.35f + 0.2f * Mathf.Sin(t * 3f));
            spearMark.enabled = Speared;
            debuffFx -= dt;
            if (debuffFx <= 0f && Taunted)
            {
                debuffFx = 0.25f;
                Fx.Line(Position, tauntTarget.Position, new Color(1f, 0.3f, 0.2f, 0.45f), 0.05f, 0.26f, 30);
            }
        }

        void UpdateSupport(float dt)
        {
            if (auraRing != null)
            {
                auraRing.transform.localScale = Vector3.one * AuraRadius * 2f;
                auraRing.color = new Color(0.45f, 0.65f, 1f, 0.2f + 0.08f * Mathf.Sin(t * 2f));
            }
            if (bannerFlag != null) bannerFlag.transform.localScale = new Vector3(0.32f * (0.85f + 0.15f * Mathf.Sin(t * 5f)), 0.3f, 1f);
            if (LM.WaveActive)
            {
                incomeTimer += dt;
                if (incomeTimer >= Balance.BannerIncomeInterval)
                {
                    incomeTimer = 0f;
                    // Balance: Bannerhalls past the second share the treasury (total income caps at two halls' worth).
                    int halls = 0;
                    foreach (var o in LM.Towers) if (o != null && o.Def.Support) halls++;
                    float share = halls <= 2 ? 1f : 2f / halls;
                    PayOut(Mathf.Max(1, Mathf.RoundToInt(BannerIncome * share)));
                }
            }
            if (BannerInspire)
            {
                inspireTimer -= dt;
                if (inspireTimer <= 0f && LM.Enemies.Count > 0)
                {
                    inspireTimer = 15f;
                    Fx.Ring(Position, Palette.HeroGlow, 0.5f, AuraRadius, 0.6f);
                    AudioManager.Play(Sfx.Horn, 0.35f);
                    foreach (var o in LM.Towers)
                        if (o != null && o != this && !o.Def.Support && (o.Position - Position).sqrMagnitude <= AuraRadius * AuraRadius)
                            o.inspiredTimer = 4f;
                }
            }
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f || LM == null) return;
            t += dt;

            // Pop-in after the Warden's hammer strike (overshoot, then settle).
            if (popTimer < PopTime)
            {
                popTimer = Mathf.Min(PopTime, popTimer + dt);
                float k = popTimer / PopTime;
                float sc = 1f + 2.2f * Mathf.Pow(k - 1f, 3f) + 1.2f * Mathf.Pow(k - 1f, 2f);
                transform.localScale = Vector3.one * Mathf.Max(0.05f, sc);
            }

            bool wasDisabled = disabledTimer > 0f;
            if (disabledTimer > 0f) disabledTimer -= dt;
            bool disabled = disabledTimer > 0f;
            if (!disabled) frozen = false;
            disabledMark1.enabled = disabledMark2.enabled = disabled && !frozen;
            if (disabled || wasDisabled) ApplyTint(disabled ? (frozen ? new Color(0.6f, 0.85f, 1.25f, 1f) : new Color(0.45f, 0.45f, 0.45f, 1f)) : Color.white);

            InAshStorm = LM.InAshStorm(Position);
            ReadAuras();
            UpdateDebuffs(dt);
            disabled = Disabled;
            if (rangeRing.enabled) rangeRing.transform.localScale = Vector3.one * EffectiveRange * 2f;
            if (Def.Support)
            {
                chargeBack.enabled = chargeRing.enabled = false;
                if (!disabled) UpdateSupport(dt);
                return;
            }

            chargeBack.enabled = chargeRing.enabled = HasAbility && !disabled;
            if (chargeRing.enabled)
            {
                chargeRing.sprite = Art.Radial(AbilityCharge);
                chargeRing.color = AbilityCharge >= 0.99f ? Color.Lerp(Palette.HeroGlow, Color.white, 0.5f + 0.5f * Mathf.Sin(t * 10f)) : Palette.HeroGlow;
            }
            if (disabled) return;

            SlowedByDrummer = LM.IsTowerSlowed(Position);
            slowRing.enabled = SlowedByDrummer;
            if (SlowedByDrummer) slowRing.transform.localScale = Vector3.one * (1.45f + 0.08f * Mathf.Sin(t * 10f));

            float rate = SlowedByDrummer ? Balance.DrummerTowerSlow : 1f;
            rate *= 1f + auraSpeed;
            if (Speared) rate *= Balance.SpearSpeedMult;
            if (Inspired && overchargeTimer <= 0f) rate *= 2f;   // Inspire and Overcharge don't stack
            if (overchargeTimer > 0f) { overchargeTimer -= dt; rate *= 2f; }
            if (rallyTimer > 0f) { rallyTimer -= dt; rate *= 1.3f; }
            rallyGlow.enabled = rallyTimer > 0f;
            if (glow != null) glow.transform.localScale = Vector3.one * ((Overcharged ? 1.6f : 1.1f) + 0.1f * Mathf.Sin(t * 5f));

            cooldown -= dt * rate;
            Enemy target = FindTarget(EffectiveRange);
            if (target != null)
            {
                Aim(target.Position);
                if (cooldown <= 0f)
                {
                    Fire(target);
                    cooldown = Interval;
                }
            }
            else cooldown = Mathf.Max(cooldown, 0f);

            if (HasAbility)
            {
                if (abilityTimer > 0f) abilityTimer -= dt * rate;
                if (abilityTimer <= 0f && target != null)
                {
                    Fx.Ring(Position, Palette.HeroGlow, 0.3f, 1.4f, 0.35f);
                    if (arrowStorm) ArrowStorm();
                    else if (meteor) Meteor(target);
                    else if (overcharge)
                    {
                        overchargeTimer = 4f;
                        Fx.Ring(Position, Palette.Magic, 0.5f, 1.6f, 0.5f);
                        AudioManager.Play(Sfx.Zap, 0.8f, 0.2f);
                    }
                    abilityTimer = abilityInterval;
                }
            }
        }

        void ApplyTint(Color mul)
        {
            for (int i = 0; i < tint.Count; i++)
            {
                Color c = tintBase[i];
                tint[i].color = new Color(c.r * mul.r, c.g * mul.g, c.b * mul.b, c.a);
            }
        }

        bool CanTarget(Enemy e, float r2)
        {
            if (e == null || !e.Targetable) return false;
            if (e.IsHidden && !SeesInvisible && !auraSight) return false;
            return (e.Position - Position).sqrMagnitude <= r2;
        }

        Enemy FindTarget(float range)
        {
            Enemy best = null;
            float bestScore = float.MinValue;
            float r2 = range * range;
            // Bone Golem taunt: shoot the golem while it's in range.
            if (Taunted && CanTarget(tauntTarget, r2)) return tauntTarget;
            foreach (var e in LM.Enemies)
            {
                if (!CanTarget(e, r2)) continue;
                float score;
                switch (Priority)
                {
                    case TargetPriority.Last: score = -e.Distance; break;
                    case TargetPriority.Strong: score = e.Hp + (e.IsBoss ? 100000f : 0f); break;
                    case TargetPriority.Close: score = -(e.Position - Position).sqrMagnitude; break;
                    default: score = e.Distance; break;
                }
                if (score > bestScore) { bestScore = score; best = e; }
            }
            return best;
        }

        List<Enemy> TargetsInRange(float range)
        {
            var list = new List<Enemy>();
            float r2 = range * range;
            foreach (var e in LM.Enemies)
                if (CanTarget(e, r2)) list.Add(e);
            return list;
        }

        void Aim(Vector2 at)
        {
            Vector2 d = at - Position;
            if (d.sqrMagnitude > 0.001f) head.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
        }

        void Fire(Enemy target)
        {
            Vector3 from = transform.position + new Vector3(0f, 0.2f, 0f);
            switch (Type)
            {
                case TowerType.Archer:
                    ShootArrow(from, target, Damage);
                    AudioManager.Play(Sfx.Arrow, 0.35f, 0.15f);
                    break;
                case TowerType.Catapult:
                    for (int i = 0; i < shots; i++)
                    {
                        Vector2 aim = target.Position + (i == 0 ? Vector2.zero : Random.insideUnitCircle * 1.1f);
                        LobStone(from, aim, 1.0f + i * 0.12f, i == 0);
                    }
                    AudioManager.Play(Sfx.Catapult, 0.5f);
                    break;
                case TowerType.Mage:
                    ShootBolt(from, target);
                    AudioManager.Play(Sfx.Zap, 0.3f, 0.15f);
                    break;
            }
        }

        void ShootArrow(Vector3 from, Enemy target, float dmg)
        {
            var kind = Kind;
            Projectile.Homing(from, target, 16f, Art.Square, Palette.Hex("#E8DCC0"), new Vector2(0.42f, 0.07f), e =>
            {
                Hit(e, dmg, kind);
                if (pierce && LM != null)
                {
                    var second = LM.ClosestEnemy(e.Position, 1.6f, e);
                    if (second != null)
                    {
                        Fx.Line(e.Position, second.Position, new Color(1f, 0.95f, 0.8f, 0.6f), 0.06f, 0.15f);
                        Hit(second, dmg * 0.75f, kind);
                    }
                }
            });
        }

        void LobStone(Vector3 from, Vector2 aim, float flightTime, bool primary)
        {
            // Siege Engine: the extra stones hit for 60% and never stun (no stun-lock from one catapult).
            float dmg = Damage * (primary ? 1f : 0.6f), radius = Splash;
            var kind = Kind;
            Projectile.Lob(from, aim, flightTime, 2.2f, Art.Circle, Palette.Hex("#8A8078"), new Vector2(0.38f, 0.38f), 0f, land =>
            {
                Fx.Burst(land, new Color(0.75f, 0.6f, 0.45f, 0.8f), radius * 0.6f, radius * 2.2f, 0.35f);
                Fx.Ring(land, new Color(1f, 0.85f, 0.6f, 0.6f), 0.2f, radius, 0.3f);
                if (burnDps > 0f) Fx.Burst(land, new Color(1f, 0.5f, 0.1f, 0.6f), radius, radius * 1.8f, 0.6f);
                AudioManager.Play(Sfx.Impact, 0.4f);
                if (LM == null) return;
                // Splash hits everything, including invisible Goblin Sneaks.
                foreach (var e in LM.EnemiesInRadius(land, radius))
                    Hit(e, dmg, kind, primary);
            });
        }

        void ShootBolt(Vector3 from, Enemy target)
        {
            float dmg = Damage;
            Projectile.Homing(from, target, 11f, Art.Glow, new Color(0.75f, 0.6f, 1f, 1f), new Vector2(0.5f, 0.5f), e =>
            {
                Fx.Burst(e.Position, new Color(0.75f, 0.6f, 1f, 0.9f), 0.4f, 1.1f, 0.25f);
                var hitSoFar = new List<Enemy> { e };
                Vector2 lastPos = e.Position;
                Hit(e, dmg, DamageKind.Magic);
                if (chain > 0 && LM != null)
                {
                    for (int i = 0; i < chain; i++)
                    {
                        Enemy next = null;
                        float best = 2.5f * 2.5f;
                        foreach (var c in LM.Enemies)
                        {
                            if (c == null || !c.Alive || hitSoFar.Contains(c)) continue;
                            if (c.IsHidden && !SeesInvisible && !auraSight) continue;
                            float d2 = (c.Position - lastPos).sqrMagnitude;
                            if (d2 < best) { best = d2; next = c; }
                        }
                        if (next == null) break;
                        Fx.Line(lastPos, next.Position, new Color(0.8f, 0.7f, 1f, 0.9f), 0.08f, 0.2f);
                        hitSoFar.Add(next);
                        lastPos = next.Position;
                        Hit(next, dmg * 0.6f, DamageKind.Magic);
                    }
                }
            });
        }

        void ArrowStorm()
        {
            var inRange = TargetsInRange(EffectiveRange);
            if (inRange.Count == 0) return;
            AudioManager.Play(Sfx.Arrow, 0.6f, 0.2f);
            Vector3 from = transform.position + new Vector3(0f, 0.2f, 0f);
            for (int i = 0; i < 6; i++)
                ShootArrow(from, inRange[Random.Range(0, inRange.Count)], Damage * 0.7f);
        }

        void Meteor(Enemy target)
        {
            Vector2 aim = target.Position;
            Vector3 from = new Vector3(aim.x - 3f, aim.y + 6f, 0f);
            Fx.Ring(aim, new Color(1f, 0.4f, 0.2f, 0.7f), 1.8f, 0.4f, 0.8f);
            AudioManager.Play(Sfx.Dragonfire, 0.5f);
            Projectile.Lob(from, aim, 0.8f, 0.5f, Art.Glow, new Color(1f, 0.55f, 0.2f, 1f), new Vector2(1.1f, 1.1f), 0f, land =>
            {
                Fx.Burst(land, new Color(1f, 0.6f, 0.2f, 0.9f), 1f, 4.2f, 0.5f);
                Fx.Ring(land, new Color(1f, 0.85f, 0.5f, 0.8f), 0.3f, 1.8f, 0.4f);
                AudioManager.Play(Sfx.Impact, 0.8f);
                if (LM == null) return;
                if (LM.CamCtl != null) LM.CamCtl.Shake(0.2f, 0.15f);
                foreach (var e in LM.EnemiesInRadius(land, 1.8f))
                    Hit(e, 150f, DamageKind.Magic);
            });
        }

        void Hit(Enemy e, float dmg, DamageKind kind, bool canStun = true)
        {
            if (e == null || !e.Alive) return;
            // Counter system + Bannerhall / Arcane Ward aura + plague.
            dmg *= TowerData.CounterMult(Def, e.Class) * (1f + auraDmg) * (Plagued ? Balance.PlagueDamageMult : 1f);
            if (markOnHit) e.ApplyMark(4f);
            if (dispelOnHit) e.Dispel(3f);
            e.TakeDamage(dmg, kind, this);
            if (!e.Alive) return;
            if (slowDuration > 0f) e.ApplySlow(slowMult, slowDuration);
            if (burnDps > 0f) e.ApplyBurn(burnDps, 3f);
            if (stunOnHit > 0f && canStun) e.Stun(stunOnHit);
        }
    }
}