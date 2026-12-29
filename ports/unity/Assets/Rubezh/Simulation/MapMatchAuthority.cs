#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Security.Cryptography;

namespace Rubezh.Simulation
{
    // One instance per match, owned exclusively by the server.
    // The simulation is never exported; connections can only submit input and
    // receive their own filtered projection. Invite credentials are out-of-band.
    public sealed class MapMatchAuthority
    {
        // Host only. Never serialize decisions or credentials into the team projection.
        public enum Cause : byte { None, SessionChanged, InvalidAction, Blocked, NotReady, NotAvailable, LostSeat, Recovered }
        public enum Resolution : byte { Applied, Denied, Cancelled, Takeover, Return, Partial }
        public readonly struct Decision
        {
            public readonly uint Sequence,Accepted,Executed;
            public readonly int Seat;
            public readonly MapCommandAction Action;
            public readonly byte Skill;
            public readonly Resolution Result;
            public readonly bool Recall,Attack,Pressed;
            public readonly Vector2 Move;
            public readonly int Argument,Value;
            public readonly Cause Reason;
            // Null means the component was not requested or the packet was cancelled before processing.
            public readonly bool? ActionApplied,SkillApplied,RecallApplied;
            internal Decision(MapInputCommand c,int seat,uint accepted,uint executed,Resolution status,Cause reason=Cause.None,
                bool? actionApplied=null,bool? skillApplied=null,bool? recallApplied=null)
            {
                ActionApplied=actionApplied;SkillApplied=skillApplied;RecallApplied=recallApplied;
                Move=c.Move;Attack=c.Attack;Pressed=c.Pressed;Argument=c.Arg;Value=c.Value;Reason=reason;
                Sequence=c.Sequence;Accepted=accepted;Executed=executed;Seat=seat;Action=c.Action;Skill=c.Skill;Recall=c.Recall;Result=status;}
        }
        internal event Action<Decision>? Decided;
        private readonly bool defensiveRelief,rallyProtocol;
        public const int IdleInputTicks=12,MaxObservedLagTicks=90;
        private sealed class SeatState
        {
            public readonly int Index,Team;
            public readonly byte[] Credential;
            public Guid? Connection;
            public uint Processed,LastInputTick,AcceptedTick,ReadyBefore,RecallBefore;
            public uint? OfflineSince;
            public bool Relieved,Applied,Rallies;
            public MapInputCommand? Executing;
            public MapInputCommand? Pending;
            public Vector2 Move;
            public bool Attack;
            public CombatTarget Target;
            public SeatState(int index,int team,byte[] credential){Index=index;Team=team;Credential=credential;}
            public void ResetControl(){Pending=null;Move=Vector2.Zero;Attack=false;Target=default;}
        }
        private readonly object gate=new object();
        private readonly OfflineSkirmish match;
        private readonly SeatState[] seats;
        private readonly SeatState?[] seatByActor=new SeatState?[10];
        private sealed class TeamFrame
        {
            public readonly uint Tick;
            public readonly MapEntityView[] Entities;
            public readonly TacticalSignal[] Signals;
            public readonly MapSkillEffect[] Effects;
            public TeamFrame(uint tick,MapEntityView[] entities,TacticalSignal[] signals,MapSkillEffect[] effects)
            {Tick=tick;Entities=entities;Signals=signals;Effects=effects;}
        }
        private readonly TeamFrame?[] cached=new TeamFrame?[2];
        private readonly List<MapSkillEffect>[] recentEffects={new List<MapSkillEffect>(96),new List<MapSkillEffect>(96)};
        private readonly uint[,] visibleAttackAt=new uint[2,10];
        // Do not leak unseen summons or spawn activity through global IDs.
        // Each team gets its own visible-lifetime aliases for moving minions.
        private readonly Dictionary<int,int>[] creepAliases={new Dictionary<int,int>(),new Dictionary<int,int>()};
        private readonly int[] nextCreepAlias={1,1};
        public MapMatchAuthority(OfflineSkirmish freshMatch,IReadOnlyCollection<int> controlledSeats,
            bool defensiveRelief=false,bool rallyProtocol=false)
        {
            this.defensiveRelief=defensiveRelief;
            this.rallyProtocol=rallyProtocol;
            match=freshMatch??throw new ArgumentNullException(nameof(freshMatch));
            match.ConfigureAuthoritySeats(controlledSeats);
            match.ConfigureAuthorityRallies(rallyProtocol);
            match.Lanes?.TrackProjectedShots();
            seats=new SeatState[controlledSeats.Count];int n=0;
            using var rng=RandomNumberGenerator.Create();
            foreach(int index in controlledSeats)
            {
                var token=new byte[32];rng.GetBytes(token);
                seats[n++]=new SeatState(index,match.PlayerAt(index).Hero.Spec.Team,token);
                seatByActor[index]=seats[n-1];
            }
            Array.Sort(seats,(a,b)=>a.Index.CompareTo(b.Index));
        }
        // Only a trusted match organizer calls this API; no transport message exposes it.
        public string InviteCredential(int index)
        {
            lock(gate)
            {
                foreach(var s in seats)if(s.Index==index)return Convert.ToBase64String(s.Credential);
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }
        public bool TryConnect(string credential,out Guid connection)=>Connect(credential,out connection,false);
        public bool TryConnectRallies(string credential,out Guid connection,byte protocol,byte replay)=>
            Connect(credential,out connection,false,true,protocol,replay);
        // Background resume requests may only claim an unoccupied seat. A deliberate
        // new login still atomically replaces an old transport, as in protocol v1.
        internal bool Connect(string credential,out Guid connection,bool resume,bool rallies=false,byte protocol=0,byte replay=0)
        {
            connection=default;
            // Validate capabilities before disturbing any active connection.
            if(rallies&&(!rallyProtocol||!MapMatchWire.SupportsRallies(protocol,replay)))return false;
            if(credential==null||credential.Length!=44)return false;
            byte[] bytes;
            try{bytes=Convert.FromBase64String(credential);}catch(FormatException){return false;}
            if(bytes.Length!=32)return false;
            lock(gate)
            {
                SeatState? seat=null;
                foreach(var s in seats)
                    if(CryptographicOperations.FixedTimeEquals(s.Credential,bytes))seat=s;
                if(seat==null||resume&&seat.Connection.HasValue)return false;
                if(seat.Connection.HasValue&&seat.Rallies)match.DetachRally(seat.Index);
                CancelCommands(seat);
                seat.Rallies=rallies;
                connection=Guid.NewGuid();seat.Connection=connection;seat.OfflineSince=null;return true;
            }
        }
        private SeatState? Find(Guid id)
        {foreach(var seat in seats)if(seat.Connection==id)return seat;return null;}
        public void Disconnect(Guid id)
        {
            lock(gate)
            {
                var seat=Find(id);if(seat==null)return;
                if(seat.Rallies)match.DetachRally(seat.Index);
                seat.Rallies=false;seat.Connection=null;seat.OfflineSince=match.TickIndex;CancelCommands(seat);
            }
        }
        private void CancelCommands(SeatState seat)
        {
            if(seat.Pending is {} c)
                Decided?.Invoke(new Decision(c,seat.Index,seat.AcceptedTick,match.TickIndex,Resolution.Cancelled,Cause.SessionChanged));
            seat.ResetControl();
        }
        public enum SubmitStatus : byte { Accepted, Unauthorized, Invalid, Duplicate, Busy, Stale, Ended }
        public SubmitStatus Submit(Guid id,byte[] packet)
        {
            lock(gate)
            {
                var seat=Find(id);if(seat==null)return SubmitStatus.Unauthorized;
                if(match.Ended)return SubmitStatus.Ended;
                if(!MapMatchWire.TryDecodeInput(packet,out var c,seat.Rallies))return SubmitStatus.Invalid;
                if(c.Sequence<=seat.Processed||c.Sequence==seat.Pending?.Sequence)return SubmitStatus.Duplicate;
                if(c.Sequence-seat.Processed>1024)return SubmitStatus.Invalid;
                if(c.ObservedTick>match.TickIndex||match.TickIndex-c.ObservedTick>MaxObservedLagTicks)return SubmitStatus.Stale;
                if(seat.Pending.HasValue)return SubmitStatus.Busy;
                if (c.Skill != 0 && (!match.SkillUnlocked(seat.Index, c.Skill)||!match.CanFundSkill(seat.Index,c.Skill))) return SubmitStatus.Invalid;
                if (c.Action is MapCommandAction.BattleSpell or MapCommandAction.Regenerate or MapCommandAction.Cloak)
                {
                    if (c.SkillTarget.Active && EquippedSpell(seat.Index) != 0) return SubmitStatus.Invalid;
                    uint ready = c.Action switch
                    {
                        MapCommandAction.BattleSpell => EquippedSpell(seat.Index) < 0 ? uint.MaxValue : match.SpellReady(seat.Index),
                        MapCommandAction.Regenerate => match.RegenReady(seat.Index),
                        _ => match.VeilReady(seat.Index)
                    };
                    if (ready == uint.MaxValue || ready > match.TickIndex || !match.PlayerAt(seat.Index).Alive)
                        return SubmitStatus.Invalid;
                }
                seat.Pending=c;seat.AcceptedTick=match.TickIndex;return SubmitStatus.Accepted;
            }
        }
        public uint Tick {get{lock(gate)return match.TickIndex;}}
        public bool Ended {get{lock(gate)return match.Ended;}}
        // Host calls this at a fixed 30 Hz; transport can never advance time.
        private CombatTarget ResolveAlias(SeatState seat,CombatTarget choice)
        {
            if(choice.Mode!=AttackMode.Creep)return choice;
            foreach(var pair in creepAliases[seat.Team])
                if(pair.Value==choice.Id)return new CombatTarget(AttackMode.Creep,pair.Key);
            // An expired alias stays an explicit, unavailable choice.
            return new CombatTarget(AttackMode.Creep,-1);
        }
        public void Step()
        {
            lock(gate)
            {
                if(match.Ended)return;
                // The same seed-salted ordering as core combat prevents a
                // permanently privileged side in simultaneous objective inputs.
                for(int order=0;order<match.PlayerCount;order++)
                {
                    var seat=seatByActor[match.AuthorityActionActor(order)];
                    if(seat==null)continue;
                    bool relieve=defensiveRelief&&seat.OfflineSince is uint start&&match.TickIndex-start>=450;
                    if(relieve!=seat.Relieved)
                    {
                        seat.Relieved=relieve;
                        Decided?.Invoke(new Decision(default,seat.Index,match.TickIndex,match.TickIndex+1,
                            relieve?Resolution.Takeover:Resolution.Return,relieve?Cause.LostSeat:Cause.Recovered));
                    }
                    if(relieve)
                    {
                        match.SetAuthorityInput(seat.Index,match.DefendDisconnected(seat.Index));
                        continue;
                    }
                    if(seat.Pending is {} c)
                    {
                        seat.Pending=null;
                        seat.Move=c.Move;seat.Attack=c.Attack;seat.Target=c.Target;seat.LastInputTick=match.TickIndex;
                        seat.Executing=c;
                        seat.ReadyBefore=match.CommandDeadline(seat.Index,c.Skill,false);
                        seat.RecallBefore=c.Recall?match.CommandDeadline(seat.Index,0,true):0;
                        seat.Applied=ApplyAction(seat,c);
                        match.SetAuthorityInput(seat.Index,new AuthorityInput(c.Move,c.Attack,c.Skill,c.HasAim?c.Aim:(Vector2?)null,c.Recall,ResolveAlias(seat,c.Target),ResolveAlias(seat,c.SkillTarget),c.Pressed));
                        seat.Processed=c.Sequence;
                    }
                    else
                    {
                        if(seat.Connection==null||match.TickIndex-seat.LastInputTick>=IdleInputTicks)
                        {seat.Move=Vector2.Zero;seat.Attack=false;}
                        match.SetAuthorityInput(seat.Index,new AuthorityInput(seat.Move,seat.Attack,target:ResolveAlias(seat,seat.Target)));
                    }
                }
                match.AdvanceAuthoritative();
                foreach(var seat in seats)
                {
                    if(seat.Executing is not {} cmd)continue;
                    seat.Executing=null;
                    // Motion is consumed even when a simultaneous discrete action fails.
                    if(Decided!=null)
                    {
                        bool? action=cmd.Action==MapCommandAction.None?null:seat.Applied;
                        bool? skill=cmd.Skill==0?null:match.CommandDeadline(seat.Index,cmd.Skill,false)>seat.ReadyBefore;
                        bool? recall=!cmd.Recall?null:match.CommandDeadline(seat.Index,0,true)>seat.RecallBefore;
                        bool applied=action!=false&&skill!=false&&recall!=false;
                        bool some=action==true||skill==true||recall==true;
                        Cause cause=applied?Cause.None:action==false?Cause.InvalidAction:
                            !match.PlayerAt(seat.Index).Alive||match.HeroCastLocked(seat.Index)?Cause.Blocked:
                            seat.ReadyBefore>seat.AcceptedTick?Cause.NotReady:Cause.NotAvailable;
                        Decided(new Decision(cmd,seat.Index,seat.AcceptedTick,match.TickIndex,
                            applied?Resolution.Applied:some?Resolution.Partial:Resolution.Denied,cause,action,skill,recall));
                    }
                }
                for(int team=0;team<2;team++)
                {
                    cached[team]=null;
                    var events=recentEffects[team];events.RemoveAll(e=>match.TickIndex-e.Tick>6);
                    byte ordinal=0;
                    foreach(var e in match.AuthorityVisuals(team))
                    {
                        if(events.Count==96)events.RemoveAt(0);
                        events.Add(new MapSkillEffect(match.TickIndex,ordinal++,e));
                    }
                    for(int i=0;i<match.PlayerCount;i++)
                    {
                        var actor=match.PlayerAt(i);
                        if(actor.Alive&&actor.LastShot==match.TickIndex&&match.CanSeeHero(team,i))
                            visibleAttackAt[team,i]=match.TickIndex;
                    }
                }
            }
        }
        private int EquippedSpell(int seat)
        {
            int spell = match.BattleSpell(seat);
            return spell == 0 && match.Neutrals?.RetributionEnabled != true ? -1 : spell;
        }
        private bool ApplyAction(SeatState seat,MapInputCommand c)
        {
            switch(c.Action)
            {
                case MapCommandAction.Buy:return match.TryBuyItem(seat.Index,c.Arg);
                case MapCommandAction.Upgrade:return match.ChooseUpgrade(seat.Index,c.Arg,(SkillUpgradeState.Choice)c.Value);
                case MapCommandAction.Blessing:return match.ChooseBlessingRouteFor(seat.Index,c.Arg);
                case MapCommandAction.Rally:return seat.Rallies&&match.ApplyRally(seat.Index,(RallyAction)c.Arg,c.Point,c.Value,false,c.Sequence);
                case MapCommandAction.Signal:return match.TrySendTacticalSignal(seat.Index,(TacticalSignalKind)c.Arg,c.Point);
                case MapCommandAction.BattleSpell:return match.TryBattleSpell(seat.Index,ResolveAlias(seat,c.SkillTarget));
                case MapCommandAction.Regenerate:return match.TryRegenerate(seat.Index);
                case MapCommandAction.Cloak:return match.TryGroupVeil(seat.Index);
                default:return c.Action==MapCommandAction.None;
            }
        }
        public bool TrySnapshot(Guid id,out byte[] packet)
        {
            lock(gate)
            {
                var seat=Find(id);
                if(seat==null){packet=Array.Empty<byte>();return false;}
                packet=MapMatchWire.EncodeSnapshot(Project(seat));return true;
            }
        }
        private TeamFrame ProjectTeam(int team)
        {
            if(cached[team] is {} previous&&previous.Tick==match.TickIndex)return previous;
            var entities=new List<MapEntityView>(128);
            for(int i=0;i<match.PlayerCount;i++)
            {
                var hero=match.PlayerAt(i);var h=hero.Hero;
                if(h.Spec.Team!=team&&!(hero.Alive?match.CanSeeHero(team,i):match.CanSeeCorpse(team,i)))continue;
                // ShotTarget, hidden owner, private health bar and last position are never copied.
                int flags=(hero.Alive?1:0)|((int)match.VisualStatus(i,team)<<2);
                if(h.Spec.Team==team&&match.IsConcealedByBrush(i))flags|=2;
                uint lastAttack=visibleAttackAt[team,i];
                if(match.TickIndex-lastAttack>6)lastAttack=0;
                entities.Add(new MapEntityView(MapEntityKind.Hero,i,h.Spec.Team,(int)match.SeatArchetype(i),flags,h.Position,h.Facing,
                    hero.Health,match.MaxHealth(i),h.Spec.BodyRadius,hero.Shield,lastAttack));
            }
            if(match.Lanes is {} lanes)
            {
                var aliases=creepAliases[team];var visible=new HashSet<int>();
                foreach(var c in lanes.Creeps)
                {
                    if(c.Health<=0||c.Team!=team&&!match.CanSeePoint(team,c.Position,c.BodyRadius))continue;
                    visible.Add(c.Id);
                    if(!aliases.TryGetValue(c.Id,out int alias))aliases.Add(c.Id,alias=nextCreepAlias[team]++);
                    float face=MathF.Atan2(c.Facing.Y,c.Facing.X);
                    entities.Add(new MapEntityView(MapEntityKind.Minion,alias,c.Team,(int)c.Kind,c.LordEvolved?1:0,
                        c.Position,face,c.Health,c.MaxHealth,c.BodyRadius));
                }
                var vanished=new List<int>();foreach(var key in aliases.Keys)if(!visible.Contains(key))vanished.Add(key);
                foreach(int key in vanished)aliases.Remove(key);
                for(int i=0;i<lanes.Objectives.BuildingCount;i++)
                {
                    var b=lanes.Objectives.BuildingAt(i);float radius=lanes.KitBuildingRadius(i);
                    bool details=b.Team==team||match.CanSeePoint(team,b.Position,radius);
                    // Static building location and public destruction are allowed; undiscovered HP is not.
                    entities.Add(new MapEntityView(MapEntityKind.Building,i,b.Team,b.IsCore?3:b.Tier,
                        (b.Health>0?1:0)|(details&&lanes.Objectives.IsProtected(i)?2:0),b.Position,0,details?b.Health:-1,b.MaxHealth,radius,
                        details?lanes.Objectives.ShieldAt(i,match.TickIndex):0,
                        details?lanes.VisibleShot(i,match,team):0));
                }
            }
            if(match.Neutrals is {} neutral)
            {
                for(int i=0;i<neutral.Monsters.Count;i++)
                {
                    var c=neutral.Monsters[i];if(c.Alive&&match.CanSeePoint(team,c.Position,c.Radius))
                        entities.Add(new MapEntityView(MapEntityKind.Camp,i,-1,(int)neutral.KindAt(i),(int)c.Phase,c.Position,c.Facing,c.Health,c.MaxHealth,c.Radius));
                }
                if(neutral.Spirit is {Alive:true} turtle&&match.CanSeePoint(team,turtle.Position,turtle.Radius))
                    entities.Add(new MapEntityView(MapEntityKind.Turtle,0,-1,0,(int)turtle.Phase,turtle.Position,turtle.Facing,turtle.Health,turtle.MaxHealth,turtle.Radius));
            }
            if(match.Guardian is {} lord&&match.CanSeeGuardian(team))
                entities.Add(new MapEntityView(MapEntityKind.Lord,0,-1,lord.LordMode?1:0,(int)lord.Phase,lord.Position,lord.Facing,lord.Health,lord.MaxHealth,lord.Radius));
            for(int i=0;i<match.MapBarrierCount;i++)
            {
                var b=match.MapBarrierAt(i);
                // Public physical geometry; no owner, source position or any actor data.
                entities.Add(new MapEntityView(MapEntityKind.Barrier,i,-1,0,0,b.Position,0,0,0,b.Radius));
            }
            int projectedProjectile=0;
            for(int i=0;i<match.KitProjectileCount;i++)
            {
                if(!match.KitProjectileVisible(i,team))continue;
                var b=match.KitProjectileAt(i);var owner=match.KitProjectileVisualOwner(i,team);
                entities.Add(new MapEntityView(MapEntityKind.Projectile,projectedProjectile++,owner.Hostile?1-team:team,0,0,b.Position,
                    MathF.Atan2(b.Direction.Y,b.Direction.X),0,0));
            }
            int projectedZone=0;
            for(int i=0;i<match.KitFieldCount;i++)
            {
                if(!match.KitFieldVisible(i,team))continue;
                var f=match.KitFieldAt(i);var owner=match.KitFieldVisualOwner(i,team);
                int flags=(match.KitFieldArmed(i)?1:0)|(match.KitFieldDealingDamage(i)?2:0);
                // Vortex visuals need only the public pulse clock, never a target or hidden caster.
                bool vortex=match.KitFieldVortex(i);
                entities.Add(new MapEntityView(MapEntityKind.Zone,projectedZone++,owner.Hostile?1-team:team,
                    vortex?(int)(f.EndsBefore-f.StartsAt):0,flags,f.Center,0,0,0,f.Radius,attackAt:vortex&&match.TickIndex>=f.StartsAt?f.StartsAt:0));
            }
            var effects=new List<MapSkillEffect>(96);
            foreach(var row in recentEffects[team])
            {
                var e=row.Cue;
                // A cue may have been produced earlier in the current tick;
                // recheck final visibility so a unit hidden later that tick
                // cannot leak its identity, position or a previously seen origin.
                if(e.Target>=0?!match.CanSeeHero(team,e.Target):!match.CanSeePoint(team,e.Point))continue;
                bool origin=e.HasOrigin&&e.Owner>=0&&match.CanSeeHero(team,e.Owner)&&
                    (match.PlayerAt(e.Owner).Hero.Spec.Team==team||match.CanSeePoint(team,e.Origin));
                effects.Add(new MapSkillEffect(row.Tick,row.Ordinal,new OfflineSkirmish.SkillVisualCue(e.Kind,origin?e.Owner:-1,origin?e.Slot:0,e.Target,
                    origin?e.Origin:e.Point,e.Point,e.Radius,e.Amount,origin)));
            }
            var signals=new List<TacticalSignal>(match.TacticalSignals(team));
            return cached[team]=new TeamFrame(match.TickIndex,entities.ToArray(),signals.ToArray(),effects.ToArray());
        }
        private MapSnapshot Project(SeatState seat)
        {
            var frame=ProjectTeam(seat.Team);
            int raw=match.AttackSuggestion(seat.Index,AttackMode.LastHit);
            int finish=raw>=0&&creepAliases[seat.Team].TryGetValue(raw,out int visibleAlias)?visibleAlias:-1;
            int tower=match.AttackSuggestion(seat.Index,AttackMode.Building);
            var items=new int[match.Economy?.SlotCount??0];for(int i=0;i<items.Length;i++)items[i]=match.Economy!.EquipmentAt(seat.Index,i);
            var unlocks = new[] { (byte)match.SkillUnlockLevel(1), (byte)match.SkillUnlockLevel(2), (byte)match.SkillUnlockLevel(3) };
            var cooldowns=new[]{match.SeatSkillCooldown(seat.Index,1),match.SeatSkillCooldown(seat.Index,2),match.SeatSkillCooldown(seat.Index,3)};
            var recall=match.RecallStatus(seat.Index);var offer=match.Upgrades?.Pending(seat.Index);var blessing=match.Guardian?.Reward(seat.Team);
            var final=match.FinalResult==null?Array.Empty<OfflineSkirmish.FinalPlayer>():new List<OfflineSkirmish.FinalPlayer>(match.FinalResult.Players).ToArray();
            byte funded=0;
            for(int button=1;button<=3;button++)if(match.CanFundSkill(seat.Index,button))funded|=(byte)(1<<(button-1));
            return new MapSnapshot(match.TickIndex,seat.Processed,seat.Team,seat.Index,match.Score(0),match.Score(1),match.WinningTeam??-1,
                match.Ended,match.CoreDestroyed,match.Economy?.Gold(seat.Index)??0,match.Economy?.Level(seat.Index)??1,
                match.PlayerAt(seat.Index).RespawnAt,cooldowns,unlocks,items,frame.Entities,frame.Signals,frame.Effects,
                match.CanShop(seat.Index),(int?)match.PositionRole(seat.Index)??-1,match.SeatAimMask(seat.Index),recall.End,recall.Ready,recall.Duration,
                EquippedSpell(seat.Index),match.SpellReady(seat.Index),match.RegenReady(seat.Index),match.VeilReady(seat.Index),
                offer?.Level??0,offer?.Slot??0,offer?.Until??0,
                blessing?.Route??-1,blessing?.Remaining??0,blessing?.Deadline??0,final,match.Veil(seat.Index),match.BasicReach(seat.Index),finish,tower,
                match.ResourceKind(seat.Index),match.ResourceAmount(seat.Index),match.ResourceLimit(seat.Index),funded,
                seat.Rallies,seat.Rallies?match.RallyReady(seat.Team):0,seat.Rallies?match.ActiveRally(seat.Team):null);
        }
    }
}
