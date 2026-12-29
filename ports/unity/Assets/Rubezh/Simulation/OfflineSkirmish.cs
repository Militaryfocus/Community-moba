#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    public enum TacticalSignalKind { None, Attention, Attack, Retreat }
    public readonly struct TacticalSignal
    {
        public readonly int Sender;
        public readonly TacticalSignalKind Kind;
        public readonly Vector2 Point;
        public readonly uint Tick;
        public TacticalSignal(int sender,TacticalSignalKind kind,Vector2 point,uint tick)
        {Sender=sender;Kind=kind;Point=point;Tick=tick;}
    }

    // Offline QA simulation. Does not expose a network/state protocol.
    public sealed partial class OfflineSkirmish
    {
        [Serializable]
        public sealed class RecallData
        {
            public bool enabled;
            public float channel_sec, cooldown_sec, regen_delay_sec, regen_hp_fraction_per_sec;
            public float FountainX, FountainZ, FountainRadius, FountainRegen;
            public Vector2 Fountain(int team) => (team == 0 ? -1f : 1f) * new Vector2(FountainX, FountainZ);
            public float FountainRegenFraction;
            public float bot_clearance, bot_min_fountain_distance;
        }

        private uint localDashAt;
        private Vector2 localDashDelta;
        internal Vector2 LocalDashDelta=>TickIndex!=0&&TickIndex==localDashAt?localDashDelta:default;
        private readonly RecallMotion? recall;
        private uint localRecallAt;
        internal bool LocalWalkStep { get; private set; }
        internal bool LocalRecallCompleted => TickIndex != 0 && TickIndex == localRecallAt;
        private MatchTally? tally;
        // Host-side opt-in trace. A subscriber owns one match, its id and its retention limit.
        // No event instance is shared with the client projection.
        internal enum ResolvePhase : byte { Setup, Move, Ability, Field, Basic, Lane, Finish }
        internal enum ResolveKind : byte { Order, Hit, Stopped, OutOfRange, Structure, Cast, Lethal }
        internal readonly struct TraceRow
        {
            internal const int Version=3;
            internal readonly uint Tick;
            internal readonly ResolvePhase Phase;
            internal readonly ResolveKind Kind;
            internal readonly int Order,Source,Target,Mask,Ordinal,VictimMask;
            internal readonly float Value;
            internal TraceRow(uint tick,int serial,ResolvePhase phase,ResolveKind kind,int order,int source,int target,float amount,int mask,int victimMask)
            {VictimMask=victimMask;Tick=tick;Ordinal=serial;Phase=phase;Kind=kind;Order=order;Source=source;Target=target;Value=amount;Mask=mask;}
        }
        internal event Action<TraceRow>? Resolution;
        private ResolvePhase tracePhase;
        private uint traceTick;
        private int traceOrder=-1,traceSerial;
        private void Trace(ResolveKind kind,int actor,int victim=-1,float actual=0)
        {
            if(Resolution==null)return;
            if(traceTick!=TickIndex){traceTick=TickIndex;traceSerial=0;}
            int mask=0,victimMask=0;
            for(int t=0;t<2;t++)
            {
                if(victim>=0&&!CanSeeHero(t,victim))continue;
                if(victim>=0)victimMask|=1<<t;
                if(actor>=0&&CanSeeHero(t,actor))mask|=1<<t;
            }
            Resolution(new TraceRow(TickIndex,traceSerial++,tracePhase,kind,traceOrder,actor,victim,actual,mask,victimMask));
        }
        // Optional QA counters: applied effects only, never read by bots.
        internal struct HeroAudit
        {
            public double Heal,ShieldAbsorbed,Taken,MinionDamage,NeutralDamage,BuildingDamage,GuardPrevented;
            public long ControlExtensionTicks;
            public int ControlOverlaps,LongControlOverlaps;
            public double WardAbsorbed;
            public int MapFarmCasts,EscapeCasts;
            public int TraitProcs, TimelyShields, AllyWards, SelfWards, LifeSavingShields;
            public int WardOutcomes, WardSurvivors, InterruptedCasts;
            public double HealSelf, HealAlly, WastedHeal, ShieldAlly;
        }
        private HeroAudit[]? heroAudit;
        private int[]? auditShieldOwner;
        private List<(int Owner,int Target,uint Due)>? auditWardOutcomes;
        internal void EnableCombatAudit()
        {
            if(TickIndex!=0)throw new InvalidOperationException("Enable audit before match.");
            heroAudit=new HeroAudit[PlayerCount];auditShieldOwner=new int[PlayerCount];Array.Fill(auditShieldOwner,-1);
            auditWardOutcomes=new List<(int,int,uint)>();
        }
        internal HeroAudit CombatAuditAt(int index)=>heroAudit?[index]??default;
        private void AuditHealing(int owner,int recipient,float gained)
        {
            if(heroAudit==null||!(gained>0f))return;
            ref var row=ref heroAudit[owner];
            row.Heal+=gained;
            if(owner==recipient)row.HealSelf+=gained;
            else row.HealAlly+=gained;
            if(owner!=recipient)ObserveMeritSave(owner,recipient,gained);
        }
        // Credit only health that survived the max-HP cap and healing modifiers.
        private void RestoreFromDamage(int owner,float amount)
        {
            float prior=hp[owner];
            hp[owner]=Math.Min(MaxHealth(owner),prior+amount*HealRate(owner));
            AuditHealing(owner,owner,hp[owner]-prior);
        }
        internal void AuditMinionDamage(int owner,float amount)
        {if(heroAudit!=null&&owner>=0&&amount>0)heroAudit[owner].MinionDamage+=amount;}
        internal void AuditBuildingDamage(int owner,float amount)
        {
            if(heroAudit!=null&&owner>=0&&amount>0)heroAudit[owner].BuildingDamage+=amount;
            if(Resolution!=null&&owner>=0&&amount>0)Trace(ResolveKind.Structure,owner,actual:amount);
        }
        internal void AuditNeutralDamage(int ownerId,float amount)
        {
            if(heroAudit==null||!(amount>0))return;
            for(int i=0;i<PlayerCount;i++)if(motion.HeroAt(i).Spec.Id==ownerId)
            {heroAudit[i].NeutralDamage+=amount;return;}
        }
        private void AuditShield(int owner,int target)
        {
            progress[target].WardOwnerPlusOne=0;
            ProtectAlly(owner,target);
            GrantFavor(owner,target);
            if(auditShieldOwner!=null){auditShieldOwner[target]=owner;progress[target].WardTick=TickIndex;}
            if(heroAudit!=null)
            {
                if(owner==target)heroAudit[owner].SelfWards++;
                else heroAudit[owner].AllyWards++;
                if(HeroKey(owner)=="tikhon")auditWardOutcomes!.Add((owner,target,TickIndex+3*MatchMotion.TickRate));
            }
        }
        private void FinishWardWindows()
        {
            if(auditWardOutcomes==null)return;
            for(int j=auditWardOutcomes.Count-1;j>=0;j--)
            {
                var w=auditWardOutcomes[j];
                // Death closes the window immediately. Do not count
                // a respawn as survival or an unfinished window as a loss.
                if(TickIndex<w.Due&&hp[w.Target]>0f)continue;
                heroAudit![w.Owner].WardOutcomes++;
                if(hp[w.Target]>0f)heroAudit[w.Owner].WardSurvivors++;
                auditWardOutcomes.RemoveAt(j);
            }
        }
        private void AuditControl(int owner,uint before,uint after)
        {
            if(Training is {} d&&before>TickIndex&&(owner==d.Ally||owner==d.Me)&&after>TickIndex)
                d.OverlapTicks+=Math.Min(before,after)-TickIndex;
            if(heroAudit!=null&&owner>=0&&after>Math.Max(TickIndex,before))
                heroAudit[owner].ControlExtensionTicks+=after-Math.Max(TickIndex,before);
            if(heroAudit!=null&&owner>=0&&Math.Min(before,after)>TickIndex)
            {
                heroAudit[owner].ControlOverlaps++;
                if(Math.Min(before,after)>=TickIndex+9)heroAudit[owner].LongControlOverlaps++;
            }
        }
        private HardControlChain? controls;
        internal void ConfigureHardControl(HardControlChain.Rules rules)
        {
            if (TickIndex != 0) throw new InvalidOperationException("Set up control rules before the match.");
            controls = new HardControlChain(rules, hp.Length);
        }
        private float HardControlFactor(int victim) => (controls?.Impact(victim, TickIndex) ?? 1f)*(1f-Math.Clamp(Gear(victim).tenacity,0f,.35f));
        private float ScaleControl(float seconds, float factor) => controls?.Duration(seconds, factor) ?? seconds*factor;
        public void ConfigureTally(float killCredit, float assistCredit)
        {
            if(TickIndex!=0||tally!=null)throw new InvalidOperationException("Set up tally once before match.");
            var teams = new int[hp.Length];
            for (var i = 0; i < teams.Length; i++) teams[i] = motion.HeroAt(i).Spec.Team;
            tally = new MatchTally(teams, SkillTiming.Ticks(killCredit), SkillTiming.Ticks(assistCredit));
        }
        public readonly struct FinalPlayer
        {
            public readonly int Id,Team,Kills,Deaths,Assists,Gold,Level;
            public readonly long Damage;
            public FinalPlayer(int id,int team,(int Kills,int Deaths,int Assists,long Damage) stats,int gold,int level)
            {Id=id;Team=team;Kills=stats.Kills;Deaths=stats.Deaths;Assists=stats.Assists;Damage=stats.Damage;Gold=gold;Level=level;}
        }
        public readonly struct TeamGoldSample
        {
            public readonly uint Tick;
            public readonly long Blue, Red;
            public long Difference => Blue - Red;
            internal TeamGoldSample(uint tick, long blue, long red)
            { Tick = tick; Blue = blue; Red = red; }
        }

        // Post-match review only. No live accessor, authority projection or
        // digest input. A replay derives the curve from its own settlements.
        private readonly List<TeamGoldSample> teamGold = new List<TeamGoldSample>();
        private void SampleTeamGold()
        {
            long blue = 0, red = 0;
            if (Economy != null)
                for (int i = 0; i < PlayerCount; i++)
                {
                    // Sum the same lifetime earnings as the final scoreboard.
                    // Spending a wallet on an item cannot lower this total.
                    if (motion.HeroAt(i).Spec.Team == 0) blue += Economy.TotalGold(i);
                    else red += Economy.TotalGold(i);
                }
            var sample = new TeamGoldSample(TickIndex, blue, red);
            int last = teamGold.Count - 1;
            if (last >= 0 && teamGold[last].Tick == TickIndex) teamGold[last] = sample;
            else teamGold.Add(sample);
        }

        public sealed class FinalMatch
        {
            public uint Tick {get;}
            public int? Winner {get;}
            public bool CoreDestroyed {get;}
            public IReadOnlyList<FinalPlayer> Players {get;}
            public IReadOnlyList<TeamGoldSample> GoldHistory {get;}
            internal FinalMatch(uint tick,int? winner,bool core,FinalPlayer[] rows,TeamGoldSample[] samples)
            {
                Tick=tick;Winner=winner;CoreDestroyed=core;
                Players=Array.AsReadOnly(rows);
                GoldHistory=Array.AsReadOnly(samples);
            }
        }
        public FinalMatch? FinalResult {get;private set;}
        public (int Kills, int Deaths, int Assists, long Damage) ResultRow(int index) =>
            FinalResult is {} result?(result.Players[index].Kills,result.Players[index].Deaths,
                result.Players[index].Assists,result.Players[index].Damage):tally?.Snapshot(index) ?? default;
        public int ResultGold(int index)=>FinalResult?.Players[index].Gold??Economy?.TotalGold(index)??0;
        private void FinalizeMatch()
        {
            if(FinalResult!=null)return;
            ExpireTacticalSignals();
            Guardian?.Finish();
            motion.ClearTemporaryBarriers();
            Lanes?.ClearSummons();
            if(recall!=null)for(int i=0;i<PlayerCount;i++)recall.Interrupt(i);
            var rows=new FinalPlayer[PlayerCount];
            for(int i=0;i<rows.Length;i++)
            {
                var h=motion.HeroAt(i).Spec;
                rows[i]=new FinalPlayer(h.Id,h.Team,ResultRow(i),Economy?.TotalGold(i)??0,Economy?.Level(i)??1);
            }
            SampleTeamGold();
            FinalResult=new FinalMatch(TickIndex,WinningTeam,CoreDestroyed,rows,teamGold.ToArray());
            Lanes?.Objectives.Freeze();
            Economy?.Freeze();
        }
        private readonly RecallData? recallData;
        public bool RecallEnabled => recallData?.enabled == true;
        public (uint End, uint Ready, uint Duration) RecallStatus(int i) => recall?.Status(i) ?? default;

        private bool AtFountain(int i)
        {
            if (recallData == null) return false;
            var h = motion.HeroAt(i);
            var core = recallData.Fountain(h.Spec.Team);
            return Vector2.DistanceSquared(h.Position, core) <= recallData.FountainRadius * recallData.FountainRadius;
        }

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

        // A basic attack waits for the first simulation tick at which its
        // double-precision countdown passes the same threshold as Advance.
        private const double AttackReadyThreshold = 0.00000001;
        public static float AttacksPerSecond(float interval)
        {
            if (!(interval > 0f) || float.IsInfinity(interval))
                throw new ArgumentOutOfRangeException(nameof(interval));
            double ticks = Math.Ceiling(((double)interval - AttackReadyThreshold) * MatchMotion.TickRate);
            return (float)(MatchMotion.TickRate / Math.Max(1d, ticks));
        }

        private float AttackInterval(int i)=>AttackInterval(i,Gear(i).attack_speed);
        private float AttackInterval(int i,float speed) =>
            AttackCycle(attacks[i].Cooldown,speed+VolleySpeed(i)+PlanRate(i));
        private static float AttackCycle(float seconds,float speed)=>seconds/(1f+Math.Clamp(speed,0f,1f));

        private float MovementSpeedFactor(int i, uint tick,float extraSpeed=0f)
        {
            float factor = tick < slowUntil[i] ? granit.GetValueOrDefault().SlowFactor : 1f;
            float speed = motion.HeroAt(i).Spec.MoveSpeed;
            if (speed > 0f) factor *= (speed + MoveSpeedBonus(i) + extraSpeed) / speed;
            return factor * PlanHaste(i) * (KitSpeedFactor(i, tick) * (Neutrals?.MovementMultiplier(i, tick) ?? 1f));
        }

        // Pure snapshot for the local player. Compare small hits by a hostile
        // hero without penetration, before shields. An invasion can raise damage.
        public (float Attack, float Rate, float Range, float Speed, float PhysicalReduction, float MagicReduction)
            CombatAttributes(int i)
        {
            float max = MaxHealth(i);
            float hit = max * .01f;
            var gear = Economy?.CombatTraits(i) ?? default;
            float factor = KitDamageFactor(i) * PlanDefense(i) * GroupGuardMultiplier(i) *
                (Neutrals?.InvasionDamageFactor(this, i, TickIndex) ?? 1f);
            float Reduction(bool magic) => 1f - gear.Taken(hit, max, magic, default) / hit * factor;
            return (BasicPreview(i), AttacksPerSecond(AttackInterval(i)), attacks[i].Range,
                motion.HeroAt(i).Spec.MoveSpeed * MovementSpeedFactor(i, TickIndex),
                Reduction(false), Reduction(true));
        }

        public readonly struct GranitSpec
        {
            public readonly SkillTiming.TargetSpec Ram;
            public readonly SkillTiming.FieldSpec Quake;
            public readonly float RamRadius, Shield, ShieldDuration, ShieldCooldown, SlowDuration, SlowFactor;

            public GranitSpec(SkillTiming.TargetSpec ram, float ramRadius, float shield, float shieldDuration,
                float shieldCooldown, SkillTiming.FieldSpec quake, float slowDuration, float slowFactor)
            {
                if (!(ramRadius > 0f) || !(shield > 0f) || !(shieldDuration > 0f) || !(shieldCooldown > 0f) ||
                    !(slowDuration > 0f) || !(slowFactor > 0f && slowFactor <= 1f) || quake.Place != 0f ||
                    float.IsInfinity(ramRadius + shield + shieldDuration + shieldCooldown + slowDuration))
                    throw new ArgumentOutOfRangeException(nameof(ramRadius));
                Ram = ram; RamRadius = ramRadius; Shield = shield; ShieldDuration = shieldDuration;
                ShieldCooldown = shieldCooldown; Quake = quake; SlowDuration = slowDuration; SlowFactor = slowFactor;
            }
        }

        public readonly struct PlayerFrame
        {
            public readonly MatchMotion.HeroState Hero;
            public readonly float Health, Shield;
            public readonly uint RespawnAt;
            public readonly uint LastShot;
            public readonly int ShotTarget;
            public bool Alive => Health > 0f;

            internal PlayerFrame(MatchMotion.HeroState hero, float health, float shield, uint respawnAt, uint lastShot, int shotTarget)
            {
                Hero = hero;
                Health = health;
                Shield = shield;
                RespawnAt = respawnAt;
                LastShot = lastShot;
                ShotTarget = shotTarget;
            }
        }

        private readonly MatchMotion motion;
        private readonly int humanId;
        internal bool BotScrimmage { get; private set; }
        internal void ConfigureBotScrimmage()
        {
            if (TickIndex != 0) throw new InvalidOperationException("Configure bot scrimmage before the first tick.");
            BotScrimmage = true;
        }
        private readonly float baseRespawn, respawnPerMinute, maxRespawn;
        private readonly BasicAttack[] attacks;
        private readonly GranitSpec? granit;
        private readonly float[] shields, speedFactors;
        private readonly uint[] shieldUntil, slowUntil;
        private readonly double[] granitCooldowns = new double[3];
        private readonly uint[] granitCues = new uint[3];
        public float SkillCooldown(int slot) => HasLocalKit ? KitCooldown(slot) : slot < 1 || slot > 3 ? 0f : granit.HasValue
            ? (float)granitCooldowns[slot - 1] : slot == 1 ? BoltCooldown : slot == 2 ? ChainCooldown : FieldCooldown;
        public uint SkillCue(int slot) => HasLocalKit ? KitCue(slot) : slot < 1 || slot > 3 ? 0 : granit.HasValue
            ? granitCues[slot - 1] : slot == 1 ? BoltCastTick : slot == 2 ? ChainCastTick : FieldCastTick;
        public bool SkillNeedsDirection(int slot) => HasLocalKit ? KitNeedsDirection(slot) : !granit.HasValue || slot == 1;
        private readonly float[] hp;
        private readonly double[] cooldown;
        private readonly uint[] respawnAt, deathTick, lastShot, blockActionUntil;
        private readonly uint[] combatHitTick;
        private readonly uint[] heroCombatUntil;
        public bool RecentAlliedHeroCombat(int team,int index) => hp[index]>0f &&
            motion.HeroAt(index).Spec.Team==team && TickIndex<heroCombatUntil[index];
        private readonly float[] combatHitAmount;
        // Presentation only. Record the actual absorption and crit decision,
        // never the identity, direction or equipment of a concealed attacker.
        [Flags] internal enum ContactAccent : byte { None=0, Critical=1, Ward=2, Shatter=4 }
        private readonly ContactAccent[] combatAccents;
        internal ContactAccent AccentAt(int index) =>
            combatHitTick[index]==TickIndex?combatAccents[index]:ContactAccent.None;
        internal (uint Tick, float Damage) CombatHitAt(int index) => (combatHitTick[index], combatHitAmount[index]);
        internal uint BountyEndedTick { get; private set; }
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
        public bool TryRetribution(int index)=>TryRetribution(index,false);
        private bool TryRetribution(int index,bool lethalOnly,CombatTarget choice=default)
        {
            if(Ended||index<0||index>=PlayerCount||!PlayerAt(index).Alive||recall?.Active(index)==true||
                TickIndex<blockActionUntil[index]||KitTaunter(index,TickIndex)>=0||
                Neutrals?.TryRetribution(this,index,lethalOnly,choice)!=true)return false;
            BreakVeil(index,-3);
            RecordLocalReplayAction(ReplayActionKind.Retribution,index,(int)choice.Mode,choice.Id);
            return true;
        }

        public int BoltCount => bolts.Count;
        public uint BoltCastTick { get; private set; }
        public BoltMotion.State BoltAt(int index) => bolts[index];

        public uint TickIndex => motion.TickIndex;
        public LaneCombat? Lanes { get; }
        public GuardianEncounter? Guardian { get; }
        public NeutralObjectives? Neutrals { get; }
        private readonly float[] neutralShield;
        private readonly uint[] neutralShieldUntil;
        internal void GrantNeutralHeal(int i, float amount)
        {
            if (!CoreDestroyed && FinalResult==null && hp[i] > 0f && amount > 0f) hp[i] = Math.Min(MaxHealth(i), hp[i] + amount);
        }
        internal void GrantNeutralShield(int i, float amount, uint ends)
        {
            if (CoreDestroyed || FinalResult!=null || hp[i] <= 0f || !(amount > 0f)) return;
            neutralShield[i] = Math.Max(ActiveNeutralShield(i), amount);
            neutralShieldUntil[i] = Math.Max(neutralShieldUntil[i], ends);
        }
        internal float ActiveNeutralShield(int i) => TickIndex < neutralShieldUntil[i] ? neutralShield[i] : 0f;
        private float ActiveSkillShield(int i) => TickIndex < shieldUntil[i] ? shields[i] : 0f;
        private bool RecallBlocked(int i, uint tick) => hp[i] <= 0f || tick < blockActionUntil[i] ||
            (rosterKits.Length > 0 && tick < rosterKits[i].Rooted) || KitTaunter(i, tick) >= 0;
        public int LocalTeam => motion.HeroAt(humanIndex).Spec.Team;
        public bool ChooseBlessingRoute(int route)=>ChooseBlessingRouteFor(humanIndex,route);
        internal bool ChooseBlessingRouteFor(int actor,int route)
        {
            bool accepted=!Ended&&Guardian?.ChooseRoute(motion.HeroAt(actor).Spec.Team,route,Lanes?.BlessingRouteCount??0,TickIndex)==true;
            if(accepted)RecordLocalReplayAction(ReplayActionKind.Blessing,actor,route);
            return accepted;
        }
        internal bool CoreDestroyed=>Lanes?.Objectives.Winner.HasValue==true;
        public bool Ended => TickIndex >= endTick || CoreDestroyed || FinalResult!=null || Expedition?.Finished==true;
        public int? WinningTeam => FinalResult!=null?FinalResult.Winner:Expedition is { Finished:true } course?course.Winner:Ended?Lanes?.WinnerAtTimeLimit():null;
        public int Score(int team) => kills[team];
        // An actual team-scoped match event at an explicit map location.
        // No enemy target lookup is performed. No events in headless bots
        // unless a sender really issues the command.
        public const int TacticalSignalLifetimeTicks=3*MatchMotion.TickRate;
        private uint[]? nextSignalAt;
        private List<TacticalSignal>[]? tacticalSignals;
        private IReadOnlyList<TacticalSignal>[]? tacticalSignalViews;
        public IReadOnlyList<TacticalSignal> TacticalSignals(int team)
        {
            if((uint)team>=2)throw new ArgumentOutOfRangeException(nameof(team));
            return Ended||tacticalSignalViews==null?Array.Empty<TacticalSignal>():tacticalSignalViews[team];
        }
        public bool TrySendTacticalSignal(int sender,TacticalSignalKind kind,Vector2 point)
        {
            if(Ended||(uint)sender>=(uint)hp.Length || kind is < TacticalSignalKind.Attention or > TacticalSignalKind.Retreat ||
                float.IsNaN(point.X)||float.IsNaN(point.Y)||
                MathF.Abs(point.X)>motion.HalfExtent.X||MathF.Abs(point.Y)>motion.HalfExtent.Y||
                (nextSignalAt!=null&&TickIndex<nextSignalAt[sender]))return false;
            nextSignalAt??=new uint[hp.Length];
            if(tacticalSignals==null)
            {
                tacticalSignals=new[]{new List<TacticalSignal>(8),new List<TacticalSignal>(8)};
                tacticalSignalViews=new IReadOnlyList<TacticalSignal>[]{
                    tacticalSignals[0].AsReadOnly(),tacticalSignals[1].AsReadOnly()};
            }
            var list=tacticalSignals[motion.HeroAt(sender).Spec.Team];
            if(list.Count>=8)list.RemoveAt(0);
            list.Add(new TacticalSignal(sender,kind,point,TickIndex));
            if(kind==TacticalSignalKind.Retreat)RetreatWarning(sender,point);
            nextSignalAt[sender]=TickIndex+MatchMotion.TickRate;
            RecordLocalReplayAction(ReplayActionKind.Signal,sender,(int)kind,point:point);
            return true;
        }
        private void ExpireTacticalSignals()
        {
            MaintainRallies();
            if(tacticalSignals==null)return;
            foreach(var list in tacticalSignals)
                for(int i=list.Count-1;i>=0;i--)
                    if(Ended||TickIndex-list[i].Tick>=TacticalSignalLifetimeTicks)list.RemoveAt(i);
        }

        // Aggregated life status is a public scoreboard fact, not enemy
        // location, current health amount, or hidden identities.
        public int PublicAliveCount(int team)
        {
            if((uint)team>=2)throw new ArgumentOutOfRangeException(nameof(team));
            int count=0;
            for(int i=0;i<hp.Length;i++)
                if(hp[i]>0f&&motion.HeroAt(i).Spec.Team==team)count++;
            return count;
        }
        public readonly struct MapBarrierView
        {
            public readonly Vector2 Position;
            public readonly float Radius;
            public readonly uint ExpiresAt;
            internal MapBarrierView(Vector2 point,float radius,uint expires)
            {Position=point;Radius=radius;ExpiresAt=expires;}
        }
        // Public physical geometry has no caster identity in the view.
        public int MapBarrierCount=>motion.TemporaryBarriers.Count;
        public MapBarrierView MapBarrierAt(int index)
        {
            var b=motion.TemporaryBarriers[index];return new MapBarrierView(b.Body.Center,b.Body.Radius,b.ExpiresAt);
        }
        // Aiming is advisory. Only the authoritative impact tests hidden occupants.
        public bool CanPreviewBarrier(int slot,Vector2 point)
        {
            if(LocalKitSkill(slot) is not {} skill || skill.map_barrier_radius<=0f)return false;
            int team=motion.HeroAt(humanIndex).Spec.Team;
            float radius=skill.map_barrier_radius;
            if(!motion.FitsBarrierGeometry(point,radius) || !BarrierAreaFree(point,skill,team))return false;
            for(int i=0;i<hp.Length;i++)
            {
                var h=motion.HeroAt(i);
                if(!MatchMotion.OverlapsBody(h.Position,h.Spec.BodyRadius,point,radius+.03f))continue;
                if(h.Spec.Team==team || (hp[i]>0f ? CanSeeHero(team,i) : CanSeeCorpse(team,i)))return false;
            }
            return true;
        }
        private bool BarrierAreaFree(Vector2 point,KitSkill skill,int viewer)
        {
            float r=skill.map_barrier_radius;
            if(Ended||Lanes?.HasThreeRoutes!=true||r<=0f||skill.map_barrier_sec<=0f)return false;
            bool Known(Vector2 pos,float radius)=>viewer<0||CanSeePoint(viewer,pos,radius);
            foreach(var c in Lanes.Creeps)
                if(c.Health>0&&MatchMotion.OverlapsBody(c.Position,c.BodyRadius,point,r+.05f)&&
                   (c.Team==viewer||Known(c.Position,c.BodyRadius)))return false;
            for(int i=0;i<Lanes.Objectives.BuildingCount;i++)
            {
                var b=Lanes.Objectives.BuildingAt(i);
                if(b.IsCore&&Vector2.DistanceSquared(point,b.Position)<100f)return false;
            }
            if(Guardian!=null&&MatchMotion.OverlapsBody(Guardian.Position,Guardian.LairRadius,point,r))return false;
            if(Neutrals!=null)
            {
                if(Neutrals.Spirit is {} spirit&&MatchMotion.OverlapsBody(spirit.Position,spirit.Radius,point,r)&&
                    Known(spirit.Position,spirit.Radius))return false;
                foreach(var c in Neutrals.Monsters)
                    if(MatchMotion.OverlapsBody(c.Home, c.Radius+.5f,point,r)||
                       (c.Alive&&MatchMotion.OverlapsBody(c.Position,c.Radius,point,r)&&Known(c.Position,c.Radius)))return false;
                if(Neutrals.NearSpiritSite(point,r+1.5f))return false;
            }
            return true;
        }
        private bool TryCreateMapBarrier(Vector2 point,KitSkill skill)
        {
            if(!BarrierAreaFree(point,skill,-1))return false;
            float r=skill.map_barrier_radius;
            return motion.TryAddTemporaryBarrier(new MapMotion.Circle(point,r,new MapMotion.ObstacleRules
            {
                blocks_movement=true,blocks_vision=skill.map_barrier_blocks_vision,blocks_projectile=skill.map_barrier_blocks_projectile,
                allows_dash=skill.map_barrier_allows_dash,allows_teleport=skill.map_barrier_allows_teleport,allows_flight=skill.map_barrier_allows_flight
            }),TickIndex+Math.Max(1u,SkillTiming.Ticks(skill.map_barrier_sec)),TickIndex);
        }
        public int PlayerCount => hp.Length;

        public OfflineSkirmish(MatchMotion motion, int humanId, IReadOnlyDictionary<int, BasicAttack> config,
            float baseRespawn, float respawnPerMinute, float maxRespawn, float matchLimit, BoltMotion.Config? boltConfig = null,
            SkillTiming.TargetSpec? chain = null, SkillTiming.FieldSpec? field = null, LaneCombat? lanes = null, GranitSpec? granit = null, GuardianEncounter? guardian = null, RecallData? recallData = null, IReadOnlyDictionary<int, KitSpec>? kits = null, NeutralObjectives? neutrals = null)
        {
            this.motion = motion;
            this.humanId = humanId;
            this.baseRespawn = baseRespawn;
            this.respawnPerMinute = respawnPerMinute;
            this.maxRespawn = maxRespawn;
            this.boltConfig = boltConfig;
            this.chain = chain;
            this.field = field;
            this.granit = granit;
            Lanes = lanes;
            if (lanes is { HasThreeRoutes: true })
            {
                motion.EnableConstrainedMap();
                void RemoveTower(int index)
                {
                    var tower=lanes.Objectives.BuildingAt(index);
                    if(!tower.IsCore)motion.RemoveObstacle(tower.Position,lanes.KitBuildingRadius(index));
                }
                for(int i=0;i<lanes.Objectives.BuildingCount;i++)
                    if(lanes.Objectives.BuildingAt(i).Health<=0f)RemoveTower(i);
                lanes.Objectives.BuildingDestroyed+=RemoveTower;
            }
            Guardian = guardian;
            Neutrals = neutrals;
            if (Neutrals != null) Neutrals.ConfigureMotion(motion,lanes is { HasThreeRoutes:true });
            endTick = SecondsToTicks(matchLimit);
            var lineup = motion.CopyHeroes();
            hp = new float[lineup.Length];
            blockHeldAttack=new bool[lineup.Length];
            veilNotice=new uint[lineup.Length];
            veilReason=new int[lineup.Length];
            this.recallData = recallData;
            recall = recallData == null ? null : new RecallMotion(recallData, lineup.Length);
            shields = new float[lineup.Length];
            neutralShield = new float[lineup.Length];
            neutralShieldUntil = new uint[lineup.Length];
            shieldUntil = new uint[lineup.Length];
            speedFactors = new float[lineup.Length];
            slowUntil = new uint[lineup.Length];
            attacks = new BasicAttack[lineup.Length];
            cooldown = new double[lineup.Length];
            progress = new ProgressState[lineup.Length];
            respawnAt = new uint[lineup.Length];
            deathTick = new uint[lineup.Length];
            counterFrom = new uint[lineup.Length];
            combatHitTick = new uint[lineup.Length];
            heroCombatUntil = new uint[lineup.Length];
            combatHitAmount = new float[lineup.Length];
            combatAccents = new ContactAccent[lineup.Length];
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
            InitKits(kits);
        }

        public PlayerFrame PlayerAt(int index) =>
            new PlayerFrame(motion.HeroAt(index), hp[index], hp[index] > 0f ? Math.Max(ActiveSkillShield(index), ActiveNeutralShield(index)) : 0f, respawnAt[index], lastShot[index], shotTarget[index]);

        public void Advance(Vector2 move, bool attackHeld, bool castBolt = false, Vector2 boltAim = default, int extraSkill = 0, Vector2? extraAim = null, bool requestRecall = false,
            CombatTarget target=default,CombatTarget skillTarget=default,bool attackPressed=false)
        {
            if (Ended) {FinalizeMatch();return;}
            if (TickIndex == 0) SampleTeamGold();
            replayRecording?.RecordFrame(TickIndex,new ReplayFrame(move,attackHeld,castBolt,boltAim,extraSkill,extraAim,requestRecall,target,skillTarget,attackPressed));
            localSkillTarget=skillTarget;
            if(Watch is {} watch&&!BotScrimmage&&watch.Holding(humanIndex)&&
               (attackHeld||attackPressed||castBolt||extraSkill!=0||requestRecall))watch.Stop(humanIndex);
            if(Expedition is {} course)PrepareCourse(course,new AuthorityInput(move,attackHeld,
                castBolt?1:extraSkill,castBolt?boltAim:extraAim,requestRecall,target,skillTarget,attackPressed));
            if(Training is {} drill)PracticeInput(drill,new AuthorityInput(move,attackHeld,
                castBolt?1:extraSkill,castBolt?boltAim:extraAim,requestRecall,target,skillTarget,attackPressed));
            // Edge inputs survive a release and new press between simulation ticks.
            // Process before the cast: entering invisibility still vetoes the old hold.
            if(authorityInputs==null)
            {
                if(attackPressed)blockHeldAttack[humanIndex]=false;
            }
            else
                for(int seat=0;seat<authorityInputs.Length;seat++)
                    if(authorityInputs[seat]?.Pressed==true)blockHeldAttack[seat]=false;
            ClearVisuals();
            var upcoming = TickIndex + 1;
            motion.ExpireTemporaryBarriers(upcoming);
            Lanes?.ExpireSummons(this,upcoming);
            BeginEconomyTick(upcoming);
            if (authorityInputs==null&&!BotScrimmage) recall?.Input(humanIndex, upcoming, requestRecall,
                RecallBlocked(humanIndex, upcoming) ||
                move.LengthSquared() > .000001f || attackHeld || castBolt || extraSkill != 0, AtFountain(humanIndex));
            if(authorityInputs!=null)
                for(int i=0;i<PlayerCount;i++)
                    if(authorityInputs[i] is {} input)
                        recall?.Input(i,upcoming,input.Recall,RecallBlocked(i,upcoming)||
                            input.Move.LengthSquared()>.000001f||input.Attack||input.Skill!=0,AtFountain(i));
            if (TeamPlay) PlanBothSides();
            movement.Clear();
            bool manualWalk=false;
            Vector2 walkStart=default;
            for (var i = 0; i < hp.Length; i++)
            {
                speedFactors[i] = MovementSpeedFactor(i, upcoming);
                cooldown[i] = Math.Max(0.0, cooldown[i] - 1.0 / MatchMotion.TickRate);
                if (hp[i] <= 0f || TickIndex + 1 < blockActionUntil[i]) { motion.ResetBotSteering(i); continue; }
                var e = motion.HeroAt(i);
                var actorMove=authorityInputs==null?move:authorityInputs[i]?.Move??Vector2.Zero;
                var forcedMove = KitMove(i, IsControlled(i), actorMove);
                if (forcedMove.HasValue)
                {
                    motion.ResetBotSteering(i);
                    movement.Add(e.Spec.Id, forcedMove.Value);
                    continue;
                }
                if (IsControlled(i))
                {
                    if(i==humanIndex&&authorityInputs==null&&!BotScrimmage&&actorMove.LengthSquared()>.000001f)
                    {
                        manualWalk=true;
                        walkStart=e.Position;
                    }
                    movement.Add(e.Spec.Id, actorMove);
                    continue;
                }

                if(Watch!=null&&WatchBotMove(i,out var watchMove))
                {
                    movement.Add(e.Spec.Id,watchMove);
                    continue;
                }
                if (UsesTactics(i))
                {
                    var direction=TacticalMove(i);
                    var intent=Intent(i);
                    if (Lanes is { HasThreeRoutes:true } && intent is BotIntent.Camp or BotIntent.River or BotIntent.Opening or BotIntent.Retreat or BotIntent.Fight or BotIntent.Escort or BotIntent.Ambush or BotIntent.Signal or BotIntent.Defend)
                    {
                        var steered=motion.SteerBot(i,direction,speedFactors[i],(int)intent,intent==BotIntent.Fight);
                        if(steered!=direction)
                            direction=intent==BotIntent.Retreat ? AvoidLair(e.Spec.Team,e.Position,steered,tactics!) :
                                SafeApproach(e,steered,tactics!);
                        motion.ObserveBotSteering(i,direction,speedFactors[i]);
                    }
                    else motion.ResetBotSteering(i);
                    movement.Add(e.Spec.Id,direction);
                    continue;
                }

                var foe = Target(i, float.PositiveInfinity, out var edge);
                if (foe >= 0 && edge > attacks[i].Range)
                    movement.Add(e.Spec.Id, motion.HeroAt(foe).Position - e.Position);
                else if (foe < 0 && Lanes != null)
                    movement.Add(e.Spec.Id, Lanes.Approach(e));
            }

            CaptureBrushTransitions();
            traceOrder=-1;tracePhase=ResolvePhase.Move;
            motion.Advance(movement, speedFactors);
            // Capture before pulls, knockbacks, blinks and respawns.
            LocalWalkStep=manualWalk&&motion.HeroAt(humanIndex).Position!=walkStart;
            TickPlans();
            TickJungleEffects();
            ExpireTacticalSignals();
            ApplyBrushTransitions();
            ObserveBotMovement();
            // The early objective clock delegates to the late objective
            // in the same tick; no simultaneous independent spawns.
            if(Expedition==null)
            {
                if(Neutrals?.CoordinatedTurtle==true){Neutrals.BeginTick(this);Guardian?.BeginTick(this);}
                else{Guardian?.BeginTick(this);Neutrals?.BeginTick(this);}
            }
            if (recall != null)
                for (var i = 0; i < hp.Length; i++)
                {
                    if (hp[i] <= 0f) continue;
                    float max = MaxHealth(i);
                    hp[i] = Math.Min(max, hp[i] + recall.Regeneration(i, TickIndex, AtFountain(i), max));
                }
            tracePhase=ResolvePhase.Ability;
            TickKits(BotScrimmage ? 0 : castBolt ? 1 : extraSkill, castBolt ? boltAim : extraAim, move);
            if (authorityInputs==null&&!BotScrimmage && !HasLocalKit && granit.HasValue)
                TickGranit(castBolt ? 1 : extraSkill, castBolt ? boltAim : extraAim, move, granit.Value);
            else if (authorityInputs==null&&!BotScrimmage && !HasLocalKit)
            {
                TickExtraSpells(extraSkill, extraAim);
                if (boltConfig.HasValue)
                    TickBolts(castBolt && extraSkill == 0, boltAim, boltConfig.Value);
            }
            tracePhase=ResolvePhase.Field;
            TickFields();
            ApplySkillBrushTransitions();
            if(Neutrals?.RetributionEnabled==true)
                for(int order=0;order<hp.Length;order++)
                {
                    int i=CombatActor(order);
                    if(!IsControlled(i)&&PositionRole(i)==ArenaRole.Jungle&&
                        Intent(i) is BotIntent.Camp or BotIntent.River or BotIntent.Guardian or BotIntent.Fight or BotIntent.Lane)
                        TryRetribution(i,true);
                }

            for(int order=0;order<hp.Length&&!CoreDestroyed;order++)
            {
                int i=CombatActor(order);
                var playerInput=authorityInputs?[i];
                if(Watch?.Holding(i)==true&&!IsControlled(i))continue;
                tracePhase=ResolvePhase.Basic;traceOrder=order;
                if(Resolution!=null)Trace(ResolveKind.Order,i);
                bool held=playerInput?.Attack??attackHeld;
                // Expiry releases only the veil veto. Respawning clears the timer
                // and independently requires a fresh press after death.
                if(!held || (UsesTeamVision && invisibleThrough[i]==TickIndex))blockHeldAttack[i]=false;
                if (hp[i] <= 0f || recall?.Active(i) == true || TickIndex < blockActionUntil[i] || KitCasting(i,TickIndex) || cooldown[i] > AttackReadyThreshold)
                {
                    if(TeamDecision!=null && hp[i]>0f && Intent(i)==BotIntent.River)
                        TeamDecision.Invoke(cooldown[i]>AttackReadyThreshold ? TeamEvent.RiverCooldown : TeamEvent.RiverDisabled,i,-1);
                    continue;
                }

                var foe = KitAttackTarget(i, attacks[i].Range, out var forced);
                if ((forced && foe < 0) || (!forced && IsControlled(i) && (!held||blockHeldAttack[i]))) continue;
                var intent = Intent(i);
                if (!forced && UsesTactics(i) && (intent == BotIntent.Retreat || (TeamPlay && intent == BotIntent.Ambush))) continue;
                var choice=playerInput?.Target??target;
                var amount = BasicPreview(i);
                var actor = motion.HeroAt(i);
                if (!forced && UsesTactics(i))
                {
                    if (!TryResolveBotAttack(i, actor, attacks[i].Range, amount, out foe)) continue;
                }
                else if(!forced&&IsControlled(i)&&choice.Active)
                {
                    if(!TryManualAttack(i,choice,amount,true,out foe,out _,out _,out _))
                    {if(Resolution!=null)Trace(ResolveKind.OutOfRange,i);continue;}
                }
                else if(foe>=0)
                {
                    if(bearings!=null)FaceContact(i,motion.HeroAt(foe).Position,target:foe);
                    Damage(foe,amount+(Neutrals?.OrangeHeroDamage(i,TickIndex)??0f),actor.Spec.Team,source:i,basic:true);
                    Neutrals?.OrangeHit(this,i,foe);
                }
                // Do not break stealth on incidental creep/neutral attacks
                // while closing on a hero. Manual attacks remain explicit.
                else if (!IsControlled(i) && intent == BotIntent.Fight && Lanes?.HasThreeRoutes == true &&
                    UsesTeamVision && TickIndex < invisibleThrough[i]) continue;
                else if (Lanes?.TryHeroAttack(actor, attacks[i].Range, amount, TickIndex, i, this) != true &&
                    !TryVisibleGuardianAttack(actor,attacks[i].Range,amount) &&
                    Neutrals?.TryAutoAttack(this, actor, attacks[i].Range, amount) != true) continue;
                Neutrals?.MarkCombat(i,TickIndex);
                BreakVeil(i,-2);
                KitBasicLanded(i, foe);
                cooldown[i] = AttackInterval(i);
                lastShot[i] = TickIndex;
                shotTarget[i] = foe >= 0 ? motion.HeroAt(foe).Spec.Id : 0;
            }

            if (Lanes != null)
            {
                tracePhase=ResolvePhase.Lane;traceOrder=-1;
                if (!Lanes.Objectives.Winner.HasValue) Lanes.Tick(this, motion);
                else Lanes.FlushEconomy(this);
            }
            if (Ended)
            {
                FinalizeMatch();
                replayRecording?.AfterTick(this);
                return;
            }

            if(Expedition==null)
            {
                Guardian?.Fight(this);
                Neutrals?.Fight(this);
            }
            // A tower or neutral may fall after the regular bot decision.
            // Close its rally before this tick's snapshot without polling bots twice.
            if(rallyEnabled)MaintainRallies(respond:false);
            for (var i = 0; i < hp.Length; i++)
            {
                if (recall?.Complete(i, TickIndex, RecallBlocked(i, TickIndex)) == true)
                {
                    if (i == humanIndex) localRecallAt = TickIndex;
                    motion.ResetHero(i);
                }
                if (hp[i] > 0f || TickIndex < respawnAt[i]) continue;
                if(Expedition is {} local)PlaceOnCourse(local,i);
                else if(Training is {} exercise)ReturnToPractice(exercise,i);
                else motion.ResetHero(i);
                hp[i] = MaxHealth(i);
                respawnAt[i] = 0;
                cooldown[i] = 0;
                lastShot[i] = 0;
                shotTarget[i] = 0;
                blockActionUntil[i] = 0;
                slowUntil[i] = shieldUntil[i] = 0;
                shields[i] = 0;
                if(auditShieldOwner!=null)auditShieldOwner[i]=-1;
                ResetKit(i);
                RefillSkillPool(i);
                ResetVisionLife(i);
                veilNotice[i]=0;
                blockHeldAttack[i]=IsControlled(i)&&(authorityInputs?[i]?.Attack??attackHeld);
                // Skill readiness belongs to the match. The legacy spell timers
                // also tick during death and must not be made ready on respawn.
            }
            if(Watch!=null)FinishWatchTick();
            CreditRoamVision();
            tracePhase=ResolvePhase.Finish;traceOrder=-1;
            EndEconomyTick(TickIndex);
            if (TickIndex % (30u * MatchMotion.TickRate) == 0) SampleTeamGold();
            FinishWardWindows();
            if(Expedition is {} scenario)
            {
                AdvanceCourse(scenario);
                if(scenario.Finished)FinalizeMatch();
            }
            if(Training is {} currentDrill)ObservePractice(currentDrill,castBolt?1:extraSkill);
            replayRecording?.AfterTick(this);
        }

        // A slain Guardian leaves a traversable court. At its scheduled
        // return, repair occupied positions using the same legal-position
        // solver before any attack, target query or render can observe them.
        internal void SetGuardianBody(GuardianEncounter boss,bool active)
        {
            if(Lanes is not { HasThreeRoutes:true })return;
            if(!active)
            {
                motion.RemoveObstacle(boss.Position,boss.Radius);
                return;
            }
            CaptureBrushTransitions();
            if(!motion.SetObstacleActive(boss.Position,boss.Radius,true))return;
            for(int i=0;i<hp.Length;i++)
                if(hp[i]>0f)motion.RepairHeroOverlap(i,boss.Position,boss.Radius);
            foreach(var creep in Lanes.Creeps)
                if(creep.Health>0f && MatchMotion.OverlapsBody(creep.Position,creep.BodyRadius,boss.Position,boss.Radius))
                    creep.Position=motion.MoveOtherBody(creep.Position,Vector2.Zero,creep.BodyRadius);
            if(Neutrals!=null)
            {
                void Repair(NeutralObjectives.Monster monster)
                {
                    if(monster.Alive && MatchMotion.OverlapsBody(monster.Position,monster.Radius,boss.Position,boss.Radius))
                        monster.Position=motion.MoveOtherBody(monster.Position,Vector2.Zero,monster.Radius);
                }
                foreach(var monster in Neutrals.Monsters)Repair(monster);
                if(Neutrals.Spirit is {} spirit)Repair(spirit);
            }
            ApplyBrushTransitions();
        }

        internal void ApplyGuardianDamage(int target, float damage) => Damage(target, damage, -1, false);

        internal void ApplyLaneDamage(int target, float damage, int team) => Damage(target, damage, team, false);
        internal void ApplySummonDamage(int target,float damage,int team,int owner)=>Damage(target,damage,team,source:owner);

        // A bot can estimate a visible target's incoming hit without
        // applying damage, consuming shields or recording prevented damage.
        private float IncomingDamage(int target, float damage, int team, int source, out float prevented,bool basic=false,int observerTeam=-1,bool spellMagic=false)
        {
            if(source>=0 && Economy != null)
                damage=Economy.CombatTraits(target).Taken(damage,MaxHealth(target),spellMagic||(!basic&&Magical(source)),Gear(source));
            damage *= KitDamageFactor(target)*PlanDefense(target,observerTeam);
            float groupedGuard = TeamGuardDamageFactor(target, source, observerTeam);
            prevented = damage * (1f - groupedGuard);
            damage *= groupedGuard;
            if (team != motion.HeroAt(target).Spec.Team)
                damage *= Neutrals?.InvasionDamageFactor(this, target, TickIndex) ?? 1f;
            return damage;
        }

        internal static bool DecisiveShield(float health,float hit,float ward,float other) =>
            health>0&&ward>other&&hit-other>=health&&hit-ward<health;

        private void Damage(int target, float damage, int team, bool heroKill = true, int source = -1,bool basic=false,bool direct=false,
            bool pure=false,bool reflected=false,bool spellMagic=false,KitSkill? fromSkill=null)
        {
            if (CoreDestroyed || FinalResult!=null || hp[target] <= 0f || !(damage > 0f)) return;
            bool critical=false;
            if(basic||direct)damage=OnHeroStrike(source,target,damage,basic,out critical)+RoamStrike(source,target);
            float original=damage,prevented=0;
            if(Expedition is { Giant:true } encounter && encounter.Rival==target)
                damage*=1f-encounter.Rules.giant_armour[encounter.Phase-1];
            if(!pure)damage=IncomingDamage(target,damage,team,source,out prevented,basic,spellMagic:spellMagic);
            progress[target].Prevented+=prevented;
            if (heroAudit != null && prevented > 0f) heroAudit[target].GuardPrevented += prevented;
            if (!(damage > 0f)) return;
            recall?.Damaged(target, TickIndex);
            float skillShield = ActiveSkillShield(target), riverShield = ActiveNeutralShield(target);
            float mitigated=damage;
            // Bonus damage never spills beyond the personal shield.
            if(skillShield>0f&&skillShield>=riverShield&&source>=0)
                damage+=Math.Min(Math.Max(0f,skillShield-damage),damage*Math.Clamp(Gear(source).shield_break,0f,.5f));
            float absorb = Math.Min(Math.Max(skillShield, riverShield), damage);
            if(skillShield>=riverShield)
            {
                if(absorb>0&&progress[target].WardOwnerPlusOne>0)SupportCredit(progress[target].WardOwnerPlusOne-1,target);
                if(heroAudit!=null&&auditShieldOwner!=null&&auditShieldOwner[target] is int guard&&guard>=0&&guard!=target&&
                    TickIndex-progress[target].WardTick<=45&&DecisiveShield(hp[target],mitigated,skillShield,riverShield))
                    heroAudit[guard].LifeSavingShields++;
                TimelyProtection(target,absorb);
            }
            shields[target] = Math.Max(0f, skillShield - absorb);
            neutralShield[target] = Math.Max(0f, riverShield - absorb);
            damage -= absorb;
            float effective = absorb + Math.Min(hp[target], damage);
            if(effective>0)ObserveMeritHit(source,target,fromSkill,damage);
            if(Expedition is { Mode:CourseKind.Chapter } chapter&&effective>0&&source==humanIndex&&fromSkill!=null)
                ChapterImpact(chapter,target,fromSkill);
            if(Training is {} practice&&effective>0)PracticeHit(practice,source,target,effective,fromSkill);
            if(basic||direct)OnHeroDamage(source,target,effective-absorb,basic);
            if(heroAudit!=null)
            {
                heroAudit[target].Taken+=effective;
                heroAudit[target].WardAbsorbed+=absorb;
                int shieldOwner=auditShieldOwner![target];
                if(shieldOwner>=0&&skillShield>=riverShield&&skillShield>0f)
                {
                    heroAudit[shieldOwner].ShieldAbsorbed+=absorb;
                    if(shieldOwner!=target)heroAudit[shieldOwner].ShieldAlly+=absorb;
                    if(shieldOwner!=target && absorb>0)ObserveMeritSave(shieldOwner,target);
                    if(Training is { Mode:Exercise.Rescue } rescue && target==rescue.Ally && shieldOwner==rescue.Me && absorb>0f)
                    {
                        rescue.ProtectedAlly+=absorb;
                        RecordRescue(rescue);
                    }
                }
            }
            if (effective > 0f)
            {
                Neutrals?.MarkCombat(target,TickIndex);
                if(source>=0&&team!=motion.HeroAt(target).Spec.Team)Neutrals?.MarkCombat(source,TickIndex);
                if (combatHitTick[target] != TickIndex)
                {
                    combatHitAmount[target] = 0f;
                    combatAccents[target] = ContactAccent.None;
                }
                if(visualTeam>=0 && (critical || absorb>0) && CanSeeHero(visualTeam,target))
                {
                    if(critical && CanSeeHero(visualTeam,source))combatAccents[target]|=ContactAccent.Critical;
                    if(absorb>0)combatAccents[target]|=absorb>=Math.Max(skillShield,riverShield)?
                        ContactAccent.Shatter:ContactAccent.Ward;
                }
                combatHitTick[target] = TickIndex;
                combatHitAmount[target] += effective;
                if (source >= 0 && motion.HeroAt(source).Spec.Team != motion.HeroAt(target).Spec.Team)
                {
                    uint until=TickIndex+2*MatchMotion.TickRate;
                    Lanes?.Retaliate(this,source,target);
                    heroCombatUntil[source]=until;
                    heroCombatUntil[target]=until;
                    CreditRoamDamage(source,target);
                    ObserveReviewHit(source,target,effective,damage>=hp[target],skillShield>=riverShield?absorb:0f);
                    TeamDamage?.Invoke(source,target);
                }
            }
            tally?.HitHero(target, source, Economy?.MapRolesEnabled==true?effective:damage, effective, TickIndex);
            if(Resolution!=null)
            {
                Trace(ResolveKind.Hit,source,target,effective-absorb);
                if(damage>=hp[target])Trace(ResolveKind.Lethal,source,target);
            }
            if(target==humanIndex && LocalImpact!=null && effective>0)
                RecordImpact(source,basic,pure,spellMagic,reflected,fromSkill,effective-absorb,absorb,damage>=hp[target],
                    original,original-mitigated-prevented,prevented,Math.Max(0,damage-hp[target]),damage+absorb-mitigated);
            if(damage>=hp[target])CaptureDeathVisibility(target);
            hp[target] = Math.Max(0f, hp[target] - damage);
            if (hp[target] > 0f) { KitAfterDamage(target); PlanHit(target,source,effective,reflected); return; }
            if(ResourceKind(target)==SkillPool.Charge)RefillSkillPool(target);
            progress[target]=new ProgressState{Prevented=progress[target].Prevented,Strikes=progress[target].Strikes};

            if (tally != null)
            {
                var credit = tally.Death(target, source, TickIndex);
                if (credit.Killer >= 0) kills[motion.HeroAt(credit.Killer).Spec.Team]++;
                if (credit.Killer >= 0 && Economy?.Wanted(target) == true) BountyEndedTick = TickIndex;
                CreditEconomyKill(credit.Killer, target, credit.Helpers);
            }
            else if (heroKill) kills[team]++;
            // A snapshot can be taken immediately after a lethal hit, including
            // a hit on a manually controlled seat during this very tick.
            if(rallyEnabled)DetachRally(target);
            if (UsesTactics(target))
            {
                if(TeamPlay) follow[target]=default;
                recovering[target] = false;
                intentions[target] = BotIntent.Lane;
                objectiveTargets[target] = null;
            }
            Neutrals?.ClearHaste(target);
            controls?.Clear(target);
            neutralShield[target] = 0f;
            neutralShieldUntil[target] = 0;
            heroCombatUntil[target]=0;
            deathTick[target] = TickIndex;
            counterFrom[target] = 0;
            var delay = Economy?.RespawnSeconds(target, TickIndex) ?? (baseRespawn + respawnPerMinute * TickIndex / MatchMotion.TickRate / 60f);
            respawnAt[target] = TickIndex + SecondsToTicks(Math.Max(1f, Math.Min(delay, maxRespawn)));
            PlanHit(target,source,effective,reflected);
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
                    else if (Guardian?.CanReceive(human) == true && CanSeeGuardian(human.Spec.Team)) aim = Guardian.Position - human.Position;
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

                var guardianWasTouched = Guardian?.Alive == true &&
                    BoltMotion.Touches(bolt, cfg, Guardian.Position, Guardian.Radius) &&
                    Vector2.Distance(bolt.Position, Guardian.Position) < closest - .0001f;
                if (guardianWasTouched)
                    Guardian!.ReceiveHit(this, human, cfg.Damage);
                else if (target >= 0) Damage(target, cfg.Damage, human.Spec.Team, source: humanIndex);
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
                Damage(target, spell.Damage, caster.Spec.Team, source: humanIndex);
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

        private void TickGranit(int slot, Vector2? aim, Vector2 move, GranitSpec cfg)
        {
            for (var i = 0; i < granitCooldowns.Length; i++)
                granitCooldowns[i] = Math.Max(0.0, granitCooldowns[i] - 1.0 / MatchMotion.TickRate);
            if (slot < 1 || slot > 3 || hp[humanIndex] <= 0f || TickIndex < blockActionUntil[humanIndex] ||
                granitCooldowns[slot - 1] > .00000001) return;
            var caster = motion.HeroAt(humanIndex);
            if (slot == 1)
            {
                var direction = aim.GetValueOrDefault();
                if (direction.LengthSquared() < .000001f)
                {
                    var foe = Target(humanIndex, cfg.Ram.Range, out _, false);
                    direction = foe >= 0 ? motion.HeroAt(foe).Position - caster.Position : move;
                }
                CaptureSkillBrushTransition();
                motion.DashHero(humanIndex, Direction(direction, caster.Facing), cfg.Ram.Range);
                var center = motion.HeroAt(humanIndex).Position;
                var stun = TickIndex + SkillTiming.Ticks(cfg.Ram.Stun) + 1;
                for (var i = 0; i < hp.Length; i++)
                {
                    var foe = motion.HeroAt(i);
                    if (hp[i] <= 0f || foe.Spec.Team == caster.Spec.Team ||
                        Vector2.Distance(center, foe.Position) - foe.Spec.BodyRadius > cfg.RamRadius)
                        continue;
                    Damage(i, cfg.Ram.Damage, caster.Spec.Team, source: humanIndex);
                    if (hp[i] > 0f) blockActionUntil[i] = Math.Max(blockActionUntil[i], stun);
                }
                Lanes?.HitCreepsWithDash(caster.Spec.Team, center, cfg.RamRadius, cfg.Ram.Damage, stun, humanIndex,this);
                granitCooldowns[0] = cfg.Ram.Cooldown;
            }
            else if (slot == 2)
            {
                shields[humanIndex] = cfg.Shield;
                AuditShield(humanIndex,humanIndex);
                shieldUntil[humanIndex] = TickIndex + SkillTiming.Ticks(cfg.ShieldDuration);
                granitCooldowns[1] = cfg.ShieldCooldown;
            }
            else
            {
                fields.Add(PlaceField(caster, cfg.Quake, null));
                granitCooldowns[2] = cfg.Quake.Cooldown;
            }
            granitCues[slot - 1] = TickIndex;
        }

        private static Vector2 Direction(Vector2 v, float facing)
        {
            var max = Math.Max(Math.Abs(v.X), Math.Abs(v.Y));
            return max > 0f && !float.IsInfinity(max) && v.LengthSquared() >= .000001f
                ? Vector2.Normalize(v / max)
                : new Vector2(MathF.Cos(facing), MathF.Sin(facing));
        }

        public bool TryTapAim(int slot, out Vector2 aim, CombatTarget selection=default)
        {
            if (HasLocalKit) return KitTapAim(slot, out aim, selection);
            aim = default;
            if (granit.HasValue)
                return slot >= 1 && slot <= 3 && hp[humanIndex] > 0f && !Ended;
            var range = slot == 1 ? boltConfig?.Range : slot == 2 ? chain?.Range : slot == 3 ? field?.Range : null;
            if (!range.HasValue || hp[humanIndex] <= 0f || Ended) return false;
            var target = Target(humanIndex, range.Value, out _, false);
            if (target < 0)
            {
                var human = motion.HeroAt(humanIndex);
                if (slot != 1 || Guardian?.CanReceive(human) != true || !CanSeeGuardian(human.Spec.Team)) return false;
                aim = Guardian.Position - human.Position;
                return true;
            }
            var offset = motion.HeroAt(target).Position - motion.HeroAt(humanIndex).Position;
            aim = slot == 3 ? offset / range.Value : offset;
            return true;
        }

        public bool TryAimPreview(int slot, Vector2 aim, out Vector2 end, out float radius,CombatTarget selection=default)
        {
            if (HasLocalKit) return KitAimPreview(slot, aim, out end, out radius,selection);
            var caster = motion.HeroAt(humanIndex);
            end = caster.Position;
            radius = 0f;
            if (Ended || hp[humanIndex] <= 0f) return false;
            if (granit.HasValue)
            {
                var cfg = granit.Value;
                if (slot == 1)
                {
                    end = motion.DashDestination(humanIndex, Direction(aim, caster.Facing), cfg.Ram.Range);
                    return true;
                }
                if (slot == 3)
                {
                    var zone = PlaceField(caster, cfg.Quake, null);
                    end = zone.Center;
                    radius = zone.Radius;
                    return true;
                }
                return false;
            }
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
            var dir = Direction(aim, caster.Facing);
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
                        {
                            Damage(j, zone.DamagePerTick, team, source: humanIndex);
                            if (hp[j] > 0f && granit.HasValue)
                                slowUntil[j] = Math.Max(slowUntil[j], TickIndex + SkillTiming.Ticks(granit.Value.SlowDuration));
                        }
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
                if (edge > closest || (edge == closest && target >= 0) || !CanSeeHero(a.Spec.Team, i)) continue;
                closest = edge;
                target = i;
            }

            return target;
        }

        private static uint SecondsToTicks(float seconds) =>
            (uint)Math.Round(seconds * MatchMotion.TickRate, MidpointRounding.AwayFromZero);
    }
}
