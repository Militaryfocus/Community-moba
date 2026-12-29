#nullable enable
using System;
using System.Numerics;

namespace Rubezh.Simulation
{
    public sealed partial class OfflineSkirmish
    {
        private struct JungleEffect
        {
            public int Victim, Path;
            public uint End, NextPulse;
            public float Strength, Remaining;
        }
        private JungleEffect[] jungleEffects = Array.Empty<JungleEffect>();
        public (int Progress, int Required, int Path) JungleSpellProgress(int seat)
        {
            if (PositionRole(seat) != ArenaRole.Jungle || Neutrals?.RetributionEnabled != true)
                return default;
            int required = Neutrals.RetributionRules.retribution_events;
            return (Math.Min(Economy?.JungleStacks(seat) ?? 0, required), required, JunglePath(seat));
        }

        public bool TryBattleSpell(int seat, CombatTarget choice) =>
            BattleSpell(seat) == 0 ? TryRetribution(seat, false, choice) : TryBattleSpell(seat);

        // An explicit choice fails closed. An automatic cast gets here only
        // after checking the epic objective and every eligible jungle camp.
        internal bool TryLaneRetribution(int seat, CombatTarget choice, float range, float damage, bool bot)
        {
            if (Neutrals == null || Lanes == null || choice.Mode is not
                (AttackMode.Auto or AttackMode.Hero or AttackMode.LastHit or AttackMode.Creep)) return false;
            var actor = motion.HeroAt(seat);
            int team = actor.Spec.Team;
            var cfg = Neutrals.RetributionRules;
            if (bot && Intent(seat) is not (BotIntent.Fight or BotIntent.Lane)) return false;
            if (choice.Mode is AttackMode.Hero or AttackMode.Auto)
            {
                var spell = JungleSpellProgress(seat);
                if (spell.Required > 0 && spell.Progress == spell.Required)
                {
                    int target = choice.Mode == AttackMode.Hero ? choice.Id : PreferredFoe(seat, range);
                    if ((uint)target < (uint)PlayerCount && VisibleFoe(team, target))
                    {
                        var victim = motion.HeroAt(target);
                        if (Vector2.Distance(actor.Position, victim.Position) <= range + victim.Spec.BodyRadius &&
                            motion.ClearSight(actor.Position, victim.Position))
                        {
                            ApplyJungleEffect(seat, target, spell.Path, cfg);
                            return true;
                        }
                    }
                }
                if (choice.Active) return false;
            }
            if (bot && (Intent(seat) != BotIntent.Lane ||
                TickIndex < (Economy?.RoleRules.jungle_lane_window_sec ?? 0f) * MatchMotion.TickRate)) return false;
            LaneCombat.Creep? best = null;
            var units = Lanes.Creeps;
            for (int j = 0; j < units.Count; j++)
            {
                var creep = units[j];
                if (creep.Team == team || creep.Health <= 0f || creep.IsSummon ||
                    choice.Mode == AttackMode.Creep && choice.Id != creep.Id ||
                    Vector2.Distance(actor.Position, creep.Position) > range + creep.BodyRadius ||
                    !CanSeePoint(team, creep.Position, creep.BodyRadius) ||
                    creep.Health > Lanes.ExpectedCreepDamage(creep, damage, this)) continue;
                if (best == null || creep.Health < best.Health || creep.Health == best.Health && creep.Id < best.Id)
                    best = creep;
            }
            if (best == null) return false;
            FaceContact(seat, best.Position);
            Lanes.DamageCreep(best, damage, seat, this);
            return true;
        }

        private void ApplyJungleEffect(int seat, int target, int path, NeutralObjectives.CampData cfg)
        {
            if (jungleEffects.Length == 0) jungleEffects = new JungleEffect[PlayerCount];
            var actor = motion.HeroAt(seat);
            var victim = motion.HeroAt(target);
            float level = ((Economy?.Level(seat) ?? 1) - 1f) / (MatchEconomy.LevelCap - 1f);
            float strength = path switch
            {
                0 => Math.Min(victim.Spec.MoveSpeed, cfg.retribution_speed_min +
                    level * (cfg.retribution_speed_max - cfg.retribution_speed_min)),
                1 => Math.Min(attacks[target].Damage, cfg.retribution_attack_min +
                    level * (cfg.retribution_attack_max - cfg.retribution_attack_min)),
                _ => cfg.retribution_drain + cfg.retribution_bonus_health * Math.Max(0f, MaxHealth(seat) - actor.Spec.MaxHealth)
            };
            FaceContact(seat, victim.Position, target:target);
            Damage(target, cfg.retribution_hero_damage, actor.Spec.Team, source:seat, pure:true);
            if (hp[target] <= 0f || hp[seat] <= 0f || path == 0 && (SpellImmune(target) || SpellSprinting(target))) return;
            jungleEffects[seat] = new JungleEffect
            {
                Victim = target, Path = path, Strength = strength, Remaining = strength,
                End = TickIndex + SkillTiming.Ticks(cfg.retribution_duration),
                NextPulse = TickIndex + MatchMotion.TickRate
            };
        }

        private float JungleShift(int seat, int path)
        {
            float total = 0f;
            for (int i = 0; i < jungleEffects.Length; i++)
            {
                ref var effect = ref jungleEffects[i];
                if (effect.End <= TickIndex || effect.Path != path || hp[i] <= 0f || hp[effect.Victim] <= 0f) continue;
                if (i == seat) total += effect.Strength;
                else if (seat == effect.Victim) total -= effect.Strength;
            }
            return total;
        }

        private void TickJungleEffects()
        {
            for (int i = 0; i < jungleEffects.Length; i++)
            {
                ref var effect = ref jungleEffects[i];
                if (effect.End == 0) continue;
                int target = effect.Victim;
                if (hp[i] <= 0f || hp[target] <= 0f ||
                    effect.Path == 0 && (SpellImmune(target) || SpellSprinting(target)))
                { effect = default; continue; }
                if (effect.Path == 2 && (TickIndex >= effect.NextPulse || TickIndex >= effect.End))
                {
                    float before = hp[target];
                    float hit = TickIndex >= effect.End ? effect.Remaining :
                        effect.Strength / Neutrals!.RetributionRules.retribution_duration;
                    Damage(target, hit, motion.HeroAt(i).Spec.Team, source:i, pure:true);
                    // A shield, overkill or a reflected lethal hit cannot
                    // create health or resurrect the caster.
                    if (hp[i] > 0f)
                        RestoreFromDamage(i, Math.Max(0f, before - hp[target]));
                    effect.Remaining -= hit;
                    effect.NextPulse += MatchMotion.TickRate;
                }
                if (TickIndex >= effect.End) effect = default;
            }
        }

        private void WriteJungleState(System.IO.BinaryWriter w)
        {
            w.Write(jungleEffects.Length);
            foreach (var e in jungleEffects)
            {
                w.Write(e.Victim); w.Write(e.Path); w.Write(e.End); w.Write(e.NextPulse);
                w.Write(e.Strength); w.Write(e.Remaining);
            }
        }
    }
}

namespace Rubezh.Simulation
{
    public sealed partial class OfflineSkirmish
    {
        public readonly struct ExecutePreview
        {
            public readonly CombatTarget Target;
            public readonly Vector2 Position;
            public readonly float Health,Maximum,Damage;
            public readonly bool InRange;
            public readonly uint Cooldown;
            public float Gap=>Math.Max(0,Health-Damage);
            public bool Lethal=>Gap<=0&&InRange&&Cooldown==0;
            internal ExecutePreview(CombatTarget target,Vector2 point,float health,float max,float damage,bool range,uint cooldown)
            {Target=target;Position=point;Health=health;Maximum=max;Damage=damage;InRange=range;Cooldown=cooldown;}
        }
        public bool PreviewExecute(int seat,CombatTarget target,out ExecutePreview result)
        {
            result=default;
            if(Ended||!target.Valid||(uint)seat>=(uint)PlayerCount||hp[seat]<=0||
                BattleSpell(seat)!=0||Neutrals is not {RetributionEnabled:true} river)return false;
            var actor=motion.HeroAt(seat);
            int team=actor.Spec.Team;
            Vector2 p;float hpNow,max,body;
            if(target.Mode==AttackMode.Guardian&&Guardian is {Alive:true} boss&&CanSeeGuardian(team))
            {p=boss.Position;hpNow=boss.Health;max=boss.MaxHealth;body=boss.Radius;}
            else if(target.Mode==AttackMode.Spirit&&river.Spirit is {Alive:true} spirit&&
                spirit.Phase!=NeutralObjectives.CampPhase.Return&&CanSeePoint(team,spirit.Position,spirit.Radius))
            {p=spirit.Position;hpNow=spirit.Health;max=spirit.MaxHealth;body=spirit.Radius;}
            else return false;
            uint ready=river.RetributionReadyAt(seat);
            result=new ExecutePreview(target,p,hpNow,max,river.RetributionDamage(TickIndex),
                Vector2.Distance(actor.Position,p)-body<=river.RetributionRules.retribution_range,ready>TickIndex?ready-TickIndex:0);
            return true;
        }
        public enum SiegeHold { Canceled, Waiting, Strike }
        public SiegeHold ManualSiege(int seat,CombatTarget target)
        {
            if(Ended||target.Mode!=AttackMode.Creep||!target.Valid||(uint)seat>=(uint)PlayerCount||
                hp[seat]<=0||Lanes==null||!AttackPreview(seat,target,out _,out bool reach))return SiegeHold.Canceled;
            for(int n=0;n<Lanes.Creeps.Count;n++)
            {
                var c=Lanes.Creeps[n];
                if(c.Id!=target.Id||c.Kind is not (LaneCombat.CreepKind.Siege or LaneCombat.CreepKind.Enhanced))continue;
                return reach&&cooldown[seat]<=1d/MatchMotion.TickRate+AttackReadyThreshold&&
                    c.Health<=Lanes.ExpectedCreepDamage(c,BasicPreview(seat),this)?SiegeHold.Strike:SiegeHold.Waiting;
            }
            return SiegeHold.Canceled;
        }
    }
}
