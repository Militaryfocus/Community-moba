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
        private readonly uint[] respawnAt, lastShot;
        private readonly int[] shotTarget;
        private readonly Dictionary<int, Vector2> movement = new Dictionary<int, Vector2>();
        private readonly int[] kills = new int[2];
        private readonly uint endTick;

        public uint TickIndex => motion.TickIndex;
        public bool Ended => TickIndex >= endTick;
        public int Score(int team) => kills[team];
        public int PlayerCount => hp.Length;

        public OfflineSkirmish(MatchMotion motion, int humanId, IReadOnlyDictionary<int, BasicAttack> config,
            float baseRespawn, float respawnPerMinute, float maxRespawn, float matchLimit)
        {
            this.motion = motion;
            this.humanId = humanId;
            this.baseRespawn = baseRespawn;
            this.respawnPerMinute = respawnPerMinute;
            this.maxRespawn = maxRespawn;
            endTick = SecondsToTicks(matchLimit);
            var lineup = motion.CopyHeroes();
            hp = new float[lineup.Length];
            attacks = new BasicAttack[lineup.Length];
            cooldown = new double[lineup.Length];
            respawnAt = new uint[lineup.Length];
            lastShot = new uint[lineup.Length];
            shotTarget = new int[lineup.Length];
            var found = false;
            for (var i = 0; i < lineup.Length; i++)
            {
                var hero = lineup[i].Spec;
                hp[i] = hero.MaxHealth;
                attacks[i] = config[hero.Id];
                found |= hero.Id == humanId;
            }

            if (!found)
                throw new ArgumentException("Player is missing from the lineup.", nameof(humanId));
        }

        public PlayerFrame PlayerAt(int index) =>
            new PlayerFrame(motion.HeroAt(index), hp[index], respawnAt[index], lastShot[index], shotTarget[index]);

        public void Advance(Vector2 move, bool attackHeld)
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

            for (var i = 0; i < hp.Length; i++)
            {
                if (hp[i] <= 0f || cooldown[i] > 0.00000001 ||
                    (motion.HeroAt(i).Spec.Id == humanId && !attackHeld))
                    continue;

                var foe = Target(i, attacks[i].Range, out _);
                if (foe < 0) continue;
                var attacker = motion.HeroAt(i).Spec;
                hp[foe] = Math.Max(0f, hp[foe] - attacks[i].Damage);
                cooldown[i] = attacks[i].Cooldown;
                lastShot[i] = TickIndex;
                shotTarget[i] = motion.HeroAt(foe).Spec.Id;
                if (hp[foe] > 0f) continue;
                kills[attacker.Team]++;
                var delay = baseRespawn + respawnPerMinute * TickIndex / MatchMotion.TickRate / 60f;
                respawnAt[foe] = TickIndex + SecondsToTicks(Math.Max(1f, Math.Min(delay, maxRespawn)));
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
            }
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
