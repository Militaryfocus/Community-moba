#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Preview
{
    // Local events and trail use only the player's own state. The independent
    // encounter journal below receives explicitly witnessed events only.
    // Keep a rolling five seconds at simulation resolution, the longer trail
    // needs just two positions per second. Reconstruct it on replay as well.
    internal sealed class ReplayReview
    {
        internal readonly struct Sample
        {
            internal readonly int Tick, Kills, Assists, Gold, Spent, Overlaps;
            internal readonly long Dealt;
            internal readonly double Taken, Neutral, Absorbed;
            internal readonly int Defenses,DashBlock;
            internal readonly float Health, Shield, Maximum;
            internal readonly int VisibleFoes;
            internal readonly Vector2 Position,ExitDirection,DashDelta;
            internal readonly Vector3 Cooldowns;
            internal readonly bool Dash,Tower,Teleported;
            internal Sample(int tick, Vector2 position, float health, long dealt, double taken,
                            int kills, int assists, bool dash, int gold=0, int spent=0,
                            int overlaps=0, double neutral=0, float shield=0, Vector3 cooldowns=default, float maximum=0, int visibleFoes=0, bool tower=false,double absorbed=0,int defenses=0,int dashBlock=0,Vector2 exitDirection=default,Vector2 dashDelta=default,bool teleported=false)
            {
                Tick=tick; Position=position; Health=health; Dealt=dealt; Taken=taken;
                Kills=kills; Assists=assists; Dash=dash; Gold=gold; Spent=spent; Overlaps=overlaps;
                Neutral=neutral; Shield=shield; Cooldowns=cooldowns; Maximum=maximum; VisibleFoes=visibleFoes; Tower=tower;
                Absorbed=absorbed; Defenses=defenses; DashBlock=dashBlock; ExitDirection=exitDirection; DashDelta=dashDelta; Teleported=teleported;
            }
            internal bool Matches(Sample other) => Tick==other.Tick && Position==other.Position &&
                Maximum==other.Maximum && VisibleFoes==other.VisibleFoes && Tower==other.Tower && Health==other.Health && Dealt==other.Dealt && Taken==other.Taken &&
                Kills==other.Kills && Assists==other.Assists && Dash==other.Dash && Gold==other.Gold &&
                Spent==other.Spent && Overlaps==other.Overlaps && Shield==other.Shield &&
                Neutral==other.Neutral && Cooldowns==other.Cooldowns && Absorbed==other.Absorbed && Defenses==other.Defenses && DashBlock==other.DashBlock &&
                ExitDirection==other.ExitDirection && DashDelta==other.DashDelta && Teleported==other.Teleported;
        }

        internal readonly struct Clip
        {
            private readonly Sample[]? interval;
            internal readonly int DashBlock;
            internal Sample Through(int tick)
            {
                if(tick>=End.Tick)return End;
                if(tick<=Anchor.Tick||interval==null)return Anchor;
                return interval[tick-Anchor.Tick-1];
            }
            internal readonly Sample Anchor, End;
            internal readonly bool Death, DashBeforeDeath, Overlap, Neutral, Fight, Kill, Wave, Shop, Tower;
            internal readonly int Marker, Enemies;
            internal Clip(Sample anchor, Sample end, bool death, bool dash, int marker,
                          bool overlap, bool neutral, bool fight, bool kill=false, bool wave=false, bool shop=false, int enemies=0, bool tower=false,Sample[]? interval=null,int dashBlock=0)
            {
                this.interval=interval;DashBlock=dashBlock;
                Anchor=anchor; End=end; Death=death; DashBeforeDeath=dash; Marker=marker;
                Overlap=overlap; Neutral=neutral; Fight=fight; Kill=kill; Wave=wave; Shop=shop; Enemies=enemies; Tower=tower;
            }
            internal bool CanPractice => Anchor.Health>0 && Anchor.Tick<End.Tick && (!Death || Marker>=0);
            internal bool CanRetry => Death && CanPractice;
        }

        private readonly Sample[] ring;
        private readonly int rate;
        private Sample last;
        private int shopRun, lastNeutral=-1, aliveSince, currentOffer;
        internal readonly SquadReview Battles;
        internal Clip Buying { get; private set; }
        internal int MissedWaves { get; private set; }
        internal const int ShopIndex=-2;
        internal bool HasClip(int i)=>(uint)i<(uint)Events.Count || (i==ShopIndex && ShopRun>0);
        internal Clip At(int i)=>i==ShopIndex?Buying:Events[i];
        private readonly List<byte> laneBySecond=new List<byte>(1024);
        internal readonly List<Sample> Trail=new List<Sample>(1024);
        internal readonly List<Clip> Events=new List<Clip>(64);
        internal readonly int[] Lanes=new int[4]; // EXP, mid, gold, outside
        internal int DeathsWithDash { get; private set; }
        internal int ExitsOffered { get; private set; }
        internal int ExitsTaken { get; private set; }
        private int consecutive;
        private bool counted;
        internal static bool Connect(Sample a,Sample b,int period) =>
            !b.Teleported&&a.Health>0&&b.Health>0&&b.Tick>a.Tick&&b.Tick-a.Tick<=period&&
            Vector2.DistanceSquared(a.Position,b.Position)<=36;
        internal int ShopRun { get; private set; }
        internal int ShopAt { get; private set; }
        internal int ShopItem { get; private set; }
        internal int LastDeath { get; private set; }=-1;
        internal int LastTick=>last.Tick;
        internal ReplayReview(int rate,Sample initial,int[]? teams=null)
        {
            if(rate<=0 || initial.Tick!=0)throw new ArgumentException();
            this.rate=rate;
            Battles=new SquadReview(rate,teams);
            ring=new Sample[5*rate+1];
            last=ring[0]=initial;
            Trail.Add(last);
        }

        internal int AnchorTick(int tick)=>Math.Max(0,tick-(ring.Length-1));

        internal void LanesUntil(int cursor, int[] result)
        {
            Array.Clear(result,0,result.Length);
            int seconds=Math.Min(laneBySecond.Count,cursor/rate);
            for(int i=0;i<seconds;i++)
                if(laneBySecond[i]<result.Length)result[laneBySecond[i]]++;
        }

        // Repeated taps navigate only the moments matching that recommendation.
        internal int EventsThrough(int cursor)
        {
            int lo=0,hi=Events.Count;
            while(lo<hi)
            {
                int middle=lo+(hi-lo)/2;
                if(Events[middle].End.Tick<=cursor)lo=middle+1;
                else hi=middle;
            }
            return lo;
        }
        internal int NextAdvice(int from, bool dash)
        {
            for(int step=1;step<=Events.Count;step++)
            {
                int i=(Math.Max(-1,from)+step)%Events.Count;
                if(dash?Events[i].DashBeforeDeath:Events[i].Overlap)return i;
            }
            return -1;
        }

        // A report requires an entire authored wave of witnessed deaths on
        // the assigned lane. A hidden death, a last hit or XP share prevents
        // that wave from reaching its expected count.
        private readonly Dictionary<uint,int> missed=new Dictionary<uint,int>();
        internal bool LostWave(uint birth,int expected)
        {
            if(birth==0 || expected<1 || expected>16)return false;
            missed.TryGetValue(birth,out int count);
            if(count>=expected)return false;
            missed[birth]=count+1;
            return count+1==expected;
        }

        internal int NextWave(int from)
        {
            for(int step=1;step<=Events.Count;step++)
            {
                int i=(Math.Max(-1,from)+step)%Events.Count;
                if(Events[i].Wave)return i;
            }
            return -1;
        }

        // Keep only the interior ticks for clips that can actually be branched.
        private Sample[]? Interval(int from,int end)
        {
            if(end<=from+1)return null;
            var samples=new Sample[end-from-1];
            for(int i=0;i<samples.Length;i++)samples[i]=ring[(from+i+1)%ring.Length];
            return samples;
        }
        private bool ExitWindow(int death,int first)
        {
            int run=0;
            for(int t=Math.Max(first,death-rate);t<death;t++)
            {
                var before=ring[t%ring.Length];
                run=before.Tick==t&&before.Health>0&&before.Dash?run+1:0;
                if(run>=6)return true;
            }
            return false;
        }
        internal void Push(Sample sample, int deathMarker, int lane, bool shopReady, bool missedWave=false, int shopItem=0)
        {
            // Once a gap occurs no following window can drive a retry.
            int tick=sample.Tick;
            if(tick!=last.Tick+1)return;
            if(sample.Health>0 && last.Health<=0)aliveSince=tick;
            bool fallen=last.Health>0 && sample.Health<=0;
            // Count the actual skill displacement relative to the known threat before the cast.
            // A second ready dash, a knockback or a changing cooldown is not an exit signal.
            if(counted && last.Health>0 && Vector2.Dot(sample.DashDelta,last.ExitDirection)>=1.5f)
            {
                ExitsTaken++;
                consecutive=0;counted=false;
            }
            if(!sample.Dash){consecutive=0;counted=false;}
            else if(++consecutive==6){ExitsOffered++;counted=true;}
            bool fight=sample.Kills>last.Kills || sample.Assists>last.Assists;
            bool overlap=sample.Overlaps>last.Overlaps;
            // Group sustained strikes on a camp into one visit. Only the
            // observer's own damage counter and position are used here.
            bool neutral=sample.Neutral>last.Neutral && (lastNeutral<0 || tick-lastNeutral>rate*5);
            if(sample.Neutral>last.Neutral)lastNeutral=tick;
            // A second death shortly after respawn must start at respawn,
            // never before the intervening death, even for clips at t < 5 s.
            int first=Math.Max(AnchorTick(tick),aliveSince);
            var anchor=first==tick?sample:ring[first%ring.Length];
            if(missedWave)MissedWaves++;
            if(fallen || fight || overlap || neutral || missedWave)
            {
                bool couldDash=fallen&&ExitWindow(tick,first);
                if(fallen)
                {
                    LastDeath=Events.Count;
                    if(couldDash)DeathsWithDash++;
                }
                Events.Add(new Clip(anchor,sample,fallen,couldDash,fallen?deathMarker:-1,
                    overlap,neutral,fight,sample.Kills>last.Kills,missedWave,false,last.VisibleFoes,fallen && last.Tower,Interval(first,tick),fallen?last.DashBlock:0));
            }
            if(sample.Teleported||tick%Math.Max(1,rate/2)==0||fallen||fight||neutral||missedWave||overlap||
                (last.Health<=0&&sample.Health>0)||Vector2.DistanceSquared(last.Position,sample.Position)>2.25f)Trail.Add(sample);
            if(tick%rate==0)
            {
                byte area=sample.Health<=0?byte.MaxValue:(byte)(lane>=0 && lane<3?lane:3);
                laneBySecond.Add(area);
                if(area<Lanes.Length)Lanes[area]++;
            }
            // A recommendation must stay affordable throughout every tick of the window.
            if(currentOffer!=shopItem || sample.Spent!=last.Spent)shopRun=0;
            currentOffer=shopItem;
            shopRun=shopReady && sample.Health>0 && sample.Spent==last.Spent ? shopRun+1 : 0;
            if(shopRun/rate>ShopRun)
            {
                ShopRun=shopRun/rate;ShopAt=tick;ShopItem=shopItem;
                Buying=new Clip(anchor,sample,false,false,-1,false,false,false,shop:true,interval:Interval(first,tick));
            }
            last=ring[tick%ring.Length]=sample;
        }
    }

    // Two distant fights can happen at the same time. Match each new contact
    // to the nearest recent fight with a shared participant or very close
    // contact. A duel only becomes a team fight when a third hero joins.
    internal sealed class SquadReview
    {
        internal enum Event { Hit, Kill, Control, Shield, Heal, Break, Retreat }
        internal readonly struct Moment
        {
            internal readonly int Tick,Actor,Target;
            internal readonly Event Action;
            internal readonly Vector2 Point;
            internal readonly float Value;
            internal Moment(int tick,int actor,int target,Event action,float value,Vector2 point)
            {Tick=tick;Actor=actor;Target=target;Action=action;Value=value;Point=point;}
        }

        internal sealed class Encounter
        {
            internal readonly List<Moment> Timeline=new List<Moment>(16);
            internal readonly float[] Damage=new float[10],ControlSeconds=new float[10];
            internal readonly int[] SeenAt=new int[10];
            internal readonly Vector2[] At=new Vector2[10];
            internal int First=-1,Last,Opening=-1,Finisher=-1,Leader=-1,Qualified=-1,Participants,Kills;
            internal int Defended=-1,Interrupted=-1,Controlled=-1,Escorted=-1;
            internal Vector2 Position;
            internal bool Includes(int seat)=>(Participants&(1<<seat))!=0;

            // Collapse periodic damage into per-second actor/target entries.
            // Keep each elimination, intervention and control separate.
            internal void Append(Moment m, int rate)
            {
                if(m.Action==Event.Hit || m.Action==Event.Heal || m.Action==Event.Shield)
                {
                    for(int i=Timeline.Count-1;i>=0;i--)
                    {
                        var old=Timeline[i];
                        if(m.Tick-old.Tick>=rate)break;
                        if(old.Action!=m.Action || old.Actor!=m.Actor || old.Target!=m.Target)continue;
                        Timeline[i]=new Moment(old.Tick,m.Actor,m.Target,m.Action,old.Value+m.Value,old.Point);
                        return;
                    }
                }
                Timeline.Add(m);
            }

            // During a fight never use its later centre or final kill count.
            // Every point comes from a contact witnessed at the recorded tick.
            internal bool LocationAt(int tick,out Vector2 point)
            {
                point=default;
                if(Qualified<0 || tick<Qualified)return false;
                point=tick>=Last?Position:Timeline[IndexAt(tick)].Point;
                return true;
            }

            internal int IndexAt(int tick)
            {
                int lo=0,hi=Timeline.Count;
                while(lo<hi)
                {
                    int mid=(lo+hi)/2;
                    if(Timeline[mid].Tick>tick)hi=mid;
                    else lo=mid+1;
                }
                return Math.Max(0,lo-1);
            }
        }

        private readonly List<Encounter> active=new List<Encounter>(8);
        internal readonly List<Encounter> Fights=new List<Encounter>(32);
        private readonly int rate;
        private readonly int[] rescuedAt=new int[10],protector=new int[10];
        private readonly Vector2[] rescuePosition=new Vector2[10];
        private readonly Encounter?[] escapes=new Encounter?[10];

        private readonly int[]? teams;
        internal SquadReview(int rate,int[]? teams=null)
        {
            if(teams!=null&&(teams.Length!=10||Array.Exists(teams,t=>t!=0&&t!=1)))throw new ArgumentException();
            this.rate=rate;this.teams=teams==null?null:(int[])teams.Clone();
        }
        private bool Qualified(Encounter fight,int tick,Vector2 point)
        {
            if(teams==null)
            {
                int mask=fight.Participants&(fight.Participants-1);
                return (mask&(mask-1))!=0;
            }
            int blue=0,red=0;
            for(int i=0;i<10;i++)
            {
                if(!fight.Includes(i)||tick-fight.SeenAt[i]>=3*rate||Vector2.DistanceSquared(fight.At[i],point)>100)continue;
                if(teams[i]==0)blue++;else red++;
            }
            return blue>=2&&red>=2;
        }
        internal void Record(int tick,int actor,int target,Vector2 point,Event action,float value=0,bool critical=false)
        {
            if(tick<0 || (uint)actor>=10 || (uint)target>=10 || actor==target ||
               action==Event.Retreat || float.IsNaN(value) || float.IsInfinity(value) || value<0)return;
            Encounter? engagement=null;
            float closest=float.PositiveInfinity;
            for(int i=active.Count-1;i>=0;i--)
            {
                var old=active[i];
                if(tick-old.Last>=rate*5){active.RemoveAt(i);continue;}
                float dist=Vector2.DistanceSquared(old.Position,point);
                float max=(old.Includes(actor)||old.Includes(target))?14f:10f;
                if(dist>max*max || dist>=closest)continue;
                engagement=old;
                closest=dist;
            }
            if(engagement==null)
            {
                engagement=new Encounter{Position=point};
                active.Add(engagement);
            }
            var e=engagement;
            bool support=action==Event.Heal || action==Event.Shield;
            e.Last=tick;
            e.Position=Vector2.Lerp(e.Position,point,.35f);
            e.Participants|=(1<<actor)|(1<<target);
            e.SeenAt[actor]=e.SeenAt[target]=tick;
            e.At[actor]=e.At[target]=point;
            if(!support && e.Opening<0){e.First=tick;e.Opening=actor;}
            if(e.Qualified<0 && e.Opening>=0)
            {
                if(Qualified(e,tick,point))
                {
                    e.Qualified=tick;
                    Fights.Add(e);
                }
            }
            if(action==Event.Hit || action==Event.Kill)
            {
                e.Damage[actor]+=value;
                if(e.Leader<0 || e.Damage[actor]>e.Damage[e.Leader])e.Leader=actor;
                if(action==Event.Kill){e.Finisher=actor;e.Kills++;}
            }
            if(action==Event.Control)
            {
                e.ControlSeconds[actor]+=value;
                if(e.Controlled<0||e.ControlSeconds[actor]>e.ControlSeconds[e.Controlled])e.Controlled=actor;
            }
            if(action==Event.Break)e.Interrupted=actor;
            if(support)
            {
                e.Defended=actor;
                if(critical && escapes[target]==null)
                {
                    escapes[target]=e;
                    rescuedAt[target]=tick;
                    rescuePosition[target]=point;
                    protector[target]=actor;
                }
            }
            // The scrubber must not fold a later hit into a previous timestamp.
            e.Append(new Moment(tick,actor,target,action,value,point),teams==null?rate:1);
        }

        // A retreat is credited only to an observed low-health ally receiving
        // actual healing/shield absorption, still alive and further toward
        // their base three seconds later. Losing sight invalidates the probe.
        internal bool Following(int seat)=>escapes[seat]!=null;
        internal void Follow(int tick,int seat,bool seenAlive,Vector2 now,Vector2 home)
        {
            var e=escapes[seat];
            if(e==null)return;
            if(!seenAlive){escapes[seat]=null;return;}
            if(tick<rescuedAt[seat]+3*rate)return;
            escapes[seat]=null;
            if(Vector2.Distance(now,home)+3>Vector2.Distance(rescuePosition[seat],home))return;
            e.Escorted=protector[seat];
            e.Last=tick;
            e.Append(new Moment(tick,protector[seat],seat,Event.Retreat,0,now),rate);
        }

        internal readonly struct HighlightCard
        {
            internal readonly int Fight,Tick,Controlled;
            internal readonly float Damage,Protected;
            internal HighlightCard(int fight,int tick,int controlled,float damage,float protection)
            {Fight=fight;Tick=tick;Controlled=controlled;Damage=damage;Protected=protection;}
        }

        // Include support actions even if no hero was killed. Multi-target CC
        // is the count of distinct observed targets on a single simulation tick.
        internal HighlightCard PersonalCard(int seat)
        {
            int best=Highlight(seat);
            if(best<0)return new HighlightCard(-1,0,0,0,0);
            var battle=Fights[best];
            int targets=0,active=-1,tick=battle.First,maximum=0;
            float protection=0,peak=-1;
            foreach(var m in battle.Timeline)
            {
                if(m.Actor!=seat)continue;
                if(m.Action==Event.Control)
                {
                    if(active!=m.Tick){active=m.Tick;targets=0;}
                    targets|=1<<m.Target;
                    int count=0;
                    for(int bits=targets;bits!=0;bits&=bits-1)count++;
                    maximum=Math.Max(maximum,count);
                }
                if(m.Action==Event.Heal || m.Action==Event.Shield)protection+=m.Value;
                float weight=m.Value;
                if(m.Action==Event.Kill || m.Action==Event.Break || m.Action==Event.Retreat)weight+=500;
                if(weight>peak){peak=weight;tick=m.Tick;}
            }
            return new HighlightCard(best,tick,maximum,battle.Damage[seat],protection);
        }

        internal int Highlight(int seat)
        {
            int best=-1;
            float high=-1;
            for(int i=0;i<Fights.Count;i++)
            {
                var f=Fights[i];
                if(!f.Includes(seat))continue;
                float score=f.Damage[seat]+f.Kills*120;
                foreach(var m in f.Timeline)
                {
                    if(m.Actor!=seat)continue;
                    if(m.Action==Event.Shield || m.Action==Event.Heal)score+=m.Value;
                    if(m.Action==Event.Control)score+=120;
                }
                if(f.Escorted==seat || f.Interrupted==seat)score+=500;
                if(f.Finisher==seat)score+=300;
                if(score>high){high=score;best=i;}
            }
            return best;
        }
    }
}
