#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    public enum TargetPriority : byte { Effective, Nearest, HealthPercent }

    public sealed partial class OfflineSkirmish
    {
        // Field names intentionally match the original hero_*.json files (Unity JsonUtility).
        [Serializable] public sealed class KitSpec
        {
            public string id = "";
            public KitSkill[] skills = Array.Empty<KitSkill>();
            public KitPassive? passive;
            public KitEnhance? basic_enhance;
            public float map_group_guard_reduction,map_group_guard_radius;
        }

        [Serializable] public sealed class KitSkill
        {
            public string kind = "", short_key = "", name_key = "", desc_key = "", target = "";
            public string movement_mode = "", projectile_terrain = "";
            public float range, speed, radius, damage, spawn_offset, cooldown, stun_sec, place_frac, windup_sec, dot_sec;
            public float amount, duration_sec, slow_sec, slow_mult, root_sec, mult, taunt_sec, damage_reduction;
            public float vision_reveal_sec, invisibility_sec, vision_radius;
            public bool vision_reveals_brush;
            // Explicit map-target bitmask: heroes=1, minions=2, neutrals=4,
            // structures=8. Zero preserves legacy behavior outside MAP-001.
            public int map_target_mask;
            public float map_forced_distance, map_hook_pull_sec, cast_lock_sec;
            public int map_channel_hits;
            public float map_heal_budget;
            public float map_chain_radius, map_chain_fraction, map_pierce_fraction;
            public bool map_dash_stop_on_hero;
            public float map_guard_ally_fraction,map_guard_ally_range;
            public float map_barrier_radius,map_barrier_sec,map_trap_lifetime_sec;
            public float map_summon_sec,map_summon_hp,map_summon_body,map_summon_speed,map_summon_range,
                map_summon_cooldown,map_summon_damage,map_summon_sight,map_summon_leash;
            public bool map_trap_sight;
            public uint lab_delay_ticks;
            public float lab_distance,lab_share;
            public bool map_barrier_blocks_vision,map_barrier_blocks_projectile,map_barrier_allows_dash,map_barrier_allows_teleport,map_barrier_allows_flight;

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
            public float dash_min_hp_frac, dash_min_range_frac, kite_range_frac, chase_foe_hp_frac, chase_max_dist;
            public bool map_skill_tactics;
            public float farm_skill_min_hp_frac, farm_skill_reserve_range,tank_pre_shield_frac;
            public int lane_skill_min_targets;
        }

        // Optional QA bot casting. Does not replace the original Godot movement/retreat AI.
        public KitBotPolicy? BotSkillPolicy { get; set; }
        private static readonly int[] defaultKitOrder = { 1, 2, 3 };

        private sealed class KitState
        {
            public KitSpec? Spec;
            public readonly uint[] Ready = new uint[3], Cue = new uint[3];
            public uint Slowed, Rooted, Hasted, Reducing, Taunted, PassiveReady, CastingUntil;
            public float Haste = 1f, DamageFactor = 1f;
            // Only keep effects that can still become the strongest. A field
            // refreshing every tick replaces its previous entry.
            public readonly List<(float Factor,uint Until)> Slows = new(3);
            public int Taunter = -1, Landed;

            public void SlowUntil(uint now, float factor, uint end)
            {
                for(int k=Slows.Count-1;k>=0;k--)
                {
                    var s=Slows[k];
                    if(s.Until<=now || (s.Factor>=factor && s.Until<=end))Slows.RemoveAt(k);
                    else if(s.Factor<=factor && s.Until>=end)return;
                }
                Slows.Add((factor,end));
                Slowed=Math.Max(Slowed,end);
            }

            public float MovementFactor(uint tick)
            {
                float factor=1f;
                if(tick<Slowed)
                    foreach(var s in Slows)
                        if(tick<s.Until)factor=Math.Min(factor,s.Factor);
                return factor*(tick<Hasted?Haste:1f);
            }
        }

        private readonly struct KitBolt
        {
            public readonly int Owner;
            public readonly KitSkill Skill;
            public readonly BoltMotion.State Motion;
            public readonly float UpgradedDamage;
            public readonly Vector2 TraceFrom;
            public readonly LaneCombat.Creep? Pierced;
            public KitBolt(int owner, KitSkill skill, BoltMotion.State state, float upgradedDamage, Vector2 traceFrom, LaneCombat.Creep? pierced=null)
            {
                Owner=owner; Skill=skill; Motion=state; UpgradedDamage=upgradedDamage;
                TraceFrom=traceFrom; Pierced=pierced;
            }
        }

        private sealed class KitZone
        {
            public readonly int Owner;
            public readonly KitSkill Skill;
            public SkillTiming.Field Field;
            public uint TrapExpiresAt;
            public bool Quiet;
            public Vector2 CastFrom,Drift;
            public bool TrapTriggered, MapContact;
            public bool IsTrap=>TrapExpiresAt>0;
            public uint AlreadyControlled;
            public readonly HashSet<int> ControlledCreeps=new HashSet<int>();
            public KitZone(int owner, KitSkill skill, SkillTiming.Field field,bool typed)
            { Owner=owner;Skill=skill;Field=field;
                TrapExpiresAt=typed&&skill.map_trap_lifetime_sec>0f?field.StartsAt+Math.Max(1u,SkillTiming.Ticks(skill.map_trap_lifetime_sec)):0; }
            public bool Armed(uint tick)=>IsTrap&&!TrapTriggered&&tick>=Field.StartsAt&&tick<TrapExpiresAt;
            public bool Scouting(uint tick)=>IsTrap&&!TrapTriggered?!Quiet&&Skill.map_trap_sight&&Armed(tick):Field.Active(tick);
        }

        private bool kitVisionEnabled;
        private KitState[] rosterKits = Array.Empty<KitState>();
        private readonly List<KitBolt> kitBolts = new List<KitBolt>();
        private readonly List<(int Owner, KitSkill Skill, Vector2 Direction, float Damage, uint Release)> pendingHooks = new();
        private readonly List<(int Owner,int Target,uint End)> hookPulls = new();
        private readonly List<(int Owner,Vector2 From,uint Start,uint End)> hookReturns = new();
        public int HookVisualCount => kitBolts.Count+hookPulls.Count+hookReturns.Count;
        public bool TryHookVisual(int index,int team,out int owner,out Vector2 tip)
        {
            owner=-1;tip=Vector2.Zero;
            if(index<0||index>=HookVisualCount)return false;
            if(index<kitBolts.Count)
            {
                var b=kitBolts[index];if(b.Skill.map_hook_pull_sec<=0f||!KitProjectileVisible(index,team))return false;
                owner=b.Owner;tip=b.Motion.Position;
            }
            else if((index-=kitBolts.Count)<hookPulls.Count)
            {
                var p=hookPulls[index];if(hp[p.Target]<=0f||!CanSeeHero(team,p.Target))return false;
                owner=p.Owner;tip=motion.HeroAt(p.Target).Position;
            }
            else
            {
                var p=hookReturns[index-hookPulls.Count];owner=p.Owner;
                tip=Vector2.Lerp(p.From,motion.HeroAt(owner).Position,Math.Clamp((TickIndex-p.Start)/(float)Math.Max(1u,p.End-p.Start),0f,1f));
                if(motion.HeroAt(owner).Spec.Team!=team&&!CanSeePoint(team,tip))return false;
            }
            return hp[owner]>0f&&CanSeeHero(team,owner);
        }
        private void ReturnHook(int owner,Vector2 point)
        { if(hp[owner]>0f)hookReturns.Add((owner,point,TickIndex,TickIndex+SkillTiming.Ticks(.25f))); }
        private bool KitCasting(int i,uint tick) => ActiveSpell(i,8)||(rosterKits.Length>i && tick<rosterKits[i].CastingUntil);
        public bool HeroCastLocked(int i)=>i>=0&&i<hp.Length&&KitCasting(i,TickIndex);
        public bool KitProjectileIsHook(int index) => kitBolts[index].Skill.map_hook_pull_sec>0f;
        // The uninterruptible part is the physical pull. The residual stun
        // after the chain returns can be cleansed normally.
        internal bool IsSuppressed(int seat)
        {
            foreach(var pull in hookPulls)
                if(pull.Target==seat && pull.End>TickIndex && hp[seat]>0f && hp[pull.Owner]>0f)return true;
            return false;
        }
        private void TickHooks()
        {
            hookReturns.RemoveAll(p=>TickIndex>=p.End||hp[p.Owner]<=0f);
            for(int i=pendingHooks.Count-1;i>=0;i--)
            {
                var p=pendingHooks[i];
                if(hp[p.Owner]<=0f||TickIndex<blockActionUntil[p.Owner]||KitTaunter(p.Owner,TickIndex)>=0)
                {pendingHooks.RemoveAt(i);continue;}
                if(TickIndex<p.Release)continue;
                var actor=motion.HeroAt(p.Owner);
                var bolt=BoltMotion.Launch(actor.Position,actor.Facing,p.Direction,p.Skill.Bolt);
                kitBolts.Add(new KitBolt(p.Owner,p.Skill,bolt,p.Damage,actor.Position));
                pendingHooks.RemoveAt(i);
            }
            for(int i=hookPulls.Count-1;i>=0;i--)
            {
                var p=hookPulls[i];
                if(hp[p.Owner]<=0f||hp[p.Target]<=0f||TickIndex>=p.End){ReturnHook(p.Owner,motion.HeroAt(p.Target).Position);hookPulls.RemoveAt(i);continue;}
                var a=motion.HeroAt(p.Owner);var b=motion.HeroAt(p.Target);var delta=a.Position-b.Position;
                float distance=delta.Length();float left=distance-a.Spec.BodyRadius-b.Spec.BodyRadius-.12f;
                if(left<=.001f){ReturnHook(p.Owner,b.Position);hookPulls.RemoveAt(i);continue;}
                CaptureSkillBrushTransition();
                motion.ForceHero(p.Target,delta/distance,left/Math.Max(1f,p.End-TickIndex));
                var point=motion.HeroAt(p.Target).Position;
                if(Vector2.DistanceSquared(point,b.Position)<.000001f){ReturnHook(p.Owner,point);hookPulls.RemoveAt(i);}
            }
        }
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
        public bool KitFieldVortex(int index)=>kitZones[index].Skill.name_key=="SKILL_ASTERIA_HOLE_NAME";
        public bool KitFieldArmed(int index)=>kitZones[index].Armed(TickIndex);
        public bool KitFieldDealingDamage(int index)=>!kitZones[index].IsTrap||kitZones[index].TrapTriggered?
            kitZones[index].Field.Active(TickIndex):false;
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
                if(!(spec.map_group_guard_reduction>=0f&&spec.map_group_guard_reduction<=.5f&&spec.map_group_guard_radius>=0f&&spec.map_group_guard_radius<=10f)||
                    (spec.map_group_guard_reduction>0f&&spec.map_group_guard_radius<=0f))throw new ArgumentException("Invalid group guard for "+spec.id);
                if (spec.skills == null || spec.skills.Length != 3)
                    throw new ArgumentException("Expected three skills for " + spec.id, nameof(kits));
                foreach (var skill in spec.skills)
                {
                    if (skill == null || !KitPositive(skill.cooldown))
                        throw new ArgumentException("Invalid skill cooldown for " + spec.id, nameof(kits));
                    if(!(skill.map_guard_ally_fraction>=0f&&skill.map_guard_ally_fraction<=1f&&skill.map_guard_ally_range>=0f&&skill.map_guard_ally_range<=12f)||
                        (skill.map_guard_ally_fraction>0f&&(skill.kind!="shield"||skill.target!="self"||skill.map_guard_ally_range<=0f))||
                        (skill.map_dash_stop_on_hero&&(skill.kind!="dash"||skill.damage<=0f)))
                        throw new ArgumentException("Invalid guard or charge rule for "+spec.id);
                    if(!(skill.map_summon_sec>=0f&&skill.map_summon_sec<=20f)||
                        (skill.map_summon_sec>0f&&(skill.kind!="haste"||!(skill.map_summon_hp>0f&&skill.map_summon_hp<=3000f&&
                            skill.map_summon_body>=.15f&&skill.map_summon_body<=1f&&skill.map_summon_speed>0f&&skill.map_summon_speed<=10f&&
                            skill.map_summon_range>0f&&skill.map_summon_range<=8f&&skill.map_summon_cooldown>=.2f&&skill.map_summon_cooldown<=10f&&
                            skill.map_summon_damage>0f&&skill.map_summon_damage<=500f&&skill.map_summon_sight>=0f&&skill.map_summon_sight<=12f&&
                            skill.map_summon_leash>=2f&&skill.map_summon_leash<=12f))))
                        throw new ArgumentException("Invalid summon config for "+spec.id);
                    if(!(skill.map_trap_lifetime_sec>=0f&&skill.map_trap_lifetime_sec<=20f)||
                        (skill.map_trap_lifetime_sec>0f&&skill.kind!="aoe")||(skill.map_trap_sight&&skill.map_trap_lifetime_sec<=0f))
                        throw new ArgumentException("Invalid trap configuration for "+spec.id);
                    if(!(skill.map_barrier_radius>=0f&&skill.map_barrier_radius<=2f&&skill.map_barrier_sec>=0f&&skill.map_barrier_sec<=8f)||
                        ((skill.map_barrier_radius>0f||skill.map_barrier_sec>0f)&&(skill.kind!="aoe"||skill.map_barrier_radius<=0f||skill.map_barrier_sec<=0f)))
                        throw new ArgumentException("Invalid temporary barrier for "+spec.id);
                    if(float.IsNaN(skill.map_heal_budget)||float.IsInfinity(skill.map_heal_budget)||skill.map_heal_budget<0f||skill.map_heal_budget>5f)throw new ArgumentException("Invalid healing budget for "+spec.id);
                    if(!(skill.map_chain_fraction>=0f && skill.map_chain_fraction<=1f &&
                        skill.map_chain_radius>=0f && skill.map_chain_radius<=10f &&
                        skill.map_pierce_fraction>=0f && skill.map_pierce_fraction<=1f) ||
                        (skill.map_chain_fraction>0f)!=(skill.map_chain_radius>0f) ||
                        (skill.map_chain_fraction>0f && (skill.kind!="target" || !MapAllows(skill,HeroHit))) ||
                        (skill.map_pierce_fraction>0f && (skill.kind!="projectile" || !MapAllows(skill,CreepHit))))
                        throw new ArgumentException("Invalid chain or pierce configuration for "+spec.id);
                    if(!(skill.map_hook_pull_sec>=0f&&skill.map_hook_pull_sec<=1f&&skill.cast_lock_sec>=0f&&skill.cast_lock_sec<=3.5f)||
                        (skill.map_hook_pull_sec>0f&&(skill.kind!="projectile"||skill.projectile_terrain!="stop"||skill.windup_sec<0f||skill.windup_sec>1f||skill.map_target_mask!=1))||
                        skill.map_channel_hits<0||skill.map_channel_hits>6||(skill.map_channel_hits>0&&skill.kind!="aoe"))
                        throw new ArgumentException("Invalid cast timing for "+spec.id);
                    if(float.IsNaN(skill.map_forced_distance)||float.IsInfinity(skill.map_forced_distance)||Math.Abs(skill.map_forced_distance)>6f)throw new ArgumentException("Invalid forced movement for "+spec.id);
                    if(skill.map_target_mask<0||skill.map_target_mask>15)throw new ArgumentException("Invalid map target mask for "+spec.id);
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
                if(zone.Skill.vision_radius<=0f || !zone.Scouting(TickIndex) ||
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
        private static bool NeedsDirection(KitSkill skill) =>
            skill.kind is "dash" or "projectile" or "target" ||
            (skill.kind == "shield" && skill.target == "ally") ||
            (skill.kind == "aoe" && skill.place_frac > 0f);
        private bool KitNeedsDirection(int slot) => LocalKitSkill(slot) is {} skill &&
            (NeedsDirection(skill)||slot==1&&Experiment(humanIndex,KitExperiment.TIK_TRIAGE));

        private float KitSpeedFactor(int i, uint tick)
        {
            if (rosterKits.Length == 0) return 1f;
            return rosterKits[i].MovementFactor(tick);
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
            if (tick < rosterKits[i].Rooted || KitCasting(i,tick)) return Vector2.Zero;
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

        private TargetPriority[]? targetPriorities;
        public TargetPriority GetTargetPriority(int seat)
        {
            if ((uint)seat >= (uint)PlayerCount) throw new ArgumentOutOfRangeException(nameof(seat));
            return targetPriorities?[seat] ?? TargetPriority.Effective;
        }

        public void SetTargetPriority(int seat, TargetPriority priority)
        {
            if ((uint)seat >= (uint)PlayerCount) throw new ArgumentOutOfRangeException(nameof(seat));
            if ((byte)priority > (byte)TargetPriority.HealthPercent) throw new ArgumentOutOfRangeException(nameof(priority));
            targetPriorities ??= new TargetPriority[PlayerCount];
            targetPriorities[seat] = priority;
        }

        // A preview of the automatic hero pick. Explicit commands and team
        // orders are resolved separately. Reading this never commits an attack.
        public int AutoAttackTarget(int seat)
        {
            if ((uint)seat >= (uint)PlayerCount) throw new ArgumentOutOfRangeException(nameof(seat));
            return hp[seat] <= 0f ? -1 : KitAttackTarget(seat, attacks[seat].Range, out _, preview:true);
        }

        // Estimate the raw basic damage needed to remove the current pool.
        // Do not advance crit/mark counters or reveal a guard's hidden partner.
        private float EffectiveDurability(int source, int target)
        {
            int team = motion.HeroAt(source).Spec.Team;
            float raw = BasicPreview(source) + (Neutrals?.OrangeHeroDamage(source, TickIndex) ?? 0f);
            float personal = ActiveSkillShield(target), river = ActiveNeutralShield(target);
            float pool = hp[target] + Math.Max(personal, river);
            if (raw <= 0f) return pool;
            float dealt = IncomingDamage(target, raw, team, source, out _, basic:true, observerTeam:team);
            if (dealt <= 0f) return float.PositiveInfinity;
            if (personal >= river && personal > 0f)
                pool = hp[target] + personal / (1f + Math.Clamp(Gear(source).shield_break, 0f, .5f));
            return pool * (raw / dealt);
        }

        private int PreferredFoe(int i, float reach)
        {
            TargetPriority priority = GetTargetPriority(i);
            if (priority == TargetPriority.Nearest) return Target(i, reach, out _);
            var actor = motion.HeroAt(i);
            int best = -1;
            float score = float.PositiveInfinity, distance = float.PositiveInfinity;
            for (int j = 0; j < PlayerCount; j++)
            {
                var enemy = motion.HeroAt(j);
                if (hp[j] <= 0f || enemy.Spec.Team == actor.Spec.Team) continue;
                float edge = Math.Max(0f, Vector2.Distance(actor.Position, enemy.Position) - enemy.Spec.BodyRadius);
                if (edge > reach || !CanSeeHero(actor.Spec.Team, j)) continue;
                float value = priority == TargetPriority.HealthPercent ? hp[j] / MaxHealth(j) : EffectiveDurability(i, j);
                if (value > score || (value == score && edge >= distance)) continue;
                best = j;
                distance = edge;
                score = value;
            }
            return best;
        }

        private int KitAttackTarget(int i, float range, out bool forced, bool preview = false)
        {
            var taunter = KitTaunter(i, TickIndex);
            forced = taunter >= 0;
            // Tactical bots first consider their order, objective and wave.
            if (!forced) return !preview && UsesTactics(i) ? -1 : PreferredFoe(i, range);
            if(UsesTeamVision && !CanSeeHero(motion.HeroAt(i).Spec.Team,taunter))return -1;
            var foe = motion.HeroAt(taunter);
            return Vector2.Distance(motion.HeroAt(i).Position, foe.Position) - foe.Spec.BodyRadius <= range ? taunter : -1;
        }

        internal bool TeamGuardActive(int index, int observerTeam = -1)
        {
            if(Lanes?.HasThreeRoutes!=true||rosterKits.Length==0||hp[index]<=0f||
                rosterKits[index].Spec is not {} kit||kit.map_group_guard_reduction<=0f)return false;
            var actor=motion.HeroAt(index);float radius=kit.map_group_guard_radius;
            for(int j=0;j<PlayerCount;j++)
            {
                if(j==index||hp[j]<=0f)continue;
                var ally=motion.HeroAt(j);
                if(ally.Spec.Team==actor.Spec.Team&&Vector2.DistanceSquared(actor.Position,ally.Position)<=radius*radius&&
                    (observerTeam<0||CanSeeHero(observerTeam,j)))return true;
            }
            return false;
        }
        private float GroupGuardMultiplier(int index,int observerTeam = -1) =>
            TeamGuardActive(index,observerTeam) ? 1f - rosterKits[index].Spec!.map_group_guard_reduction : 1f;

        private float TeamGuardDamageFactor(int index,int source,int observerTeam = -1)
        {
            if(source<0||source>=PlayerCount||motion.HeroAt(source).Spec.Team==motion.HeroAt(index).Spec.Team)return 1f;
            return GroupGuardMultiplier(index,observerTeam);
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
            float previous=ActiveSkillShield(i);
            shields[i] = Math.Max(previous, max * passive.shield_frac);
            if(shields[i]>previous)AuditShield(i,i);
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
                // A cleave follows the struck hero even when kiting backwards.
                // Keep locomotion and the fallback direction for untargeted casts.
                var strike = target.Position - actor.Position;
                if (Lanes?.HasThreeRoutes == true && strike.LengthSquared() > .000001f)
                    facing = Vector2.Normalize(strike);
                range = Math.Max(range, strike.Length() - target.Spec.BodyRadius);
            }
            float damage = (attacks[i].Damage + AttackDamageBonus(i)) * BasicPower(i) * enhance.mult;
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
            if(i==humanIndex){spearSeat=-1;slamGuideUntil=0;}
            state.Slowed = state.Rooted = state.Hasted = state.Reducing = state.Taunted = state.CastingUntil = 0;
            pendingHooks.RemoveAll(p=>p.Owner==i);hookPulls.RemoveAll(p=>p.Owner==i||p.Target==i);hookReturns.RemoveAll(p=>p.Owner==i);
            state.Slows.Clear();
            state.Haste = state.DamageFactor = 1f;
            state.Taunter = -1;
            state.Landed = 0;
            // Ready holds absolute match ticks. A fresh roster already starts
            // at zero. Launched bolts and armed traps retain their own lifetime;
            // pending hooks and channelled effects cancel on death.
            // Cue sequence and passive internal cooldown are match-time values, not animation state.
        }

        private void TickKits(int localSlot, Vector2? aim, Vector2 move)
        {
            if (rosterKits.Length == 0) return;
            if(AlternateMapCombat)
            {
                // Both teams alternate priority deterministically across
                // ticks, including local input. No side is always resolved first.
                for(int order=0;order<rosterKits.Length;order++)
                {
                    int i=CombatActor(order);
                    if(IsControlled(i))
                    {
                        if(authorityInputs!=null)
                        {
                            var input=authorityInputs[i]!.Value;
                            if(input.Skill>=1&&input.Skill<=3)TryKitCast(i,input.Skill-1,input.Aim,input.Move);
                        }
                        else if(localSlot>=1&&localSlot<=3)TryKitCast(i,localSlot-1,aim,move);
                    }
                    else if(BotSkillPolicy!=null)TickBotKit(i,BotSkillPolicy);
                }
            }
            else
            {
                if(localSlot>=1&&localSlot<=3)TryKitCast(humanIndex,localSlot-1,aim,move);
                if(BotSkillPolicy!=null)
                    for(int i=0;i<rosterKits.Length;i++)if(BotScrimmage||i!=humanIndex)TickBotKit(i,BotSkillPolicy);
            }
            if(Training is {} drill&&drill.Battle is {} check&&check.Experiment!=KitExperiment.None)
            {
                if(check.Experiment!=KitExperiment.AST_CANCEL)LabRepeat(drill,check);
                EchoHowl(drill,check);
            }
            TickHooks();
            TickKitBolts();
            // A projectile landing on the exit tick interrupts the channel
            // before a voluntary release can replace the caster's recovery.
            if(Training is {} channel&&channel.Battle is {Experiment:KitExperiment.AST_CANCEL} stop)
                LabRepeat(channel,stop);
            TickKitZones();
            if(spearSeat>=0&&(TickIndex>=spearEnd||hp[humanIndex]<=0f||!CanSeeHero(LocalTeam,spearSeat)))
                spearSeat=-1;
        }

        // Leaps and phase strikes place their impact like aimed fields.
        // Rolls and contact charges always travel their configured distance.
        private static bool PlacedDash(KitSkill skill) => skill.damage>0f && !skill.map_dash_stop_on_hero;
        private static Vector2 DashAim(KitSkill skill,Vector2 offset)
        {
            if(!PlacedDash(skill))return offset;
            // Stop just short of the target instead of overlapping its model.
            float distance=offset.Length();
            if(distance<.001f)return Vector2.Zero;
            float gap=Math.Min(distance*.5f,skill.radius*.6f);
            return offset/distance*Math.Min(1f,(distance-gap)/skill.range);
        }
        private static float DashReach(KitSkill skill,Vector2 aim,float power=1f) =>
            PlacedDash(skill)?skill.range*Math.Min(1f,aim.Length()):
            skill.damage==0f?skill.range*power:skill.range;

        private Vector2 DashTap(int i,KitSkill skill,Vector2 move)
        {
            if(skill.damage<=0f)return move;
            var actor=motion.HeroAt(i);
            if(Lanes?.HasThreeRoutes==true&&skill.map_target_mask!=0)
            {
                var target=SelectMapSkillTarget(i,skill,skill.range,null);
                if(target.HasValue)return DashAim(skill,target.Value.Point-actor.Position);
            }
            else
            {
                int target=Target(i,skill.range,out _,false);
                if(target>=0)return DashAim(skill,motion.HeroAt(target).Position-actor.Position);
            }
            return Direction(move,actor.Facing);
        }

        // A charge ends at first physical enemy contact on its actual aim
        // ray. Preview/AI can consider only team-visible heroes; a blind
        // manual cast may collide physically, not auto-lock hidden targets.
        private float KitDashDistance(int owner,KitSkill skill,Vector2 direction,float range,bool visibleOnly)
        {
            if(Lanes?.HasThreeRoutes!=true||!skill.map_dash_stop_on_hero)return range;
            var actor=motion.HeroAt(owner);var end=actor.Position+direction*range;
            float fraction=1f;
            for(int i=0;i<PlayerCount;i++)
            {
                var h=motion.HeroAt(i);
                if(hp[i]<=0f||h.Spec.Team==actor.Spec.Team||(visibleOnly&&!CanSeeHero(actor.Spec.Team,i)))continue;
                float entry=MapMotion.SegmentEntry(actor.Position,end,h.Position,actor.Spec.BodyRadius+h.Spec.BodyRadius);
                if(entry<fraction)fraction=entry;
            }
            return Math.Max(0f,range*fraction);
        }
        private Vector2 KitDashEndpoint(int owner,KitSkill skill,Vector2 direction,float power=1f)
        {
            var actor=motion.HeroAt(owner);var unit=Direction(direction,actor.Facing);
            return motion.DashDestination(owner,unit,KitDashDistance(owner,skill,unit,DashReach(skill,direction,power),true),
                MapMotion.ParseTravel(skill.movement_mode??""));
        }

        private bool SafeDash(int team,Vector2 point) =>
            tactics==null||Lanes==null||!Lanes.BotUnderUncoveredTower(team,point,tactics.tower_range,tactics.tower_low_hp_frac);

        private bool CanKite(int i,int slot,KitSkill skill,Vector2 away)
        {
            var actor=motion.HeroAt(i);
            var end=KitDashEndpoint(i,skill,away,SkillPowerFactor(i,slot,skill.name_key));
            if(!SafeDash(actor.Spec.Team,end))return false;
            float required=away.Length()+actor.Spec.BodyRadius;
            for(int j=0;j<hp.Length;j++)
            {
                var other=motion.HeroAt(j);
                if(hp[j]>0f&&other.Spec.Team!=actor.Spec.Team&&CanSeeHero(actor.Spec.Team,j)&&
                    Vector2.DistanceSquared(end,other.Position)<required*required)return false;
            }
            return true;
        }

        // A role is unique per team. Stagger the five role pairs over six
        // ticks, independent of sorted entity IDs and the picker slot.
        internal const uint FarmPeriod = 6;
        internal static uint FarmPhase(ArenaRole? role, int index, uint seed) =>
            role.HasValue ? ((uint)role.Value + seed % FarmPeriod) % FarmPeriod : (uint)index % FarmPeriod;
        internal event Action<int,uint>? FarmSkillCast;

        private bool TryBotMapSkill(int i,int slot,KitSkill skill,KitBotPolicy policy,int foe,float foeDistance)
        {
            if(Lanes?.HasThreeRoutes!=true||!policy.map_skill_tactics)return false;
            var actor=motion.HeroAt(i);int team=actor.Spec.Team;
            var intent=Intent(i);
            bool CastMap(Vector2? aim,Vector2 move,MapSkillTarget? preferred=null)
            {
                bool accepted=TryKitCast(i,slot,aim,move,preferred);
                if(accepted && intent!=BotIntent.Retreat) FarmSkillCast?.Invoke(i,TickIndex);
                if(accepted&&heroAudit!=null)
                {
                    if(intent==BotIntent.Retreat)heroAudit[i].EscapeCasts++;
                    else heroAudit[i].MapFarmCasts++;
                }
                return accepted;
            }
            if(intent==BotIntent.Retreat)
            {
                if(foe<0||foeDistance>policy.farm_skill_reserve_range)return false;
                Vector2 home=recallData?.Fountain(team)??EconomyCore(team);
                if(skill.kind=="haste"&&Vector2.DistanceSquared(actor.Position,home)>9f)
                    return CastMap(null,Vector2.Zero);
                if(skill.kind!="dash"||TickIndex<rosterKits[i].Rooted)return false;
                Vector2 direction=Direction(home-actor.Position,actor.Facing);
                var end=KitDashEndpoint(i,skill,direction,SkillPowerFactor(i,slot,skill.name_key));
                if(Vector2.DistanceSquared(end,home)>=Vector2.DistanceSquared(actor.Position,home)-.25f||
                    (tactics!=null&&Lanes.BotUnderUncoveredTower(team,end,tactics.tower_range,tactics.tower_low_hp_frac)))return false;
                return CastMap(direction,Vector2.Zero);
            }
            if(TickIndex%FarmPeriod!=FarmPhase(PositionRole(i),i,combatOrderSalt)||skill.map_trap_lifetime_sec>0f||skill.damage<=0f||skill.map_target_mask==0||
                hp[i]/MaxHealth(i)<policy.farm_skill_min_hp_frac||
                (foe>=0&&foeDistance<policy.farm_skill_reserve_range))return false;
            MapSkillTarget? target=null;
            if(intent is BotIntent.Camp or BotIntent.River)
            {
                var neutral=objectiveTargets[i];
                if(MapAllows(skill,NeutralHit)&&neutral is {Alive:true}&&CanSeePoint(team,neutral.Position,neutral.Radius))
                    target=new MapSkillTarget(CastTargetKind.Neutral,-1,neutral.Position,neutral.Radius,neutral:neutral);
            }
            else if(intent==BotIntent.Guardian)
            {
                if(MapAllows(skill,NeutralHit)&&Guardian?.CanReceive(actor)==true&&CanSeeGuardian(team))
                    target=new MapSkillTarget(CastTargetKind.Guardian,-1,Guardian.Position,Guardian.Radius);
            }
            else if(intent==BotIntent.Siege&&MapAllows(skill,StructureHit))
            {
                int index=siegeTargets[i];var b=Lanes.Objectives.BuildingAt(index);
                if(b.Team!=team&&b.Health>0f&&!Lanes.Objectives.IsProtected(index)&&CanSeePoint(team,b.Position,Lanes.KitBuildingRadius(index))&&
                    (!TeamPlay||Lanes.BotHasTowerCover(team,b.Position,tactics!.tower_range)))
                    target=new MapSkillTarget(CastTargetKind.Structure,index,b.Position,Lanes.KitBuildingRadius(index));
            }
            else if(intent is BotIntent.Lane or BotIntent.Siege && PositionRole(i) is ArenaRole.Exp or ArenaRole.Gold or ArenaRole.Mid)
            {
                if(!MapAllows(skill,CreepHit))return false;
                float best=float.PositiveInfinity;int bestCount=0;
                foreach(var creep in Lanes.Creeps)
                {
                    if(creep.Team==team||creep.Health<=0f||!CanSeePoint(team,creep.Position,creep.BodyRadius))continue;
                    float dist=Vector2.Distance(actor.Position,creep.Position);
                    if(dist>skill.range+creep.BodyRadius+(skill.kind=="aoe"?skill.radius:0))continue;
                    int count=1;
                    if(skill.kind=="aoe")
                    {
                        count=0;
                        foreach(var other in Lanes.Creeps)
                            if(other.Team!=team&&other.Health>0f&&Vector2.DistanceSquared(creep.Position,other.Position)<=skill.radius*skill.radius&&
                                CanSeePoint(team,other.Position,other.BodyRadius))count++;
                        if(count<Math.Max(1,policy.lane_skill_min_targets))continue;
                    }
                    if(count<bestCount||(count==bestCount&&dist>=best))continue;
                    best=dist;bestCount=count;
                    target=new MapSkillTarget(CastTargetKind.Creep,-1,creep.Position,creep.BodyRadius,creep:creep);
                }
            }
            if(!target.HasValue)return false;
            var selected=target.Value;Vector2 delta=selected.Point-actor.Position;
            float distance=delta.Length();
            switch(skill.kind)
            {
                case "projectile":
                case "target":
                    if(distance>skill.range+selected.Radius)return false;
                    return CastMap(delta,Vector2.Zero,preferred:selected);
                case "aoe":
                    if(distance>skill.range+skill.radius+selected.Radius)return false;
                    var aim=delta/skill.range;
                    if(Vector2.Distance(PlaceKitField(i,skill,aim).Center,selected.Point)>skill.radius+selected.Radius)return false;
                    return CastMap(aim,Vector2.Zero);
                case "dash":
                    if(TickIndex<rosterKits[i].Rooted)return false;
                    var jump=DashAim(skill,delta);
                    var end=KitDashEndpoint(i,skill,jump);
                    if(Vector2.Distance(end,selected.Point)>skill.radius+selected.Radius||
                        (tactics!=null&&Lanes.BotUnderUncoveredTower(team,end,tactics.tower_range,tactics.tower_low_hp_frac)))return false;
                    return CastMap(jump,Vector2.Zero);
                default:return false;
            }
        }

        private void TickBotKit(int i, KitBotPolicy policy)
        {
            if(Watch?.Holding(i)==true)return;
            // An opportunistic farming cast would reveal the flanker on entry.
            // Resume the normal kit as soon as the approach ends.
            if(Intent(i)==BotIntent.Ambush)return;
            var state = rosterKits[i];
            if (state.Spec == null || hp[i] <= 0f || recall?.Active(i) == true) return;
            // Preserve a tactical shield, interrupt or escape. Commit a spell
            // only when no hero ability was committed this tick. A stunned
            // bot can still request a cleanse through the spell resolver.
            if (TickIndex >= blockActionUntil[i] && KitTaunter(i, TickIndex) < 0)
                ChooseBotSkill(i, policy);
            if (TeamPlay && policy.map_skill_tactics && state.Cue[0] != TickIndex &&
                state.Cue[1] != TickIndex && state.Cue[2] != TickIndex) TryBotBattleSpell(i);
        }

        private void ChooseBotSkill(int i, KitBotPolicy policy)
        {
            var state = rosterKits[i];
            if (state.Spec == null) return;
            if (TeamPlay && policy.map_skill_tactics && state.Spec.id == "klin" && TryKlinExit(i)) return;
            var actor = motion.HeroAt(i);
            int foe = SharedFoe(i,tacticalEngageRange,false,out float dist);
            if (foe<0) foe=Target(i, float.PositiveInfinity, out dist, false);
            if (foe >= 0 && tactics != null && Lanes?.HasThreeRoutes == true &&
                policy.map_skill_tactics && (Intent(i) == BotIntent.Fight ||
                    TeamPlay && Intent(i) == BotIntent.Lane && (state.Spec.id is "veya" or "strizh") &&
                    dist <= Math.Max(state.Spec.skills[0].range,state.Spec.skills[2].range+state.Spec.skills[2].radius)))
            {
                if (KitCasting(i, TickIndex)) return;
                if (AwaitingHook(i,foe) && PositionRole(i)==ArenaRole.Mid) return;
                if (TryFrontlineCombo(i, policy, foe, dist)) return;
                if (TrySkirmishCombo(i, policy, foe, dist)) return;
                if (TryRescueCombo(i, policy, foe, dist)) return;
            }
            if (Intent(i) == BotIntent.Lane && TickIndex % FarmPeriod == FarmPhase(PositionRole(i),i,combatOrderSalt) &&
                GoldWaveAction(i, attacks[i].Range, out _) == WaveAction.Hold) return;
            var enemy = foe >= 0 ? motion.HeroAt(foe) : default;
            var offset = foe >= 0 ? enemy.Position - actor.Position : Vector2.Zero;
            var hpFraction = hp[i] / MaxHealth(i);
            var order = policy.skill_order?.Length > 0 ? policy.skill_order : defaultKitOrder;
            foreach (int slot in order)
            {
                if (!SkillUnlocked(i, slot) || !CanFundSkill(i,slot) || TickIndex < state.Ready[slot - 1]) continue;
                var skill = state.Spec.skills[slot - 1];
                var intent = Intent(i);
                if (TeamPlay && policy.map_skill_tactics && foe >= 0 && intent != BotIntent.Retreat &&
                    ((state.Spec.id == "klin" && slot == 2 && ReservePhase(i, foe)) ||
                     (state.Spec.id == "asteria" && slot == 3 && !CanChannelHole(i, foe)))) continue;
                if(TryBotMapSkill(i,slot-1,skill,policy,foe,dist))return;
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
                        cast = foe >= 0 && dist <= (skill.place_frac>0f?skill.range:0f) + skill.radius;
                        aim = offset / skill.range;
                        break;
                    case "dash":
                        if(skill.damage<=0f)
                        {
                            aim=-offset;
                            cast=foe>=0 && dist<attacks[i].Range*policy.kite_range_frac &&
                                TickIndex>=state.Rooted && CanKite(i,slot-1,skill,-offset);
                            break;
                        }
                        var jump=DashAim(skill,offset);
                        aim=jump;
                        cast=foe>=0&&hpFraction>policy.dash_min_hp_frac&&
                            dist>attacks[i].Range*policy.dash_min_range_frac&&dist<=skill.range+skill.radius;
                        if(cast&&Lanes?.HasThreeRoutes==true&&policy.map_skill_tactics)
                        {
                            var landing=KitDashEndpoint(i,skill,jump);
                            cast=Vector2.Distance(landing,enemy.Position)<=skill.radius+enemy.Spec.BodyRadius &&
                                SafeDash(actor.Spec.Team,landing);
                        }
                        break;
                    case "heal":
                        int wounded = WeakestKitAlly(i, skill.radius);
                        cast = hp[wounded] / MaxHealth(wounded) < policy.support_hp_frac;
                        break;
                    case "shield":
                        aim=null;
                        int holder = skill.target == "ally" ? WeakestKitAlly(i, skill.range) : i;
                        bool needs = holder != i ? hp[holder] / MaxHealth(holder) < policy.support_hp_frac :
                            hpFraction < (policy.map_skill_tactics&&Lanes?.HasThreeRoutes==true&&economyRoles?[i]=="tank"&&
                            LocalTacticalCounts(i,8f).Allies>=2?Math.Max(policy.self_shield_hp_frac,policy.tank_pre_shield_frac):policy.self_shield_hp_frac)
                            && dist < policy.self_shield_foe_dist;
                        cast = needs && (TickIndex >= shieldUntil[holder] || shields[holder] <= 0f);
                        break;
                    case "haste":
                        cast = foe >= 0 && (skill.map_summon_sec>0f ? dist<=skill.map_summon_leash :
                            hp[foe] / MaxHealth(foe) < policy.chase_foe_hp_frac &&
                            dist > attacks[i].Range && dist < policy.chase_max_dist);
                        break;
                    case "warcry":
                        cast = foe >= 0 && dist - enemy.Spec.BodyRadius <= skill.radius;
                        break;
                }
                if (cast && policy.map_skill_tactics && Lanes?.HasThreeRoutes == true && skill.kind == "projectile" &&
                    skill.map_hook_pull_sec <= 0f)
                {
                    if (!HoldControl(i, foe, skill) && CastBotProjectile(i, slot - 1, foe, offset)) return;
                    continue;
                }
                if (cast && TeamPlay && skill.map_hook_pull_sec > 0f)
                {
                    // Escort and defense can acquire a target between movement
                    // and casting. Check the same partner and ray as in Fight.
                    aim = OpenHook(i, skill);
                    if (!aim.HasValue) continue;
                }
                if (cast && !HoldControl(i, foe, skill) && TryKitCast(i, slot - 1, aim, Vector2.Zero)) return;
            }
        }

        private const int HeroHit=1,CreepHit=2,NeutralHit=4,StructureHit=8;
        private int MapTargetMask(KitSkill skill)
        {
            if(Lanes?.HasThreeRoutes==true&&skill.map_target_mask!=0)return skill.map_target_mask&15;
            return skill.kind switch
            {
                "projectile"=>HeroHit|CreepHit|NeutralHit|StructureHit,
                "aoe"=>HeroHit|NeutralHit,
                "dash"=>HeroHit|CreepHit,
                _=>HeroHit
            };
        }
        private bool MapAllows(KitSkill skill,int type)=>(MapTargetMask(skill)&type)!=0;
        private enum CastTargetKind { Hero,Creep,Guardian,Neutral,Structure }
        private readonly struct MapSkillTarget
        {
            internal readonly CastTargetKind Kind;
            internal readonly int Index;
            internal readonly Vector2 Point;
            internal readonly float Radius;
            internal readonly LaneCombat.Creep? Creep;
            internal readonly NeutralObjectives.Monster? Neutral;
            internal MapSkillTarget(CastTargetKind kind,int index,Vector2 point,float radius,
                LaneCombat.Creep? creep=null,NeutralObjectives.Monster? neutral=null)
            {Kind=kind;Index=index;Point=point;Radius=radius;Creep=creep;Neutral=neutral;}
        }
        private bool MatchesTarget(CombatTarget choice,MapSkillTarget candidate)
        {
            int id=choice.Id;
            return choice.Mode switch
            {
                AttackMode.Hero=>candidate.Kind==CastTargetKind.Hero&&candidate.Index==id,
                AttackMode.Structure=>candidate.Kind==CastTargetKind.Structure&&candidate.Index==id,
                AttackMode.Creep=>candidate.Creep!=null&&candidate.Creep.Id==id,
                AttackMode.Spirit=>candidate.Neutral!=null&&candidate.Neutral==Neutrals?.Spirit,
                AttackMode.Camp=>candidate.Neutral!=null&&Neutrals!=null&&(uint)id<(uint)Neutrals.Monsters.Count&&candidate.Neutral==Neutrals.Monsters[id],
                AttackMode.Guardian=>candidate.Kind==CastTargetKind.Guardian,
                _=>false
            };
        }
        // A quick tap can use a lock as the initial direction of a shot
        // or the center of a placed field. Drags never home in on a lock.
        internal static bool UsesTapLock(KitSkill skill) => skill.map_target_mask!=0 &&
            (skill.kind=="projectile" || skill.kind=="aoe" && skill.place_frac>0f);

        public CombatTarget AimRecipient(int slot,Vector2? aim,CombatTarget selection=default)
        {
            var skill=LocalKitSkill(slot);
            if(!SkillUnlocked(humanIndex,slot)||skill==null||Lanes?.HasThreeRoutes!=true||skill.map_target_mask==0)return default;
            if(skill.kind=="dash"&&Experiment(humanIndex,KitExperiment.MGL_MARK))return selection;
            if(skill.kind!="target")return !aim.HasValue&&UsesTapLock(skill)?selection:default;
            var picked=SelectMapSkillTarget(humanIndex,skill,skill.range,aim,choice:selection);
            if(!picked.HasValue)return selection;
            var p=picked.Value;
            if(p.Creep!=null)return new CombatTarget(AttackMode.Creep,p.Creep.Id);
            if(p.Kind==CastTargetKind.Hero)return new CombatTarget(AttackMode.Hero,p.Index);
            if(p.Kind==CastTargetKind.Structure)return new CombatTarget(AttackMode.Structure,p.Index);
            if(p.Kind==CastTargetKind.Guardian)return new CombatTarget(AttackMode.Guardian);
            if(p.Neutral!=null&&Neutrals!=null)
            {
                if(p.Neutral==Neutrals.Spirit)return new CombatTarget(AttackMode.Spirit);
                for(int j=0;j<Neutrals.Monsters.Count;j++)if(Neutrals.Monsters[j]==p.Neutral)return new CombatTarget(AttackMode.Camp,j);
            }
            return default;
        }
        // The authority and the filtered network projection rank visible
        // candidates identically. A locked recipient must still pass range.
        internal static float AimScore(Vector2 offset,float range,Vector2 direction,int priority,bool locked,float cone=.9961946f)
        {
            float distance=offset.Length();
            if(distance>range)return float.NegativeInfinity;
            if(direction==Vector2.Zero)return priority*10000f-distance;
            float alignment=distance>.0001f?Vector2.Dot(direction,offset/distance):1f;
            if(!locked&&alignment<.35f)return float.NegativeInfinity;
            bool assisted=priority==4&&alignment>=cone;
            return (assisted?200f:0f)+alignment*100f+priority*.001f-distance*.00001f;
        }
        // A visible intercept is an advisory marker on the trajectory.
        // Hidden bodies can still intercept the actual projectile later.
        // Local HUD state never participates in target selection or damage.
        // Losing team sight drops a spear lock permanently, even if the hero
        // later returns to view while the original slow would still be active.
        private int spearSeat=-1;
        private uint spearEnd,slamGuideUntil;
        internal uint EarliestSlam()
        {
            if(TickIndex>=slamGuideUntil||hp[humanIndex]<=0f||LocalKitSkill(2) is not {} slam||
               !SkillUnlocked(humanIndex,2))return 0;
            var state=rosterKits[humanIndex];
            return Math.Max(TickIndex+1,Math.Max(state.CastingUntil,Math.Max(state.Ready[1],
                Math.Max(blockActionUntil[humanIndex],state.Taunted))))+SkillTiming.Ticks(slam.windup_sec);
        }
        internal bool DriftLane(int viewer,out Vector2 start,out Vector2 end,out float radius)
        {
            start=end=Vector2.Zero;radius=0f;
            for(int i=0;i<kitZones.Count;i++)
            {
                var zone=kitZones[i];
                if(zone.Drift==Vector2.Zero||TickIndex>=zone.Field.StartsAt||!KitFieldVisible(i,viewer))continue;
                start=zone.Field.Center;radius=zone.Field.Radius;
                var offset=start-zone.CastFrom+zone.Drift*(zone.Skill.map_channel_hits-1);
                if(offset.LengthSquared()>zone.Skill.range*zone.Skill.range)
                    offset=Vector2.Normalize(offset)*zone.Skill.range;
                end=zone.CastFrom+offset;
                return Vector2.DistanceSquared(start,end)>.00001f;
            }
            return false;
        }
        internal enum StopKind { Clear, Hero, Creep, Wall, Other }
        internal StopKind ShotStop(int slot,Vector2 aim,out Vector2 point)
        {
            var actor=motion.HeroAt(humanIndex);
            point=actor.Position;
            var skill=LocalKitSkill(slot);
            if(skill==null||skill.kind!="projectile")return StopKind.Clear;
            var launch=BoltMotion.Launch(actor.Position,actor.Facing,aim,skill.Bolt);
            var end=launch.Position+launch.Direction*skill.range;
            float wall=skill.projectile_terrain=="stop"?motion.ProjectileEntry(actor.Position,end,skill.radius):float.PositiveInfinity;
            var candidate=SelectMapSkillTarget(humanIndex,skill,skill.range,null,traceEnd:end);
            if(candidate is {} target)
            {
                float body=target.Kind==CastTargetKind.Hero?motion.HeroAt(target.Index).Spec.BodyRadius:target.Radius;
                if(MapMotion.SegmentEntry(actor.Position,end,target.Point,body+skill.radius)<wall)
                {
                    point=target.Point;
                    return target.Kind switch
                    {
                        CastTargetKind.Hero=>StopKind.Hero,CastTargetKind.Creep=>StopKind.Creep,_=>StopKind.Other
                    };
                }
            }
            if(float.IsPositiveInfinity(wall)){point=end;return StopKind.Clear;}
            point=Vector2.Lerp(actor.Position,end,wall);
            return StopKind.Wall;
        }
        internal (uint Ticks,bool Intersects) SpearWindow(Vector2 end)
        {
            if(spearSeat<0||TickIndex>=spearEnd||!CanSeeHero(LocalTeam,spearSeat))return default;
            var me=motion.HeroAt(humanIndex);
            var foe=motion.HeroAt(spearSeat);
            float entry=MapMotion.SegmentEntry(me.Position,end,foe.Position,foe.Spec.BodyRadius+me.Spec.BodyRadius+.001f);
            return (spearEnd-TickIndex,!float.IsPositiveInfinity(entry));
        }
        internal (float Distance,bool Ready) NextShotFrom(Vector2 point)
        {
            var p=progress[humanIndex];
            if(!p.HasStrike||Passives==null||TickIndex>=p.ActiveUntil)return default;
            float distance=Vector2.Distance(p.StrikeAt,point);
            uint wait=(uint)Math.Max(1,Math.Ceiling((cooldown[humanIndex]-AttackReadyThreshold)*MatchMotion.TickRate));
            return (distance,distance>=Passives.strizh_reposition_m&&TickIndex+wait<p.ActiveUntil);
        }
        internal (bool Found,bool Overlap,int Spare) TrapWindow(Vector2 point)
        {
            var pool=LocalKitSkill(3);
            if(pool!=null)foreach(var trap in kitZones)
            {
                if(trap.Owner!=humanIndex||!trap.Armed(TickIndex))continue;
                bool overlaps=Vector2.Distance(trap.Field.Center,point)<=trap.Field.Radius+pool.radius;
                return(true,overlaps,(int)(trap.TrapExpiresAt-TickIndex)-(int)SkillTiming.Ticks(pool.windup_sec));
            }
            return default;
        }
        internal (float Amount,float Bonus,bool Blocked) WardEstimate()
        {
            var slot=LocalKitSkill(2);
            if(slot==null||slot.kind!="shield"||slot.target!="self")return default;
            float amount=slot.amount*LevelPower(humanIndex)*SkillPowerFactor(humanIndex,1,slot.name_key);
            return (amount,amount-amount/ChargePower(humanIndex),ActiveSkillShield(humanIndex)>=amount);
        }
        internal int AlliesAtLanding(Vector2 point)
        {
            var heal=LocalKitSkill(3);
            if(heal==null||!SkillUnlocked(humanIndex,3)||SkillCooldown(3)>0||!CanFundSkill(humanIndex,3))return -1;
            int n=0;
            for(int j=0;j<PlayerCount;j++)
            {
                var h=motion.HeroAt(j);
                if(j!=humanIndex&&h.Spec.Team==LocalTeam&&hp[j]>0&&hp[j]<MaxHealth(j)&&
                    Vector2.DistanceSquared(point,h.Position)<=heal.radius*heal.radius)n++;
            }
            return n;
        }
        internal float PrayerEstimate(int seat,Vector2? aim=null)
        {
            var heal=LocalKitSkill(1);
            if(heal==null||heal.map_heal_budget<=0f||(uint)seat>=(uint)PlayerCount||hp[seat]<=0f||
               motion.HeroAt(seat).Spec.Team!=LocalTeam||!SkillUnlocked(humanIndex,1)||
               Vector2.DistanceSquared(motion.HeroAt(humanIndex).Position,motion.HeroAt(seat).Position)>heal.radius*heal.radius)
                return -1;
            float amount=heal.amount*LevelPower(humanIndex)*SkillPowerFactor(humanIndex,0,heal.name_key);
            var forecast=HealPool(humanIndex,heal,amount);
            float missing=Math.Max(0,MaxHealth(seat)-hp[seat]);
            int priority=PrayerPriority(humanIndex,heal,aim);
            if(priority==-2)return -1;
            float share=PrayerScale(seat,priority,amount,forecast);
            return Math.Min(missing,Math.Min(missing,amount)*share*HealRate(seat));
        }
        internal (bool Hero,bool Execute,bool Shield) ExecutionForecast(Vector2 aim,CombatTarget choice)
        {
            if(LocalKitSkill(3) is not {} skill||Passives==null)return default;
            var selected=SelectMapSkillTarget(humanIndex,skill,skill.range,aim,choice:choice);
            if(selected is not {} target||target.Kind!=CastTargetKind.Hero)return default;
            return (true,hp[target.Index]<=MaxHealth(target.Index)*Passives.klin_health_fraction,PlayerAt(target.Index).Shield>0f);
        }

        internal Vector2? FirstVisibleContact(int slot,Vector2 end)
        {
            var skill=LocalKitSkill(slot);
            if(skill==null||skill.kind!="projectile")return null;
            return SelectMapSkillTarget(humanIndex,skill,skill.range,null,traceEnd:end)?.Point;
        }

        // Real cast targets, independent of presentation. Aimed unit skills
        // reject targets behind the stick and cannot lock concealed entities.
        private MapSkillTarget? SelectMapSkillTarget(int owner,KitSkill skill,float range,Vector2? aim,bool heroes=true,CombatTarget choice=default,Vector2? traceEnd=null)
        {
            var actor=motion.HeroAt(owner);int team=actor.Spec.Team;
            bool aimed=aim.HasValue&&aim.Value.LengthSquared()>.000001f;
            var direction=aimed?Direction(aim!.Value,actor.Facing):Vector2.Zero;
            MapSkillTarget? chosen=null;float best=float.NegativeInfinity;
            void Consider(MapSkillTarget candidate,int priority)
            {
                if(choice.Active&&!MatchesTarget(choice,candidate))return;
                float score;
                if(traceEnd.HasValue)
                {
                    float body=candidate.Kind==CastTargetKind.Hero?motion.HeroAt(candidate.Index).Spec.BodyRadius:candidate.Radius;
                    score=-MapMotion.SegmentEntry(actor.Position,traceEnd.Value,candidate.Point,body+skill.radius);
                }
                else score=AimScore(candidate.Point-actor.Position,range+candidate.Radius,direction,priority,choice.Active);
                if(score<=best)return;
                best=score;chosen=candidate;
            }
            if(heroes&&MapAllows(skill,HeroHit))for(int j=0;j<PlayerCount;j++)
            {
                var h=motion.HeroAt(j);
                if(hp[j]<=0f||h.Spec.Team==team||!CanSeeHero(team,j))continue;
                Consider(new MapSkillTarget(CastTargetKind.Hero,j,h.Position,0f),4);
            }
            if(Lanes!=null&&MapAllows(skill,CreepHit))
                foreach(var c in Lanes.Creeps)
                    if(c.Team!=team&&c.Health>0f&&(!UsesTeamVision||CanSeePoint(team,c.Position,c.BodyRadius)))
                        Consider(new MapSkillTarget(CastTargetKind.Creep,-1,c.Position,c.BodyRadius,creep:c),2);
            if(MapAllows(skill,NeutralHit))
            {
                if(Guardian?.CanReceive(actor)==true&&CanSeeGuardian(team))
                    Consider(new MapSkillTarget(CastTargetKind.Guardian,-1,Guardian.Position,Guardian.Radius),3);
                if(Neutrals!=null)
                {
                    if(Neutrals.Spirit is {Alive:true} spirit&&(!UsesTeamVision||CanSeePoint(team,spirit.Position,spirit.Radius)))
                        Consider(new MapSkillTarget(CastTargetKind.Neutral,-1,spirit.Position,spirit.Radius,neutral:spirit),3);
                    foreach(var camp in Neutrals.Monsters)
                        if(camp.Alive&&camp.Phase!=NeutralObjectives.CampPhase.Return&&
                            (!UsesTeamVision||CanSeePoint(team,camp.Position,camp.Radius)))
                            Consider(new MapSkillTarget(CastTargetKind.Neutral,-1,camp.Position,camp.Radius,neutral:camp),1);
                }
            }
            if(Lanes!=null&&MapAllows(skill,StructureHit))
                for(int j=0;j<Lanes.Objectives.BuildingCount;j++)
                {
                    var b=Lanes.Objectives.BuildingAt(j);
                    if(b.Team!=team&&b.Health>0f&&!Lanes.Objectives.IsProtected(j)&&
                        (!UsesTeamVision||CanSeePoint(team,b.Position,Lanes.KitBuildingRadius(j))))
                        Consider(new MapSkillTarget(CastTargetKind.Structure,j,b.Position,Lanes.KitBuildingRadius(j)),0);
                }
            return chosen;
        }
        private void ApplyMapDisplacement(int owner,int victim,KitSkill skill,Vector2 center)
        {
            if(CoreDestroyed||FinalResult!=null||Lanes?.HasThreeRoutes!=true||hp[victim]<=0f||
                Math.Abs(skill.map_forced_distance)<.001f||SpellImmune(victim))return;
            var target=motion.HeroAt(victim);Vector2 away=target.Position-center;
            float distance=Math.Abs(skill.map_forced_distance);
            if(skill.map_forced_distance<0)
            {
                distance=Math.Min(distance,away.Length());away=-away;
            }
            if(away.LengthSquared()<.000001f||distance<.001f)return;
            CaptureSkillBrushTransition();
            var beforePull=target.Position;
            motion.ForceHero(victim,Vector2.Normalize(away),distance);
            if(Training is {} d&&d.Battle is {Hero:"ratibor"} c&&owner==d.Me&&victim==d.Enemy)
            {
                var ally=motion.HeroAt(d.Ally).Position;
                c.FirstDistance=Vector2.Distance(ally,beforePull);
                c.SecondDistance=Vector2.Distance(ally,motion.HeroAt(victim).Position);
                c.Aligned=c.SecondDistance>c.FirstDistance;
            }
            if(beforePull!=motion.HeroAt(victim).Position)ObserveMeritPull(owner,victim,skill);
        }
        private bool HitMapSkillTarget(int owner,KitSkill skill,MapSkillTarget target,float damage)
        {
            var actor=motion.HeroAt(owner);int team=actor.Spec.Team;
            switch(target.Kind)
            {
                case CastTargetKind.Hero:
                    if(!MapAllows(skill,HeroHit)||!CanSeeHero(team,target.Index)||hp[target.Index]<=0f)return false;
                    RevealToTeam(team,target.Index,skill.vision_reveal_sec);
                    if(Training is {} d&&d.Battle is {} combatTest&&owner==d.Me&&target.Index==d.Enemy)
                    {
                        if(combatTest.Hero=="iskra")combatTest.Charged=IskraDirectPower(owner)>1f;
                        if(combatTest.Hero=="klin")combatTest.Extra=hp[target.Index]<=MaxHealth(target.Index)*Passives!.klin_health_fraction;
                        if(combatTest.Hero=="mgla")combatTest.Phase=HeroVisibility(1-team,owner)==VisibilityState.Invisible;
                    }
                    Damage(target.Index,damage,team,source:owner,direct:true,fromSkill:skill);ApplyKitControl(target.Index,skill,owner:owner);
                    ApplyMapDisplacement(owner,target.Index,skill,actor.Position);
                    return true;
                case CastTargetKind.Creep:
                    if(!MapAllows(skill,CreepHit)||target.Creep is not {Health:>0f} c||c.Team==team||
                        (UsesTeamVision&&!CanSeePoint(team,c.Position,c.BodyRadius)))return false;
                    Lanes!.DamageCreep(c,damage,owner,this);
                    c.StunnedUntil=Math.Max(c.StunnedUntil,TickIndex+SkillTiming.Ticks(Math.Max(skill.stun_sec,skill.root_sec))+1);
                    return true;
                case CastTargetKind.Guardian:
                    return MapAllows(skill,NeutralHit)&&CanSeeGuardian(team)&&Guardian?.ReceiveHit(this,actor,damage)==true;
                case CastTargetKind.Neutral:
                    return MapAllows(skill,NeutralHit)&&target.Neutral!=null&&
                        Neutrals?.TryAttackObjective(this,actor,target.Neutral,skill.range,damage)==true;
                case CastTargetKind.Structure:
                    return MapAllows(skill,StructureHit)&&Lanes?.KitHitBuilding(target.Index,team,damage,TickIndex,owner,this)==true;
                default:return false;
            }
        }
        private void HitMapSkillArea(int owner,KitSkill skill,Vector2 center,float radius,float damage,bool dash=false,KitZone? zone=null)
        {
            var actor=motion.HeroAt(owner);int team=actor.Spec.Team;
            if(MapAllows(skill,CreepHit)&&Lanes!=null)
            {
                foreach(var c in Lanes.Creeps)
                {
                    if(c.Team==team||c.Health<=0f||Vector2.Distance(center,c.Position)>radius+c.BodyRadius)continue;
                    Lanes.DamageCreep(c,damage,owner,this);
                    if(zone!=null)zone.MapContact=true;
                    if((dash||zone?.ControlledCreeps.Add(c.Id)==true)&&c.Health>0f)
                    {
                        c.StunnedUntil=Math.Max(c.StunnedUntil,TickIndex+SkillTiming.Ticks(Math.Max(skill.stun_sec,skill.root_sec))+1);
                        Vector2 away=c.Position-center;float distance=Math.Abs(skill.map_forced_distance);
                        if(skill.map_forced_distance<0){distance=Math.Min(distance,away.Length());away=-away;}
                        if(distance>.001f&&away.LengthSquared()>.000001f)
                            c.Position=motion.ForceOtherBody(c.Position,Vector2.Normalize(away),distance,c.BodyRadius);
                    }
                }
            }
            if(MapAllows(skill,NeutralHit))
            {
                bool hit=Neutrals?.TryAreaDamage(this,actor,center,radius,damage)==true;
                if(Guardian?.CanReceive(actor)==true&&Vector2.Distance(center,Guardian.Position)<=radius+Guardian.Radius)
                    hit|=Guardian.ReceiveHit(this,actor,damage);
                if(hit&&zone!=null)zone.MapContact=true;
            }
            if(MapAllows(skill,StructureHit)&&Lanes!=null)
                for(int j=0;j<Lanes.Objectives.BuildingCount;j++)
                {
                    var b=Lanes.Objectives.BuildingAt(j);
                    if(b.Team!=team&&b.Health>0f&&Vector2.Distance(center,b.Position)<=radius+Lanes.KitBuildingRadius(j))
                        if(Lanes.KitHitBuilding(j,team,damage,TickIndex,owner,this)&&zone!=null)zone.MapContact=true;
                }
        }
        // Only the primary hit can stun. The arc never acquires an unseen
        // second hero, including from the primary target's brush.
        private int ChainRecipient(int owner,int primary,KitSkill skill,Vector2? fork=null)
        {
            if(skill.map_chain_fraction<=0f || Lanes?.HasThreeRoutes!=true || CoreDestroyed || FinalResult!=null)return -1;
            int team=motion.HeroAt(owner).Spec.Team, next=-1;
            var from=motion.HeroAt(primary).Position;
            float best=skill.map_chain_radius*skill.map_chain_radius;
            for(int j=0;j<hp.Length;j++)
            {
                var other=motion.HeroAt(j);
                if(j==primary || hp[j]<=0f || other.Spec.Team==team)continue;
                float d=Vector2.DistanceSquared(from,other.Position);
                if(fork.HasValue&&fork.Value.LengthSquared()>.000001f&&Experiment(owner,KitExperiment.ISK_FORK)&&
                   Vector2.Dot(Vector2.Normalize(fork.Value),other.Position-from)<.8660254f*MathF.Sqrt(d))continue;
                if(d>best || (d==best&&next>=0) || !CanSeeHero(team,j))continue;
                next=j;best=d;
            }
            return next;
        }
        public Vector2? ChainPreview(int slot,Vector2 aim,CombatTarget selection=default)
        {
            var skill=LocalKitSkill(slot);
            if(skill==null||skill.map_chain_fraction<=0f||hp[humanIndex]<=0f)return null;
            var target=SelectMapSkillTarget(humanIndex,skill,skill.range,aim,choice:selection);
            if(!target.HasValue||target.Value.Kind!=CastTargetKind.Hero)return null;
            int next=ChainRecipient(humanIndex,target.Value.Index,skill,aim);
            return next<0?(Vector2?)null:motion.HeroAt(next).Position;
        }
        private void ChainToHero(int owner,int primary,KitSkill skill,int slot,float damage,Vector2? fork)
        {
            int next=ChainRecipient(owner,primary,skill,fork);
            if(next<0)return;
            var from=motion.HeroAt(primary).Position;
            int team=motion.HeroAt(owner).Spec.Team;
            SkillVisual(SkillVisualKind.Link,owner,slot+1,next,from,motion.HeroAt(next).Position);
            Damage(next,damage*skill.map_chain_fraction,team,source:owner,fromSkill:skill);
        }

        private (float Pool,float Demand) HealPool(int owner,KitSkill skill,float heal)
        {
            var actor=motion.HeroAt(owner);
            float demand=0f;
            for(int j=0;j<PlayerCount;j++)
            {
                var ally=motion.HeroAt(j);
                if(hp[j]>0f&&ally.Spec.Team==actor.Spec.Team&&Vector2.DistanceSquared(actor.Position,ally.Position)<=skill.radius*skill.radius)
                    demand+=Math.Min(heal,Math.Max(0f,MaxHealth(j)-hp[j]));
            }
            return (heal*skill.map_heal_budget,demand);
        }
        public (float Pool,float Unassigned) HealPreview(int slot)
        {
            var skill=LocalKitSkill(slot);
            if(!SkillUnlocked(humanIndex,slot)||skill==null||skill.kind!="heal"||skill.map_heal_budget<=0f||Lanes?.HasThreeRoutes!=true||hp[humanIndex]<=0f)return default;
            float heal=skill.amount*LevelPower(humanIndex)*SkillPowerFactor(humanIndex,slot-1,skill.name_key);
            var forecast=HealPool(humanIndex,skill,heal);
            return (forecast.Pool,Math.Max(0f,forecast.Pool-forecast.Demand));
        }

        // Experiments are instantiated only by the explicit lab button in a
        // new practice scene. They cannot be selected by a replay or wire input.
        internal bool CanRepeatLab(int button)
        {
            if(Training?.Battle is not {} c||c.End!=0||hp[humanIndex]<=0f||button<1||button>3||
               blockActionUntil[humanIndex]>TickIndex||KitTaunter(humanIndex,TickIndex)>=0)return false;
            return c.Experiment switch
            {
                KitExperiment.GRA_RELEASE=>button==1&&hookPulls.Exists(p=>p.Owner==humanIndex&&p.End>TickIndex&&hp[p.Target]>0f),
                KitExperiment.AST_CANCEL=>button==3&&HasChannelExit(),
                KitExperiment.GOR_OPEN=>button==3&&c.BarrierAt>0&&TickIndex<c.BarrierEnd,
                KitExperiment.STR_RECALL=>button==3&&!c.Recall&&HasLivingScout(),
                _=>false
            };
        }
        private bool HasChannelExit()
        {
            foreach(var zone in kitZones)
            {
                if(zone.Owner!=humanIndex||zone.Skill!=LocalKitSkill(3)||zone.Skill.map_channel_hits!=6)continue;
                uint start=zone.Field.StartsAt,interval=(zone.Field.EndsBefore-start)/6;
                return TickIndex>=start+interval&&TickIndex<start+5*interval;
            }
            return false;
        }
        private bool HasLivingScout()
        {
            if(Lanes!=null)foreach(var scout in Lanes.Creeps)
                if(scout.IsSummon&&scout.SummonOwner==humanIndex&&scout.Health>0)return true;
            return false;
        }
        private void LabRepeat(Drill d,CombatCheck c)
        {
            int me=d.Me;
            int button=authorityInputs![me]?.Skill??0;
            if(button==0||!CanRepeatLab(button)||HeroSkillCue(me,button)==TickIndex)return;
            switch(c.Experiment)
            {
                case KitExperiment.GRA_RELEASE:
                    for(int j=hookPulls.Count-1;j>=0;j--)
                    {
                        var pull=hookPulls[j];
                        if(pull.Owner!=me||pull.End<=TickIndex||hp[pull.Target]<=0f)continue;
                        // Preserve the original stun and any later control,
                        // even when a shorter independent stun overlapped it.
                        if(blockActionUntil[pull.Target]==pull.End)blockActionUntil[pull.Target]=c.StunEnd;
                        ReturnHook(me,motion.HeroAt(pull.Target).Position);
                        hookPulls.RemoveAt(j);
                        c.Repeated=TickIndex;
                    }
                    break;
                case KitExperiment.AST_CANCEL:
                    for(int k=kitZones.Count-1;k>=0;k--)
                    {
                        var zone=kitZones[k];
                        if(zone.Owner!=me||zone.Skill!=LocalKitSkill(3)||zone.Skill.map_channel_hits!=6)continue;
                        uint start=zone.Field.StartsAt,interval=(zone.Field.EndsBefore-start)/6;
                        if(TickIndex<=start+interval||TickIndex>=start+5*interval)continue;
                        kitZones.RemoveAt(k);
                        rosterKits[me].CastingUntil=TickIndex+zone.Skill.lab_delay_ticks;
                        c.Repeated=TickIndex;
                    }
                    break;
                case KitExperiment.STR_RECALL:
                    foreach(var scout in Lanes!.Creeps)
                        if(scout.IsSummon&&scout.SummonOwner==me&&scout.Health>0)
                        {c.Recall=true;c.Repeated=TickIndex;break;}
                    break;
                case KitExperiment.GOR_OPEN:
                    if(TickIndex<c.BarrierAt+LocalKitSkill(3)!.lab_delay_ticks)break;
                    if(!motion.RemoveTemporaryBarrier(c.BarrierCenter,c.BarrierEnd))break;
                    c.BarrierAt=0;
                    progress[me].BarrierUntil=0;
                    c.Repeated=TickIndex;
                    break;
            }
        }
        internal bool ScoutReturning(int owner)=>owner==humanIndex&&Training?.Battle?.Recall==true;

        private void EchoHowl(Drill d,CombatCheck c)
        {
            if(c.EchoAt==0)return;
            int owner=d.Me;
            if(hp[owner]<=0f){c.EchoAt=0;return;}
            if(TickIndex<c.EchoAt)return;
            c.EchoAt=0;
            var at=motion.HeroAt(owner).Position;
            float radius=LocalKitSkill(3)!.radius;
            for(int j=0;j<PlayerCount;j++)
            {
                var other=motion.HeroAt(j);
                if(hp[j]<=0||other.Spec.Team!=LocalTeam||Vector2.DistanceSquared(at,other.Position)>radius*radius)continue;
                float gain=Math.Min(c.EchoAmount,Math.Max(0f,MaxHealth(j)-hp[j]))*HealRate(j);
                gain=Math.Min(gain,MaxHealth(j)-hp[j]);
                if(gain<=0f)continue;
                hp[j]+=gain;
                SupportCredit(owner,j);GrantFavor(owner,j);AuditHealing(owner,j,gain);
                SkillVisual(SkillVisualKind.Heal,owner,3,j,at,other.Position,.8f,gain);
            }
        }

        private int PrayerPriority(int owner,KitSkill skill,Vector2? aim)
        {
            if(!Experiment(owner,KitExperiment.TIK_TRIAGE)||!aim.HasValue||aim.Value.LengthSquared()<.000001f)return -1;
            int target=ShieldTarget(owner,skill.radius,aim);
            return target>=0?target:-2;
        }
        private float PrayerScale(int target,int priority,float heal,(float Pool,float Demand) budget)
        {
            if(priority==target)return 1f;
            float first=priority<0?0f:Math.Min(heal,Math.Max(0f,MaxHealth(priority)-hp[priority]));
            float demand=budget.Demand-first;
            return demand>0?Math.Min(1f,(budget.Pool-first)/demand):1f;
        }
        private Vector2? LabDash(int owner,KitSkill skill,Vector2? gesture,bool manual,out bool retreat)
        {
            retreat=false;
            if(!manual||!gesture.HasValue||gesture.Value.LengthSquared()<.000001f||owner!=humanIndex||
               Training?.Battle is not {} c||c.Experiment!=KitExperiment.KLI_BACK||skill!=LocalKitSkill(2)||
               c.ReturnUntil==0||TickIndex>c.ReturnUntil)return gesture;
            var delta=c.Opening-motion.HeroAt(owner).Position;
            if(delta.LengthSquared()<.000001f||Vector2.Dot(Vector2.Normalize(delta),Vector2.Normalize(gesture.Value))<.94f)
                return gesture;
            retreat=true;
            return Vector2.Normalize(delta)*Math.Min(1f,delta.Length()/skill.range);
        }

        private bool TryKitCast(int i, int slot, Vector2? aim, Vector2 move,MapSkillTarget? preferred=null)
        {
            var state = rosterKits[i];
            if (!SkillUnlocked(i, slot + 1) || CoreDestroyed || FinalResult != null || state.Spec == null ||
                hp[i] <= 0f || TickIndex < state.Ready[slot] ||
                TickIndex < blockActionUntil[i] || KitCasting(i,TickIndex) || KitTaunter(i, TickIndex) >= 0) return false;
            if(!CanFundSkill(i,slot+1))return false;
            var skill = state.Spec.skills[slot];
            // Revalidate a queued tap against this seat's team vision at cast
            // time. A stale lock must not silently fire at a different target.
            var request=IsControlled(i)?authorityInputs?[i]?.SkillTarget??localSkillTarget:default;
            bool manual=aim.HasValue&&aim.Value.LengthSquared()>.000001f;
            if (!aim.HasValue && UsesTapLock(skill) &&
                (authorityInputs?[i] is {} || IsControlled(i) && Lanes?.HasThreeRoutes==true))
            {
                if(!TryMapTapAim(i,skill,out var tap,request))return false;
                aim=tap;
            }
            var actor = motion.HeroAt(i);
            var team = actor.Spec.Team;
            bool observedUltimate=slot==2 && TeamPlay && VisibleFoe(1-team,i);
            var power = SkillPowerFactor(i, slot, skill.name_key);
            var upgradedDamage = skill.damage * power;
            var levelPower=LevelPower(i);var damagePower=SkillDamagePower(i);
            switch (skill.kind)
            {
                case "projectile":
                {
                    var aimVector = aim.GetValueOrDefault();
                    if(!aim.HasValue)
                    {
                        if(Lanes?.HasThreeRoutes==true&&skill.map_target_mask!=0) TryMapTapAim(i,skill,out aimVector);
                        else FindProjectileTap(i,skill.range,out aimVector);
                    }
                    if(skill.map_hook_pull_sec>0f)
                    {
                        var direction=Direction(aimVector,actor.Facing);motion.FaceHero(i,direction);
                        pendingHooks.Add((i,skill,direction,upgradedDamage,TickIndex+SkillTiming.Ticks(skill.windup_sec)));
                        break;
                    }
                    var bolt=BoltMotion.Launch(actor.Position, actor.Facing, aimVector, skill.Bolt);
                    if(bearings!=null)FaceContact(i,actor.Position+bolt.Direction,skill:true);
                    kitBolts.Add(new KitBolt(i,skill,bolt,upgradedDamage,actor.Position));
                    break;
                }
                case "target":
                {
                    if(Lanes?.HasThreeRoutes==true&&skill.map_target_mask!=0)
                    {
                        var selected=preferred??SelectMapSkillTarget(i,skill,skill.range,aim,choice:request);
                        if(!selected.HasValue||!HitMapSkillTarget(i,skill,selected.Value,upgradedDamage*damagePower))return false;
                        var target=selected.Value;
                        FaceContact(i,target.Point,skill:true);
                        SkillVisual(SkillVisualKind.Link,i,slot+1,target.Kind==CastTargetKind.Hero&&hp[target.Index]>0?target.Index:-1,actor.Position,target.Point);
                        if(target.Kind==CastTargetKind.Hero)ChainToHero(i,target.Index,skill,slot,upgradedDamage*damagePower,manual?aim:null);
                    }
                    else
                    {
                        var target=aim.HasValue?AimedKitTarget(i,skill.range,aim.Value):Target(i,skill.range,out _,false);
                        if(target<0)return false;
                        RevealToTeam(team,target,skill.vision_reveal_sec);
                        FaceContact(i,motion.HeroAt(target).Position,skill:true,target:target);
                        SkillVisual(SkillVisualKind.Link,i,slot+1,target,actor.Position,motion.HeroAt(target).Position);
                        Damage(target,upgradedDamage*damagePower,team,source:i,direct:true,fromSkill:skill);
                        ApplyKitControl(target,skill,owner:i);
                    }
                    break;
                }
                case "aoe":
                    var area=new KitZone(i,skill,PlaceKitField(i,skill,aim,power),Lanes?.HasThreeRoutes==true);
                    if(area.IsTrap&&manual&&Experiment(i,KitExperiment.OME_QUIET))
                    {area.Quiet=true;area.TrapExpiresAt=area.Field.StartsAt+skill.lab_delay_ticks;}
                    if(manual&&slot==2&&Experiment(i,KitExperiment.VEY_DRIFT))
                    {
                        Training!.Battle!.Opening=actor.Position;
                        area.CastFrom=actor.Position;
                        area.Drift=Direction(area.Field.Center-actor.Position,actor.Facing)*skill.lab_distance;
                    }
                    kitZones.Add(area);
                    break;
                case "dash":
                {
                    if (TickIndex < state.Rooted) return false;
                    if(slot==0&&Experiment(i,KitExperiment.KLI_BACK))
                    {
                        var lab=Training!.Battle!;
                        lab.Opening=actor.Position;
                        lab.ReturnUntil=TickIndex+skill.lab_delay_ticks;
                    }
                    var direction=LabDash(i,skill,aim,manual,out bool retreat)??DashTap(i,skill,move);
                    CaptureSkillBrushTransition();
                    var unit=Direction(direction,actor.Facing);
                    float max=DashReach(skill,direction,power);
                    if(manual&&skill.map_dash_stop_on_hero&&Experiment(i,KitExperiment.RAT_SHORT))
                        max=Math.Clamp(max*direction.Length(),skill.lab_distance,max);
                    motion.DashHero(i,unit,KitDashDistance(i,skill,unit,max,false),MapMotion.ParseTravel(skill.movement_mode??""));
                    var center = motion.HeroAt(i).Position;
                    if(i==humanIndex){localDashAt=TickIndex;localDashDelta=center-actor.Position;}
                    if(Expedition is {Mode:CourseKind.Chapter} chapter && i==chapter.Me)
                        ChapterDash(chapter,slot+1,actor.Position,center);
                    SkillVisual(SkillVisualKind.Dash,i,slot+1,i,actor.Position,center,retreat?0:skill.radius);
                    if(retreat)break;
                    int marked=Experiment(i,KitExperiment.MGL_MARK)&&request.Mode==AttackMode.Hero&&
                        (uint)request.Id<(uint)PlayerCount&&CanSeeHero(team,request.Id)?request.Id:-1;
                    for (int order=marked<0?0:-1;order<hp.Length;order++)
                    {
                        if(order>=0&&order==marked)continue;
                        int j=order<0?marked:order;
                        var foe = motion.HeroAt(j);
                        if (!MapAllows(skill,HeroHit) || hp[j] <= 0f || foe.Spec.Team == team || Vector2.Distance(center, foe.Position) - foe.Spec.BodyRadius > skill.radius) continue;
                        RevealToTeam(team,j,skill.vision_reveal_sec);
                        if (skill.damage > 0f) Damage(j,upgradedDamage*damagePower,team,source:i,direct:true,fromSkill:skill);
                        ApplyKitControl(j,skill,owner:i);
                        ApplyMapDisplacement(i,j,skill,center);
                    }
                    if(skill.damage>0f||skill.stun_sec>0f)
                    {
                        if(Lanes?.HasThreeRoutes==true&&skill.map_target_mask!=0)
                            HitMapSkillArea(i,skill,center,skill.radius,upgradedDamage*damagePower,dash:true);
                        else Lanes?.HitCreepsWithDash(team,center,skill.radius,upgradedDamage*damagePower,
                            TickIndex+SkillTiming.Ticks(skill.stun_sec)+1,i,this);
                    }
                    break;
                }
                case "shield":
                {
                    int holder = skill.target == "ally" ? ShieldTarget(i,skill.range,aim) : i;
                    float shield=skill.amount*levelPower*power;
                    if(holder<0 || ActiveSkillShield(holder)>=shield)return false;
                    shields[holder] = shield;
                    AuditShield(i,holder);
                    shieldUntil[holder] = TickIndex + SkillTiming.Ticks(skill.duration_sec);
                    SkillVisual(SkillVisualKind.Shield,i,slot+1,holder,actor.Position,motion.HeroAt(holder).Position,1f,shields[holder]);
                    if(Lanes?.HasThreeRoutes==true&&skill.map_guard_ally_fraction>0f)
                    {
                        int ally=-1;float fraction=1.0001f;
                        float ward=skill.amount*levelPower*power*skill.map_guard_ally_fraction;
                        for(int j=0;j<PlayerCount;j++)
                        {
                            var h=motion.HeroAt(j);
                            if(j==i||hp[j]<=0f||h.Spec.Team!=team||ActiveSkillShield(j)>=ward||
                                Vector2.DistanceSquared(actor.Position,h.Position)>skill.map_guard_ally_range*skill.map_guard_ally_range)continue;
                            float q=hp[j]/MaxHealth(j);
                            if(q>=fraction)continue;fraction=q;ally=j;
                        }
                        if(ally>=0)
                        {
                            shields[ally]=ward;shieldUntil[ally]=TickIndex+SkillTiming.Ticks(skill.duration_sec);
                            AuditShield(i,ally);
                            SkillVisual(SkillVisualKind.Shield,i,slot+1,ally,actor.Position,motion.HeroAt(ally).Position,1f,ward);
                        }
                    }
                    break;
                }
                case "heal":
                    float heal=skill.amount*levelPower*power,healScale=1f;
                    float pool=0f,restoredTotal=0f;
                    bool capped=Lanes?.HasThreeRoutes==true&&skill.map_heal_budget>0f;
                    bool restored=false;
                    int priority=PrayerPriority(i,skill,aim);
                    if(priority==-2)return false;
                    bool echo=Experiment(i,KitExperiment.LAD_ECHO)&&manual;
                    if(echo)heal*=skill.lab_share;
                    if(capped)
                    {
                        // A single wounded ally retains the full heal. Group
                        // healing shares a real total pool instead of multiplying
                        // its maximum by every recipient in a 5-man fight.
                        var forecast=HealPool(i,skill,heal);
                        pool=forecast.Pool;
                        healScale=PrayerScale(-2,priority,heal,forecast);
                    }
                    for (int j = 0; j < hp.Length; j++)
                    {
                        var ally = motion.HeroAt(j);
                        if (hp[j] > 0f && ally.Spec.Team == team && Vector2.DistanceSquared(actor.Position, ally.Position) <= skill.radius * skill.radius)
                        {
                            float before=hp[j];
                            hp[j]=Math.Min(MaxHealth(j),hp[j]+Math.Min(heal,Math.Max(0f,MaxHealth(j)-hp[j]))*(priority==j?1f:healScale)*HealRate(j));
                            float restoredHp=hp[j]-before;
                            if(restoredHp>0&&i==humanIndex&&Training is {} d&&d.Battle is {} c)
                                c.HealedMask|=j==d.Ally?1:j==c.Partner?2:0;
                            if(restoredHp>0){SupportCredit(i,j);GrantFavor(i,j);}
                            if(heroAudit!=null)
                            {
                                AuditHealing(i,j,restoredHp);
                                if(!capped)pool+=heal;
                                restoredTotal+=restoredHp;
                            }
                            if (hp[j]>before)
                            {
                                restored=true;
                                SkillVisual(SkillVisualKind.Heal,i,slot+1,j,actor.Position,ally.Position,.8f,hp[j]-before);
                            }
                        }
                    }
                    if(!restored)return false;
                    if(echo)
                    {
                        var lab=Training!.Battle!;
                        lab.EchoAt=TickIndex+skill.lab_delay_ticks;
                        lab.EchoAmount=skill.amount*levelPower*power*(1f-skill.lab_share);
                    }
                    if(heroAudit!=null)heroAudit[i].WastedHeal+=Math.Max(0f,pool-restoredTotal);
                    break;
                case "haste":
                    state.Hasted = TickIndex + SkillTiming.Ticks(skill.duration_sec * power);
                    state.Haste=Math.Clamp(skill.mult,1f,2f);
                    if(skill.map_summon_sec>0f&&Lanes?.TrySummon(this,motion,i,skill)==true&&
                        Experiment(i,KitExperiment.STR_RECALL))
                        Training!.Battle!.Recall=false;
                    break;
                case "warcry":
                    state.Reducing = TickIndex + SkillTiming.Ticks(skill.duration_sec * power);
                    state.DamageFactor = Math.Clamp(1f - skill.damage_reduction, 0f, 1f);
                    for (int j = 0; j < hp.Length; j++)
                    {
                        var foe = motion.HeroAt(j);
                        if (hp[j] <= 0f || foe.Spec.Team == team || Vector2.Distance(actor.Position, foe.Position) - foe.Spec.BodyRadius > skill.radius) continue;
                        if (skill.taunt_sec <= 0f || SpellImmune(j)) continue;
                        float duration = ScaleControl(skill.taunt_sec, HardControlFactor(j));
                        uint prior=rosterKits[j].Taunted;
                        uint covered=ReviewControlUntil(j);
                        rosterKits[j].Taunter = i;
                        rosterKits[j].Taunted = Math.Max(rosterKits[j].Taunted, TickIndex + SkillTiming.Ticks(duration));
                        if(i==humanIndex&&Training is {} drill&&drill.Battle is {Hero:"ratibor"} combat&&j==drill.Enemy)
                            combat.Extended=rosterKits[j].Taunted>Math.Max(prior,Math.Max(blockActionUntil[j],rosterKits[j].Rooted));
                        ConfirmControl(i,j,prior);
                        AuditControl(i,prior,rosterKits[j].Taunted);
                        ObserveReviewControl(i,j,covered);
                    }
                    break;
                default: return false;
            }
            if(i==humanIndex&&Training is {} drillState&&drillState.Battle is {Experiment:KitExperiment.None} check)
            {
                if(check.Hero=="gorn"&&slot==0||check.Hero=="lada"&&slot==2)check.Charged=EmpoweredCast(i);
                if(check.Hero=="gorn"&&slot==0)check.HammerPower=ChargePower(i);
                // The second variant adds a normal shield between the opener
                // and the follow-up shot. The shot must actually reach health.
                if(check.Variant&&(check.Hero=="mgla"&&slot==1||check.Hero=="klin"&&slot==0))
                {
                    shields[drillState.Enemy]=BasicPreview(i)*1.5f;
                    shieldUntil[drillState.Enemy]=TickIndex+30;
                }
            }
            if(i==humanIndex&&slot==1)slamGuideUntil=0;
            PayCast(i,slot);
            state.CastingUntil=TickIndex+SkillTiming.Ticks(skill.cast_lock_sec);
            if(Resolution!=null)Trace(ResolveKind.Cast,i,actual:slot+1);
            state.Ready[slot] = TickIndex + Math.Max(1u, SkillTiming.Ticks(skill.cooldown * SkillCooldownFactor(i, slot)));
            if(observedUltimate)
                counterFrom[i]=TickIndex+Math.Max(1u,SkillTiming.Ticks(Math.Max(skill.cast_lock_sec,
                    Math.Max(skill.windup_sec+skill.dot_sec,skill.duration_sec))));
            BreakVeil(i,-3);
            OpenVeil(i,skill.invisibility_sec);
            state.Cue[slot] = TickIndex;
            SkillVisual(SkillVisualKind.Cast,i,slot+1,i,motion.HeroAt(i).Position,motion.HeroAt(i).Position,
                skill.kind == "heal" || skill.kind == "warcry" ? skill.radius : 0f);
            return true;
        }

        private void ApplyKitControl(int target, KitSkill skill, bool hard = true,int owner=-1)
        {
            if(CoreDestroyed||FinalResult!=null||hp[target]<=0f||SpellImmune(target))return;
            var state=rosterKits[target];
            uint prior=Math.Max(blockActionUntil[target],state.Rooted);
            if (hard && (skill.stun_sec > 0f || skill.root_sec > 0f))
            {
                uint covered=ReviewControlUntil(target);
                float factor = HardControlFactor(target);
                if(heroAudit!=null&&owner>=0&&skill.stun_sec>0f&&TickIndex>=blockActionUntil[target])
                {
                    // Attribute only a pending wind-up or active channel.
                    // A cast lock during recovery alone is not an interruption.
                    bool pending=false;
                    foreach(var hook in pendingHooks)if(hook.Owner==target){pending=true;break;}
                    if(!pending)foreach(var zone in kitZones)
                        if(zone.Owner==target&&zone.Skill.cast_lock_sec>0f&&TickIndex<zone.Field.EndsBefore)
                        {pending=true;break;}
                    if(pending){heroAudit[owner].InterruptedCasts++;ObserveReviewInterrupt(owner,target);}
                }
                if (skill.stun_sec > 0f)
                {
                    uint stunned=TickIndex+SkillTiming.Ticks(ScaleControl(skill.stun_sec,factor))+1;
                    blockActionUntil[target]=Math.Max(blockActionUntil[target],stunned);
                    if(Training?.Battle is {Experiment:KitExperiment.GRA_RELEASE} lab&&IsSuppressed(target))
                        lab.StunEnd=Math.Max(lab.StunEnd,stunned);
                }
                if (skill.root_sec > 0f)
                    state.Rooted = Math.Max(state.Rooted, TickIndex + SkillTiming.Ticks(ScaleControl(skill.root_sec, factor)));
                if(owner==humanIndex&&Training?.Battle is {Hero:"granit"} check&&check.Hooked==target&&
                   skill==rosterKits[owner].Spec!.skills[1])
                    check.Extended=blockActionUntil[target]>Math.Max(prior,state.Taunted);
                ConfirmControl(owner,target,prior);
                uint activeUntil=Math.Max(blockActionUntil[target],state.Rooted);
                AuditControl(owner,prior,activeUntil);
                ObserveReviewControl(owner,target,covered);
                if(owner>=0&&activeUntil>prior&&rosterKits[owner].Spec is {} caster)
                {
                    int slot=Array.IndexOf(caster.skills,skill)+1;
                    if(slot>0)SkillVisual(SkillVisualKind.Control,owner,slot,target,
                        motion.HeroAt(owner).Position,motion.HeroAt(target).Position);
                }
            }
            if (skill.slow_sec > 0f && !SpellSprinting(target))
            {
                float mult = Math.Clamp(skill.slow_mult, .2f, 1f);
                state.SlowUntil(TickIndex,mult,TickIndex+SkillTiming.Ticks(skill.slow_sec));
            }
        }

        // A tap may protect the caster. A drag must resolve to a teammate
        // in that direction or fail without consuming the cooldown.
        private int ShieldTarget(int owner,float reach,Vector2? aim)
        {
            if(!aim.HasValue || aim.Value.LengthSquared()<.000001f)return WeakestKitAlly(owner,reach);
            var actor=motion.HeroAt(owner);
            var direction=Direction(aim.Value,actor.Facing);
            int best=-1;
            float alignment=.7071f, nearest=float.PositiveInfinity;
            for(int j=0;j<hp.Length;j++)
            {
                var ally=motion.HeroAt(j);
                if(j==owner || hp[j]<=0f || ally.Spec.Team!=actor.Spec.Team)continue;
                var delta=ally.Position-actor.Position;
                float distance=delta.Length();
                if(distance<.001f || distance>reach)continue;
                float dot=Vector2.Dot(direction,delta/distance);
                if(dot<alignment || (dot==alignment && distance>=nearest))continue;
                best=j;alignment=dot;nearest=distance;
            }
            return best;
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

        private bool TryMapTapAim(int owner, KitSkill skill, out Vector2 aim, CombatTarget selection=default)
        {
            aim = default;
            var selected = SelectMapSkillTarget(owner, skill, skill.range, null, choice:selection);
            if (!selected.HasValue) return false;
            var delta = selected.Value.Point - motion.HeroAt(owner).Position;
            aim = skill.kind == "aoe" ? delta / skill.range : delta;
            return true;
        }

        private bool KitTapAim(int slot, out Vector2 aim, CombatTarget selection)
        {
            aim = default;
            var skill = LocalKitSkill(slot);
            if (skill == null || Ended || hp[humanIndex] <= 0f) return false;
            var actor = motion.HeroAt(humanIndex);
            if(skill.kind=="dash")
            {
                aim=DashTap(humanIndex,skill,Vector2.Zero);
                return true;
            }
            if(skill.kind=="shield" && skill.target=="ally"||skill.kind=="heal")return true;
            if(Lanes?.HasThreeRoutes==true&&skill.map_target_mask!=0&&KitNeedsDirection(slot))
                return TryMapTapAim(humanIndex,skill,out aim,selection);
            if (skill.kind == "projectile") return FindProjectileTap(humanIndex, skill.range, out aim);
            if (!KitNeedsDirection(slot)) return true;
            var target = Target(humanIndex, skill.range, out _, false);
            if (target < 0) return skill.kind == "dash";
            var offset = motion.HeroAt(target).Position - actor.Position;
            aim = skill.kind == "aoe" ? offset / skill.range : offset;
            return true;
        }

        private bool KitAimPreview(int slot, Vector2 aim, out Vector2 end, out float radius,CombatTarget selection=default)
        {
            var actor = motion.HeroAt(humanIndex);
            end = actor.Position;
            radius = 0f;
            var skill = LocalKitSkill(slot);
            if (skill == null || Ended || hp[humanIndex] <= 0f) return false;
            if(selection.Active && aim==Vector2.Zero && Lanes?.HasThreeRoutes==true && UsesTapLock(skill) &&
                !TryMapTapAim(humanIndex,skill,out aim,selection))return false;
            switch (skill.kind)
            {
                case "shield" when skill.target=="ally":
                    int holder=ShieldTarget(humanIndex,skill.range,aim);
                    if(holder<0 || ActiveSkillShield(holder)>=skill.amount*LevelPower(humanIndex)*
                        SkillPowerFactor(humanIndex,slot-1,skill.name_key))return false;
                    end=motion.HeroAt(holder).Position;
                    return true;
                case "projectile":
                    var bolt = BoltMotion.Launch(actor.Position, actor.Facing, aim, skill.Bolt);
                    end = bolt.Position + bolt.Direction * skill.range;
                    if(skill.projectile_terrain=="stop")
                    {
                        float entry=motion.ProjectileEntry(actor.Position,end,skill.radius);
                        if(skill.map_hook_pull_sec>0f)
                        {
                            // Never reveal a body in fog. A real hook can still
                            // collide with it later or miss a moving hero.
                            for(int j=0;j<PlayerCount;j++)
                            {
                                var enemy=motion.HeroAt(j);
                                if(enemy.Spec.Team==actor.Spec.Team||hp[j]<=0f||!CanSeeHero(actor.Spec.Team,j))continue;
                                float hit=MapMotion.SegmentEntry(actor.Position,end,enemy.Position,skill.radius+enemy.Spec.BodyRadius);
                                if(hit<entry)entry=hit;
                            }
                        }
                        if(!float.IsPositiveInfinity(entry))end=Vector2.Lerp(actor.Position,end,entry);
                    }
                    return true;
                case "dash":
                    var travel=LabDash(humanIndex,skill,aim,true,out bool retreat)??aim;
                    end=KitDashEndpoint(humanIndex,skill,travel,SkillPowerFactor(humanIndex,slot-1,skill.name_key));
                    if(Experiment(humanIndex,KitExperiment.RAT_SHORT)&&aim.LengthSquared()>.000001f)
                    {
                        float max=Math.Clamp(skill.range*aim.Length(),skill.lab_distance,skill.range);
                        var ray=Direction(aim,actor.Facing);
                        end=motion.DashDestination(humanIndex,ray,KitDashDistance(humanIndex,skill,ray,max,true),
                            MapMotion.ParseTravel(skill.movement_mode));
                    }
                    radius=retreat?0:skill.radius;
                    return true;
                case "target":
                    if(Lanes?.HasThreeRoutes==true&&skill.map_target_mask!=0)
                    {
                        var selected=SelectMapSkillTarget(humanIndex,skill,skill.range,aim,choice:selection);
                        if(!selected.HasValue)return false;end=selected.Value.Point;return true;
                    }
                    int target=AimedKitTarget(humanIndex,skill.range,aim);
                    if(target<0)return false;end=motion.HeroAt(target).Position;return true;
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
                ResolveBoltStep(shot,BoltMotion.Advance(shot.Motion,shot.Skill.Bolt),ref keep);
            }
            if (keep < kitBolts.Count) kitBolts.RemoveRange(keep, kitBolts.Count - keep);
        }

        // Trace the entire step, starting at the caster on the first tick.
        // Spawn offsets are visual and must never skip a point-blank hit.
        private void ResolveBoltStep(KitBolt shot,BoltMotion.State bolt,ref int keep)
        {
            var skill = shot.Skill;
            var cfg = skill.Bolt;

            var segmentStart=shot.TraceFrom;
            float wallEntry=skill.projectile_terrain=="stop"?motion.ProjectileEntry(segmentStart,bolt.Position,cfg.Radius):float.PositiveInfinity;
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
                if(!MapAllows(skill,HeroHit)||foe.Spec.Team==team||(hp[j]<=0f&&deathTick[j]!=TickIndex))continue;
                float distance = Hit(foe.Position,foe.Spec.BodyRadius);
                if (distance >= best - .0001f) continue;
                hero = j;
                best = distance;
            }
            if (MapAllows(skill,NeutralHit)&&Guardian?.CanReceive(actor) == true)
            {
                float distance = Hit(Guardian.Position,Guardian.Radius);
                if (distance < best - .0001f) { guardian = true; best = distance; hero = -1; }
            }
            if (Lanes != null)
            {
                for (int j = 0; j < Lanes.Objectives.BuildingCount; j++)
                {
                    var b = Lanes.Objectives.BuildingAt(j);
                    if(!MapAllows(skill,StructureHit)||b.Team==team||b.Health<=0f||Lanes.Objectives.IsProtected(j))continue;
                    float distance = Hit(b.Position,Lanes.KitBuildingRadius(j));
                    if (distance >= best - .0001f) continue;
                    building = j; best = distance; hero = -1; guardian = false;
                }
                foreach (var c in Lanes.Creeps)
                {
                    if(!MapAllows(skill,CreepHit)||c.Team==team||c.Health<=0f||c==shot.Pierced)continue;
                    float distance = Hit(c.Position,c.BodyRadius);
                    if (distance >= best - .0001f) continue;
                    creep = c; best = distance; hero = building = -1; guardian = false;
                }
            }
            float damage = shot.UpgradedDamage*SkillDamagePower(shot.Owner);
            if(MapAllows(skill,NeutralHit)&&Neutrals!=null)
            {
                var impactConfig = new BoltMotion.Config(cfg.Range, cfg.Speed, cfg.Radius, damage, cfg.SpawnOffset, cfg.Cooldown);
                if (Neutrals.TryBoltHit(this, actor, bolt, impactConfig, best - .0001f,segmentStart,wallEntry)) return;
            }
            if(Training is {} drill && (hero>=0 ? hp[hero]<=0f :
               !guardian && building<0 && creep==null && (!float.IsPositiveInfinity(wallEntry)||bolt.Life<=0.0)))
                PracticeMiss(drill,shot);
            if (hero >= 0)
            {
                ObserveMeritProjectile(shot.Owner,hero,bolt,cfg);
                RevealToTeam(team,hero,skill.vision_reveal_sec);
                SkillVisual(SkillVisualKind.Impact,shot.Owner,Array.IndexOf(rosterKits[shot.Owner].Spec!.skills,skill)+1,
                    hero,actor.Position,motion.HeroAt(hero).Position,.65f);
                Damage(hero, damage, team, source: shot.Owner,direct:true,fromSkill:skill);
                ApplyKitControl(hero,skill,owner:shot.Owner);
                if(shot.Owner==humanIndex&&HeroKey(humanIndex)=="ratibor"&&CanSeeHero(LocalTeam,hero)&&
                    rosterKits[hero].Slowed>TickIndex&&!SpellImmune(hero)&&!SpellSprinting(hero))
                {
                    spearSeat=hero;
                    spearEnd=TickIndex+SkillTiming.Ticks(skill.slow_sec);
                }
                if(skill.map_hook_pull_sec>0f&&hp[hero]>0f&&hp[shot.Owner]>0f)
                {
                    var end=TickIndex+SkillTiming.Ticks(skill.map_hook_pull_sec)+1;
                    hookPulls.RemoveAll(p=>p.Target==hero);
                    hookPulls.Add((shot.Owner,hero,end));
                    if(Experiment(shot.Owner,KitExperiment.GRA_RELEASE))Training!.Battle!.StunEnd=blockActionUntil[hero];
                    if(shot.Owner==humanIndex)slamGuideUntil=TickIndex+45;
                    TeamDecision?.Invoke(TeamEvent.HookHit,shot.Owner,hero);
                    SkillVisual(SkillVisualKind.Link,shot.Owner,1,hero,actor.Position,motion.HeroAt(hero).Position,.35f);
                    blockActionUntil[hero]=Math.Max(blockActionUntil[hero],end);
                }
                else {ApplyMapDisplacement(shot.Owner,hero,skill,actor.Position);if(skill.map_hook_pull_sec>0f)ReturnHook(shot.Owner,motion.HeroAt(hero).Position);}
            }
            else if (guardian) Guardian!.ReceiveHit(this, actor, damage);
            else if (building >= 0) Lanes!.KitHitBuilding(building,team,damage,TickIndex,shot.Owner,this);
            else if (creep != null)
            {
                if(shot.Owner==humanIndex&&Training?.Battle is {} check)
                {
                    check.Intercepts++;
                    if(shot.Pierced!=null||skill.map_pierce_fraction<=0f)check.Fail(TickIndex,Fault.Miss,1);
                }
                Lanes!.DamageCreep(creep,damage,shot.Owner,this);
                if(shot.Pierced==null && skill.map_pierce_fraction>0f && Lanes.HasThreeRoutes)
                {
                    // Resolve the remaining contacts this tick, even at the
                    // end of flight. Passing Pierced bounds recursion to one.
                    var next=new KitBolt(shot.Owner,skill,bolt,shot.UpgradedDamage*skill.map_pierce_fraction,
                        segmentStart,creep);
                    ResolveBoltStep(next,bolt,ref keep);
                }
                if (skill.stun_sec > 0f)
                    creep.StunnedUntil = Math.Max(creep.StunnedUntil, TickIndex + SkillTiming.Ticks(skill.stun_sec) + 1);
            }
            else if (!float.IsPositiveInfinity(wallEntry))
            {
                var point=Vector2.Lerp(segmentStart,bolt.Position,wallEntry);
                SkillVisual(SkillVisualKind.Impact,shot.Owner,Array.IndexOf(rosterKits[shot.Owner].Spec!.skills,skill)+1,
                    -1,actor.Position,point,.45f);
                if(skill.map_hook_pull_sec>0f)
                {
                    TeamDecision?.Invoke(TeamEvent.HookMiss,shot.Owner,-1);
                    ReturnHook(shot.Owner,point);
                }
            }
            else if (bolt.Life > 0.0) kitBolts[keep++] = new KitBolt(shot.Owner,skill,bolt,shot.UpgradedDamage,bolt.Position,shot.Pierced);
            else if(skill.map_hook_pull_sec>0f)
            {
                TeamDecision?.Invoke(TeamEvent.HookMiss,shot.Owner,-1);
                ReturnHook(shot.Owner,bolt.Position);
            }
        }

        private void TickKitZones()
        {
            int keep = 0;
            for (int k = 0; k < kitZones.Count; k++)
            {
                var entry = kitZones[k];
                if(entry.IsTrap&&!entry.TrapTriggered)
                {
                    if(TickIndex>=entry.TrapExpiresAt)continue;
                    bool tripped=false;
                    if(entry.Armed(TickIndex))
                    {
                        int trapTeam=motion.HeroAt(entry.Owner).Spec.Team;
                        // Physical entry is authoritative even when the owner
                        // cannot see the target. No hidden target is looked up by AI.
                        for(int j=0;j<PlayerCount;j++)
                            if(hp[j]>0f&&motion.HeroAt(j).Spec.Team!=trapTeam&&
                                entry.Field.Contains(motion.HeroAt(j).Position)){tripped=true;break;}
                    }
                    if(!tripped){kitZones[keep++]=entry;continue;}
                    entry.TrapTriggered=true;entry.Field=entry.Field.Rebase(TickIndex);
                }
                var field = entry.Field;
                if(entry.Skill.cast_lock_sec>0f&&(hp[entry.Owner]<=0f||TickIndex<blockActionUntil[entry.Owner]||
                    KitTaunter(entry.Owner,TickIndex)>=0))
                {
                    rosterKits[entry.Owner].CastingUntil=0;
                    continue;
                }
                if (field.Active(TickIndex))
                {
                    var actor = motion.HeroAt(entry.Owner);
                    if(TickIndex==field.StartsAt&&entry.Skill.map_barrier_radius>0f)
                    {
                        bool placed=TryCreateMapBarrier(field.Center,entry.Skill);
                        BarrierPlaced(entry.Owner,field.Center,entry.Skill,placed);
                        if(placed&&Experiment(entry.Owner,KitExperiment.GOR_OPEN))
                        {
                            var lab=Training!.Battle!;
                            lab.BarrierAt=TickIndex;lab.BarrierEnd=progress[entry.Owner].BarrierUntil;
                            lab.BarrierCenter=field.Center;
                        }
                    }
                    if (TickIndex == field.StartsAt)
                        SkillVisual(SkillVisualKind.Zone,entry.Owner,Array.IndexOf(rosterKits[entry.Owner].Spec!.skills,entry.Skill)+1,
                            -1,actor.Position,field.Center,field.Radius);
                    int team = actor.Spec.Team;
                    float damage = field.DamagePerTick*SkillDamagePower(entry.Owner);
                    bool lastPulse=false;
                    if(entry.Skill.map_channel_hits>0)
                    {
                        uint span=field.EndsBefore-field.StartsAt;
                        uint interval=Math.Max(1u,span/(uint)entry.Skill.map_channel_hits);
                        uint age=TickIndex-field.StartsAt;
                        if(age%interval!=0||age/interval>=(uint)entry.Skill.map_channel_hits)
                        { if(field.EndsBefore>TickIndex+1)kitZones[keep++]=entry;continue; }
                        if(age>0&&entry.Drift!=Vector2.Zero)
                        {
                            Vector2 offset=field.Center+entry.Drift-entry.CastFrom;
                            if(offset.LengthSquared()>entry.Skill.range*entry.Skill.range)
                                offset=Vector2.Normalize(offset)*entry.Skill.range;
                            field=entry.Field=field.WithCenter(entry.CastFrom+offset);
                        }
                        lastPulse=age/interval+1==entry.Skill.map_channel_hits;
                        damage*=span/(float)entry.Skill.map_channel_hits;
                    }
                    if(Expedition is {Mode:CourseKind.Chapter} chapter && entry.Owner==chapter.Me)
                        ChapterPulse(chapter,entry.Skill);
                    for (int i = 0; i < hp.Length; i++)
                    {
                        var hero = motion.HeroAt(i);
                        if(!MapAllows(entry.Skill,HeroHit)||hp[i]<=0f||hero.Spec.Team==team||!field.Contains(hero.Position))continue;
                        uint mask = 1u << i;
                        RevealToTeam(team,i,entry.Skill.vision_reveal_sec);
                        if ((entry.AlreadyControlled & mask) == 0 || entry.Skill.map_channel_hits>0)
                            SkillVisual(SkillVisualKind.Impact,entry.Owner,Array.IndexOf(rosterKits[entry.Owner].Spec!.skills,entry.Skill)+1,
                                i,actor.Position,hero.Position,.65f);
                        float burst=TrapBurst(entry,i);
                        if(entry.IsTrap&&entry.Owner==humanIndex&&Training is {} drillState&&drillState.Battle is {Hero:"omela"} check&&
                           (entry.AlreadyControlled&mask)==0)
                        {
                            if(i==drillState.Enemy){check.Phase=true;check.Extra=burst>0f;}
                            if(i==drillState.Other)check.Intercepts++;
                        }
                        Damage(i,damage+burst,team,source:entry.Owner,fromSkill:entry.Skill);
                        ApplyKitControl(i,entry.Skill,(entry.AlreadyControlled&mask)==0,entry.Owner);
                        if(Expedition?.Guard is {} grade&&entry.Owner==humanIndex&&grade.Target==i&&
                            grade.HitAt==TickIndex&&entry.Skill==LocalKitSkill(2))
                            grade.Extended=blockActionUntil[i]>Math.Max(grade.PriorControl,TickIndex);
                        if((entry.AlreadyControlled&mask)==0 || entry.Skill.name_key=="SKILL_ASTERIA_HOLE_NAME")
                            ApplyMapDisplacement(entry.Owner,i,entry.Skill,field.Center);
                        entry.AlreadyControlled |= mask;
                    }
                    if(Lanes?.HasThreeRoutes==true&&entry.Skill.map_target_mask!=0)
                        HitMapSkillArea(entry.Owner,entry.Skill,field.Center,field.Radius,damage,zone:entry);
                    else if(Neutrals?.TryAreaDamage(this,actor,field.Center,field.Radius,damage)==true)entry.MapContact=true;
                    // One verdict per completed volley, independent of how
                    // many targets or pulses hit. An interrupted channel is not a miss.
                    if(lastPulse&&Training is {} drill&&drill.Me==entry.Owner)
                    {
                        if(entry.AlreadyControlled!=0||entry.MapContact)drill.ConnectedZones++;
                        else
                        {
                            drill.Misses++;
                            drill.Log(TickIndex,DrillEvent.Miss,Array.IndexOf(rosterKits[entry.Owner].Spec!.skills,entry.Skill)+1);
                        }
                    }
                }
                if (field.EndsBefore > TickIndex + 1) kitZones[keep++] = entry;
            }
            if (keep < kitZones.Count) kitZones.RemoveRange(keep, kitZones.Count - keep);
        }
    }
}
