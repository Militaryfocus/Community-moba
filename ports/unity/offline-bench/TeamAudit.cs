using Rubezh.Simulation;
using Event = Rubezh.Simulation.OfflineSkirmish.TeamEvent;

// Observations only. Each control opening gets a single 60-tick continuation window.
// Repeated damage, e.g. a channeled spell, cannot create an extra opening.
internal sealed class TeamAudit
{
    private readonly OfflineSkirmish match;
    private readonly LaneCombat lanes;
    private readonly string key;
    private readonly bool verbose;
    private readonly uint[] coreWindows=new uint[2];
    private readonly uint[] latestCoreHeroHit=new uint[2];
    private int priorClaims;
    private int snapshotMask;
    private readonly uint[] start, blockedThrough, blockedStart, attackedAt, ambushUntil;
    private readonly int[] opener, aggressor;
    private readonly bool[] waiting, helped;
    private sealed class Side
    {
        public int Opportunities, Followed, Overlaps, HookHits, HookMisses, Ambushes, AmbushHits;
        public int Threats, Help, AliveAfterHelp, Replies, Blocked, LongBlocked;
        public uint MaxBlocked;
        public float CoreHp;
        public readonly int[] Reasons=new int[Enum.GetValues<Event>().Length];
    }
    private readonly Side[] sides={new(),new()};
    private int Team(int i)=>match.PlayerAt(i).Hero.Spec.Team;
    internal TeamAudit(OfflineSkirmish fight,LaneCombat lanes,int seed,int leg,bool verbose)
    {
        match=fight; this.lanes=lanes; this.verbose=verbose; key=$"seed={seed} leg={leg}";
        int n=match.PlayerCount;
        start=new uint[n]; opener=new int[n]; waiting=new bool[n];
        blockedThrough=new uint[n]; blockedStart=new uint[n];
        attackedAt=new uint[n]; aggressor=new int[n]; helped=new bool[n]; ambushUntil=new uint[n];
        match.TeamDecision+=Record;
        match.TeamDamage+=Damage;
        lanes.StructureDamaged+=Structure;
    }
    private void Structure(LaneCombat.StructureHit hit)
    {
        var building=lanes.Objectives.BuildingAt(hit.Index);
        if(!building.IsCore||hit.Hp<=0f)return;
        if(hit.HeroIndex<0)
        {
            if(verbose) Console.Error.WriteLine(FormattableString.Invariant(
                $"TEAM_WAVE {key} tick={hit.Tick} team={1-building.Team} creep={hit.CreepId} lord={hit.Lord} damage={hit.Hp:F2} hp={building.Health:F2}"));
            return;
        }
        latestCoreHeroHit[1-building.Team]=hit.Tick;
        sides[1-building.Team].CoreHp+=hit.Hp;
        if(verbose) Console.Error.WriteLine(FormattableString.Invariant(
            $"TEAM_CORE {key} tick={hit.Tick} hero={hit.HeroIndex} index={hit.Index} damage={hit.Hp:F2} hp={building.Health:F2}"));
    }

    private void Record(Event kind,int i,int target)
    {
        if(i<0)return;
        var side=sides[Team(i)];
        uint now=match.TickIndex;
        side.Reasons[(int)kind]++;
        if(verbose && kind is Event.RiverReply or Event.RiverStrike or Event.Intercept)
        {
            snapshotMask|=1<<i;
            if(target>=0)snapshotMask|=1<<target;
            if(kind==Event.Intercept)
                for(int seat=0;seat<match.PlayerCount;seat++)
                    if(Team(seat)==Team(i)&&match.PositionRole(seat)==ArenaRole.Gold)snapshotMask|=1<<seat;
        }
        if(verbose && kind is not (Event.RiverCooldown or Event.RiverDisabled or Event.RiverNoTarget or Event.RiverWaiting or Event.RiverBlocked))
            Console.Error.WriteLine($"TEAM_EVENT {key} tick={now} actor={i} target={target} event={kind}");
        switch(kind)
        {
            case Event.RiverBlocked:
                if(blockedStart[i]==0 || blockedThrough[i]+1!=now)
                {
                    side.Blocked++;
                    blockedStart[i]=now;
                }
                blockedThrough[i]=now;
                uint ticks=now-blockedStart[i]+1;
                if(ticks==MatchMotion.TickRate)side.LongBlocked++;
                side.MaxBlocked=Math.Max(side.MaxBlocked,ticks);
                break;
            case Event.RiverReply: side.Replies++;break;
            case Event.HookHit: side.HookHits++;break;
            case Event.HookMiss: side.HookMisses++;break;
            case Event.Engage: side.Ambushes++;ambushUntil[target]=now+60;break;
            case Event.Overlap: side.Overlaps++;Impact(i,target);break;
            case Event.Control:
                Impact(i,target);
                if(start[target]!=0 && now-start[target]<=60)break;
                for(int ally=0;ally<match.PlayerCount;ally++)
                {
                    if(ally==i||Team(ally)!=Team(i)||!match.CanFollowNow(ally,target))continue;
                    start[target]=now;opener[target]=i;waiting[target]=true;
                    side.Opportunities++;
                    if(verbose)Console.Error.WriteLine($"TEAM_OPEN {key} tick={now} actor={i} target={target} ready={ally}");
                    break;
                }
                break;
        }
    }
    private void Damage(int i,int target)
    {
        if(verbose)
        {
            snapshotMask|=(1<<i)|(1<<target);
            Console.Error.WriteLine(FormattableString.Invariant(
                $"TEAM_DAMAGE {key} tick={match.TickIndex} actor={i} target={target} hp_before={match.PlayerAt(target).Health:F2}"));
        }
        Impact(i,target);
    }
    private void Impact(int i,int target)
    {
        uint now=match.TickIndex;
        int team=Team(i);
        var side=sides[team];
        if(ambushUntil[target]!=0 && ambushUntil[target]>=now)
        {
            side.AmbushHits++;
            ambushUntil[target]=0;
        }
        if(waiting[target] && now-start[target]<=60 && i!=opener[target] && Team(opener[target])==team)
        {
            waiting[target]=false;side.Followed++;
            if(verbose)Console.Error.WriteLine($"TEAM_FOLLOW {key} tick={now} actor={i} target={target} delay={now-start[target]}");
        }
        if(match.PositionRole(target)==ArenaRole.Gold && attackedAt[target]==0)
        {
            attackedAt[target]=now;
            aggressor[target]=i;
            helped[target]=false;
            sides[1-team].Threats++;
        }
        for(int ally=0;ally<match.PlayerCount;ally++)
        {
            if(ally==i||attackedAt[ally]==0||now-attackedAt[ally]>90||helped[ally]||
                aggressor[ally]!=target||Team(ally)!=team||!match.PlayerAt(ally).Alive)continue;
            helped[ally]=true;side.Help++;
        }
    }
    internal void Observe()
    {
        for(int i=0;i<match.PlayerCount;i++)
        {
            if(!match.PlayerAt(i).Alive)waiting[i]=false;
            if(attackedAt[i]==0)continue;
            bool alive=match.PlayerAt(i).Alive;
            if(alive && match.TickIndex-attackedAt[i]<90)continue;
            if(alive&&helped[i])sides[Team(i)].AliveAfterHelp++;
            if(verbose) Console.Error.WriteLine(FormattableString.Invariant(
                $"TEAM_RESCUE {key} tick={match.TickIndex} began={attackedAt[i]} gold={i} attacker={aggressor[i]} helped={helped[i]} alive={alive} hp={match.PlayerAt(i).Health:F2}"));
            attackedAt[i]=0;
        }
        if(verbose)Trace();
        if(verbose&&match.TickIndex%(15*MatchMotion.TickRate)==0)
            for(int team=0;team<2;team++)
            {
                var o=match.CurrentOrder(team);
                Console.Error.WriteLine($"TEAM_TIMELINE {key} tick={match.TickIndex} team={team} task={o.Task} front={o.Front} mask={o.Members} foe={o.Foe} structure={o.Structure}");
            }
    }
    private void Trace()
    {
        uint now=match.TickIndex;
        for(int i=0;i<match.PlayerCount;i++)
        {
            if((snapshotMask&(1<<i))==0)continue;
            var p=match.PlayerAt(i);
            Console.Error.WriteLine(FormattableString.Invariant(
                $"TEAM_SEAT {key} tick={now} actor={i} team={Team(i)} hero={match.SeatArchetype(i)} hp={p.Health:F2} shield={p.Shield:F2} x={p.Hero.Position.X:F2} y={p.Hero.Position.Y:F2} intent={match.Intent(i)} last_shot={p.LastShot}"));
        }
        snapshotMask=0;
        var n=match.Neutrals;
        if(n!=null && priorClaims!=n.SpiritKills(0)+n.SpiritKills(1))
        {
            priorClaims=n.SpiritKills(0)+n.SpiritKills(1);
            Console.Error.WriteLine($"TEAM_CAPTURE {key} tick={now} blue={n.SpiritKills(0)} red={n.SpiritKills(1)}");
        }
        for(int index=0;index<lanes.Objectives.BuildingCount;index++)
        {
            var b=lanes.Objectives.BuildingAt(index);
            if(!b.IsCore)continue;
            int side=1-b.Team;
            bool available=b.Health>0f&&!lanes.Objectives.IsProtected(index)&&lanes.BotHasTowerCover(side,b.Position,lanes.TowerReach);
            if(available && coreWindows[side]==0)
            {
                coreWindows[side]=now;
                Console.Error.WriteLine($"TEAM_WINDOW {key} tick={now} team={side} index={index} state=open");
            }
            if(!available && coreWindows[side]!=0)
            {
                Console.Error.WriteLine($"TEAM_WINDOW {key} tick={now} team={side} index={index} state=close hero_hit={latestCoreHeroHit[side]>=coreWindows[side]}");
                coreWindows[side]=0;
            }
        }
    }

    internal void Finish()
    {
        match.TeamDecision-=Record;
        match.TeamDamage-=Damage;
        lanes.StructureDamaged-=Structure;
        for(int t=0;t<2;t++)
        {
            var s=sides[t];
            Console.Error.WriteLine(FormattableString.Invariant(
                $"TEAM_AUDIT {key} team={t} opportunities={s.Opportunities} follow={s.Followed} overlaps={s.Overlaps} hook_hits={s.HookHits} hook_misses={s.HookMisses} ambush={s.Ambushes} ambush_hit={s.AmbushHits} threats={s.Threats} help={s.Help} alive3={s.AliveAfterHelp} river_reply={s.Replies} river_blocked={s.Blocked} river_s={s.LongBlocked} river_max_ticks={s.MaxBlocked} river_hidden_ticks={s.Reasons[(int)Event.RiverHidden]} river_reserved_ticks={s.Reasons[(int)Event.RiverReserve]} river_danger_ticks={s.Reasons[(int)Event.RiverDanger]} river_no_target={s.Reasons[(int)Event.RiverNoTarget]} river_waiting_ticks={s.Reasons[(int)Event.RiverWaiting]} river_cooldown_ticks={s.Reasons[(int)Event.RiverCooldown]} river_disabled_ticks={s.Reasons[(int)Event.RiverDisabled]} hero_core_dmg={s.CoreHp:F2}"));
        }
    }
}
