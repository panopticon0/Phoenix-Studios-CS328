using UnityEngine;

namespace LastBastion
{
    /// <summary>
    /// In-level HUD (beta). The HUD mechanic is a Bloons-style command layout:
    ///  - a shop sidebar on the right: drag a tower (or Dragonfire) onto the map, or click it then click the map;
    ///  - a contextual upgrade panel that docks on the side of the screen away from the selected tower,
    ///    with three upgrade paths, targeting priority and sell;
    ///  - The hero's card with a radial Shield Slam clock, level/XP and hero points, and his skill-tree panel;
    ///  - the wave box (scout preview + Start / Call Early), boss bar with wind-up warnings,
    ///    compact advisor toasts at the bottom, tutorial objectives, world labels and popups.
    /// </summary>
    public class HUD : MonoBehaviour
    {
        const float ShopW = 248f;
        const float PanelW = 372f;
        const float HeroCardX = 16f, HeroCardY = 72f, HeroCardW = 500f, HeroCardH = 180f;
        const float MinCardW = 300f, MinCardH = 76f;
        // Hero card can be minimized to a compact strip (portrait, health, ability). Remembered between runs.
        bool heroMin;
        float CardW => heroMin ? MinCardW : HeroCardW;
        float CardH => heroMin ? MinCardH : HeroCardH;
        float rowStart = 16f;   // where the bottom row (objectives, toasts, level-up) begins

        LevelManager lm;
        Rect archerCard, waveButton, slamButton, powerCard, heroPortrait, reinforceCard;
        string tipTitle, tipBody;
        Rect tipAnchor;
        bool tipLeft;
        // Steadier UI: tooltips wait a moment before appearing, the upgrade panel keeps the side it opened
        // on (it no longer flips while the hero walks across the screen), and the off-screen hero arrow
        // has some hysteresis so it doesn't flicker at the edge.
        string shownTip;
        float tipSince;
        object dockFor;
        bool dockLeft;
        bool heroOffscreen;
        const float TipDelay = 0.3f;

        void Awake()
        {
            lm = GetComponent<LevelManager>();
            heroMin = PlayerPrefs.GetInt("LB_heroCardMin", 0) == 1;
        }

        void OnGUI()
        {
            if (lm == null || lm.Cam == null || lm.HeroUnit == null || lm.Level == null) return;
            UI.Begin();
            UI.FrameStart();
            float W = UI.W, H = UI.H;
            bool playing = lm.State == GameState.Playing;
            tipTitle = null;

            DrawWorldLabels(W, H);
            DrawPopups();

            bool prev = GUI.enabled;
            GUI.enabled = playing;
            DrawTopBar(W);

            // Bloons-style: when the upgrade/hero panel docks on the right it REPLACES the shop.
            // (Drawing the shop underneath let its drag-cards grab clicks meant for the BUY buttons.)
            object sel = lm.SelectedTower != null ? (object)lm.SelectedTower : lm.HeroSelected ? (object)lm.HeroUnit : null;
            if (sel != dockFor)
            {
                // Pick the side once, when the selection changes, and keep it.
                dockFor = sel;
                if (sel != null)
                {
                    Vector2 wp = lm.SelectedTower != null ? lm.SelectedTower.Position : (lm.HeroUnit.Dead ? lm.HeroUnit.RespawnPoint : lm.HeroUnit.Position);
                    dockLeft = G(wp).x > (W - ShopW) * 0.5f;
                }
            }
            bool panelOpen = sel != null;
            bool panelOverShop = panelOpen && !dockLeft, leftDock = panelOpen && dockLeft;
            if (!panelOverShop) DrawShop(W, H);
            else { archerCard = new Rect(0, 0, 0, 0); powerCard = new Rect(0, 0, 0, 0); reinforceCard = new Rect(0, 0, 0, 0); }
            DrawWaveBox(W, H);
            DrawHeroCard(H);
            DrawBossBar(W);
            if (lm.SelectedTower != null) DrawTowerPanel(W, H);
            else if (lm.HeroSelected) DrawHeroPanel(W, H);
            // Fixed bottom layout: nothing here reflows when panels, toasts or level-ups come and go.
            // The centre zone sits between where the left and right panels dock, so nothing overlaps.
            rowStart = 16f;
            float zoneL = 16f + PanelW + 16f, zoneR = W - PanelW - 32f;
            if (zoneR - zoneL < 520f) { zoneL = 16f; zoneR = W - ShopW - 24f; }
            bool tutCard = lm.Tutorial != null && lm.Tutorial.Ready;
            DrawObjectives(zoneL, zoneR, H);
            if (!leftDock) DrawLevelUpPanel(16f, W, H);
            DrawToasts(zoneL, zoneR, H, tutCard);
            if (!tutCard) DrawHint(zoneL, zoneR, H);
            DrawTutorialPointer();
            if (tipTitle != null)
            {
                if (tipTitle != shownTip) { shownTip = tipTitle; tipSince = Time.unscaledTime; }
                if (Time.unscaledTime - tipSince >= TipDelay) UI.Tooltip(tipAnchor, tipTitle, tipBody, tipLeft);
            }
            else shownTip = null;
            GUI.enabled = prev;

            if (lm.State == GameState.Paused) DrawPause(W, H);
            else if (lm.State == GameState.Victory || lm.State == GameState.Defeat) DrawEnd(W, H);

            UI.FrameEnd();
        }

        // ================================================================== World overlays

        Vector2 G(Vector3 world) => UI.WorldToGUI(lm.Cam, world);

        void WorldLabel(Vector3 world, string text, Color color, int size = 20, float yOff = 0f)
        {
            Vector2 g = G(world);
            var st = UI.S(size, TextAnchor.MiddleCenter, FontStyle.Bold, color);
            float w = Mathf.Min(UI.W - 16f, Mathf.Max(80f, UI.TextWidth(text, st) + 28f));
            // Keep labels on screen (below the top bar) instead of sliding off the edge.
            float x = Mathf.Clamp(g.x - w * 0.5f, 8f, UI.W - w - 8f);
            float y = Mathf.Clamp(g.y - 16f + yOff, 70f, UI.H - size - 20f);
            Rect r = new Rect(x, y, w, size + 12f);
            UI.Rounded(r, new Color(0f, 0f, 0f, 0.6f), 10f);
            UI.Label(r, text, st);
        }

        void DrawWorldLabels(float W, float H)
        {
            // Ember Vent countdown
            foreach (var v in lm.Vents)
            {
                if (v == null || v.Current == EmberVent.Phase.Dormant) continue;
                bool warn = v.Current == EmberVent.Phase.Warning;
                WorldLabel(v.Position + Vector2.up * (EmberVent.Radius + 0.6f), warn ? "ERUPTING IN " + Mathf.CeilToInt(v.TimeLeft) : "ERUPTING!", warn ? Palette.Gold : Palette.Ember, 20);
            }

            // Rockslide cliff
            if (lm.Cliff != null)
            {
                var c = lm.Cliff;
                if (c.Ready) WorldLabel(c.Position + Vector2.down * 1.9f, c.DisplayName.ToUpper() + " READY: click or R", Palette.HeroGlow, 18);
                else if (c.Current == Rockslide.Phase.Recharging) WorldLabel(c.Position + Vector2.down * 1.9f, c.DisplayName + " recharging " + Mathf.CeilToInt(c.RechargeLeft) + "s", Palette.Dim, 16);
            }

            // Ash Storm
            if (lm.Storm != null && lm.Storm.Active)
                WorldLabel(lm.Storm.Center + Vector2.up * (AshStorm.Radius * 0.6f), lm.Storm.DisplayName.ToUpper() + ": towers inside -40% range", Palette.Muted, 18);

            // Siege of the Bastion hazards
            if (lm.Portcullis != null)
            {
                var pc = lm.Portcullis;
                if (pc.Ready) WorldLabel(pc.Position + Vector2.down * 2.4f, "PORTCULLIS READY: click or G", Palette.HeroGlow, 16);
                else if (pc.Current == Portcullis.Phase.Down) WorldLabel(pc.Position + Vector2.down * 2.4f, "HOLDING " + Mathf.CeilToInt(pc.DownLeft) + "s  ·  " + Mathf.RoundToInt(pc.HpFrac * 100f) + "%", Palette.Gold, 16);
            }
            if (lm.Barrage != null && lm.Barrage.Incoming > 0)
            {
                foreach (var pt in lm.Barrage.TargetPoints)
                    WorldLabel(pt + Vector2.up * (Balance.BarrageRadius + 0.5f), "INCOMING!", Palette.Bad, 16);
            }
            if (lm.Spire != null && lm.Spire.Aiming)
                WorldLabel(lm.Spire.Position + Vector2.up * 2f, lm.Spire.AimingAtHero ? "SPIRE TARGETING " + lm.HeroUnit.Name.ToUpper() + "!" : "STORM SPIRE: striking the strongest", lm.Spire.AimingAtHero ? Palette.Bad : Palette.Frost, 16);
            foreach (var tw in lm.Towers)
            {
                if (tw == null || !tw.Chained) continue;
                WorldLabel(tw.Position + Vector2.up * 1.1f, "CHAINED: click x" + tw.ChainHitsLeft, Palette.Undead, 15);
            }

            // Boss wind-up: STUN NOW cue
            if (lm.Boss != null && lm.Boss.Alive && lm.Boss.WindingUp)
            {
                bool flash = Mathf.Repeat(Time.unscaledTime * 4f, 1f) < 0.5f;
                WorldLabel(lm.Boss.Position + Vector2.up * (lm.Boss.Def.Radius + 1.1f), lm.Boss.WindUpName + ": STUN TO INTERRUPT!", flash ? Palette.Interrupt : Palette.Parchment, 20);
            }

            // Hero nameplate, respawn countdown, and off-screen arrow
            var h = lm.HeroUnit;
            if (h.Dead)
            {
                WorldLabel(h.RespawnPoint + Vector2.up * 1.3f, h.Name + " returns in " + Mathf.CeilToInt(h.RespawnLeft) + "s", Palette.HeroGlow, 18);
            }
            else
            {
                string plate = h.Name.ToUpper() + "  Lv " + h.Level + (h.Points > 0 ? "  <color=#7FC36A>+" + h.Points + "</color>" : "");
                WorldLabel(h.Position + Vector2.up * 1.25f, plate, Palette.HeroGlow, 16);
                Vector2 g = G(h.Position);
                float margin = heroOffscreen ? 90f : 60f;
                bool off = g.x < margin || g.x > W - margin || g.y < 70f + (heroOffscreen ? 30f : 0f) || g.y > H - margin;
                heroOffscreen = off;
                if (off)
                {
                    Vector2 c = new Vector2(W * 0.5f, H * 0.5f);
                    Vector2 d = (g - c).normalized;
                    float sx = d.x != 0f ? ((d.x > 0 ? W - ShopW - 50f : 50f) - c.x) / d.x : float.MaxValue;
                    float sy = d.y != 0f ? ((d.y > 0 ? H - 50f : 100f) - c.y) / d.y : float.MaxValue;
                    Vector2 edge = c + d * Mathf.Min(Mathf.Abs(sx), Mathf.Abs(sy));
                    Rect r = new Rect(edge.x - 30f, edge.y - 30f, 60f, 60f);
                    UI.Disc(r, h.Def.Body);
                    UI.Circle(r, h.Def.Glow, 4f);
                    UI.Label(r, h.Name.Substring(0, 1), UI.S(26, TextAnchor.MiddleCenter, FontStyle.Bold, h.Def.Glow));
                    Vector2 tip = edge + d * 40f;
                    UI.Disc(new Rect(tip.x - 9f, tip.y - 9f, 18f, 18f), Palette.HeroGlow);
                    if (GUI.Button(r, GUIContent.none, GUIStyle.none)) { lm.CamCtl.Focus(h.Position); lm.SelectHero(); }
                    UI.Block(r);
                }
            }

            // Placement helper near the cursor
            if (lm.Placing && !UI.PointerOverUI)
            {
                Vector2 m = UI.MouseGui;
                string text = lm.PlacingPower ? "Dragonfire: drop on enemies" : lm.PlacingReinforce ? "Reinforcements: drop on a road" : TowerData.Get(lm.PlacingType).Name + "  " + TowerData.Get(lm.PlacingType).Cost + "g";
                if (!lm.PlacementValid && !string.IsNullOrEmpty(lm.PlacementReason)) text = lm.PlacementReason;
                Color col = lm.PlacementValid ? Palette.Parchment : Palette.Bad;
                float w = text.Length * 11f + 30f;
                Rect r = new Rect(m.x + 26f, m.y + 18f, w, 34f);
                UI.Rounded(r, new Color(0f, 0f, 0f, 0.7f), 8f);
                UI.Label(r, text, UI.S(19, TextAnchor.MiddleCenter, FontStyle.Bold, col));
            }
        }

        void DrawPopups()
        {
            foreach (var p in lm.Popups)
            {
                Vector2 g = G(p.World);
                float a = 1f - Mathf.Clamp01((p.Age - 0.8f) / 0.6f);
                var st = UI.S(22, TextAnchor.MiddleCenter, FontStyle.Bold, Color.white);
                float w = Mathf.Min(UI.W - 16f, UI.TextWidth(p.Text, st) + 20f);
                float x = Mathf.Clamp(g.x - w * 0.5f, 8f, UI.W - w - 8f);
                float y = Mathf.Clamp(g.y - 16f, 70f, UI.H - 48f);
                Rect r = new Rect(x, y, w, 32f);
                Color prevC = GUI.color;
                GUI.color = new Color(0f, 0f, 0f, 0.7f * a);
                GUI.Label(new Rect(r.x + 2f, r.y + 2f, r.width, r.height), p.Text, st);
                GUI.color = new Color(p.Color.r, p.Color.g, p.Color.b, a);
                GUI.Label(r, p.Text, st);
                GUI.color = prevC;
            }
        }

        // ================================================================== Top bar

        void DrawTopBar(float W)
        {
            Rect bar = UI.Block(new Rect(0f, 0f, W, 64f));
            UI.Fill(bar, new Color(0.07f, 0.055f, 0.045f, 0.94f));
            UI.Fill(new Rect(0f, 62f, W, 2f), Palette.PanelBorder);

            float x = 24f;
            float pulse = lm.GoldPulse;
            Rect coin = new Rect(x - 3f * pulse, 17f - 3f * pulse, 30f + 6f * pulse, 30f + 6f * pulse);
            UI.Disc(coin, Palette.Gold);
            UI.Circle(new Rect(x + 6f, 23f, 18f, 18f), Palette.EmberDeep, 2f);
            if (Event.current.type == EventType.Repaint) lm.GoldIconGui = new Vector2(x + 15f, 32f);
            UI.Label(new Rect(x + 42f, 0f, 150f, 64f), lm.Gold.ToString(), UI.S(30 + Mathf.RoundToInt(4f * pulse), TextAnchor.MiddleLeft, FontStyle.Bold, Palette.Gold));
            x += 180f;

            UI.Disc(new Rect(x, 17f, 30f, 30f), Palette.Bad);
            UI.Label(new Rect(x + 42f, 0f, 160f, 64f), lm.Lives + " / " + lm.MaxLives, UI.S(30, TextAnchor.MiddleLeft, FontStyle.Bold, Palette.Parchment));
            x += 190f;

            UI.Label(new Rect(x, 0f, 260f, 64f), "Wave " + lm.WaveNumber + " / " + lm.WaveCount, UI.S(30, TextAnchor.MiddleLeft, FontStyle.Bold, Palette.Parchment));

            UI.Label(new Rect(W * 0.5f - 300f, 0f, 600f, 64f), lm.Level.Name.ToUpper() + "   <color=#A89A86><size=20>" + GameSession.CurrentDifficulty + "</size></color>", UI.S(28, TextAnchor.MiddleCenter, FontStyle.Bold, Palette.Ember));

            bool prev = GUI.enabled;
            GUI.enabled = true;
            if (UI.Button(new Rect(W - 436f, 10f, 120f, 44f), AudioManager.Muted ? "Sound: Off" : "Sound: On", BtnKind.Ghost, 18))
                AudioManager.Muted = !AudioManager.Muted;
            GUI.enabled = prev;
            if (UI.Button(new Rect(W - 304f, 10f, 140f, 44f), lm.FastForward ? "Speed 2x [F]" : "Speed 1x [F]", lm.FastForward ? BtnKind.Accent : BtnKind.Normal, 19))
                lm.ToggleSpeed();
            if (UI.Button(new Rect(W - 152f, 10f, 128f, 44f), "Pause [Esc]", BtnKind.Normal, 19))
                lm.Pause();
        }

        // ================================================================== Shop sidebar (drag to build)

        void DrawShop(float W, float H)
        {
            Rect side = UI.Block(new Rect(W - ShopW - 8f, 72f, ShopW, H - 72f - 216f));
            UI.Panel(side);
            float x = side.x + 10f, w = side.width - 20f, y = side.y + 10f;
            UI.Label(new Rect(x, y, w, 26f), "TOWERS  <color=#A89A86><size=15>drag onto the map</size></color>", UI.S(19, TextAnchor.MiddleLeft, FontStyle.Bold, Palette.Ember));
            y += 32f;

            for (int i = 0; i < TowerData.BuildOrder.Length; i++)
            {
                var type = TowerData.BuildOrder[i];
                var def = TowerData.Get(type);
                Rect r = new Rect(x, y, w, 84f);
                if (i == 0) archerCard = r;
                bool afford = lm.Gold >= def.Cost;
                bool active = lm.Placing && !lm.PlacingPower && !lm.PlacingReinforce && lm.PlacingType == type;
                bool hover = r.Contains(Event.current.mousePosition);
                UI.Rounded(r, active ? new Color(0.35f, 0.22f, 0.12f, 1f) : hover ? new Color(1f, 1f, 1f, 0.08f) : new Color(1f, 1f, 1f, 0.03f), 10f);
                UI.Outline(r, active ? Palette.Ember : hover ? Palette.Muted : Palette.PanelBorder, active ? 3f : 2f, 10f);
                TowerIcon(new Rect(r.x + 8f, r.y + 10f, 64f, 64f), def, afford, type);
                int key = i < 3 ? i + 1 : 5;
                UI.Label(new Rect(r.x + 80f, r.y + 6f, r.width - 84f, 26f), def.Name, UI.S(19, TextAnchor.MiddleLeft, FontStyle.Bold, afford ? Palette.Parchment : Palette.Dim));
                UI.Label(new Rect(r.x + 80f, r.y + 30f, r.width - 84f, 24f), def.Cost + " gold  <color=#A89A86><size=14>[" + key + "]</size></color>", UI.S(18, TextAnchor.MiddleLeft, FontStyle.Bold, afford ? Palette.Gold : Palette.Bad));
                UI.Label(new Rect(r.x + 80f, r.y + 54f, r.width - 84f, 24f), def.Support ? "Buffs towers + gold" : "Strong: " + ClassList(def.StrongVs), UI.S(14, TextAnchor.MiddleLeft, FontStyle.Normal, Palette.Dim));
                HandleCardPress(r, () => lm.BeginPlacement(type, true));
                if (hover && !lm.Placing)
                {
                    tipTitle = def.Name + "  (" + def.Cost + "g)";
                    tipBody = def.Blurb + "\n" + (def.Support
                        ? "Aura " + def.Range.ToString("0.0") + " units  ·  +" + Balance.BannerIncome + " gold every " + Balance.BannerIncomeInterval.ToString("0") + "s during waves"
                        : "Damage " + def.Damage + "  ·  Range " + def.Range + "  ·  " + (1f / def.Interval).ToString("0.0") + "/s\n" + TowerData.CounterText(def) + " (1.5x" + (def.WeakVs.Length > 0 ? " / 0.6x" : "") + ")");
                    tipAnchor = r;
                    tipLeft = true;
                }
                y += 90f;
            }

            // Power-ups
            y += 4f;
            UI.Label(new Rect(x, y, w, 24f), "POWER-UPS", UI.S(18, TextAnchor.MiddleLeft, FontStyle.Bold, Palette.Shard));
            y += 26f;
            Rect p = new Rect(x, y, w, 80f);
            powerCard = p;
            if (Event.current.type == EventType.Repaint) lm.PowerIconGui = new Vector2(p.x + 42f, p.center.y);
            bool hasCharge = lm.PowerCharges > 0;
            bool pActive = lm.Placing && lm.PlacingPower;
            bool pHover = p.Contains(Event.current.mousePosition);
            float pulse = lm.PowerPulse;
            UI.Rounded(p, pActive ? new Color(0.4f, 0.16f, 0.06f, 1f) : pHover ? new Color(1f, 0.5f, 0.2f, 0.12f) : new Color(1f, 0.5f, 0.2f, 0.05f), 10f);
            UI.Outline(p, pActive || pulse > 0f ? Palette.Shard : Palette.PanelBorder, pActive ? 3f : 2f + 2f * pulse, 10f);
            Rect icon = new Rect(p.x + 10f, p.y + 10f, 60f, 60f);
            UI.Disc(icon, hasCharge ? new Color(0.9f, 0.35f, 0.1f, 1f) : Palette.StoneDark);
            UI.Disc(new Rect(icon.x + 13f, icon.y + 11f, 34f, 37f), hasCharge ? Palette.Gold : Palette.Dim);
            UI.Disc(new Rect(icon.x + 22f, icon.y + 25f, 17f, 20f), hasCharge ? Color.white : Palette.StoneDark);
            UI.Label(new Rect(p.x + 80f, p.y + 6f, p.width - 84f, 26f), "Dragonfire", UI.S(19, TextAnchor.MiddleLeft, FontStyle.Bold, hasCharge ? Palette.Parchment : Palette.Dim));
            for (int i = 0; i < Balance.DragonfireMaxCharges; i++)
            {
                Rect pip = new Rect(p.x + 82f + i * 26f, p.y + 34f, 20f, 20f);
                UI.Disc(pip, i < lm.PowerCharges ? Palette.Shard : new Color(1f, 1f, 1f, 0.1f));
                UI.Circle(pip, Palette.Hex("#8A2E08"), 2f);
            }
            UI.Label(new Rect(p.x + 80f, p.y + 56f, p.width - 84f, 20f), "drag onto enemies  [4]", UI.S(14, TextAnchor.MiddleLeft, FontStyle.Normal, Palette.Dim));
            HandleCardPress(p, () => lm.BeginPowerPlacement(true));
            if (pHover && !lm.Placing)
            {
                tipTitle = "Dragonfire (" + lm.PowerCharges + "/" + Balance.DragonfireMaxCharges + ")";
                tipBody = "A dragon sweeps over and burns the area: " + Balance.DragonfireDamage + " magic damage, burning ground for 4s, and invisible enemies revealed. Enemies drop Ember Shards that recharge it.";
                tipAnchor = p;
                tipLeft = true;
            }
            y += 86f;

            if (lm.Level.HasReinforcements)
            {
                Rect q = new Rect(x, y, w, 80f);
                reinforceCard = q;
                if (Event.current.type == EventType.Repaint) lm.ReinforceIconGui = new Vector2(q.x + 42f, q.center.y);
                bool has = lm.ReinforceCharges > 0;
                bool qActive = lm.Placing && lm.PlacingReinforce;
                bool qHover = q.Contains(Event.current.mousePosition);
                float qp = lm.ReinforcePulse;
                UI.Rounded(q, qActive ? new Color(0.12f, 0.2f, 0.38f, 1f) : qHover ? new Color(0.5f, 0.7f, 1f, 0.12f) : new Color(0.5f, 0.7f, 1f, 0.05f), 10f);
                UI.Outline(q, qActive || qp > 0f ? Palette.Frost : Palette.PanelBorder, qActive ? 3f : 2f + 2f * qp, 10f);
                Rect qi = new Rect(q.x + 10f, q.y + 10f, 60f, 60f);
                UI.Disc(qi, has ? Palette.HeroBlue : Palette.StoneDark);
                UI.Fill(new Rect(qi.x + 26f, qi.y + 10f, 4f, 40f), has ? Palette.Hex("#5A3A22") : Palette.Dim);
                UI.Rounded(new Rect(qi.x + 30f, qi.y + 12f, 18f, 14f), has ? Palette.Bad : Palette.Dim, 2f);
                UI.Label(new Rect(q.x + 80f, q.y + 6f, q.width - 84f, 26f), "Reinforcements", UI.S(19, TextAnchor.MiddleLeft, FontStyle.Bold, has ? Palette.Parchment : Palette.Dim));
                for (int i = 0; i < Balance.ReinforceMaxCharges; i++)
                {
                    Rect pip = new Rect(q.x + 82f + i * 26f, q.y + 34f, 20f, 20f);
                    UI.Disc(pip, i < lm.ReinforceCharges ? Palette.Frost : new Color(1f, 1f, 1f, 0.1f));
                    UI.Circle(pip, Palette.HeroBlue, 2f);
                }
                UI.Label(new Rect(q.x + 80f, q.y + 56f, q.width - 84f, 20f), "drag onto a road  [T]", UI.S(14, TextAnchor.MiddleLeft, FontStyle.Normal, Palette.Dim));
                HandleCardPress(q, () => lm.BeginReinforcePlacement(true));
                if (qHover && !lm.Placing)
                {
                    tipTitle = "Royal Reinforcements (" + lm.ReinforceCharges + "/" + Balance.ReinforceMaxCharges + ")";
                    tipBody = "Three Bastion footmen march onto the road and BLOCK it for " + Balance.SoldierDuration.ToString("0") + "s (2 enemies each). Earn a call every time you INTERRUPT an enemy wind-up, and every fifth wave.";
                    tipAnchor = q;
                    tipLeft = true;
                }
                y += 86f;
            }
            else reinforceCard = new Rect(0, 0, 0, 0);

            // War Portcullis status (Siege of the Bastion)
            if (lm.Portcullis != null && y + 70f < side.yMax)
            {
                var pc = lm.Portcullis;
                Rect gs = new Rect(x, y + 2f, w, 64f);
                UI.Rounded(gs, new Color(1f, 1f, 1f, 0.04f), 10f);
                Rect clock = new Rect(gs.x + 10f, gs.y + 8f, 48f, 48f);
                UI.Disc(clock, new Color(0f, 0f, 0f, 0.5f));
                UI.Clock(clock, pc.Current == Portcullis.Phase.Down ? pc.HpFrac : pc.RechargeFrac, pc.Ready ? Palette.HeroGlow : pc.Current == Portcullis.Phase.Down ? Palette.Bad : Palette.Dim);
                string gl = pc.Ready ? "Portcullis ready" : pc.Current == Portcullis.Phase.Down ? "Holding " + Mathf.CeilToInt(pc.DownLeft) + "s" : "Winching " + Mathf.CeilToInt(pc.RechargeLeft) + "s";
                UI.Label(new Rect(gs.x + 68f, gs.y + 6f, gs.width - 72f, 26f), gl, UI.S(17, TextAnchor.MiddleLeft, FontStyle.Bold, pc.Ready ? Palette.HeroGlow : Palette.Muted));
                UI.Label(new Rect(gs.x + 68f, gs.y + 32f, gs.width - 72f, 22f), "click the gate or press G", UI.S(14, TextAnchor.MiddleLeft, FontStyle.Normal, Palette.Dim));
                if (GUI.Button(gs, GUIContent.none, GUIStyle.none)) pc.Trigger();
                y += 70f;
            }

            // Rockslide status (the player-triggered hazard)
            if (lm.Cliff != null && y + 74f < side.yMax)
            {
                Rect rs = new Rect(x, y + 4f, w, 66f);
                var c = lm.Cliff;
                UI.Rounded(rs, new Color(1f, 1f, 1f, 0.04f), 10f);
                Rect clock = new Rect(rs.x + 10f, rs.y + 9f, 48f, 48f);
                UI.Disc(clock, new Color(0f, 0f, 0f, 0.5f));
                UI.Clock(clock, c.RechargeFrac, c.Ready ? Palette.HeroGlow : Palette.Dim);
                string label = c.Ready ? c.DisplayName + " ready" : c.Current == Rockslide.Phase.Recharging ? c.DisplayName + " " + Mathf.CeilToInt(c.RechargeLeft) + "s" : c.DisplayName + "!";
                UI.Label(new Rect(rs.x + 68f, rs.y + 6f, rs.width - 72f, 28f), label, UI.S(18, TextAnchor.MiddleLeft, FontStyle.Bold, c.Ready ? Palette.HeroGlow : Palette.Muted));
                UI.Label(new Rect(rs.x + 68f, rs.y + 34f, rs.width - 72f, 24f), (lm.Marsh ? "click the dead tree" : "click the cliff") + " or press R", UI.S(15, TextAnchor.MiddleLeft, FontStyle.Normal, Palette.Dim));
                if (GUI.Button(rs, GUIContent.none, GUIStyle.none)) c.Trigger();
            }
        }

        static string ClassList(EnemyClass[] cs)
        {
            var parts = new System.Collections.Generic.List<string>();
            foreach (var c in cs) parts.Add(c.ToString().ToLower());
            return string.Join(", ", parts.ToArray());
        }

        void HandleCardPress(Rect r, System.Action begin)
        {
            var e = Event.current;
            if (GUI.enabled && e.type == EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition))
            {
                begin();
                e.Use();
            }
        }

        void TowerIcon(Rect r, TowerDef def, bool lit, TowerType type)
        {
            // Load tower artwork
            var art = Art.LoadTower(type);

            if (art != null)
            {
                UI.Rounded(r, Palette.StoneDark, 8f);

                Color prev = GUI.color;

                GUI.color = lit ? Color.white
                    : new Color(0.45f, 0.45f, 0.45f, 1f);

                GUI.DrawTexture(r, art.texture, ScaleMode.ScaleToFit, true);

                GUI.color = prev;
                return;
            }

            // Original placeholder artwork
            UI.Rounded(r, lit ? Palette.StoneDark : Palette.Hex("#3A332E"), 8f);
            UI.Rounded(new Rect(r.x + 7f, r.y + 7f, r.width - 14f, r.height - 14f),
                lit ? Palette.Stone : Palette.Hex("#5A524A"), 6f);

            float s = r.width * 0.5f;

            if (def.Support)
            {
                UI.Rounded(new Rect(r.center.x - s * 0.5f, r.center.y - s * 0.4f, s, s * 0.8f),
                    lit ? def.Roof : Palette.Hex("#4A443E"), 4f);

                UI.Fill(new Rect(r.center.x - 2f, r.y + r.height * 0.18f, 4f, r.height * 0.5f),
                    lit ? Palette.Hex("#5A3A22") : Palette.Dim);

                UI.Rounded(new Rect(r.center.x + 2f, r.y + r.height * 0.18f, s * 0.45f, s * 0.35f),
                    lit ? Palette.Gold : Palette.Dim, 2f);

                return;
            }

            UI.Disc(new Rect(r.center.x - s * 0.5f, r.center.y - s * 0.5f, s, s),
                lit ? def.Roof : Palette.Hex("#4A443E"));
        }

        // ================================================================== Wave box (Bloons "play" corner)

        void DrawWaveBox(float W, float H)
        {
            Rect r = UI.Block(new Rect(W - ShopW - 8f, H - 208f, ShopW, 192f));
            UI.Panel(r, lm.WaveCountdown && lm.CanStartWave);
            float x = r.x + 12f, w = r.width - 24f;

            if (lm.WaveNumber >= lm.WaveCount && !lm.WaveCountdown)
            {
                UI.Label(new Rect(x, r.y + 12f, w, 30f), "FINAL WAVE", UI.S(22, TextAnchor.MiddleLeft, FontStyle.Bold, Palette.Bad));
                UI.Label(new Rect(x, r.y + 46f, w, 60f), "Orcs left: " + lm.Enemies.Count, UI.S(19, TextAnchor.UpperLeft, FontStyle.Normal, Palette.Muted, true));
                waveButton = new Rect(0, 0, 0, 0);
                return;
            }

            string head;
            if (!lm.WaveCountdown) head = "Wave " + lm.WaveNumber + " attacking";
            else if (lm.WaveNumber == 0) head = "Next: Wave 1";
            else if (lm.AutoWaves) head = "Wave " + (lm.WaveNumber + 1) + " in " + Mathf.CeilToInt(lm.NextWaveTimer) + "s";
            else head = "Next: Wave " + (lm.WaveNumber + 1);
            UI.Label(new Rect(x, r.y + 8f, w, 28f), head + (lm.NextWaveIsBoss && lm.WaveCountdown ? "  <color=#D9533B>BOSS</color>" : ""), UI.S(20, TextAnchor.MiddleLeft, FontStyle.Bold, Palette.Parchment));
            string preview = lm.WaveCountdown ? lm.NextWavePreview : lm.Enemies.Count + " orcs on the road";
            UI.Label(new Rect(x, r.y + 38f, w, 62f), preview, UI.S(16, TextAnchor.UpperLeft, FontStyle.Normal, Palette.Muted, true));

            waveButton = new Rect(x, r.yMax - 76f, w, 64f);
            if (lm.WaveCountdown)
            {
                bool prev = GUI.enabled;
                GUI.enabled = prev && lm.CanStartWave;
                string btn = lm.WaveNumber == 0 || !lm.AutoWaves ? "START WAVE  [Space]" : lm.EarlyBonus > 0 ? "CALL EARLY  +" + lm.EarlyBonus + "g" : "CALL EARLY  [Space]";
                if (UI.Button(waveButton, btn, BtnKind.Accent, 21)) lm.StartNextWave(true);
                GUI.enabled = prev;
            }
            else
            {
                UI.Rounded(waveButton, new Color(0f, 0f, 0f, 0.35f), 10f);
                UI.Label(waveButton, "Wave in progress", UI.S(19, TextAnchor.MiddleCenter, FontStyle.Bold, Palette.Dim));
            }
        }

        // ================================================================== Hero card

        void DrawHeroCard(float H)
        {
            var h = lm.HeroUnit;
            if (heroMin) { DrawHeroCardMin(); return; }
            Rect r = UI.Block(new Rect(HeroCardX, HeroCardY, HeroCardW, HeroCardH));
            UI.Panel(r, lm.HeroSelected);
            if (MinimizeButton(new Rect(r.xMax - 30f, r.y + 4f, 26f, 24f), "–", "Minimize the hero card")) return;

            // Portrait (click to select / find him)
            Rect portrait = new Rect(r.x + 14f, r.y + 14f, 112f, 112f);
            heroPortrait = portrait;
            DrawHeroFace(portrait, h.Def, h.Dead, h.Name);
            if (h.Dead)
            {
                UI.Clock(portrait, h.RespawnFrac, new Color(1f, 0.82f, 0.35f, 0.55f));
                UI.Label(portrait, Mathf.CeilToInt(h.RespawnLeft) + "s", UI.S(34, TextAnchor.MiddleCenter, FontStyle.Bold, Palette.Parchment));
            }
            // Level badge
            Rect lvl = new Rect(portrait.xMax - 34f, portrait.yMax - 34f, 40f, 40f);
            UI.Disc(lvl, Palette.Ink);
            UI.Circle(lvl, Palette.HeroGlow, 3f);
            UI.Label(lvl, h.Level.ToString(), UI.S(20, TextAnchor.MiddleCenter, FontStyle.Bold, Palette.HeroGlow));
            if (h.Points > 0)
            {
                float pl = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 6f);
                Rect pt = new Rect(portrait.x - 4f, portrait.y - 4f, 40f, 40f);
                UI.Disc(pt, Color.Lerp(Palette.Good, Color.white, pl * 0.3f));
                UI.Label(pt, "+" + h.Points, UI.S(18, TextAnchor.MiddleCenter, FontStyle.Bold, Palette.Ink));
            }
            if (GUI.Button(portrait, GUIContent.none, GUIStyle.none))
            {
                lm.SelectHero();
                lm.CamCtl.Focus(h.Dead ? h.RespawnPoint : h.Position);
            }
            UI.Label(new Rect(portrait.x - 6f, portrait.yMax + 6f, portrait.width + 12f, 22f), "click / [H]", UI.S(15, TextAnchor.MiddleCenter, FontStyle.Normal, Palette.Dim));

            float x = r.x + 140f, w = 230f;
            UI.Label(new Rect(x, r.y + 10f, w + 120f, 28f), h.Name, UI.S(23, TextAnchor.MiddleLeft, FontStyle.Bold, Palette.Parchment));
            // XP bar
            UI.Bar(new Rect(x, r.y + 42f, w, 10f), h.XpIntoLevel, Palette.HeroGlow, new Color(0f, 0f, 0f, 0.6f));
            UI.Label(new Rect(x, r.y + 52f, w, 20f), h.Level >= HeroData.MaxLevel ? "Max level" : "Level " + h.Level + "  ·  XP " + h.Xp + " / " + HeroData.LevelXp[h.Level], UI.S(14, TextAnchor.MiddleLeft, FontStyle.Normal, Palette.Dim));
            if (h.Dead)
            {
                UI.Label(new Rect(x, r.y + 80f, w, 50f), "Recovering at the gate: back in " + Mathf.CeilToInt(h.RespawnLeft) + "s", UI.S(18, TextAnchor.UpperLeft, FontStyle.Bold, Palette.Bad, true));
            }
            else
            {
                UI.Bar(new Rect(x, r.y + 80f, w, 18f), h.Hp / h.MaxHp, h.Hp / h.MaxHp > 0.35f ? Palette.Good : Palette.Bad, new Color(0f, 0f, 0f, 0.6f));
                UI.Label(new Rect(x, r.y + 80f, w, 18f), Mathf.CeilToInt(h.Hp) + " / " + Mathf.CeilToInt(h.MaxHp), UI.S(14, TextAnchor.MiddleCenter, FontStyle.Bold, Palette.Parchment));
                string status = h.Moving ? "Moving" : h.Ranged ? (h.RangedTarget != null ? (h.Wizard ? "Casting" : "Shooting") : "Watching the road") : h.BlockingCount > 0 ? "Blocking " + h.BlockingCount + " / " + h.MaxBlock : "Holding position";
                if (h.Invulnerable) status = "LAST STAND!";
                UI.Label(new Rect(x, r.y + 102f, w, 22f), status, UI.S(17, TextAnchor.MiddleLeft, FontStyle.Normal, Palette.Muted));
            }
            UI.Label(new Rect(x, r.y + 130f, w, 40f), h.Points > 0 ? "<color=#7FC36A>Hero point ready!</color> Spend it in the tree." : "RMB: move  ·  click portrait: skill tree", UI.S(15, TextAnchor.UpperLeft, FontStyle.Normal, Palette.Dim, true));

            // Ability: big round button with a radial cooldown clock
            DrawAbilityButton(new Rect(r.xMax - 118f, r.y + 20f, 100f, 100f), h, false);
        }

        /// <summary>Compact hero strip: portrait, level, health and the ability button. "+" restores the full card.</summary>
        void DrawHeroCardMin()
        {
            var h = lm.HeroUnit;
            Rect r = UI.Block(new Rect(HeroCardX, HeroCardY, MinCardW, MinCardH));
            UI.Panel(r, lm.HeroSelected);
            if (MinimizeButton(new Rect(r.xMax - 28f, r.y + 4f, 24f, 22f), "+", "Expand the hero card")) return;

            Rect portrait = new Rect(r.x + 10f, r.y + 10f, 56f, 56f);
            heroPortrait = portrait;
            DrawHeroFace(portrait, h.Def, h.Dead, h.Name);
            if (h.Dead)
            {
                UI.Clock(portrait, h.RespawnFrac, new Color(1f, 0.82f, 0.35f, 0.55f));
                UI.Label(portrait, Mathf.CeilToInt(h.RespawnLeft) + "s", UI.S(20, TextAnchor.MiddleCenter, FontStyle.Bold, Palette.Parchment));
            }
            if (h.Points > 0)
            {
                float pl = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 6f);
                Rect pt = new Rect(portrait.x - 4f, portrait.y - 4f, 26f, 26f);
                UI.Disc(pt, Color.Lerp(Palette.Good, Color.white, pl * 0.3f));
                UI.Label(pt, "+" + h.Points, UI.S(14, TextAnchor.MiddleCenter, FontStyle.Bold, Palette.Ink));
            }
            if (GUI.Button(portrait, GUIContent.none, GUIStyle.none))
            {
                lm.SelectHero();
                lm.CamCtl.Focus(h.Dead ? h.RespawnPoint : h.Position);
            }

            float x = portrait.xMax + 10f, w = 124f;
            UI.Label(new Rect(x, r.y + 6f, w + 10f, 24f), h.Name + "  <color=#FFD36A>Lv " + h.Level + "</color>", UI.S(17, TextAnchor.MiddleLeft, FontStyle.Bold, Palette.Parchment));
            if (h.Dead)
                UI.Label(new Rect(x, r.y + 32f, w, 36f), "Back in " + Mathf.CeilToInt(h.RespawnLeft) + "s", UI.S(15, TextAnchor.UpperLeft, FontStyle.Bold, Palette.Bad));
            else
            {
                UI.Bar(new Rect(x, r.y + 34f, w, 14f), h.Hp / h.MaxHp, h.Hp / h.MaxHp > 0.35f ? Palette.Good : Palette.Bad, new Color(0f, 0f, 0f, 0.6f));
                UI.Label(new Rect(x, r.y + 34f, w, 14f), Mathf.CeilToInt(h.Hp) + " / " + Mathf.CeilToInt(h.MaxHp), UI.S(12, TextAnchor.MiddleCenter, FontStyle.Bold, Palette.Parchment));
                UI.Bar(new Rect(x, r.y + 54f, w, 6f), h.XpIntoLevel, Palette.HeroGlow, new Color(0f, 0f, 0f, 0.6f));
            }

            DrawAbilityButton(new Rect(r.xMax - 92f, r.y + 10f, 56f, 56f), h, true);
        }

        bool MinimizeButton(Rect b, string glyph, string tip)
        {
            bool hover = b.Contains(Event.current.mousePosition);
            UI.Rounded(b, new Color(1f, 1f, 1f, hover ? 0.16f : 0.06f), 6f);
            UI.Label(b, glyph, UI.S(18, TextAnchor.MiddleCenter, FontStyle.Bold, hover ? Palette.Parchment : Palette.Dim));
            if (hover) { tipTitle = heroMin ? "Expand" : "Minimize"; tipBody = tip + " (remembered next time)."; tipAnchor = b; tipLeft = false; }
            if (!GUI.Button(b, GUIContent.none, GUIStyle.none)) return false;
            heroMin = !heroMin;
            try { PlayerPrefs.SetInt("LB_heroCardMin", heroMin ? 1 : 0); PlayerPrefs.Save(); } catch { }
            AudioManager.Play(Sfx.Click, 0.6f);
            return true;
        }

        /// <summary>Round ability button with a radial cooldown clock (full and compact sizes).</summary>
        void DrawAbilityButton(Rect ab, Hero h, bool compact)
        {
            slamButton = ab;
            bool ready = h.AbilityReady;
            float rp = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 5f);
            float grow = compact ? 5f : 8f;
            if (ready) UI.Disc(new Rect(ab.x - grow * rp, ab.y - grow * rp, ab.width + 2f * grow * rp, ab.height + 2f * grow * rp), new Color(1f, 0.85f, 0.4f, 0.25f));
            UI.Disc(ab, ready ? Palette.Hex("#6A4A18") : Palette.Hex("#2A221D"));
            if (!ready && !h.Dead) UI.Clock(new Rect(ab.x + 4f, ab.y + 4f, ab.width - 8f, ab.height - 8f), 1f - h.AbilityLeft / h.AbilityCooldown, new Color(1f, 0.82f, 0.35f, 0.45f));
            UI.Circle(ab, ready ? Palette.HeroGlow : Palette.PanelBorder, compact ? 3f : 4f);
            string label = ready ? "Q" : h.Dead ? "-" : Mathf.CeilToInt(h.AbilityLeft) + "s";
            if (compact)
                UI.Label(ab, label, UI.S(ready ? 22 : 18, TextAnchor.MiddleCenter, FontStyle.Bold, ready ? Palette.Parchment : Palette.Muted));
            else
            {
                UI.Disc(new Rect(ab.center.x - 22f, ab.center.y - 26f, 44f, 36f), ready ? Palette.Hex("#D9C27A") : Palette.Hex("#5A524A"));
                UI.Label(new Rect(ab.x, ab.y + 54f, ab.width, 36f), label, UI.S(ready ? 22 : 26, TextAnchor.MiddleCenter, FontStyle.Bold, ready ? Palette.Parchment : Palette.Muted));
                UI.Label(new Rect(ab.x - 24f, ab.yMax + 4f, ab.width + 48f, 22f), ready ? "<color=#FFD36A>" + h.Def.AbilityName.ToUpper() + "</color>" : h.Def.AbilityName, UI.S(14, TextAnchor.MiddleCenter, FontStyle.Bold, Palette.Muted));
            }
            if (GUI.Button(ab, GUIContent.none, GUIStyle.none)) h.UseAbility();
            if (ab.Contains(Event.current.mousePosition))
            {
                tipTitle = h.Def.AbilityName + "  [Q]";
                tipBody = h.Wizard ? "Opens a rift on the enemy he's aiming at (within " + h.Range.ToString("0.0") + " units): every enemy in a " + h.AbilityRadius.ToString("0.0") + "-unit radius takes " + h.AbilityDamage.ToString("0") + " damage and is thrown " + h.RiftPush.ToString("0.#") + " units back up the road (bosses less). The jolt INTERRUPTS wind-ups. Cooldown " + h.AbilityCooldown.ToString("0") + "s." :
                          (h.Ranged ? "Rains arrows on the enemy she's aiming at (within " + h.Range.ToString("0.0") + " units): " : "Hits every enemy around him: ") +
                          h.AbilityDamage.ToString("0") + " damage and a " + h.AbilityStun.ToString("0.#") + "s stun in a " + h.AbilityRadius.ToString("0.0") + "-unit radius. Stuns INTERRUPT boss wind-ups. Cooldown " + h.AbilityCooldown.ToString("0") + "s.";
                tipAnchor = ab;
                tipLeft = false;
            }
        }

        // ================================================================== Docked panels

        Rect DockRect(Vector2 worldPos, float W, float H)
        {
            float top = dockLeft ? HeroCardY + CardH + 8f : 76f;
            float bottom = dockLeft ? H - 16f : H - 216f;
            return new Rect(dockLeft ? 16f : W - PanelW - 16f, top, PanelW, bottom - top);
        }

        void DrawTowerPanel(float W, float H)
        {
            var tw = lm.SelectedTower;
            if (tw == null) return;
            Rect r = DockRect(tw.Position, W, H);
            UI.Block(r);
            UI.Panel(r, true);
            float x = r.x + 16f, w = r.width - 32f, y = r.y + 12f;

            UI.Label(new Rect(x, y, w - 50f, 32f), tw.Def.Name, UI.S(26, TextAnchor.MiddleLeft, FontStyle.Bold, Palette.Parchment));
            if (UI.Button(new Rect(r.xMax - 52f, y, 36f, 36f), "X", BtnKind.Ghost, 20)) { lm.ClearSelection(); return; }
            y += 34f;
            UI.Label(new Rect(x, y, w, 22f), (tw.Def.Support ? "Gold earned " + tw.GoldEarned : tw.Kills + " defeated") + "  ·  invested " + tw.Invested + "g", UI.S(16, TextAnchor.MiddleLeft, FontStyle.Normal, Palette.Dim));
            y += 28f;

            TowerIcon(new Rect(x, y, 70f, 70f), tw.Def, true, tw.Type);
            string kind = tw.Kind == DamageKind.Magic ? "magic" : tw.Kind == DamageKind.True ? "armor-piercing" : "physical";
            if (tw.Def.Support)
            {
                UI.Label(new Rect(x + 82f, y, w - 82f, 24f), "Banner aura <b>" + tw.AuraRadius.ToString("0.0") + "</b> units", UI.S(17, TextAnchor.MiddleLeft, FontStyle.Normal, Palette.Muted));
                UI.Label(new Rect(x + 82f, y + 22f, w - 82f, 24f), "Doesn't attack: buffs & gold", UI.S(17, TextAnchor.MiddleLeft, FontStyle.Normal, Palette.Muted));
            }
            else
            {
                UI.Label(new Rect(x + 82f, y, w - 82f, 24f), "Damage <b>" + (tw.Damage * (1f + tw.AuraDamage)).ToString("0.#") + "</b> " + kind, UI.S(17, TextAnchor.MiddleLeft, FontStyle.Normal, Palette.Muted));
                UI.Label(new Rect(x + 82f, y + 22f, w - 82f, 24f), (1f / tw.Interval).ToString("0.00") + " attacks/s  ·  Range <b>" + tw.EffectiveRange.ToString("0.0") + "</b>", UI.S(17, TextAnchor.MiddleLeft, FontStyle.Normal, Palette.Muted));
            }
            var specials = tw.SpecialLines();
            UI.Label(new Rect(x + 82f, y + 44f, w - 82f, 30f), specials.Count > 0 ? string.Join(" · ", specials.ToArray()) : "No specials yet", UI.S(14, TextAnchor.UpperLeft, FontStyle.Normal, Palette.Dim, true));
            y += 78f;

            string status = null;
            Color sc = Palette.Bad;
            if (tw.Chained) { status = "SOUL-CHAINED: click the tower " + tw.ChainHitsLeft + "x"; sc = Palette.Undead; }
            else if (tw.Frozen) { status = "FROZEN by a Banshee's wail: " + tw.DisabledLeft.ToString("0.0") + "s"; sc = Palette.Frost; }
            else if (tw.Disabled) status = "KNOCKED OUT: " + tw.DisabledLeft.ToString("0.0") + "s";
            else if (tw.Plagued) { status = "PLAGUED: -50% damage"; sc = Palette.Undead; }
            else if (tw.Speared) { status = "SPEARED: -40% attack speed"; sc = Palette.Bad; }
            else if (tw.Taunted) { status = "TAUNTED by a Bone Golem"; sc = Palette.Bad; }
            else if (tw.Inspired) { status = "INSPIRED: double speed"; sc = Palette.HeroGlow; }
            else if (tw.InAshStorm) { status = "In the " + (lm.Storm != null ? lm.Storm.DisplayName : "storm") + ": -40% range"; sc = Palette.Muted; }
            else if (tw.SlowedByDrummer) { status = "Slowed 30% by a War Drummer"; sc = Palette.Ember; }
            else if (tw.Rallied) { status = "RALLIED: +30% attack speed"; sc = Palette.HeroGlow; }
            else if (tw.Overcharged) { status = "OVERCHARGED: double speed"; sc = Palette.Magic; }
            else if (tw.Warded) { status = "WARDED: immune to enemy debuffs"; sc = Palette.Frost; }
            else if (tw.AuraDamage > 0f) { status = "BUFFED: +" + Mathf.RoundToInt(tw.AuraDamage * 100f) + "% damage" + (tw.AuraSpeed > 0f ? ", +" + Mathf.RoundToInt(tw.AuraSpeed * 100f) + "% speed" : ""); sc = Palette.Frost; }
            if (status != null)
            {
                Rect sr = new Rect(x, y, w, 28f);
                UI.Rounded(sr, new Color(sc.r, sc.g, sc.b, 0.18f), 8f);
                UI.Label(sr, status, UI.S(16, TextAnchor.MiddleCenter, FontStyle.Bold, sc));
            }
            y += 34f;

            // Counter line, then targeting priority (Bloons style)
            if (!tw.Def.Support)
            {
                UI.Label(new Rect(x, y - 4f, w, 22f), TowerData.CounterText(tw.Def), UI.S(15, TextAnchor.MiddleLeft, FontStyle.Bold, Palette.Good));
                y += 20f;
                UI.Label(new Rect(x, y, 110f, 44f), "Targeting", UI.S(18, TextAnchor.MiddleLeft, FontStyle.Bold, Palette.Parchment));
                if (UI.Button(new Rect(x + 112f, y + 2f, 44f, 40f), "<", BtnKind.Normal, 20)) tw.CyclePriority(-1);
                Rect pr = new Rect(x + 160f, y + 2f, w - 212f, 40f);
                UI.Rounded(pr, new Color(0f, 0f, 0f, 0.35f), 8f);
                UI.Label(pr, TowerData.PriorityName(tw.Priority), UI.S(20, TextAnchor.MiddleCenter, FontStyle.Bold, Palette.Gold));
                if (UI.Button(new Rect(x + w - 48f, y + 2f, 44f, 40f), ">", BtnKind.Normal, 20)) tw.CyclePriority(1);
                y += 52f;
            }

            // Three upgrade paths, stacked
            float rowH = Mathf.Min(140f, (r.yMax - y - 76f) / 3f);
            for (int b = 0; b < 3; b++)
            {
                Rect row = new Rect(x, y, w, rowH - 8f);
                DrawUpgradeRow(tw, b, row);
                y += rowH;
            }

            if (UI.Button(new Rect(x, r.yMax - 64f, w, 50f), "Sell  +" + tw.SellValue + "g", BtnKind.Danger, 20)) lm.Sell(tw);
        }

        void DrawUpgradeRow(Tower tw, int b, Rect row)
        {
            Color bc = Palette.Branch(b);
            UI.Rounded(row, new Color(1f, 1f, 1f, 0.04f), 10f);
            UI.Fill(new Rect(row.x, row.y + 8f, 4f, row.height - 16f), bc);
            int level = tw.Levels[b];
            UI.Label(new Rect(row.x + 14f, row.y + 6f, 120f, 24f), TowerData.Branch(tw.Def, b).ToUpper(), UI.S(16, TextAnchor.MiddleLeft, FontStyle.Bold, bc));
            for (int i = 0; i < 3; i++)
                UI.Disc(new Rect(row.x + 100f + i * 22f, row.y + 11f, 14f, 14f), i < level ? bc : new Color(1f, 1f, 1f, 0.12f));

            Rect btn = new Rect(row.xMax - 116f, row.y + 34f, 106f, row.height - 44f);
            if (level >= 3)
            {
                UI.Label(new Rect(row.x + 14f, row.y + 32f, row.width - 28f, row.height - 40f), "<b>" + tw.Def.Upgrades[b, 2].Name + "</b>\nPath complete.", UI.S(15, TextAnchor.UpperLeft, FontStyle.Normal, Palette.Muted, true));
                UI.Label(btn, "MAXED", UI.S(18, TextAnchor.MiddleCenter, FontStyle.Bold, bc));
                return;
            }
            var up = tw.Def.Upgrades[b, level];
            UI.Label(new Rect(row.x + 14f, row.y + 32f, row.width - 140f, row.height - 38f), "<b>" + up.Name + "</b>\n" + up.Desc, UI.S(15, TextAnchor.UpperLeft, FontStyle.Normal, Palette.Muted, true));
            string reason;
            bool allowed = tw.CanUpgrade(b, out reason);
            int cost = tw.NextCost(b);
            if (!allowed)
            {
                UI.Rounded(btn, new Color(0f, 0f, 0f, 0.35f), 8f);
                UI.Label(btn, "Path\nclosed", UI.S(16, TextAnchor.MiddleCenter, FontStyle.Bold, Palette.Dim));
                return;
            }
            bool afford = lm.Gold >= cost;
            bool prev = GUI.enabled;
            GUI.enabled = prev && afford;
            if (UI.Button(btn, "BUY\n" + cost + "g", BtnKind.Accent, 18)) lm.TryUpgrade(tw, b);
            GUI.enabled = prev;
            if (!afford) UI.Label(new Rect(btn.x, btn.yMax - 4f, btn.width, 16f), "need " + (cost - lm.Gold) + "g", UI.S(13, TextAnchor.MiddleCenter, FontStyle.Normal, Palette.Bad));
        }

        void DrawHeroPanel(float W, float H)
        {
            var h = lm.HeroUnit;
            Rect r = DockRect(h.Dead ? h.RespawnPoint : h.Position, W, H);
            UI.Block(r);
            UI.Panel(r, true);
            float x = r.x + 16f, w = r.width - 32f, y = r.y + 12f;

            UI.Label(new Rect(x, y, w - 50f, 32f), h.Name + "  <color=#FFD36A>Lv " + h.Level + "</color>", UI.S(26, TextAnchor.MiddleLeft, FontStyle.Bold, Palette.Parchment));
            if (UI.Button(new Rect(r.xMax - 52f, y, 36f, 36f), "X", BtnKind.Ghost, 20)) { lm.ClearSelection(); return; }
            y += 38f;
            UI.Bar(new Rect(x, y, w, 12f), h.XpIntoLevel, Palette.HeroGlow, new Color(0f, 0f, 0f, 0.6f));
            y += 16f;
            UI.Label(new Rect(x, y, w, 22f), h.Level >= HeroData.MaxLevel ? "Max level" : "XP " + h.Xp + " / " + HeroData.LevelXp[h.Level] + "  (every enemy defeated; double for the hero's own kills)", UI.S(14, TextAnchor.MiddleLeft, FontStyle.Normal, Palette.Dim, true));
            y += 30f;

            Rect pts = new Rect(x, y, w, 40f);
            UI.Rounded(pts, h.Points > 0 ? new Color(0.5f, 0.76f, 0.42f, 0.2f) : new Color(1f, 1f, 1f, 0.04f), 8f);
            UI.Label(pts, h.Points > 0 ? "Hero points to spend: <b>" + h.Points + "</b>" : "Earn hero points by leveling up", UI.S(18, TextAnchor.MiddleCenter, FontStyle.Bold, h.Points > 0 ? Palette.Good : Palette.Dim));
            y += 48f;

            string stats = "Health " + Mathf.CeilToInt(h.MaxHp) + "  ·  Damage " + h.Damage.ToString("0") + (h.Kind == DamageKind.True ? " (ignores armor)" : h.Kind == DamageKind.Magic ? " magic" : "") +
                           (h.Ranged ? "  ·  Range " + h.Range.ToString("0.0") : "  ·  Blocks " + h.MaxBlock) +
                           "\n" + h.Def.AbilityName + " " + h.AbilityRadius.ToString("0.0") + "u, " + (h.Wizard ? "throws back " + h.RiftPush.ToString("0.#") + "u, " : "") + h.AbilityStun.ToString("0.#") + "s stun, " + h.AbilityCooldown.ToString("0") + "s cd" +
                           (h.HasWard ? "  ·  Ward " + h.WardRadius.ToString("0") + "u" : "");
            UI.Label(new Rect(x, y, w, 46f), stats, UI.S(15, TextAnchor.UpperLeft, FontStyle.Normal, Palette.Muted, true));
            y += 52f;

            float rowH = Mathf.Min(140f, (r.yMax - y - 16f) / 3f);
            for (int b = 0; b < 3; b++)
            {
                Rect row = new Rect(x, y + b * rowH, w, rowH - 8f);
                Color bc = Palette.Branch(b);
                UI.Rounded(row, new Color(1f, 1f, 1f, 0.04f), 10f);
                UI.Fill(new Rect(row.x, row.y + 8f, 4f, row.height - 16f), bc);
                int level = h.Tree[b];
                UI.Label(new Rect(row.x + 14f, row.y + 6f, 120f, 24f), h.Def.BranchNames[b].ToUpper(), UI.S(16, TextAnchor.MiddleLeft, FontStyle.Bold, bc));
                for (int i = 0; i < 3; i++)
                    UI.Disc(new Rect(row.x + 110f + i * 22f, row.y + 11f, 14f, 14f), i < level ? bc : new Color(1f, 1f, 1f, 0.12f));
                Rect btn = new Rect(row.xMax - 116f, row.y + 34f, 106f, row.height - 44f);
                if (level >= 3)
                {
                    UI.Label(new Rect(row.x + 14f, row.y + 32f, row.width - 28f, row.height - 40f), "<b>" + h.Def.Tree[b, 2].Name + "</b>\nBranch mastered.", UI.S(15, TextAnchor.UpperLeft, FontStyle.Normal, Palette.Muted, true));
                    UI.Label(btn, "MAXED", UI.S(18, TextAnchor.MiddleCenter, FontStyle.Bold, bc));
                    continue;
                }
                var up = h.Def.Tree[b, level];
                UI.Label(new Rect(row.x + 14f, row.y + 32f, row.width - 140f, row.height - 38f), "<b>" + up.Name + "</b>\n" + up.Desc, UI.S(15, TextAnchor.UpperLeft, FontStyle.Normal, Palette.Muted, true));
                bool prev = GUI.enabled;
                GUI.enabled = prev && h.CanLearn(b);
                if (UI.Button(btn, "LEARN\n1 point", BtnKind.Accent, 17)) { h.Learn(b); if (h.Points == 0) lm.DismissLevelUp(); }
                GUI.enabled = prev;
            }
        }

        // ================================================================== Objectives, boss bar, toasts

        /// <summary>Tutorial objective card, docked right beside the hero card so it never covers the road.</summary>
        float DrawObjectives(float x, float right, float H)
        {
            var tut = lm.Tutorial;
            if (tut == null || !tut.Ready) return x;
            float w = Mathf.Min(right - x, 620f);
            x += (right - x - w) * 0.5f;
            Rect r = UI.Block(new Rect(x, H - 196f, w, 180f));
            float flash = tut.FlashAmount;
            UI.Rounded(r, new Color(0.08f + 0.2f * flash, 0.06f + 0.15f * flash, 0.04f, 0.95f), 12f);
            UI.Outline(r, Palette.HeroGlow, 3f, 12f);
            UI.Label(new Rect(r.x + 18f, r.y + 8f, w - 36f, 24f), "TRAINING  " + Mathf.Min(tut.Step + 1, tut.StepCount) + " / " + tut.StepCount, UI.S(16, TextAnchor.MiddleLeft, FontStyle.Bold, Palette.Dim));
            UI.Bar(new Rect(r.x + 150f, r.y + 16f, w - 168f, 8f), Mathf.Clamp01((float)tut.Step / tut.StepCount), Palette.HeroGlow, new Color(0f, 0f, 0f, 0.5f));
            UI.Label(new Rect(r.x + 18f, r.y + 34f, w - 36f, 30f), tut.Title, UI.S(22, TextAnchor.MiddleLeft, FontStyle.Bold, Palette.HeroGlow));
            UI.Label(new Rect(r.x + 18f, r.y + 68f, w - 36f, r.height - 74f), tut.Body, UI.S(17, TextAnchor.UpperLeft, FontStyle.Normal, Palette.Parchment, true));
            return r.xMax + 16f;
        }

        /// <summary>
        /// Level-up panel: says what leveling gives (1 hero point), what the next upgrade in each branch does,
        /// and lets the player learn it in one click. Stays until the points are spent or "Later".
        /// </summary>
        float DrawLevelUpPanel(float x, float right, float H)
        {
            var h = lm.HeroUnit;
            if (!lm.LevelUpPanelOpen || h.Points <= 0 || lm.HeroSelected) return x;

            float origX = x;                        // this panel no longer takes space in the bottom row
            float w = HeroCardW, ph = 180f;         // same width as the hero card
            x = rowStart;                           // left edge, or right of the upgrade panel when that's docked left
            float y = HeroCardY + CardH + 8f;       // directly below the hero card

            Rect r = UI.Block(new Rect(x, y, w, ph));

            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 4f);
            UI.Rounded(r, new Color(0.07f, 0.09f, 0.05f, 0.96f), 12f);
            UI.Outline(r, Color.Lerp(Palette.HeroGlow, Palette.Good, pulse), 3f, 12f);
            UI.Label(new Rect(r.x + 16f, r.y + 8f, w - 60f, 30f), h.Name + " reached <color=#FFD36A>Level " + h.Level + "</color>!", UI.S(22, TextAnchor.MiddleLeft, FontStyle.Bold, Palette.Parchment));
            string sub = "+1 hero point" + (h.Points > 1 ? " (" + h.Points + " to spend)" : "") + ". Pick an upgrade:";
            if (h.Level < HeroData.MaxLevel) sub += "  <color=#7A6E62>next level in " + h.XpToNext + " XP</color>";
            UI.Label(new Rect(r.x + 16f, r.y + 38f, w - 32f, 22f), sub, UI.S(15, TextAnchor.MiddleLeft, FontStyle.Normal, Palette.Muted));

            bool prevE = GUI.enabled;
            if (GUI.Button(new Rect(r.xMax - 40f, r.y + 8f, 30f, 28f), "x", UI.S(18, TextAnchor.MiddleCenter, FontStyle.Bold, Palette.Dim))) { lm.DismissLevelUp(); return origX; }

            float bw = (w - 32f - 16f) / 3f;
            for (int b = 0; b < 3; b++)
            {
                Rect btn = new Rect(r.x + 16f + b * (bw + 8f), r.y + 66f, bw, 70f);
                Color bc = Palette.Branch(b);
                int lvl = h.Tree[b];
                bool can = h.CanLearn(b);
                bool hover = can && btn.Contains(Event.current.mousePosition);
                UI.Rounded(btn, hover ? new Color(bc.r * 0.45f, bc.g * 0.45f, bc.b * 0.45f, 1f) : new Color(1f, 1f, 1f, can ? 0.07f : 0.03f), 8f);
                UI.Outline(btn, can ? bc : Palette.PanelBorder, 2f, 8f);
                UI.Label(new Rect(btn.x + 8f, btn.y + 4f, btn.width - 16f, 20f), h.Def.BranchNames[b].ToUpper() + "  " + lvl + "/3", UI.S(13, TextAnchor.MiddleLeft, FontStyle.Bold, bc));
                string nm = lvl >= 3 ? "Mastered" : h.Def.Tree[b, lvl].Name;
                UI.Label(new Rect(btn.x + 8f, btn.y + 24f, btn.width - 16f, 42f), nm, UI.S(16, TextAnchor.UpperLeft, FontStyle.Bold, can ? Palette.Parchment : Palette.Dim, true));
                if (lvl < 3 && btn.Contains(Event.current.mousePosition))
                {
                    tipTitle = h.Def.Tree[b, lvl].Name + "  (" + h.Def.BranchNames[b] + " " + (lvl + 1) + "/3)";
                    tipBody = h.Def.Tree[b, lvl].Desc + "\nClick to learn for 1 hero point.";
                    tipAnchor = btn;
                    tipLeft = false;
                }
                GUI.enabled = prevE && can;
                if (GUI.Button(btn, GUIContent.none, GUIStyle.none))
                {
                    AudioManager.Play(Sfx.Click, 0.6f);
                    h.Learn(b);
                    if (h.Points == 0) lm.DismissLevelUp();
                }
                GUI.enabled = prevE;
            }

            float by = r.y + 142f;
            if (UI.Button(new Rect(r.x + 16f, by, 170f, 30f), "Full tree  [H]", BtnKind.Ghost, 16)) lm.SelectHero();
            if (UI.Button(new Rect(r.xMax - 126f, by, 110f, 30f), "Later", BtnKind.Ghost, 16)) lm.DismissLevelUp();
            return origX;
        }

        /// <summary>Hero portrait (card, level-up panel, hero select): real art if present, else the code-drawn face.</summary>
        public static void DrawHeroFace(Rect portrait, HeroDef d, bool dead, string heroName = null)
        {
            // Art lookup: Resources/Art/Portraits/kaela.png or aldric.png ("Sir " is dropped).
            string key = (heroName ?? d.ShortName).ToLower().Replace("sir ", "").Trim();
            var art = Art.Load("Portraits/" + key);
            if (art != null)
            {
                UI.Disc(portrait, Palette.Ink);
                UI.Portrait(portrait, art.texture, dead ? new Color(0.4f, 0.4f, 0.4f, 1f) : Color.white);
                UI.Circle(portrait, d.Glow, 4f);
                return;
            }

            // ---- no art yet: the original code-drawn face ----
            UI.Disc(portrait, dead ? Palette.StoneDark : d.Body);
            UI.Circle(portrait, d.Glow, 4f);
            float s = portrait.width / 112f;
            if (d.Class == HeroClass.Wizard)
            {
                UI.Disc(new Rect(portrait.x + 34f * s, portrait.y + 36f * s, 44f * s, 44f * s), dead ? Palette.Dim : Palette.Hex("#E9C9A4"));
                UI.Rounded(new Rect(portrait.x + 22f * s, portrait.y + 30f * s, 68f * s, 12f * s), dead ? Palette.Dim : Palette.Hex("#2A1E52"), 5f * s);
                UI.Rounded(new Rect(portrait.x + 40f * s, portrait.y + 10f * s, 32f * s, 26f * s), dead ? Palette.Dim : Palette.Hex("#4A3A8E"), 8f * s);
                UI.Rounded(new Rect(portrait.x + 40f * s, portrait.y + 66f * s, 32f * s, 26f * s), dead ? Palette.Dim : Palette.Hex("#E8E4DC"), 10f * s);
                UI.Disc(new Rect(portrait.x + 80f * s, portrait.y + 70f * s, 18f * s, 18f * s), d.Trim);
            }
            else if (d.Ranged)
            {
                UI.Disc(new Rect(portrait.x + 28f * s, portrait.y + 18f * s, 56f * s, 56f * s), dead ? Palette.Dim : d.Cloak);
                UI.Disc(new Rect(portrait.x + 38f * s, portrait.y + 30f * s, 36f * s, 36f * s), dead ? Palette.Dim : Palette.Hex("#E9C9A4"));
                UI.Rounded(new Rect(portrait.x + 24f * s, portrait.y + 76f * s, 64f * s, 14f * s), d.Trim, 6f * s);
            }
            else
            {
                UI.Disc(new Rect(portrait.x + 33f * s, portrait.y + 24f * s, 46f * s, 46f * s), dead ? Palette.Dim : Palette.Hex("#D8D2CA"));
                UI.Rounded(new Rect(portrait.x + 28f * s, portrait.y + 74f * s, 56f * s, 18f * s), d.Cloak, 6f * s);
            }
        }

        void DrawBossBar(float W)
        {
            var b = lm.Boss;
            if (b == null || !b.Alive) return;
            float left = HeroCardX + CardW + 12f;
            float avail = W - ShopW - 8f - left;
            float w = Mathf.Clamp(avail - 40f, 420f, 820f);
            float y = 76f;
            // Fixed height: the bar no longer grows and shrinks when the boss winds up.
            Rect r = UI.Block(new Rect(left + (avail - w) * 0.5f, y, w, 116f));
            var gorruk = b as BossGorruk;
            bool enraged = gorruk != null && gorruk.Enraged;
            var malgrath = b as BossMalgrath;
            UI.Panel(r, b.WindingUp || enraged);
            string title = b.Def.Name.ToUpper();
            if (enraged) title += "  <color=#D9533B>ENRAGED</color>";
            if (b.Staggered) title += "  <color=#8FD8FF>STAGGERED +25%</color>";
            if (malgrath != null && malgrath.Warded) title += "  <color=#7AE0C8>WARDED: " + malgrath.CrystalsLeft + " crystals left</color>";
            UI.Label(new Rect(r.x + 16f, r.y + 6f, w - 32f, 32f), title, UI.S(21, TextAnchor.MiddleCenter, FontStyle.Bold, Palette.Parchment));
            Rect hp = new Rect(r.x + 20f, r.y + 44f, w - 40f, 22f);
            UI.Bar(hp, b.Hp / b.MaxHp, Palette.Bad, new Color(0f, 0f, 0f, 0.6f));
            if (gorruk != null) UI.Fill(new Rect(hp.x + hp.width * 0.5f - 1f, hp.y - 4f, 2f, hp.height + 8f), Palette.Gold);
            if (malgrath != null)
            {
                UI.Fill(new Rect(hp.x + hp.width * (2f / 3f) - 1f, hp.y - 4f, 2f, hp.height + 8f), Palette.Undead);
                UI.Fill(new Rect(hp.x + hp.width * (1f / 3f) - 1f, hp.y - 4f, 2f, hp.height + 8f), Palette.Undead);
                if (malgrath.Warded) UI.Outline(hp, Palette.Undead, 3f, 4f);
            }
            UI.Label(hp, Mathf.CeilToInt(b.Hp) + " / " + Mathf.CeilToInt(b.MaxHp), UI.S(15, TextAnchor.MiddleCenter, FontStyle.Bold, Palette.Parchment));
            Rect wr = new Rect(r.x + 20f, r.y + 76f, w - 40f, 28f);
            if (b.WindingUp)
            {
                UI.Bar(wr, b.WindUpProgress, Palette.Interrupt, new Color(0f, 0f, 0f, 0.6f));
                bool flash = Mathf.Repeat(Time.unscaledTime * 4f, 1f) < 0.5f;
                UI.Label(wr, b.WindUpName + " CHARGING: STUN TO INTERRUPT!", UI.S(16, TextAnchor.MiddleCenter, FontStyle.Bold, flash ? Palette.Ink : Palette.Parchment));
            }
            else UI.Label(wr, b.Def.Mechanic, UI.S(16, TextAnchor.MiddleCenter, FontStyle.Normal, Palette.Dim));
        }

        /// <summary>
        /// Advisor toasts: a fixed slot at the bottom-centre (above the tutorial card on the Training Grounds).
        /// The box grows upward to fit long messages, so text never spills out.
        /// </summary>
        void DrawToasts(float zoneL, float zoneR, float H, bool aboveTutorial)
        {
            if (lm.Announcements.Count == 0) return;
            var a = lm.Announcements[0];
            float fadeIn = Mathf.Clamp01(a.Age / 0.25f);
            float fadeOut = Mathf.Clamp01((a.Duration - a.Age) / 0.5f);
            float alpha = Mathf.Min(fadeIn, fadeOut);
            float w = Mathf.Min(700f, zoneR - zoneL);
            float left = zoneL + (zoneR - zoneL - w) * 0.5f;
            var bodyStyle = UI.S(16, TextAnchor.UpperLeft, FontStyle.Normal, Palette.Muted, true);
            float bodyH = UI.TextHeight(a.Body, bodyStyle, w - 96f);
            float h = Mathf.Clamp(bodyH + 46f, 100f, 200f);
            float bottom = aboveTutorial ? H - 196f - 12f : H - 52f;
            Rect r = new Rect(left, bottom - h, w, h);
            UI.Block(r);

            Color prevColor = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, alpha);
            UI.Rounded(r, new Color(0.07f, 0.055f, 0.045f, 0.93f), 12f);
            UI.Outline(r, a.Accent, 2f, 12f);
            Rect face = new Rect(r.x + 12f, r.y + 14f, 56f, 56f);
            UI.Disc(face, Palette.Hex("#3F6E8F"));
            UI.Disc(new Rect(face.x + 16f, face.y + 8f, 24f, 24f), Palette.Hex("#E3C4A0"));
            UI.Circle(face, a.Accent, 3f);
            UI.Label(new Rect(r.x + 82f, r.y + 6f, w - 150f, 28f), a.Title, UI.S(19, TextAnchor.MiddleLeft, FontStyle.Bold, a.Accent));
            UI.Label(new Rect(r.x + 82f, r.y + 34f, w - 96f, h - 40f), a.Body, bodyStyle);
            if (lm.Announcements.Count > 1)
                UI.Label(new Rect(r.xMax - 64f, r.y + 6f, 50f, 24f), "+" + (lm.Announcements.Count - 1), UI.S(15, TextAnchor.MiddleRight, FontStyle.Bold, Palette.Dim));
            bool prevE = GUI.enabled;
            GUI.enabled = true;
            if (GUI.Button(new Rect(r.xMax - 34f, r.y + 6f, 28f, 26f), "x", UI.S(16, TextAnchor.MiddleCenter, FontStyle.Bold, Palette.Dim)))
                a.Age = Mathf.Max(a.Age, a.Duration - 0.3f);
            GUI.enabled = prevE;
            GUI.color = prevColor;
        }

        void DrawHint(float left, float right, float H)
        {
            string text;
            if (lm.Placing) text = lm.PlacingPower ? "Drop Dragonfire on the enemies.  <b>RMB / Esc</b> cancel" : lm.PlacingReinforce ? "Drop the footmen on a road.  <b>RMB / Esc</b> cancel" : "Drop the tower beside the road.  <b>RMB / Esc</b> cancel";
            else if (lm.HeroSelected) text = "<b>" + lm.HeroUnit.Name + " selected:</b> click the ground or right-click to move";
            else text = "<b>Drag</b> towers from the shop   <b>RMB</b> move hero   <b>Q</b> " + lm.HeroUnit.Def.AbilityName + "   <b>4</b> Dragonfire" + (lm.Level.HasReinforcements ? "   <b>T</b> Reinforce" : "") +
                        (lm.Cliff != null ? "   <b>R</b> " + lm.Cliff.DisplayName : "") + (lm.Portcullis != null ? "   <b>G</b> Portcullis" : "") + "   <b>WASD</b> pan";
            if (right - left < 420f) return;
            UI.Label(new Rect(left, H - 46f, right - left, 30f), text, UI.S(16, TextAnchor.MiddleCenter, FontStyle.Normal, Palette.Dim, true));
        }

        void DrawTutorialPointer()
        {
            var tut = lm.Tutorial;
            if (tut == null || !tut.Ready || tut.Finished) return;
            Rect target;
            string label;
            switch (tut.Target)
            {
                case TutorialDirector.Focus.ShopArcher: target = archerCard; label = "Drag me onto the map!"; break;
                case TutorialDirector.Focus.WaveButton: target = waveButton; label = "Click to start"; break;
                case TutorialDirector.Focus.SlamButton: target = slamButton; label = "Press Q"; break;
                case TutorialDirector.Focus.PowerCard: target = powerCard; label = "Drag onto orcs!"; break;
                case TutorialDirector.Focus.Tower:
                    if (lm.SelectedTower != null || lm.Towers.Count == 0) return;
                    Vector2 g = G(lm.Towers[0].Position);
                    target = new Rect(g.x - 40f, g.y - 40f, 80f, 80f);
                    label = "Click your tower";
                    break;
                default: return;
            }
            if (target.width <= 0f) return;
            float p = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 6f);
            Rect o = new Rect(target.x - 6f - 4f * p, target.y - 6f - 4f * p, target.width + 12f + 8f * p, target.height + 12f + 8f * p);
            UI.Outline(o, Palette.HeroGlow, 4f, 14f);
            float lw = label.Length * 11f + 30f;
            bool leftSide = target.x > UI.W * 0.5f;
            Rect lr = new Rect(leftSide ? o.x - lw - 12f : o.xMax + 12f, target.center.y - 18f, lw, 36f);
            UI.Rounded(lr, Palette.HeroGlow, 10f);
            UI.Label(lr, label, UI.S(18, TextAnchor.MiddleCenter, FontStyle.Bold, Palette.Ink));
        }

        // ================================================================== Overlays

        void DrawPause(float W, float H)
        {
            UI.Veil(0.6f);
            float w = 560f, h = 640f;
            Rect r = new Rect((W - w) * 0.5f, (H - h) * 0.5f, w, h);
            UI.Panel(r, true);
            UI.Shadowed(new Rect(r.x, r.y + 20f, w, 60f), "Paused", UI.S(52, TextAnchor.MiddleCenter, FontStyle.Bold, Palette.Parchment), 3f);
            float bx = r.x + 60f, bw = w - 120f, y = r.y + 100f;
            if (UI.Button(new Rect(bx, y, bw, 60f), "Resume", BtnKind.Accent)) lm.Resume();
            y += 72f;
            if (UI.Button(new Rect(bx, y, bw, 60f), "Restart Level")) lm.Restart();
            y += 72f;
            if (UI.Button(new Rect(bx, y, bw, 60f), "Level Select")) lm.ToLevelSelect();
            y += 72f;
            if (UI.Button(new Rect(bx, y, bw, 60f), "Title Screen")) lm.ToTitle();
            y += 84f;
            float mv = AudioManager.MusicVolume;
            float nmv = UI.Slider(new Rect(bx, y, bw, 40f), "Music", mv);
            if (!Mathf.Approximately(mv, nmv)) AudioManager.MusicVolume = nmv;
            y += 48f;
            float sv = AudioManager.SfxVolume;
            float nsv = UI.Slider(new Rect(bx, y, bw, 40f), "Effects", sv);
            if (!Mathf.Approximately(sv, nsv)) AudioManager.SfxVolume = nsv;
            y += 52f;
            if (UI.Button(new Rect(bx, y, bw, 44f), AudioManager.Muted ? "Sound: Off  [M]" : "Sound: On  [M]", BtnKind.Ghost, 20)) AudioManager.Muted = !AudioManager.Muted;
            UI.Label(new Rect(r.x + 20f, r.yMax - 40f, w - 40f, 30f), "Debug: F9 = +500 gold   ·   F10 = skip to the boss wave", UI.S(16, TextAnchor.MiddleCenter, FontStyle.Normal, Palette.Dim));
        }

        void DrawEnd(float W, float H)
        {
            bool won = lm.State == GameState.Victory;
            UI.Veil(0.65f);
            float w = 680f, h = 560f;
            Rect r = new Rect((W - w) * 0.5f, (H - h) * 0.5f, w, h);
            UI.Panel(r, true);
            string title = won ? (lm.Level.IsTutorial ? "TRAINING COMPLETE" : "VICTORY") : "THE BASTION HAS FALLEN";
            UI.Shadowed(new Rect(r.x, r.y + 26f, w, 70f), title, UI.S(won ? 56 : 44, TextAnchor.MiddleCenter, FontStyle.Bold, won ? Palette.Gold : Palette.Bad), 3f);
            string sub;
            if (!won) sub = "The enemy broke through the gate. Rebuild and try again, Commander.";
            else if (lm.Level.IsTutorial) sub = "You're ready, Commander. The Ashen Pass awaits.";
            else if (lm.Siege) sub = "The Hollow King is destroyed. The Last Bastion stands!";
            else if (lm.Marsh) sub = "The Weeping Marsh is quiet. Vesperine's Legion is dust.";
            else sub = "The Ashen Pass holds. Gorruk's Warhost is broken.";
            UI.Label(new Rect(r.x + 40f, r.y + 104f, w - 80f, 60f), sub, UI.S(22, TextAnchor.MiddleCenter, FontStyle.Italic, Palette.Muted, true));

            if (won)
            {
                float sx = r.x + w * 0.5f - 3f * 44f;
                for (int i = 0; i < 3; i++)
                {
                    Rect s = new Rect(sx + i * 88f, r.y + 176f, 76f, 76f);
                    bool lit = i < lm.StarsEarned;
                    UI.Disc(s, lit ? Palette.Gold : new Color(1f, 1f, 1f, 0.08f));
                    UI.Circle(s, lit ? Palette.Hex("#FFE9A0") : Palette.PanelBorder, 3f);
                }
            }

            int mins = Mathf.FloorToInt(lm.ElapsedTime / 60f), secs = Mathf.FloorToInt(lm.ElapsedTime % 60f);
            string stats = "Lives left: <b>" + lm.Lives + " / " + lm.MaxLives + "</b>     Waves: <b>" + lm.WaveNumber + " / " + lm.WaveCount + "</b>\nEnemies defeated: <b>" + lm.Kills + "</b>     " + lm.HeroUnit.Name + ": <b>Lv " + lm.HeroUnit.Level + "</b>     Time: <b>" + mins + ":" + secs.ToString("00") + "</b>";
            UI.Label(new Rect(r.x + 40f, r.y + 272f, w - 80f, 70f), stats, UI.S(21, TextAnchor.MiddleCenter, FontStyle.Normal, Palette.Parchment, true));

            float bw = (w - 80f - 24f) / 3f, y = r.yMax - 110f;
            if (UI.Button(new Rect(r.x + 40f, y, bw, 64f), won ? "Play Again" : "Try Again", BtnKind.Accent, 22)) lm.Restart();
            if (UI.Button(new Rect(r.x + 40f + bw + 12f, y, bw, 64f), "Level Select", BtnKind.Normal, 22)) lm.ToLevelSelect();
            if (UI.Button(new Rect(r.x + 40f + 2f * (bw + 12f), y, bw, 64f), "Title Screen", BtnKind.Normal, 22)) lm.ToTitle();
        }
    }
}