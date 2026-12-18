using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    // Offline QA slice: hero-vs-hero attacks only. Does not expose a network/state protocol.
    public sealed class OfflineSkirmish
    {
        public readonly struct BasicAttack
        {
            public readonly float Range, Damage, Cooldown;

            public BasicAttack(float range, float damage, float cooldown)
            {
                if (!(range > 0) || !(damage > 0) || !(cooldown > 0) ||
                    float.IsInfinity(range) || float.IsInfinity(damage) || float.IsInfinity(cooldown))
                    throw new ArgumentOutOfRangeException(nameof(range), "Attack values must be finite and positive.");
                Range = range;
                Damage = damage;
                Cooldown = cooldown;
            }
        }

        public readonly struct PlayerFrame
        {
            public readonly MatchMotion.HeroState Hero;
            public readonly float Health;
            public readonly uint RespawnAt;
            public readonly uint LastShot;
            public readonly int ShotTarget;
            public bool Alive => Health > 0f;

            internal PlayerFrame(MatchMotion.HeroState hero, float health, uint respawnAt, uint lastShot, int shotTarget)
            {
                Hero = hero;
                Health = health;
                RespawnAt = respawnAt;
                LastShot = lastShot;
                ShotTarget = shotTarget;
            }
        }

        private readonly MatchMotion motion;
        private readonly int humanId;
        private readonly float baseRespawn, respawnPerMinute, maxRespawn;
        private readonly BasicAttack[] attacks;
        private readonly float[] hp;
        private readonly double[] cooldown;
        private readonly uint[] respawnAt, deathTick, lastShot;
        private readonly int[] shotTarget;
        private readonly Dictionary<int, Vector2> movement = new Dictionary<int, Vector2>();
        private readonly int[] kills = new int[2];
        private readonly uint endTick;
        private readonly BoltMotion.Config? boltConfig;
        private readonly List<BoltMotion.State> bolts = new List<BoltMotion.State>();
        private double boltCooldown;
        private int humanIndex;
        public float BoltCooldown => (float)boltCooldown;
        public int BoltCount => bolts.Count;
        public uint BoltCastTick { get; private set; }
        public BoltMotion.State BoltAt(int index) => bolts[index];

        public uint TickIndex => motion.TickIndex;
        public bool Ended => TickIndex >= endTick;
        public int Score(int team) => kills[team];
        public int PlayerCount => hp.Length;

        public OfflineSkirmish(MatchMotion motion, int humanId, IReadOnlyDictionary<int, BasicAttack> config,
            float baseRespawn, float respawnPerMinute, float maxRespawn, float matchLimit, BoltMotion.Config? boltConfig = null)
        {
            this.motion = motion;
            this.humanId = humanId;
            this.baseRespawn = baseRespawn;
            this.respawnPerMinute = respawnPerMinute;
            this.maxRespawn = maxRespawn;
            this.boltConfig = boltConfig;
            endTick = SecondsToTicks(matchLimit);
            var lineup = motion.CopyHeroes();
            hp = new float[lineup.Length];
            attacks = new BasicAttack[lineup.Length];
            cooldown = new double[lineup.Length];
            respawnAt = new uint[lineup.Length];
            deathTick = new uint[lineup.Length];
            lastShot = new uint[lineup.Length];
            shotTarget = new int[lineup.Length];
            var found = false;
            for (var i = 0; i < lineup.Length; i++)
            {
                var hero = lineup[i].Spec;
                hp[i] = hero.MaxHealth;
                attacks[i] = config[hero.Id];
                if (hero.Id == humanId) { found = true; humanIndex = i; }
            }

            if (!found)
                throw new ArgumentException("Player is missing from the lineup.", nameof(humanId));
        }

        public PlayerFrame PlayerAt(int index) =>
            new PlayerFrame(motion.HeroAt(index), hp[index], respawnAt[index], lastShot[index], shotTarget[index]);

        public void Advance(Vector2 move, bool attackHeld, bool castBolt = false, Vector2 boltAim = default)
        {
            if (Ended) return;
            movement.Clear();
            for (var i = 0; i < hp.Length; i++)
            {
                cooldown[i] = Math.Max(0.0, cooldown[i] - 1.0 / MatchMotion.TickRate);
                if (hp[i] <= 0f) continue;
                var e = motion.HeroAt(i);
                if (e.Spec.Id == humanId)
                {
                    movement.Add(e.Spec.Id, move);
                    continue;
                }

                var foe = Target(i, float.PositiveInfinity, out var edge);
                if (foe >= 0 && edge > attacks[i].Range)
                    movement.Add(e.Spec.Id, motion.HeroAt(foe).Position - e.Position);
            }

            motion.Advance(movement);
            if (boltConfig.HasValue)
                TickBolts(castBolt, boltAim, boltConfig.Value);

            for (var i = 0; i < hp.Length; i++)
            {
                if (hp[i] <= 0f || cooldown[i] > 0.00000001 ||
                    (motion.HeroAt(i).Spec.Id == humanId && !attackHeld))
                    continue;

                var foe = Target(i, attacks[i].Range, out _);
                if (foe < 0) continue;
                var attacker = motion.HeroAt(i).Spec;
                Damage(foe, attacks[i].Damage, attacker.Team);
                cooldown[i] = attacks[i].Cooldown;
                lastShot[i] = TickIndex;
                shotTarget[i] = motion.HeroAt(foe).Spec.Id;
            }

            for (var i = 0; i < hp.Length; i++)
            {
                if (hp[i] > 0f || TickIndex < respawnAt[i]) continue;
                motion.ResetHero(i);
                hp[i] = motion.HeroAt(i).Spec.MaxHealth;
                respawnAt[i] = 0;
                cooldown[i] = 0;
                lastShot[i] = 0;
                shotTarget[i] = 0;
                if (i == humanIndex) boltCooldown = 0.0;
            }
        }

        private void Damage(int target, float damage, int team)
        {
            if (hp[target] <= 0f) return;
            hp[target] = Math.Max(0f, hp[target] - damage);
            if (hp[target] > 0f) return;

            kills[team]++;
            deathTick[target] = TickIndex;
            var delay = baseRespawn + respawnPerMinute * TickIndex / MatchMotion.TickRate / 60f;
            respawnAt[target] = TickIndex + SecondsToTicks(Math.Max(1f, Math.Min(delay, maxRespawn)));
        }

        private void TickBolts(bool cast, Vector2 aim, BoltMotion.Config cfg)
        {
            boltCooldown = Math.Max(0.0, boltCooldown - 1.0 / MatchMotion.TickRate);
            var human = motion.HeroAt(humanIndex);
            if (cast && hp[humanIndex] > 0f && boltCooldown <= 0.00000001)
            {
                if (aim.LengthSquared() < .000001f)
                {
                    var nearest = Target(humanIndex, cfg.Range, out _);
                    if (nearest >= 0) aim = motion.HeroAt(nearest).Position - human.Position;
                }
                bolts.Add(BoltMotion.Launch(human.Position, human.Facing, aim, cfg));
                boltCooldown = cfg.Cooldown;
                BoltCastTick = TickIndex;
            }

            var write = 0;
            for (var i = 0; i < bolts.Count; i++)
            {
                var bolt = BoltMotion.Advance(bolts[i], cfg);
                var target = -1;
                var closest = float.PositiveInfinity;
                for (var j = 0; j < hp.Length; j++)
                {
                    var hero = motion.HeroAt(j);
                    // A body killed this tick still intercepts a later projectile, but takes no damage.
                    if (hero.Spec.Team == human.Spec.Team || (hp[j] <= 0f && deathTick[j] != TickIndex) ||
                        !BoltMotion.Touches(bolt, cfg, hero.Position, hero.Spec.BodyRadius)) continue;
                    var distance = Vector2.Distance(bolt.Position, hero.Position);
                    if (target >= 0 && distance >= closest - .0001f) continue;
                    closest = distance;
                    target = j;
                }

                if (target >= 0)
                    Damage(target, cfg.Damage, human.Spec.Team);
                else if (bolt.Life > 0.0)
                    bolts[write++] = bolt;
            }
            if (write < bolts.Count)
                bolts.RemoveRange(write, bolts.Count - write);
        }

        private int Target(int attacker, float reach, out float closest)
        {
            var a = motion.HeroAt(attacker);
            closest = reach;
            var target = -1;
            for (var i = 0; i < hp.Length; i++)
            {
                var e = motion.HeroAt(i);
                if (hp[i] <= 0f || e.Spec.Team == a.Spec.Team) continue;
                var edge = Math.Max(0f, Vector2.Distance(a.Position, e.Position) - e.Spec.BodyRadius);
                if (edge > closest || (edge == closest && target >= 0)) continue;
                closest = edge;
                target = i;
            }

            return target;
        }

        private static uint SecondsToTicks(float seconds) =>
            (uint)Math.Round(seconds * MatchMotion.TickRate, MidpointRounding.AwayFromZero);
    }
}
