#nullable enable
using System;
using System.Numerics;

namespace Rubezh.Simulation
{
    // Match tick owns combat and rewards. The renderer only reads these values.
    public sealed class GuardianEncounter
    {
        public enum Stance { Absent, Sleeping, Ready, Windup, Impact }

        [Serializable] public sealed class Data
        {
#pragma warning disable CS0649 // Filled by Unity's JsonUtility.
            public float hp_max, attack_range, attack_damage, attack_cooldown;
            public float attack_windup_sec, attack_impact_sec, attack_half_angle_deg, leash_sec, regen_frac_per_sec;
            public float spawn_sec, respawn_sec, power_per_minute_frac;
            public float blessing_pick_sec, blessing_creep_hp_mult, blessing_creep_damage_mult, blessing_tower_damage_mult;
            public float blessing_banner_hp_mult, blessing_banner_speed_mult, blessing_banner_radius, blessing_bot_lane_radius;
            public int blessing_waves;
            public float lord_neutral_hp_mult,lord_neutral_damage_mult,lord_respawn_sec;
            public float lord_evolve_sec,lord_late_respawn_sec;
            public float lord_minion_hp_mult,lord_minion_damage_mult,lord_minion_tower_mult;
            public int lord_empowered_waves;

#pragma warning restore CS0649
        }

        public readonly struct Blessing
        {
            public readonly int Route, Remaining;
            public readonly uint Deadline;
            public bool Selecting => Deadline != 0;
            internal Blessing(int route, int remaining, uint deadline)
            {
                Route = route; Remaining = remaining; Deadline = deadline;
            }
        }

        // A designation is an ally-only annotation. It never grants vision,
        // changes rewards or redirects a human seat.
        private readonly int[] indications=new int[MatchMotion.TeamSize*2];
        private int capturedBy=-1,splitRoute=-1;
        public uint FirstMarch {get;private set;}
        public uint SecondMarch {get;private set;}
        private uint ThirdMarch;
        public bool ShowMarch(OfflineSkirmish match)=>!match.Ended&&LordMode&&LastWinningTeam==match.LocalTeam&&
            match.TickIndex<SecondMarch&&Reward(match.LocalTeam).Remaining>0;
        internal bool Indicate(OfflineSkirmish match,int seat,int route)
        {
            if((uint)seat>=(uint)match.PlayerCount||(uint)route>=3||!ShowMarch(match))return false;
            var actor=match.PlayerAt(seat);
            if(!actor.Alive||actor.Hero.Spec.Team!=match.LocalTeam)return false;
            indications[seat]=route+1;return true;
        }
        public int Indicated(OfflineSkirmish match,int seat)=>ShowMarch(match)&&(uint)seat<(uint)match.PlayerCount&&
            match.PlayerAt(seat).Alive&&match.PlayerAt(seat).Hero.Spec.Team==match.LocalTeam?indications[seat]-1:-1;
        internal bool SplitMarch(OfflineSkirmish match,int seat,int route)
        {
            if(!match.EnabledTrial(OfflineSkirmish.TeamTrial.Split)||!LordMode||splitRoute!=-1||
                match.Ended||match.TickIndex>=FirstMarch||match.TickIndex-PhaseStart>=(uint)match.TrialRules.split_ticks||
                route==Reward(LastWinningTeam).Route||(uint)route>=3||(uint)seat>=(uint)match.PlayerCount||
                match.PlayerAt(seat).Hero.Spec.Id!=capturedBy)return false;
            splitRoute=route;return true;
        }
        internal bool SplitBonus(int team,int route,uint tick)=>splitRoute==route&&LastWinningTeam==team&&tick==ThirdMarch;
        internal bool SuppressCharge(int team,uint tick)=>splitRoute>=0&&LastWinningTeam==team&&tick==FirstMarch;
        private readonly Blessing[] blessings = new Blessing[2];
        private readonly uint windup, impact, cooldown, leash, respawn, pick;
        private readonly float wakeRadius;
        internal float LairRadius { get; }
        private uint nextAttack, lastEngaged;
        private bool hasAggro;
        private float power = 1f;
        public Data Balance { get; }
        public Vector2 Position { get; }
        public float Radius { get; }
        public float Health { get; private set; }
        public float MaxHealth { get; private set; }
        public float Facing { get; private set; } = -MathF.PI / 2f;
        public Stance Phase { get; private set; }
        public uint NextSpawn { get; private set; }
        public uint PhaseStart { get; private set; }
        public uint PhaseEnd { get; private set; }
        public int LastWinningTeam { get; private set; } = -1;
        public bool LordMode {get;private set;}
        private uint lordInitialAt;
        internal bool LordEvolvedAt(uint tick)=>LordMode&&tick>=SkillTiming.Ticks(Balance.lord_evolve_sec);
        internal uint RespawnDelay(uint tick)=>!LordMode?respawn:
            SkillTiming.Ticks(LordEvolvedAt(tick)?Balance.lord_late_respawn_sec:Balance.lord_respawn_sec);
        public bool RecentCapture(uint tick,int noticeSeconds)=>!Alive&&LastWinningTeam>=0&&
            tick>=PhaseStart&&tick-PhaseStart<noticeSeconds*MatchMotion.TickRate;
        public bool Alive => Phase != Stance.Absent;
        public bool BodyPresent => Alive || LastWinningTeam < 0;
        public bool IsEngaged(uint tick) => Alive && hasAggro && tick - lastEngaged <= leash;
        public Blessing Reward(int team) => blessings[team];

        public GuardianEncounter(Data data, Vector2 position, float radius, float lairRadius)
        {
            if (!(data.hp_max > 0) || !(data.attack_range > 0) || !(data.attack_damage > 0) ||
                !(data.attack_cooldown > 0) || !(data.respawn_sec > 0) || !(data.leash_sec > 0) ||
                !(data.attack_half_angle_deg > 0 && data.attack_half_angle_deg < 180) ||
                !(radius > 0) || !(lairRadius > 0) || data.blessing_waves < 1)
                throw new ArgumentOutOfRangeException(nameof(data), "Missing Guardian balance.");
            Balance = data; Position = position; Radius = radius;
            LairRadius = lairRadius;
            wakeRadius = Math.Min(lairRadius, data.attack_range);
            windup = CeilingTicks(data.attack_windup_sec);
            impact = CeilingTicks(data.attack_impact_sec);
            cooldown = Math.Max(1u, SkillTiming.Ticks(data.attack_cooldown));
            leash = Math.Max(1u, SkillTiming.Ticks(data.leash_sec));
            respawn = Math.Max(1u, SkillTiming.Ticks(data.respawn_sec));
            pick = Math.Max(1u, SkillTiming.Ticks(data.blessing_pick_sec));
            NextSpawn = SkillTiming.Ticks(data.spawn_sec);
        }

        private static uint CeilingTicks(float sec) => Math.Max(1u, (uint)Math.Ceiling(sec * MatchMotion.TickRate));

        internal void BeginTick(OfflineSkirmish match)
        {
            var tick = match.TickIndex;
            if(SecondMarch!=0&&tick<=SecondMarch)
                for(int seat=0;seat<indications.Length;seat++)
                    if(tick==SecondMarch||indications[seat]!=0&&!match.PlayerAt(seat).Alive)indications[seat]=0;
            if(match.Neutrals is {CoordinatedTurtle:true} turtle)
            {
                if(!LordMode&&(!(Balance.lord_neutral_hp_mult>0f&&Balance.lord_neutral_hp_mult<=5f&&
                    Balance.lord_neutral_damage_mult>0f&&Balance.lord_neutral_damage_mult<=5f&&
                    Balance.lord_respawn_sec>=1f/MatchMotion.TickRate&&Balance.lord_respawn_sec<=600f&&
                    Balance.lord_evolve_sec>=480f&&Balance.lord_evolve_sec<=1200f&&
                    Balance.lord_late_respawn_sec>=1f/MatchMotion.TickRate&&Balance.lord_late_respawn_sec<=Balance.lord_respawn_sec&&
                    Balance.lord_empowered_waves>=1&&Balance.lord_empowered_waves<=5&&
                    Balance.lord_minion_hp_mult>=1f&&Balance.lord_minion_hp_mult<=4f&&
                    Balance.lord_minion_damage_mult>=1f&&Balance.lord_minion_damage_mult<=4f&&
                    Balance.lord_minion_tower_mult>=1f&&Balance.lord_minion_tower_mult<=4f)))
                    throw new ArgumentException("Invalid Lord balance.");
                LordMode=true;
                if(LastWinningTeam<0&&!Alive)
                {
                    NextSpawn=Math.Max(SkillTiming.Ticks(Balance.spawn_sec),turtle.LordForecastAt);
                    if(!turtle.CanSpawnLord(tick))return;
                    lordInitialAt=tick;
                }
            }
            if (!Alive && tick >= NextSpawn)
            {
                power = 1f + Balance.power_per_minute_frac *
                    Math.Max(0f,(tick-(LordMode?lordInitialAt:SkillTiming.Ticks(Balance.spawn_sec)))/(float)MatchMotion.TickRate/60f);
                MaxHealth=Balance.hp_max*power*(LordMode?Balance.lord_neutral_hp_mult:1f);
                Health = MaxHealth;
                Phase = Stance.Sleeping;
                PhaseStart = tick; PhaseEnd = nextAttack = 0;
                hasAggro = false;
                Facing = -MathF.PI / 2f;
                if(LastWinningTeam>=0)match.SetGuardianBody(this,true);
            }
            for (int team = 0; team < 2; team++)
            {
                var state = blessings[team];
                if (state.Selecting && tick >= state.Deadline)
                    blessings[team] = new Blessing(match.Lanes?.ChooseBlessingRoute(team, match, false) ?? state.Route,
                        state.Remaining, 0);
            }
            if (Alive && Nearest(match, wakeRadius) >= 0)
            {
                lastEngaged = tick; hasAggro = true;
            }
        }

        internal bool CanReceive(MatchMotion.HeroState hero) =>
            Alive && Vector2.Distance(hero.Position, Position) - hero.Spec.BodyRadius <= Balance.attack_range;

        internal bool CanAutoAttack(MatchMotion.HeroState hero, float reach, uint tick) =>
            IsEngaged(tick) && CanReceive(hero) && Vector2.Distance(hero.Position, Position) - Radius <= reach;

        internal bool ReceiveHit(OfflineSkirmish match, MatchMotion.HeroState attacker, float damage)
        {
            if(match.CoreDestroyed||match.FinalResult!=null)return false;
            if (!CanReceive(attacker) || !(damage > 0f) || float.IsInfinity(damage)) return false;
            match.Neutrals?.MarkCombat(match,attacker);
            lastEngaged = match.TickIndex;
            hasAggro = true;
            float before=Health;
            Health = Math.Max(0f, Health - damage);
            match.AuditNeutralDamage(attacker.Spec.Id,before-Health);
            if (Health > 0) return true;
            var tick = match.TickIndex;
            Phase = Stance.Absent;
            PhaseStart = tick; PhaseEnd = 0;
            // The death tick fixes the countdown even when the match crosses
            // the evolution threshold while the neutral objective is absent.
            NextSpawn=tick+RespawnDelay(tick);
            LastWinningTeam = attacker.Spec.Team;
            if(LordMode&&match.Lanes!=null)
            {
                Array.Clear(indications,0,indications.Length);
                capturedBy=attacker.Spec.Id;splitRoute=-1;
                // The hit can precede this tick's scheduled spawn.
                FirstMarch=match.Lanes.NextWaveAfter(tick==0?0:tick-1);
                SecondMarch=match.Lanes.NextWaveAfter(FirstMarch);
                ThirdMarch=match.Lanes.NextWaveAfter(SecondMarch);
            }
            match.SetGuardianBody(this,false);
            match.CreditEconomyGuardian(LastWinningTeam);
            if(LordMode)match.CreditJungleObjectiveById(attacker.Spec.Id);
            int route=LordMode?match.Lanes?.ChooseLordRoute(LastWinningTeam)??0:
                match.Lanes?.ChooseBlessingRoute(LastWinningTeam,match,match.BotScrimmage||LastWinningTeam!=match.LocalTeam)??0;
            bool canChoose=!LordMode&&(match.Lanes?.BlessingRouteCount??0)>1&&!match.BotScrimmage&&LastWinningTeam==match.LocalTeam;
            blessings[LastWinningTeam]=new Blessing(route,LordMode?Balance.lord_empowered_waves:Balance.blessing_waves,
                canChoose?tick+pick:0);
            return true;
        }

        public bool ChooseRoute(int team, int route, int routeCount, uint tick)
        {
            if ((uint)team >= 2 || route < 0 || route >= routeCount) return false;
            var state = blessings[team];
            if (!state.Selecting || tick >= state.Deadline) return false;
            blessings[team] = new Blessing(route, state.Remaining, 0);
            return true;
        }

        internal void Finish() => Array.Clear(blessings, 0, blessings.Length);

        internal bool ConsumeWave(int team,out int route,out bool banner)=>ConsumeWave(team,out route,out banner,out _);
        internal bool ConsumeWave(int team,out int route,out bool banner,out bool summonLord)
        {
            var state=blessings[team];
            route=state.Route;banner=false;summonLord=false;
            if(state.Selecting||state.Remaining<=0)return false;
            banner=!LordMode&&state.Remaining==1;
            summonLord=LordMode&&state.Remaining==Balance.lord_empowered_waves;
            blessings[team]=new Blessing(route,state.Remaining-1,0);
            return true;
        }

        internal void Fight(OfflineSkirmish match)
        {
            if (!Alive) return;
            var tick = match.TickIndex;
            if (Phase == Stance.Windup)
            {
                if (tick < PhaseEnd) return;
                Phase = Stance.Impact; PhaseStart = tick; PhaseEnd = tick + impact;
                var heading = new Vector2(MathF.Cos(Facing), MathF.Sin(Facing));
                var minDot = MathF.Cos(Balance.attack_half_angle_deg * MathF.PI / 180f);
                for (int i = 0; i < match.PlayerCount; i++)
                {
                    var p = match.PlayerAt(i);
                    if (!p.Alive) continue;
                    var delta = p.Hero.Position - Position;
                    var length = delta.Length();
                    if (length - p.Hero.Spec.BodyRadius <= Balance.attack_range &&
                        (length <= .000001f || Vector2.Dot(heading, delta / length) >= minDot))
                        match.ApplyGuardianDamage(i,Balance.attack_damage*power*(LordMode?Balance.lord_neutral_damage_mult:1f));
                }
                return;
            }
            if (Phase == Stance.Impact && tick < PhaseEnd) return;
            if (!IsEngaged(tick))
            {
                Phase = Stance.Sleeping;
                hasAggro = false;
                Health = Math.Min(MaxHealth, Health + MaxHealth * Balance.regen_frac_per_sec / MatchMotion.TickRate);
                return;
            }
            Phase = Stance.Ready;
            if (tick < nextAttack) return;
            var target = Nearest(match, Balance.attack_range);
            if (target < 0) return;
            var aim = match.PlayerAt(target).Hero.Position - Position;
            if (aim.LengthSquared() > .000001f) Facing = MathF.Atan2(aim.Y, aim.X);
            Phase = Stance.Windup; PhaseStart = tick; PhaseEnd = tick + windup;
            nextAttack = tick + cooldown;
        }

        private int Nearest(OfflineSkirmish match, float reach)
        {
            var best = reach;
            var index = -1;
            for (int i = 0; i < match.PlayerCount; i++)
            {
                var p = match.PlayerAt(i);
                if (!p.Alive || !match.CanNeutralSeeHero(i)) continue;
                var d = Vector2.Distance(p.Hero.Position, Position) - p.Hero.Spec.BodyRadius;
                if (d > best || (d == best && index >= 0)) continue;
                best = d; index = i;
            }
            return index;
        }
    }
}
