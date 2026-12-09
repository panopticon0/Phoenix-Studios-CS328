using UnityEngine;

namespace LastBastion
{
    /// <summary>
    /// Hazard (Siege of the Bastion): the War Portcullis. Unique mechanic: a player-dropped HARD BLOCK.
    /// Click the gatehouse (or press G) to slam the iron grate down across the road: every enemy that
    /// reaches it stops and batters it for up to 8 seconds, bunching the whole horde up for splash.
    /// The grate has 900 HP (bosses hit it three times as hard); when it breaks or the time runs out
    /// it winches back up and takes 35 seconds to reset.
    /// </summary>
    public class Portcullis : MonoBehaviour
    {
        public enum Phase { Ready, Down, Recharging }

        public Phase Current { get; private set; }
        public Vector2 Position { get; private set; }
        public float HpFrac => Mathf.Clamp01(hp / Balance.PortcullisHp);
        public float DownLeft => Current == Phase.Down ? timer : 0f;
        public float RechargeLeft => Current == Phase.Recharging ? timer : 0f;
        public float RechargeFrac => Current == Phase.Ready ? 1f : Current == Phase.Down ? 0f : 1f - timer / Balance.PortcullisRecharge;
        public bool Ready => Current == Phase.Ready;
        public string DisplayName => "War Portcullis";

        float hp, timer, shake;
        SpriteRenderer grate, glow;
        Transform grateRoot;

        public static Portcullis Create(Transform parent, Vector2 pos)
        {
            var go = new GameObject("WarPortcullis");
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(pos.x, pos.y, 0f);
            var p = go.AddComponent<Portcullis>();
            p.Position = pos;
            p.Current = Phase.Ready;
            p.Build();
            return p;
        }

        void Build()
        {
            glow = Art.Make("readyGlow", transform, Art.Glow, new Color(1f, 0.8f, 0.4f, 0.35f), Vector2.zero, new Vector2(3.4f, 4.2f), 4);
            for (int side = -1; side <= 1; side += 2)
            {
                Vector2 o = new Vector2(0f, side * 1.45f);
                Art.Make("towerShadow", transform, Art.Square, new Color(0f, 0f, 0f, 0.35f), o + new Vector2(0.08f, -0.1f), new Vector2(1.1f, 1.1f), 9);
                Art.Make("gateTower", transform, Art.Square, Palette.Stone, o, new Vector2(1.0f, 1.0f), 10);
                Art.Make("gateTop", transform, Art.Square, Palette.StoneDark, o, new Vector2(0.7f, 0.7f), 11);
                Art.Make("winch", transform, Art.Ring, Palette.Iron, o, new Vector2(0.45f, 0.45f), 12);
            }
            grateRoot = new GameObject("Grate").transform;
            grateRoot.SetParent(transform, false);
            grate = Art.Make("grateShade", grateRoot, Art.Square, new Color(0.15f, 0.13f, 0.12f, 0.55f), Vector2.zero, new Vector2(0.5f, 2.1f), 8);
            for (int i = 0; i < 6; i++)
                Art.Make("bar", grateRoot, Art.Square, Palette.Hex("#3A3632"), new Vector2(0f, -0.95f + i * 0.38f), new Vector2(0.42f, 0.09f), 9);
            Art.Make("rail", grateRoot, Art.Square, Palette.Hex("#4A4540"), Vector2.zero, new Vector2(0.1f, 2.1f), 9);
            grateRoot.gameObject.SetActive(false);
        }

        public bool HitTest(Vector2 p) => (p - Position).sqrMagnitude <= 1.5f * 1.5f;

        public void Trigger()
        {
            var lm = LevelManager.I;
            if (Current != Phase.Ready)
            {
                AudioManager.Play(Sfx.Error, 0.6f);
                if (lm != null) lm.AddPopup(Position + Vector2.up * 2f, Current == Phase.Down ? "Already down" : "Winching up: " + Mathf.CeilToInt(timer) + "s", Palette.Muted);
                return;
            }
            Current = Phase.Down;
            hp = Balance.PortcullisHp;
            timer = Balance.PortcullisHold;
            grateRoot.gameObject.SetActive(true);
            shake = 0.3f;
            Fx.Burst(Position, new Color(0.6f, 0.55f, 0.5f, 0.7f), 0.6f, 2.4f, 0.4f);
            AudioManager.Play(Sfx.Impact);
            if (lm != null)
            {
                if (lm.CamCtl != null) lm.CamCtl.Shake(0.25f, 0.12f);
                lm.OnPortcullisDropped();
            }
        }

        /// <summary>Called by each enemy before it moves: true = it is held at the grate this frame.</summary>
        public bool Holds(Enemy e, float dt)
        {
            if (Current != Phase.Down || e == null || e.Route == null) return false;
            float gate = e.Route.ProjectDistance(Position);
            if (Mathf.Abs(e.Route.DistanceTo(Position)) > 1.2f) return false;
            if (e.Distance < gate - 1.3f || e.Distance > gate - 0.1f) return false;
            hp -= e.Def.HeroDps * (e.IsBoss ? 3f : 1f) * dt;
            if (hp <= 0f) Break();
            return Current == Phase.Down;
        }

        void Break()
        {
            Fx.Burst(Position, new Color(0.6f, 0.55f, 0.5f, 0.8f), 0.8f, 3f, 0.5f);
            Fx.Sparks(Position, new Color(0.8f, 0.75f, 0.7f, 1f), 14, 4f, 0.5f);
            AudioManager.Play(Sfx.Rockslide, 0.7f);
            if (LevelManager.I != null) LevelManager.I.AddPopup(Position + Vector2.up * 2f, "The portcullis breaks!", Palette.Bad);
            Raise();
        }

        void Raise()
        {
            Current = Phase.Recharging;
            timer = Balance.PortcullisRecharge;
            grateRoot.gameObject.SetActive(false);
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            if (Current == Phase.Down)
            {
                timer -= dt;
                if (shake > 0f) shake -= dt;
                grateRoot.localPosition = shake > 0f ? (Vector3)(Random.insideUnitCircle * 0.05f) : Vector3.zero;
                grate.color = new Color(0.15f + 0.4f * (1f - HpFrac), 0.13f, 0.12f, 0.55f);
                if (timer <= 0f) Raise();
            }
            else if (Current == Phase.Recharging)
            {
                timer -= dt;
                if (timer <= 0f) Current = Phase.Ready;
            }
            glow.enabled = Current == Phase.Ready;
            if (glow.enabled) glow.color = new Color(1f, 0.8f, 0.4f, 0.22f + 0.12f * Mathf.Sin(Time.time * 3f));
        }
    }
}
