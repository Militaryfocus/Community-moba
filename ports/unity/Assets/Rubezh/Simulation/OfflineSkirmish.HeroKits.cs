#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    public sealed partial class OfflineSkirmish
    {
        // Field names intentionally match the original hero_*.json files (Unity JsonUtility).
        [Serializable] public sealed class KitSpec
        {
            public string id = "";
            public KitSkill[] skills = Array.Empty<KitSkill>();
            public KitPassive? passive;
            public KitEnhance? basic_enhance;
        }

        [Serializable] public sealed class KitSkill
        {
            public string kind = "", short_key = "", name_key = "", target = "";
            public string movement_mode = "", projectile_terrain = "";
            public float range, speed, radius, damage, spawn_offset, cooldown, stun_sec, place_frac, windup_sec, dot_sec;
            public float amount, duration_sec, slow_sec, slow_mult, root_sec, mult, taunt_sec, damage_reduction;
            public float vision_reveal_sec, invisibility_sec, vision_radius;
            public bool vision_reveals_brush;

            internal BoltMotion.Config Bolt => new BoltMotion.Config(range, speed, radius, damage, spawn_offset, cooldown);
        }

        [Serializable] public sealed class KitPassive
        {
            public string kind = "";
            public float threshold, shield_frac, duration_sec, icd_sec;
        }

        [Serializable] public sealed class KitEnhance
        {
            public int every;
            public float cone_deg, range, mult;
        }

        [Serializable] public sealed class KitBotPolicy
        {
            public int[] skill_order = Array.Empty<int>();
            public float support_hp_frac, self_shield_hp_frac, self_shield_foe_dist;
            public float dash_min_hp_frac, dash_min_range_frac, chase_foe_hp_frac, chase_max_dist;
        }

        // Optional QA bot casting. Does not replace the original Godot movement/retreat AI.
        public KitBotPolicy? BotSkillPolicy { get; set; }
        private static readonly int[] defaultKitOrder = { 1, 2, 3 };

        private sealed class KitState
        {
            public KitSpec? Spec;
            public readonly uint[] Ready = new uint[3], Cue = new uint[3];
            public uint Slowed, Rooted, Hasted, Reducing, Taunted, PassiveReady;
            public float Slow = 1f, Haste = 1f, DamageFactor = 1f;
            public int Taunter = -1, Landed;
        }

        private readonly struct KitBolt
        {
            public readonly int Owner;
            public readonly KitSkill Skill;
            public readonly BoltMotion.State Motion;
            public readonly float UpgradedDamage;
            public KitBolt(int owner, KitSkill skill, BoltMotion.State state, float upgradedDamage)
            { Owner = owner; Skill = skill; Motion = state; UpgradedDamage = upgradedDamage; }
        }

        private sealed class KitZone
        {
            public readonly int Owner;
            public readonly KitSkill Skill;
            public readonly SkillTiming.Field Field;
            public uint AlreadyControlled;
            public KitZone(int owner, KitSkill skill, SkillTiming.Field field)
            { Owner = owner; Skill = skill; Field = field; }
        }

        private bool kitVisionEnabled;
        private KitState[] rosterKits = Array.Empty<KitState>();
        private readonly List<KitBolt> kitBolts = new List<KitBolt>();
        private readonly List<KitZone> kitZones = new List<KitZone>();
        public int KitProjectileCount => kitBolts.Count;
        public BoltMotion.State KitProjectileAt(int index) => kitBolts[index].Motion;
        public (int Owner, bool Hostile) KitProjectileVisualOwner(int index, int team) =>
            PersistentSkillVisualOwner(kitBolts[index].Owner, team);
        public bool KitProjectileVisible(int index, int team)
        {
            var shot = kitBolts[index];
            return !UsesTeamVision || motion.HeroAt(shot.Owner).Spec.Team == team ||
                CanSeePoint(team, shot.Motion.Position);
        }
        public int KitFieldCount => kitZones.Count;
        public SkillTiming.Field KitFieldAt(int index) => kitZones[index].Field;
        public (int Owner, bool Hostile) KitFieldVisualOwner(int index, int team) =>
            PersistentSkillVisualOwner(kitZones[index].Owner, team);

        // A visible threat needs a warning but not the hidden caster's identity.
        private (int Owner, bool Hostile) PersistentSkillVisualOwner(int owner, int team)
        {
            bool hostile = motion.HeroAt(owner).Spec.Team != team;
            return (hostile && (hp[owner] <= 0f || !CanSeeHero(team, owner)) ? -1 : owner, hostile);
        }
        public bool KitFieldVisible(int index, int team)
        {
            var zone = kitZones[index];
            if (UsesTeamVision) return motion.HeroAt(zone.Owner).Spec.Team == team || CanSeePoint(team, zone.Field.Center);
            return motion.HeroAt(zone.Owner).Spec.Team == team || CanSeeHero(team, zone.Owner) ||
                (TickIndex >= zone.Field.StartsAt && CanSeePoint(team, zone.Field.Center));
        }
        public uint HeroSkillCue(int heroIndex, int slot) =>
            rosterKits.Length > heroIndex && heroIndex >= 0 && slot >= 1 && slot <= 3 ? rosterKits[heroIndex].Cue[slot - 1] : 0;

        private void InitKits(IReadOnlyDictionary<int, KitSpec>? kits)
        {
            if (kits == null || kits.Count == 0) return;
            rosterKits = new KitState[hp.Length];
            for (int i = 0; i < rosterKits.Length; i++)
            {
                var state = rosterKits[i] = new KitState();
                if (!kits.TryGetValue(motion.HeroAt(i).Spec.Id, out var spec)) continue;
                if (spec.skills == null || spec.skills.Length != 3)
                    throw new ArgumentException("Expected three skills for " + spec.id, nameof(kits));
                foreach (var skill in spec.skills)
                {
                    if (skill == null || !KitPositive(skill.cooldown))
                        throw new ArgumentException("Invalid skill cooldown for " + spec.id, nameof(kits));
                    if(!ValidVisionDuration(skill.vision_reveal_sec)||!ValidVisionDuration(skill.invisibility_sec) ||
                       (skill.vision_reveal_sec>0f && skill.kind is not ("projectile" or "target" or "dash" or "aoe")) ||
                       (skill.invisibility_sec>0f && skill.kind!="haste") ||
                       !(skill.vision_radius>=0f && skill.vision_radius<=120f) ||
                       (skill.vision_radius>0f && skill.kind!="aoe") ||
                       (skill.vision_reveals_brush && skill.vision_radius<=0f))
                        throw new ArgumentException("Invalid vision effect for " + spec.id);
                    kitVisionEnabled |= skill.vision_radius>0f;
                    switch (skill.kind)
                    {
                        case "projectile":
                            _ = skill.Bolt;
                            if((skill.projectile_terrain ?? "") is not ("" or "pass" or "stop"))
                                throw new ArgumentException("Unknown projectile terrain policy for " + spec.id);
                            break;
                        case "target": case "dash": case "aoe":
                            if(skill.kind=="dash") _=MapMotion.ParseTravel(skill.movement_mode ?? "");
                            if (!KitPositive(skill.range))
                                throw new ArgumentException("Invalid skill range for " + spec.id, nameof(kits));
                            break;
                        case "shield": case "heal": case "haste": case "warcry": break;
                        default: throw new ArgumentException("Unknown skill " + skill.kind + " for " + spec.id, nameof(kits));
                    }
                }
                state.Spec = spec;
            }
        }

        // A configured scouting field contributes only during its actual
        // active lifetime. Ordinary damage zones never grant team sight.
        private bool KitVisionSees(int team,Vector2 point,float radius,int brushGroup)
        {
            if(!kitVisionEnabled)return false;
            foreach(var zone in kitZones)
            {
                if(zone.Skill.vision_radius<=0f || !zone.Field.Active(TickIndex) ||
                    motion.HeroAt(zone.Owner).Spec.Team!=team)continue;
                float reach=zone.Skill.vision_radius+Math.Max(0f,radius);
                if(Vector2.DistanceSquared(zone.Field.Center,point)>reach*reach ||
                    (brushGroup>=0 && !zone.Skill.vision_reveals_brush && BrushAt(zone.Field.Center)!=brushGroup) ||
                    !motion.ClearSight(zone.Field.Center,point))continue;
                return true;
            }
            return false;
        }

        private static bool ValidVisionDuration(float v) => v>=0f && v<=120f;
        private static bool KitPositive(float v) => v > 0f && !float.IsInfinity(v);
        private bool HasLocalKit => rosterKits.Length > 0 && rosterKits[humanIndex].Spec != null;
        private KitSkill? LocalKitSkill(int slot) => HasLocalKit && slot >= 1 && slot <= 3
            ? rosterKits[humanIndex].Spec!.skills[slot - 1] : null;
        private float KitCooldown(int slot) => LocalKitSkill(slot) != null && rosterKits[humanIndex].Ready[slot - 1] > TickIndex
            ? (rosterKits[humanIndex].Ready[slot - 1] - TickIndex) / (float)MatchMotion.TickRate : 0f;
        private uint KitCue(int slot) => HeroSkillCue(humanIndex, slot);
        private bool KitNeedsDirection(int slot)
        {
            var skill = LocalKitSkill(slot);
            return skill != null && (skill.kind == "dash" || skill.kind == "projectile" || skill.kind == "target" ||
                (skill.kind == "aoe" && skill.place_frac > 0f));
        }

        private float KitSpeedFactor(int i, uint tick)
        {
            if (rosterKits.Length == 0) return 1f;
            var state = rosterKits[i];
            return (tick < state.Slowed ? state.Slow : 1f) * (tick < state.Hasted ? state.Haste : 1f);
        }

        private int KitTaunter(int i, uint tick)
        {
            if (rosterKits.Length == 0) return -1;
            var state = rosterKits[i];
            return tick < state.Taunted && state.Taunter >= 0 && hp[state.Taunter] > 0f ? state.Taunter : -1;
        }

        // Null means normal movement. Root stops movement but does not stop non-dash casts or attacks.
        private Vector2? KitMove(int i, bool isHuman, Vector2 move)
        {
            if (rosterKits.Length == 0) return null;
            var tick = TickIndex + 1;
            if (tick < rosterKits[i].Rooted) return Vector2.Zero;
            var taunter = KitTaunter(i, tick);
            if (taunter < 0) return null;
            var actor = motion.HeroAt(i);
            // Keep the control effect active, but cannot steer to coordinates
            // of a hidden provocateur. Resume only when team sight returns.
            if(UsesTeamVision && !CanSeeHero(actor.Spec.Team,taunter))return Vector2.Zero;
            var foe = motion.HeroAt(taunter);
            var offset = foe.Position - actor.Position;
            return offset.Length() - foe.Spec.BodyRadius > attacks[i].Range ? offset : Vector2.Zero;
        }

        private int KitAttackTarget(int i, float range, out bool forced)
        {
            var taunter = KitTaunter(i, TickIndex);
            forced = taunter >= 0;
            if (!forced) return Target(i, range, out _);
            if(UsesTeamVision && !CanSeeHero(motion.HeroAt(i).Spec.Team,taunter))return -1;
            var foe = motion.HeroAt(taunter);
            return Vector2.Distance(motion.HeroAt(i).Position, foe.Position) - foe.Spec.BodyRadius <= range ? taunter : -1;
        }

        private float KitDamageFactor(int i) => rosterKits.Length > 0 && TickIndex < rosterKits[i].Reducing
            ? rosterKits[i].DamageFactor : 1f;

        private void KitAfterDamage(int i)
        {
            if (rosterKits.Length == 0) return;
            var state = rosterKits[i];
            var passive = state.Spec?.passive;
            if (passive == null || passive.kind != "low_hp_shield" || hp[i] <= 0f || TickIndex < state.PassiveReady) return;
            var max = MaxHealth(i);
            if (hp[i] >= max * passive.threshold) return;
            shields[i] = Math.Max(TickIndex < shieldUntil[i] ? shields[i] : 0f, max * passive.shield_frac);
            shieldUntil[i] = TickIndex + SkillTiming.Ticks(passive.duration_sec);
            state.PassiveReady = TickIndex + SkillTiming.Ticks(passive.icd_sec);
        }

        private float KitBasicMultiplier(int i)
        {
            if (rosterKits.Length == 0) return 1f;
            var s = rosterKits[i];
            var e = s.Spec?.basic_enhance;
            return e != null && e.every > 0 && s.Landed + 1 >= e.every ? e.mult : 1f;
        }

        private void KitBasicLanded(int i, int primary)
        {
            if (rosterKits.Length == 0) return;
            var s = rosterKits[i];
            var enhance = s.Spec?.basic_enhance;
            if (enhance == null || enhance.every <= 0 || ++s.Landed < enhance.every) return;
            s.Landed = 0;
            var actor = motion.HeroAt(i);
            var team = actor.Spec.Team;
            var facing = new Vector2(MathF.Cos(actor.Facing), MathF.Sin(actor.Facing));
            float range = enhance.range;
            if (primary >= 0)
            {
                var target = motion.HeroAt(primary);
                range = Math.Max(range, Vector2.Distance(actor.Position, target.Position) - target.Spec.BodyRadius);
            }
            float damage = (attacks[i].Damage + AttackDamageBonus(i)) * LevelPower(i) * enhance.mult;
            float dot = MathF.Cos(enhance.cone_deg * MathF.PI / 360f);
            for (int j = 0; j < hp.Length; j++)
            {
                var other = motion.HeroAt(j);
                if (j != primary && hp[j] > 0f && other.Spec.Team != team &&
                    InKitCone(actor.Position, facing, other.Position, other.Spec.BodyRadius, range, dot))
                    Damage(j, damage, team, source: i);
            }
            // When the primary was not a tracked hero, the lane layer may already have hit a creep.
            if (primary < 0 || Lanes == null) return;
            foreach (var creep in Lanes.Creeps)
                if (creep.Health > 0f && creep.Team != team &&
                    InKitCone(actor.Position, facing, creep.Position,creep.BodyRadius, range, dot))
                    Lanes.DamageCreep(creep,damage,i,this);
        }

        private static bool InKitCone(Vector2 origin, Vector2 facing, Vector2 target, float targetRadius, float range, float dot)
        {
            var offset = target - origin;
            float length = offset.Length();
            return length - targetRadius <= range && (length <= 0f || Vector2.Dot(facing, offset) >= dot * length);
        }

        private void ResetKit(int i)
        {
            if (rosterKits.Length == 0) return;
            var state = rosterKits[i];
            state.Slowed = state.Rooted = state.Hasted = state.Reducing = state.Taunted = 0;
            state.Slow = state.Haste = state.DamageFactor = 1f;
            state.Taunter = -1;
            state.Landed = 0;
            Array.Clear(state.Ready, 0, state.Ready.Length);
            // Cue sequence and passive internal cooldown are match-time values, not animation state.
        }

        private void TickKits(int localSlot, Vector2? aim, Vector2 move)
        {
            if (rosterKits.Length == 0) return;
            if (localSlot >= 1 && localSlot <= 3)
                TryKitCast(humanIndex, localSlot - 1, aim, move);
            if (BotSkillPolicy != null)
                for (int i = 0; i < rosterKits.Length; i++)
                    if (BotScrimmage || i != humanIndex) TickBotKit(i, BotSkillPolicy);
            TickKitBolts();
            TickKitZones();
        }

        private void TickBotKit(int i, KitBotPolicy policy)
        {
            var state = rosterKits[i];
            if (state.Spec == null || hp[i] <= 0f || recall?.Active(i) == true || TickIndex < blockActionUntil[i] || KitTaunter(i, TickIndex) >= 0) return;
            var actor = motion.HeroAt(i);
            int foe = Target(i, float.PositiveInfinity, out float dist, false);
            var enemy = foe >= 0 ? motion.HeroAt(foe) : default;
            var offset = foe >= 0 ? enemy.Position - actor.Position : Vector2.Zero;
            var hpFraction = hp[i] / MaxHealth(i);
            var order = policy.skill_order?.Length > 0 ? policy.skill_order : defaultKitOrder;
            foreach (int slot in order)
            {
                if (slot < 1 || slot > 3 || TickIndex < state.Ready[slot - 1]) continue;
                var skill = state.Spec.skills[slot - 1];
                var intent = Intent(i);
                if ((intent == BotIntent.Retreat || intent == BotIntent.Guardian || intent == BotIntent.Camp || intent == BotIntent.River) &&
                    skill.kind != "heal" && skill.kind != "shield") continue;
                if (intent == BotIntent.Opening && (foe < 0 || dist > attacks[i].Range) &&
                    skill.kind != "heal" && skill.kind != "shield") continue;
                Vector2? aim = offset;
                bool cast = false;
                switch (skill.kind)
                {
                    case "projectile":
                    case "target":
                        cast = foe >= 0 && dist <= skill.range;
                        break;
                    case "aoe":
                        cast = foe >= 0 && dist <= skill.range * skill.place_frac + skill.radius;
                        aim = offset / skill.range;
                        break;
                    case "dash":
                        cast = foe >= 0 && skill.damage > 0f && hpFraction > policy.dash_min_hp_frac &&
                            dist > attacks[i].Range * policy.dash_min_range_frac && dist <= skill.range + skill.radius;
                        break;
                    case "heal":
                        int wounded = WeakestKitAlly(i, skill.radius);
                        cast = hp[wounded] / MaxHealth(wounded) < policy.support_hp_frac;
                        break;
                    case "shield":
                        int holder = skill.target == "ally" ? WeakestKitAlly(i, skill.range) : i;
                        bool needs = holder != i ? hp[holder] / MaxHealth(holder) < policy.support_hp_frac :
                            hpFraction < policy.self_shield_hp_frac && dist < policy.self_shield_foe_dist;
                        cast = needs && (TickIndex >= shieldUntil[holder] || shields[holder] <= 0f);
                        break;
                    case "haste":
                        cast = foe >= 0 && hp[foe] / MaxHealth(foe) < policy.chase_foe_hp_frac &&
                            dist > attacks[i].Range && dist < policy.chase_max_dist;
                        break;
                    case "warcry":
                        cast = foe >= 0 && dist - enemy.Spec.BodyRadius <= skill.radius;
                        break;
                }
                if (cast && TryKitCast(i, slot - 1, aim, Vector2.Zero)) return;
            }
        }

        private bool TryKitCast(int i, int slot, Vector2? aim, Vector2 move)
        {
            var state = rosterKits[i];
            if (state.Spec == null || hp[i] <= 0f || TickIndex < state.Ready[slot] ||
                TickIndex < blockActionUntil[i] || KitTaunter(i, TickIndex) >= 0) return false;
            var skill = state.Spec.skills[slot];
            var actor = motion.HeroAt(i);
            var team = actor.Spec.Team;
            var power = SkillPowerFactor(i, slot, skill.name_key);
            var upgradedDamage = skill.damage * power;
            var levelPower=LevelPower(i);var damagePower=SkillDamagePower(i);
            switch (skill.kind)
            {
                case "projectile":
                {
                    var aimVector = aim.GetValueOrDefault();
                    if (!aim.HasValue) FindProjectileTap(i, skill.range, out aimVector);
                    var bolt=BoltMotion.Launch(actor.Position, actor.Facing, aimVector, skill.Bolt);
                    float launchWall=skill.projectile_terrain=="stop"?motion.ProjectileEntry(actor.Position,bolt.Position,skill.radius):float.PositiveInfinity;
                    if(float.IsPositiveInfinity(launchWall))
                        kitBolts.Add(new KitBolt(i, skill, bolt, upgradedDamage));
                    else SkillVisual(SkillVisualKind.Impact,i,slot+1,-1,actor.Position,
                        Vector2.Lerp(actor.Position,bolt.Position,launchWall),.45f);
                    break;
                }
                case "target":
                {
                    var target = aim.HasValue ? AimedKitTarget(i, skill.range, aim.Value) : Target(i, skill.range, out _, false);
                    if (target < 0) return false;
                    RevealToTeam(team,target,skill.vision_reveal_sec);
                    SkillVisual(SkillVisualKind.Link, i, slot+1, target, actor.Position, motion.HeroAt(target).Position);
                    Damage(target,upgradedDamage*damagePower,team,source:i);
                    ApplyKitControl(target, skill);
                    break;
                }
                case "aoe":
                    kitZones.Add(new KitZone(i, skill, PlaceKitField(i, skill, aim, power)));
                    break;
                case "dash":
                {
                    if (TickIndex < state.Rooted) return false;
                    var direction = aim.GetValueOrDefault();
                    if (!aim.HasValue || direction.LengthSquared() < .000001f)
                    {
                        var target = Target(i, skill.range, out _, false);
                        direction = target >= 0 ? motion.HeroAt(target).Position - actor.Position : move;
                    }
                    CaptureSkillBrushTransition();
                    motion.DashHero(i, Direction(direction, actor.Facing), skill.damage == 0f ? skill.range * power : skill.range,
                        MapMotion.ParseTravel(skill.movement_mode ?? ""));
                    var center = motion.HeroAt(i).Position;
                    SkillVisual(SkillVisualKind.Dash,i,slot+1,i,actor.Position,center,skill.radius);
                    for (int j = 0; j < hp.Length; j++)
                    {
                        var foe = motion.HeroAt(j);
                        if (hp[j] <= 0f || foe.Spec.Team == team || Vector2.Distance(center, foe.Position) - foe.Spec.BodyRadius > skill.radius) continue;
                        RevealToTeam(team,j,skill.vision_reveal_sec);
                        if (skill.damage > 0f) Damage(j,upgradedDamage*damagePower,team,source:i);
                        ApplyKitControl(j, skill);
                    }
                    if (skill.damage > 0f || skill.stun_sec > 0f)
                        Lanes?.HitCreepsWithDash(team, center, skill.radius,upgradedDamage*damagePower,
                            TickIndex+SkillTiming.Ticks(skill.stun_sec)+1,i,this);
                    break;
                }
                case "shield":
                {
                    int holder = skill.target == "ally" ? WeakestKitAlly(i, skill.range) : i;
                    shields[holder] = skill.amount * levelPower * power;
                    shieldUntil[holder] = TickIndex + SkillTiming.Ticks(skill.duration_sec);
                    SkillVisual(SkillVisualKind.Shield,i,slot+1,holder,actor.Position,motion.HeroAt(holder).Position,1f,shields[holder]);
                    break;
                }
                case "heal":
                    for (int j = 0; j < hp.Length; j++)
                    {
                        var ally = motion.HeroAt(j);
                        if (hp[j] > 0f && ally.Spec.Team == team && Vector2.DistanceSquared(actor.Position, ally.Position) <= skill.radius * skill.radius)
                        {
                            float before=hp[j];
                            hp[j] = Math.Min(MaxHealth(j), hp[j] + skill.amount * levelPower * power);
                            if (hp[j]>before)
                                SkillVisual(SkillVisualKind.Heal,i,slot+1,j,actor.Position,ally.Position,.8f,hp[j]-before);
                        }
                    }
                    break;
                case "haste":
                    state.Hasted = TickIndex + SkillTiming.Ticks(skill.duration_sec * power);
                    state.Haste = Math.Clamp(skill.mult, 1f, 2f);
                    break;
                case "warcry":
                    state.Reducing = TickIndex + SkillTiming.Ticks(skill.duration_sec * power);
                    state.DamageFactor = Math.Clamp(1f - skill.damage_reduction, 0f, 1f);
                    for (int j = 0; j < hp.Length; j++)
                    {
                        var foe = motion.HeroAt(j);
                        if (hp[j] <= 0f || foe.Spec.Team == team || Vector2.Distance(actor.Position, foe.Position) - foe.Spec.BodyRadius > skill.radius) continue;
                        if (skill.taunt_sec <= 0f) continue;
                        float duration = ScaleControl(skill.taunt_sec, HardControlFactor(j));
                        rosterKits[j].Taunter = i;
                        rosterKits[j].Taunted = Math.Max(rosterKits[j].Taunted, TickIndex + SkillTiming.Ticks(duration));
                    }
                    break;
                default: return false;
            }
            state.Ready[slot] = TickIndex + Math.Max(1u, SkillTiming.Ticks(skill.cooldown * SkillCooldownFactor(i, slot)));
            RevealHero(i);
            GrantInvisibility(i,skill.invisibility_sec);
            state.Cue[slot] = TickIndex;
            SkillVisual(SkillVisualKind.Cast,i,slot+1,i,motion.HeroAt(i).Position,motion.HeroAt(i).Position,
                skill.kind == "heal" || skill.kind == "warcry" ? skill.radius : .85f);
            return true;
        }

        private void ApplyKitControl(int target, KitSkill skill, bool hard = true)
        {
            if (hp[target] <= 0f) return;
            var state = rosterKits[target];
            if (hard && (skill.stun_sec > 0f || skill.root_sec > 0f))
            {
                float factor = HardControlFactor(target);
                if (skill.stun_sec > 0f)
                    blockActionUntil[target] = Math.Max(blockActionUntil[target],
                        TickIndex + SkillTiming.Ticks(ScaleControl(skill.stun_sec, factor)) + 1);
                if (skill.root_sec > 0f)
                    state.Rooted = Math.Max(state.Rooted, TickIndex + SkillTiming.Ticks(ScaleControl(skill.root_sec, factor)));
            }
            if (skill.slow_sec > 0f)
            {
                float mult = Math.Clamp(skill.slow_mult, .2f, 1f);
                state.Slow = TickIndex < state.Slowed ? Math.Min(state.Slow, mult) : mult;
                state.Slowed = Math.Max(state.Slowed, TickIndex + SkillTiming.Ticks(skill.slow_sec));
            }
        }

        private int WeakestKitAlly(int owner, float reach)
        {
            var actor = motion.HeroAt(owner);
            int best = owner;
            float bestFraction = hp[owner] / MaxHealth(owner);
            for (int i = 0; i < hp.Length; i++)
            {
                var other = motion.HeroAt(i);
                if (hp[i] <= 0f || other.Spec.Team != actor.Spec.Team ||
                    Vector2.DistanceSquared(other.Position, actor.Position) > reach * reach) continue;
                float fraction = hp[i] / MaxHealth(i);
                if (fraction >= bestFraction - .0001f) continue;
                best = i;
                bestFraction = fraction;
            }
            return best;
        }

        private SkillTiming.Field PlaceKitField(int i, KitSkill skill, Vector2? aim, float power = 1f)
        {
            var actor = motion.HeroAt(i);
            return SkillTiming.Field.Place(TickIndex, actor.Position, actor.Facing, skill.range, skill.place_frac, skill.radius,
                skill.damage * power, skill.windup_sec, skill.dot_sec, motion.HalfExtent, motion.Margin, aim);
        }

        private int AimedKitTarget(int owner, float range, Vector2 aim)
        {
            var actor = motion.HeroAt(owner);
            var dir = Direction(aim, actor.Facing);
            int best = -1;
            float bestAlignment = float.NegativeInfinity;
            for (int i = 0; i < hp.Length; i++)
            {
                var other = motion.HeroAt(i);
                if (hp[i] <= 0f || other.Spec.Team == actor.Spec.Team || !CanSeeHero(actor.Spec.Team, i)) continue;
                var offset = other.Position - actor.Position;
                float distance = offset.Length();
                if (distance > range) continue;
                float score = distance > 0f ? Vector2.Dot(dir, offset / distance) : 0f;
                if (score <= bestAlignment) continue;
                best = i;
                bestAlignment = score;
            }
            return best;
        }

        private bool FindProjectileTap(int i, float range, out Vector2 aim)
        {
            var actor = motion.HeroAt(i);
            int target = Target(i, range, out _, false);
            if (target >= 0) { aim = motion.HeroAt(target).Position - actor.Position; return true; }
            if (Lanes != null)
            {
                float best = range * range;
                aim = default;
                foreach (var creep in Lanes.Creeps)
                {
                    if (creep.Team == actor.Spec.Team || creep.Health <= 0f ||
                        (UsesTeamVision && !CanSeePoint(actor.Spec.Team,creep.Position,creep.BodyRadius))) continue;
                    var offset = creep.Position - actor.Position;
                    float distance = offset.LengthSquared();
                    if (distance > best || (distance == best && aim != default)) continue;
                    best = distance;
                    aim = offset;
                }
                if (aim != default) return true;
                for (int j = 0; j < Lanes.Objectives.BuildingCount; j++)
                {
                    var building = Lanes.Objectives.BuildingAt(j);
                    if (building.Team == actor.Spec.Team || building.Health <= 0f || Lanes.Objectives.IsProtected(j)) continue;
                    var offset = building.Position - actor.Position;
                    float maxDistance = range + Lanes.KitBuildingRadius(j);
                    float distance = offset.LengthSquared();
                    if (distance > maxDistance * maxDistance || (aim != default && distance >= best)) continue;
                    best = distance;
                    aim = offset;
                }
                if (aim != default) return true;
            }
            if (Guardian?.CanReceive(actor) == true && Vector2.Distance(actor.Position, Guardian.Position) <= range + Guardian.Radius &&
                CanSeeGuardian(actor.Spec.Team))
            { aim = Guardian.Position - actor.Position; return true; }
            var neutral = Neutrals?.AimTarget(this,actor);
            if (neutral.HasValue && Vector2.DistanceSquared(actor.Position, neutral.Value) <= range * range)
            { aim = neutral.Value - actor.Position; return true; }
            aim = default;
            return false;
        }

        private bool KitTapAim(int slot, out Vector2 aim)
        {
            aim = default;
            var skill = LocalKitSkill(slot);
            if (skill == null || Ended || hp[humanIndex] <= 0f) return false;
            var actor = motion.HeroAt(humanIndex);
            if (skill.kind == "projectile") return FindProjectileTap(humanIndex, skill.range, out aim);
            if (!KitNeedsDirection(slot)) return true;
            var target = Target(humanIndex, skill.range, out _, false);
            if (target < 0) return skill.kind == "dash";
            var offset = motion.HeroAt(target).Position - actor.Position;
            aim = skill.kind == "aoe" ? offset / skill.range : offset;
            return true;
        }

        private bool KitAimPreview(int slot, Vector2 aim, out Vector2 end, out float radius)
        {
            var actor = motion.HeroAt(humanIndex);
            end = actor.Position;
            radius = 0f;
            var skill = LocalKitSkill(slot);
            if (skill == null || Ended || hp[humanIndex] <= 0f) return false;
            switch (skill.kind)
            {
                case "projectile":
                    var bolt = BoltMotion.Launch(actor.Position, actor.Facing, aim, skill.Bolt);
                    end = bolt.Position + bolt.Direction * skill.range;
                    if(skill.projectile_terrain=="stop")
                    {
                        float entry=motion.ProjectileEntry(actor.Position,end,skill.radius);
                        if(!float.IsPositiveInfinity(entry))end=Vector2.Lerp(actor.Position,end,entry);
                    }
                    return true;
                case "dash":
                    end = motion.DashDestination(humanIndex, Direction(aim, actor.Facing), skill.damage == 0f
                        ? skill.range * SkillPowerFactor(humanIndex, slot - 1, skill.name_key) : skill.range,
                        MapMotion.ParseTravel(skill.movement_mode ?? ""));
                    return true;
                case "target":
                    int target = AimedKitTarget(humanIndex, skill.range, aim);
                    if (target < 0) return false;
                    end = motion.HeroAt(target).Position;
                    return true;
                case "aoe":
                    var zone = PlaceKitField(humanIndex, skill, aim);
                    end = zone.Center;
                    radius = zone.Radius;
                    return true;
                default: return false;
            }
        }

        private void TickKitBolts()
        {
            int keep = 0;
            for (int i = 0; i < kitBolts.Count; i++)
            {
                var shot = kitBolts[i];
                var skill = shot.Skill;
                var cfg = skill.Bolt;
                var bolt = BoltMotion.Advance(shot.Motion, cfg);
                Vector2? segmentStart=skill.projectile_terrain=="stop"?shot.Motion.Position:(Vector2?)null;
                float wallEntry=segmentStart.HasValue?motion.ProjectileEntry(segmentStart.Value,bolt.Position,cfg.Radius):float.PositiveInfinity;
                float Hit(Vector2 center,float radius)=>BoltMotion.ImpactScore(bolt,cfg,center,radius,segmentStart,wallEntry);
                var actor = motion.HeroAt(shot.Owner);
                var team = actor.Spec.Team;
                var best = float.PositiveInfinity;
                int hero = -1, building = -1;
                LaneCombat.Creep? creep = null;
                bool guardian = false;
                for (int j = 0; j < hp.Length; j++)
                {
                    var foe = motion.HeroAt(j);
                    if (foe.Spec.Team == team || (hp[j] <= 0f && deathTick[j] != TickIndex)) continue;
                    float distance = Hit(foe.Position,foe.Spec.BodyRadius);
                    if (distance >= best - .0001f) continue;
                    hero = j;
                    best = distance;
                }
                if (Guardian?.CanReceive(actor) == true)
                {
                    float distance = Hit(Guardian.Position,Guardian.Radius);
                    if (distance < best - .0001f) { guardian = true; best = distance; hero = -1; }
                }
                if (Lanes != null)
                {
                    for (int j = 0; j < Lanes.Objectives.BuildingCount; j++)
                    {
                        var b = Lanes.Objectives.BuildingAt(j);
                        if (b.Team == team || b.Health <= 0f || Lanes.Objectives.IsProtected(j)) continue;
                        float distance = Hit(b.Position,Lanes.KitBuildingRadius(j));
                        if (distance >= best - .0001f) continue;
                        building = j; best = distance; hero = -1; guardian = false;
                    }
                    foreach (var c in Lanes.Creeps)
                    {
                        if (c.Team == team || c.Health <= 0f) continue;
                        float distance = Hit(c.Position,c.BodyRadius);
                        if (distance >= best - .0001f) continue;
                        creep = c; best = distance; hero = building = -1; guardian = false;
                    }
                }
                float damage = shot.UpgradedDamage*SkillDamagePower(shot.Owner);
                if (Neutrals != null)
                {
                    var impactConfig = new BoltMotion.Config(cfg.Range, cfg.Speed, cfg.Radius, damage, cfg.SpawnOffset, cfg.Cooldown);
                    if (Neutrals.TryBoltHit(this, actor, bolt, impactConfig, best - .0001f,segmentStart,wallEntry)) continue;
                }
                if (hero >= 0)
                {
                    RevealToTeam(team,hero,skill.vision_reveal_sec);
                    SkillVisual(SkillVisualKind.Impact,shot.Owner,Array.IndexOf(rosterKits[shot.Owner].Spec!.skills,skill)+1,
                        hero,actor.Position,motion.HeroAt(hero).Position,.65f);
                    Damage(hero, damage, team, source: shot.Owner);
                    ApplyKitControl(hero, skill);
                }
                else if (guardian) Guardian!.ReceiveHit(this, actor, damage);
                else if (building >= 0) Lanes!.KitHitBuilding(building,team,damage,TickIndex,shot.Owner,this);
                else if (creep != null)
                {
                    Lanes!.DamageCreep(creep,damage,shot.Owner,this);
                    if (skill.stun_sec > 0f)
                        creep.StunnedUntil = Math.Max(creep.StunnedUntil, TickIndex + SkillTiming.Ticks(skill.stun_sec) + 1);
                }
                else if (!float.IsPositiveInfinity(wallEntry))
                {
                    var point=Vector2.Lerp(shot.Motion.Position,bolt.Position,wallEntry);
                    SkillVisual(SkillVisualKind.Impact,shot.Owner,Array.IndexOf(rosterKits[shot.Owner].Spec!.skills,skill)+1,
                        -1,actor.Position,point,.45f);
                }
                else if (bolt.Life > 0.0) kitBolts[keep++] = new KitBolt(shot.Owner, skill, bolt, shot.UpgradedDamage);
            }
            if (keep < kitBolts.Count) kitBolts.RemoveRange(keep, kitBolts.Count - keep);
        }

        private void TickKitZones()
        {
            int keep = 0;
            for (int k = 0; k < kitZones.Count; k++)
            {
                var entry = kitZones[k];
                var field = entry.Field;
                if (field.Active(TickIndex))
                {
                    var actor = motion.HeroAt(entry.Owner);
                    if (TickIndex == field.StartsAt)
                        SkillVisual(SkillVisualKind.Zone,entry.Owner,Array.IndexOf(rosterKits[entry.Owner].Spec!.skills,entry.Skill)+1,
                            -1,actor.Position,field.Center,field.Radius);
                    int team = actor.Spec.Team;
                    float damage = field.DamagePerTick*SkillDamagePower(entry.Owner);
                    for (int i = 0; i < hp.Length; i++)
                    {
                        var hero = motion.HeroAt(i);
                        if (hp[i] <= 0f || hero.Spec.Team == team || !field.Contains(hero.Position)) continue;
                        uint mask = 1u << i;
                        RevealToTeam(team,i,entry.Skill.vision_reveal_sec);
                        if ((entry.AlreadyControlled & mask) == 0)
                            SkillVisual(SkillVisualKind.Impact,entry.Owner,Array.IndexOf(rosterKits[entry.Owner].Spec!.skills,entry.Skill)+1,
                                i,actor.Position,hero.Position,.65f);
                        Damage(i, damage, team, source: entry.Owner);
                        ApplyKitControl(i, entry.Skill, (entry.AlreadyControlled & mask) == 0);
                        entry.AlreadyControlled |= mask;
                    }
                    Neutrals?.TryAreaDamage(this, actor, field.Center, field.Radius, damage);
                }
                if (field.EndsBefore > TickIndex + 1) kitZones[keep++] = entry;
            }
            if (keep < kitZones.Count) kitZones.RemoveRange(keep, kitZones.Count - keep);
        }
    }
}
