#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    // Offline QA simulation. Does not expose a network/state protocol.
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
        private readonly uint[] respawnAt, deathTick, lastShot, blockActionUntil;
        private readonly int[] shotTarget;
        private readonly Dictionary<int, Vector2> movement = new Dictionary<int, Vector2>();
        private readonly int[] kills = new int[2];
        private readonly uint endTick;
        private readonly BoltMotion.Config? boltConfig;
        private readonly SkillTiming.TargetSpec? chain;
        private readonly SkillTiming.FieldSpec? field;
        private readonly List<SkillTiming.Field> fields = new List<SkillTiming.Field>();
        private double chainCooldown, fieldCooldown;
        public float ChainCooldown => (float)chainCooldown;
        public float FieldCooldown => (float)fieldCooldown;
        public int FieldCount => fields.Count;
        public SkillTiming.Field FieldAt(int index) => fields[index];
        public uint ChainCastTick { get; private set; }
        public uint FieldCastTick { get; private set; }
        private readonly List<BoltMotion.State> bolts = new List<BoltMotion.State>();
        private double boltCooldown;
        private int humanIndex;
        public float BoltCooldown => (float)boltCooldown;
        public int BoltCount => bolts.Count;
        public uint BoltCastTick { get; private set; }
        public BoltMotion.State BoltAt(int index) => bolts[index];

        public uint TickIndex => motion.TickIndex;
        public LaneCombat? Lanes { get; }
        public bool Ended => TickIndex >= endTick || Lanes?.Objectives.Winner.HasValue == true;
        public int? WinningTeam => Ended ? Lanes?.WinnerAtTimeLimit() : null;
        public int Score(int team) => kills[team];
        public int PlayerCount => hp.Length;

        public OfflineSkirmish(MatchMotion motion, int humanId, IReadOnlyDictionary<int, BasicAttack> config,
            float baseRespawn, float respawnPerMinute, float maxRespawn, float matchLimit, BoltMotion.Config? boltConfig = null,
            SkillTiming.TargetSpec? chain = null, SkillTiming.FieldSpec? field = null, LaneCombat? lanes = null)
        {
            this.motion = motion;
            this.humanId = humanId;
            this.baseRespawn = baseRespawn;
            this.respawnPerMinute = respawnPerMinute;
            this.maxRespawn = maxRespawn;
            this.boltConfig = boltConfig;
            this.chain = chain;
            this.field = field;
            Lanes = lanes;
            endTick = SecondsToTicks(matchLimit);
            var lineup = motion.CopyHeroes();
            hp = new float[lineup.Length];
            attacks = new BasicAttack[lineup.Length];
            cooldown = new double[lineup.Length];
            respawnAt = new uint[lineup.Length];
            deathTick = new uint[lineup.Length];
            blockActionUntil = new uint[lineup.Length];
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

        public void Advance(Vector2 move, bool attackHeld, bool castBolt = false, Vector2 boltAim = default, int extraSkill = 0, Vector2? extraAim = null)
        {
            if (Ended) return;
            movement.Clear();
            for (var i = 0; i < hp.Length; i++)
            {
                cooldown[i] = Math.Max(0.0, cooldown[i] - 1.0 / MatchMotion.TickRate);
                if (hp[i] <= 0f || TickIndex + 1 < blockActionUntil[i]) continue;
                var e = motion.HeroAt(i);
                if (e.Spec.Id == humanId)
                {
                    movement.Add(e.Spec.Id, move);
                    continue;
                }

                var foe = Target(i, float.PositiveInfinity, out var edge);
                if (foe >= 0 && edge > attacks[i].Range)
                    movement.Add(e.Spec.Id, motion.HeroAt(foe).Position - e.Position);
                else if (foe < 0 && Lanes != null)
                    movement.Add(e.Spec.Id, Lanes.Approach(e));
            }

            motion.Advance(movement);
            TickExtraSpells(extraSkill, extraAim);
            if (boltConfig.HasValue)
                TickBolts(castBolt && extraSkill == 0, boltAim, boltConfig.Value);
            TickFields();

            for (var i = 0; i < hp.Length; i++)
            {
                if (hp[i] <= 0f || TickIndex < blockActionUntil[i] || cooldown[i] > 0.00000001 ||
                    (motion.HeroAt(i).Spec.Id == humanId && !attackHeld))
                    continue;

                var foe = Target(i, attacks[i].Range, out _);
                var actor = motion.HeroAt(i);
                if (foe < 0 && (Lanes == null || !Lanes.TryHeroAttack(actor, attacks[i].Range, attacks[i].Damage, TickIndex)))
                    continue;
                if (foe >= 0) Damage(foe, attacks[i].Damage, actor.Spec.Team);
                cooldown[i] = attacks[i].Cooldown;
                lastShot[i] = TickIndex;
                shotTarget[i] = foe >= 0 ? motion.HeroAt(foe).Spec.Id : 0;
            }

            if (Lanes != null && !Lanes.Objectives.Winner.HasValue) Lanes.Tick(this, motion);
            if (Lanes?.Objectives.Winner.HasValue == true) return;

            for (var i = 0; i < hp.Length; i++)
            {
                if (hp[i] > 0f || TickIndex < respawnAt[i]) continue;
                motion.ResetHero(i);
                hp[i] = motion.HeroAt(i).Spec.MaxHealth;
                respawnAt[i] = 0;
                cooldown[i] = 0;
                lastShot[i] = 0;
                shotTarget[i] = 0;
                blockActionUntil[i] = 0;
                if (i == humanIndex) boltCooldown = chainCooldown = fieldCooldown = 0.0;
            }
        }

        internal void ApplyLaneDamage(int target, float damage, int team) => Damage(target, damage, team, false);

        private void Damage(int target, float damage, int team, bool heroKill = true)
        {
            if (hp[target] <= 0f) return;
            hp[target] = Math.Max(0f, hp[target] - damage);
            if (hp[target] > 0f) return;

            if (heroKill) kills[team]++;
            deathTick[target] = TickIndex;
            var delay = baseRespawn + respawnPerMinute * TickIndex / MatchMotion.TickRate / 60f;
            respawnAt[target] = TickIndex + SecondsToTicks(Math.Max(1f, Math.Min(delay, maxRespawn)));
        }

        private void TickBolts(bool cast, Vector2 aim, BoltMotion.Config cfg)
        {
            boltCooldown = Math.Max(0.0, boltCooldown - 1.0 / MatchMotion.TickRate);
            var human = motion.HeroAt(humanIndex);
            if (cast && hp[humanIndex] > 0f && TickIndex >= blockActionUntil[humanIndex] && boltCooldown <= 0.00000001)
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

        private void TickExtraSpells(int extraSkill, Vector2? aim)
        {
            chainCooldown = Math.Max(0.0, chainCooldown - 1.0 / MatchMotion.TickRate);
            fieldCooldown = Math.Max(0.0, fieldCooldown - 1.0 / MatchMotion.TickRate);
            if (hp[humanIndex] <= 0f || TickIndex < blockActionUntil[humanIndex]) return;
            var caster = motion.HeroAt(humanIndex);
            if (extraSkill == 2 && chain.HasValue && chainCooldown <= .00000001)
            {
                var spell = chain.Value;
                var target = aim.HasValue ? AimedTarget(spell.Range, aim.Value) : Target(humanIndex, spell.Range, out _, false);
                if (target < 0) return;
                Damage(target, spell.Damage, caster.Spec.Team);
                var ticks = SkillTiming.Ticks(spell.Stun);
                if (hp[target] > 0f && ticks > 0)
                    blockActionUntil[target] = Math.Max(blockActionUntil[target], TickIndex + ticks + 1);
                chainCooldown = spell.Cooldown;
                ChainCastTick = TickIndex;
            }
            else if (extraSkill == 3 && field.HasValue && fieldCooldown <= .00000001)
            {
                var spell = field.Value;
                fields.Add(PlaceField(caster, spell, aim));
                FieldCastTick = TickIndex;
                fieldCooldown = spell.Cooldown;
            }
        }

        public bool TryTapAim(int slot, out Vector2 aim)
        {
            aim = default;
            var range = slot == 1 ? boltConfig?.Range : slot == 2 ? chain?.Range : slot == 3 ? field?.Range : null;
            if (!range.HasValue || hp[humanIndex] <= 0f || Ended) return false;
            var target = Target(humanIndex, range.Value, out _, false);
            if (target < 0) return false;
            var offset = motion.HeroAt(target).Position - motion.HeroAt(humanIndex).Position;
            aim = slot == 3 ? offset / range.Value : offset;
            return true;
        }

        public bool TryAimPreview(int slot, Vector2 aim, out Vector2 end, out float radius)
        {
            var caster = motion.HeroAt(humanIndex);
            end = caster.Position;
            radius = 0f;
            if (Ended || hp[humanIndex] <= 0f) return false;
            if (slot == 1 && boltConfig.HasValue)
            {
                var spell = boltConfig.Value;
                var bolt = BoltMotion.Launch(caster.Position, caster.Facing, aim, spell);
                end = bolt.Position + bolt.Direction * spell.Range;
                return true;
            }
            if (slot == 2 && chain.HasValue)
            {
                var target = AimedTarget(chain.Value.Range, aim);
                if (target < 0) return false;
                end = motion.HeroAt(target).Position;
                return true;
            }
            if (slot == 3 && field.HasValue)
            {
                var zone = PlaceField(caster, field.Value, aim);
                end = zone.Center;
                radius = zone.Radius;
                return true;
            }
            return false;
        }

        private SkillTiming.Field PlaceField(MatchMotion.HeroState caster, SkillTiming.FieldSpec spell, Vector2? aim) =>
            SkillTiming.Field.Place(TickIndex, caster.Position, caster.Facing, spell.Range,
                spell.Place, spell.Radius, spell.Damage, spell.Windup, spell.Duration, motion.HalfExtent, motion.Margin, aim);

        private int AimedTarget(float range, Vector2 aim)
        {
            var caster = motion.HeroAt(humanIndex);
            var extent = Math.Max(Math.Abs(aim.X), Math.Abs(aim.Y));
            var dir = extent > 0f && !float.IsInfinity(extent) && aim.LengthSquared() >= .000001f
                ? Vector2.Normalize(aim / extent)
                : new Vector2(MathF.Cos(caster.Facing), MathF.Sin(caster.Facing));
            var best = -1;
            var score = float.NegativeInfinity;
            for (var i = 0; i < hp.Length; i++)
            {
                var foe = motion.HeroAt(i);
                if (hp[i] <= 0f || foe.Spec.Team == caster.Spec.Team) continue;
                var offset = foe.Position - caster.Position;
                var squared = offset.LengthSquared();
                if (squared > range * range) continue;
                var alignment = squared > 0f ? Vector2.Dot(dir, offset / MathF.Sqrt(squared)) : 0f;
                if (alignment <= score) continue;
                score = alignment;
                best = i;
            }
            return best;
        }

        private void TickFields()
        {
            var team = motion.HeroAt(humanIndex).Spec.Team;
            var keep = 0;
            for (var i = 0; i < fields.Count; i++)
            {
                var zone = fields[i];
                if (zone.Active(TickIndex))
                {
                    for (var j = 0; j < hp.Length; j++)
                    {
                        var hero = motion.HeroAt(j);
                        if (hp[j] > 0f && hero.Spec.Team != team && zone.Contains(hero.Position))
                            Damage(j, zone.DamagePerTick, team);
                    }
                }
                if (zone.EndsBefore > TickIndex + 1)
                    fields[keep++] = zone;
            }
            if (keep < fields.Count) fields.RemoveRange(keep, fields.Count - keep);
        }

        private int Target(int attacker, float reach, out float closest, bool toEdge = true)
        {
            var a = motion.HeroAt(attacker);
            closest = reach;
            var target = -1;
            for (var i = 0; i < hp.Length; i++)
            {
                var e = motion.HeroAt(i);
                if (hp[i] <= 0f || e.Spec.Team == a.Spec.Team) continue;
                var edge = Math.Max(0f, Vector2.Distance(a.Position, e.Position) - (toEdge ? e.Spec.BodyRadius : 0f));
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
