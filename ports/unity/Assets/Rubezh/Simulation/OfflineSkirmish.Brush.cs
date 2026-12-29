#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    public sealed partial class OfflineSkirmish
    {
        public readonly struct Brush
        {
            public readonly Vector2 Center, Radii;
            public readonly int Group;
            public Brush(Vector2 center, Vector2 radii,int group=0)
            {
                if (!(radii.X > 0) || !(radii.Y > 0) || float.IsInfinity(radii.X) || float.IsInfinity(radii.Y) ||
                    float.IsNaN(center.X) || float.IsNaN(center.Y) || float.IsInfinity(center.X) || float.IsInfinity(center.Y) || group<0)
                    throw new ArgumentOutOfRangeException(nameof(radii));
                Center = center; Radii = radii; Group=group;
            }

            internal bool Contains(Vector2 position) => ((position - Center) / Radii).LengthSquared() <= 1f;
        }

        public enum VisibilityState { Visible, Hidden, Concealed, Invisible, Revealed, LastKnown }
        private uint[] forcedRevealThrough = Array.Empty<uint>();
        private uint[] invisibleThrough = Array.Empty<uint>();
        private bool[] enemySawDeath = Array.Empty<bool>();
        private Brush[] brush = Array.Empty<Brush>();
        private int[] brushGroups=Array.Empty<int>();
        private uint[] revealedThrough = Array.Empty<uint>();
        private uint revealTicks, brushTransitionTicks;
        private uint[] transitionThrough = Array.Empty<uint>();
        private int[] beforeBrush = Array.Empty<int>();
        private Vector2[] beforePosition = Array.Empty<Vector2>();
        private bool[] beforeSeen = Array.Empty<bool>();
        private bool skillBrushTransitionPending;
        private float heroSight, creepSight;

        public bool UsesTeamVision => heroSight > 0f;
        public float HeroSightRadius => heroSight;
        public float CreepSightRadius => creepSight;

        public void ConfigureBrush(IReadOnlyList<Brush> zones, float revealSeconds, float heroSightRadius = 0f, float creepSightRadius = 0f, float transitionSeconds = 0f)
        {
            if (TickIndex != 0) throw new InvalidOperationException("Set up brush before the match.");
            if (float.IsNaN(heroSightRadius) || float.IsInfinity(heroSightRadius) || heroSightRadius < 0f ||
                float.IsNaN(creepSightRadius) || float.IsInfinity(creepSightRadius) || creepSightRadius < 0f ||
                (heroSightRadius == 0f) != (creepSightRadius == 0f))
                throw new ArgumentOutOfRangeException(nameof(heroSightRadius));
            if(!(revealSeconds>=0f && revealSeconds<=120f))throw new ArgumentOutOfRangeException(nameof(revealSeconds));
            if (float.IsNaN(transitionSeconds) || float.IsInfinity(transitionSeconds) || transitionSeconds < 0f || transitionSeconds > 1f)
                throw new ArgumentOutOfRangeException(nameof(transitionSeconds));
            heroSight = heroSightRadius; creepSight = creepSightRadius;
            brushTransitionTicks = SkillTiming.Ticks(transitionSeconds);
            transitionThrough = new uint[hp.Length];
            beforeBrush = new int[hp.Length];
            beforePosition = new Vector2[hp.Length];
            beforeSeen = new bool[hp.Length];
            brush = new Brush[zones.Count];
            brushGroups=new int[zones.Count];
            var shared=new Dictionary<int,int>();
            for(int i=0;i<zones.Count;i++)
            {
                // Recheck default structs and preserve the original
                // independent identity when no explicit group was authored.
                var zone=zones[i];
                brush[i]=new Brush(zone.Center,zone.Radii,zone.Group);
                brushGroups[i]=i;
                if(zone.Group==0)continue;
                if(shared.TryGetValue(zone.Group,out int group))brushGroups[i]=group;
                else shared.Add(zone.Group,i);
            }
            revealedThrough = new uint[hp.Length];
            forcedRevealThrough = new uint[hp.Length];
            invisibleThrough = new uint[hp.Length];
            enemySawDeath = new bool[hp.Length];
            revealTicks = (uint)MathF.Ceiling(Math.Max(0f, revealSeconds) * MatchMotion.TickRate);
            if (Neutrals != null) Neutrals.CanSeeHero = CanNeutralSeeHero;
        }

        private int BrushAt(Vector2 position)
        {
            for (int i = 0; i < brush.Length; ++i)
                if (brush[i].Contains(position)) return brushGroups[i];
            return -1;
        }

        public bool CanSeeHero(int team, int index)
        {
            var state=HeroVisibility(team,index);
            return state is VisibilityState.Visible or VisibilityState.Revealed;
        }

        // Canonical state for live entities. A corpse is not a vision source
        // or a target and uses a separate, witnessed presentation rule.
        public VisibilityState HeroVisibility(int team,int index)
        {
            var target=motion.HeroAt(index);
            if(target.Spec.Team==team)return VisibilityState.Visible;
            if(hp[index]<=0f)return UsesTeamVision?VisibilityState.Hidden:VisibilityState.Visible;
            if(Watch?.Holding(index)==true)return VisibilityState.Revealed;
            bool revealed=(revealedThrough.Length>index && revealedThrough[index]>TickIndex) ||
                (transitionThrough.Length>index && transitionThrough[index]>TickIndex);
            if(!UsesTeamVision)
                return brush.Length==0 || revealed || CanSeePoint(team,target.Position,target.Spec.BodyRadius) ?
                    VisibilityState.Visible : VisibilityState.Concealed;
            if(forcedRevealThrough[index]>TickIndex)return VisibilityState.Revealed;
            if(invisibleThrough[index]>TickIndex)return VisibilityState.Invisible;
            int zone=BrushAt(target.Position);
            if(TeamSees(team,target.Position,target.Spec.BodyRadius,revealed?-1:zone))
                return revealed?VisibilityState.Revealed:VisibilityState.Visible;
            return zone>=0?VisibilityState.Concealed:VisibilityState.Hidden;
        }

        // A two-team match needs one enemy-only reveal timer per hero.
        // This is a genuine detection effect, not the ordinary self reveal
        // on attacking, which still requires a friendly source in range.
        internal void RevealToTeam(int team,int index,float seconds)
        {
            if(!UsesTeamVision || seconds<=0f || team==motion.HeroAt(index).Spec.Team || hp[index]<=0f)return;
            forcedRevealThrough[index]=Math.Max(forcedRevealThrough[index],TickIndex+SkillTiming.Ticks(seconds));
        }

        internal void GrantInvisibility(int index,float seconds)
        {
            if(!UsesTeamVision || hp[index]<=0f || seconds<=0f)return;
            invisibleThrough[index]=Math.Max(invisibleThrough[index],TickIndex+SkillTiming.Ticks(seconds));
        }

        internal void CaptureDeathVisibility(int index)
        {
            if(UsesTeamVision)enemySawDeath[index]=CanSeeHero(1-motion.HeroAt(index).Spec.Team,index);
        }

        public bool CanSeeCorpse(int team,int index)
        {
            if(hp[index]>0f)return false;
            var target=motion.HeroAt(index);
            return !UsesTeamVision || target.Spec.Team==team ||
                (enemySawDeath[index] && CanSeePoint(team,target.Position,target.Spec.BodyRadius));
        }

        private void ResetVisionLife(int index)
        {
            if(revealedThrough.Length<=index)return;
            revealedThrough[index]=transitionThrough[index]=forcedRevealThrough[index]=invisibleThrough[index]=0;
            enemySawDeath[index]=false;
        }

        // The crossed eye is only a local player's factual concealment state,
        // never an estimate based on which enemy happens to be rendered.
        public bool InBrush(int index) => hp[index] > 0f && BrushAt(motion.HeroAt(index).Position) >= 0;

        public bool IsConcealedByBrush(int index) => InBrush(index) &&
            !CanSeeHero(1 - motion.HeroAt(index).Spec.Team, index);

        internal void CaptureBrushTransitions()
        {
            // A map can disable the concealment grace period while bots
            // still need the start-of-step sight sample for projectile aim.
            if (!UsesTeamVision || (brushTransitionTicks == 0 && !TracksBotMotion)) return;
            for (int i = 0; i < hp.Length; i++)
            {
                var h = motion.HeroAt(i);
                beforePosition[i] = h.Position;
                beforeBrush[i] = hp[i] > 0f ? BrushAt(h.Position) : -1;
                beforeSeen[i] = false;
            }
            // Only a nearby enemy hero can trigger the mutual-vision delay.
            // Avoid repeated full team sight tests when teams are far apart.
            for (int i = 0; i < hp.Length; i++)
            {
                if (hp[i] <= 0f) continue;
                var h = motion.HeroAt(i);
                for (int j = 0; j < hp.Length; j++)
                {
                    if (hp[j] <= 0f) continue;
                    var enemy = motion.HeroAt(j);
                    if (enemy.Spec.Team == h.Spec.Team) continue;
                    float reach = heroSight + Math.Min(h.Spec.BodyRadius, enemy.Spec.BodyRadius);
                    if (Vector2.DistanceSquared(beforePosition[i], beforePosition[j]) > reach * reach) continue;
                    // A nearby enemy in open ground or the same brush is
                    // already a sufficient witness. Only concealed targets
                    // require the more expensive full-team sight query.
                    if (!motion.HasVisionBlockers && invisibleThrough[i]<=TickIndex &&
                        (beforeBrush[i] < 0 || beforeBrush[i] == beforeBrush[j] ||
                        revealedThrough[i] > TickIndex || transitionThrough[i] > TickIndex))
                        beforeSeen[i] = true;
                    else
                        beforeSeen[i] = CanSeeHero(1 - h.Spec.Team, i);
                    break;
                }
            }
        }

        internal void ApplyBrushTransitions()
        {
            if (!UsesTeamVision || brushTransitionTicks == 0) return;
            for (int i = 0; i < hp.Length; i++)
            {
                if (hp[i] <= 0f) continue;
                var h = motion.HeroAt(i);
                int zone = BrushAt(h.Position);
                if (zone == beforeBrush[i]) continue;
                for (int j = 0; j < hp.Length; j++)
                {
                    if (hp[j] <= 0f || !beforeSeen[j]) continue;
                    var other = motion.HeroAt(j);
                    if (other.Spec.Team == h.Spec.Team) continue;
                    // The short delay cannot be triggered by an unobserved
                    // opponent. Both heroes had vision of each other and
                    // were within normal hero sight before crossing.
                    float reach = heroSight + Math.Min(h.Spec.BodyRadius, other.Spec.BodyRadius);
                    if (!beforeSeen[i] || Vector2.DistanceSquared(beforePosition[i], beforePosition[j]) > reach * reach ||
                        !motion.ClearSight(beforePosition[i],beforePosition[j]))
                        continue;
                    if (zone >= 0)
                        transitionThrough[i] = Math.Max(transitionThrough[i], TickIndex + brushTransitionTicks);
                    if (beforeBrush[i] >= 0 && beforeBrush[j] == beforeBrush[i] &&
                        BrushAt(other.Position) == beforeBrush[i])
                        transitionThrough[j] = Math.Max(transitionThrough[j], TickIndex + brushTransitionTicks);
                }
            }
        }

        // Ordinary skill ticks do not move a hero. Capture a second sight
        // snapshot only immediately before the first actual skill dash.
        private void CaptureSkillBrushTransition()
        {
            if (skillBrushTransitionPending || !UsesTeamVision || brushTransitionTicks == 0) return;
            CaptureBrushTransitions();
            skillBrushTransitionPending = true;
        }

        private void ApplySkillBrushTransitions()
        {
            if (!skillBrushTransitionPending) return;
            ApplyBrushTransitions();
            skillBrushTransitionPending = false;
        }

        internal bool CanNeutralSeeHero(int index) =>
            (!UsesTeamVision || invisibleThrough[index]<=TickIndex) &&
            (brush.Length == 0 || revealedThrough[index] > TickIndex || BrushAt(motion.HeroAt(index).Position) < 0);

        // Position and spawn/capture announcements are public map facts;
        // combat phase, health and automatic target selection are not.
        public bool CanSeeGuardian(int team) => Guardian is { BodyPresent:true } boss &&
            (!UsesTeamVision || CanSeePoint(team,boss.Position,boss.Radius));

        public bool GuardianDangerFor(int index)
        {
            var actor=motion.HeroAt(index);
            return hp[index]>0f && CanSeeGuardian(actor.Spec.Team) &&
                Guardian is { Phase:GuardianEncounter.Stance.Windup } boss &&
                Vector2.Distance(actor.Position,boss.Position)<=boss.Balance.attack_range+2f;
        }

        private bool TryVisibleGuardianAttack(MatchMotion.HeroState actor,float range,float damage) =>
            Guardian?.CanAutoAttack(actor,range,TickIndex)==true && CanSeeGuardian(actor.Spec.Team) &&
            Guardian.ReceiveHit(this,actor,damage);

        public bool CanSeePoint(int team, Vector2 point, float radius = 0f)
        {
            if (UsesTeamVision) return TeamSees(team, point, radius, BrushAt(point));
            int zone = BrushAt(point);
            if (zone < 0) return true;
            for (int i = 0; i < hp.Length; i++)
            {
                var scout = motion.HeroAt(i);
                if (hp[i] > 0f && scout.Spec.Team == team && BrushAt(scout.Position) == zone) return true;
            }
            return Lanes?.StructureReveals(team, point, radius) == true;
        }

        // A reveal bypasses brush concealment, never distance. Each side
        // sees a target through a living ally, a living wave or a friendly structure.
        private bool RoamerSoleVisionSource(int scout,int target)
        {
            if(!UsesTeamVision||hp[scout]<=0f||hp[target]<=0f||forcedRevealThrough[target]>TickIndex||Watch?.Holding(target)==true||
                invisibleThrough[target]>TickIndex)return false;
            var observer=motion.HeroAt(scout);var other=motion.HeroAt(target);
            int zone=revealedThrough[target]>TickIndex||transitionThrough[target]>TickIndex?-1:BrushAt(other.Position);
            float reach=heroSight+other.Spec.BodyRadius;
            if(Vector2.DistanceSquared(observer.Position,other.Position)>reach*reach||
                (zone>=0&&BrushAt(observer.Position)!=zone)||!motion.ClearSight(observer.Position,other.Position))return false;
            return !TeamSees(observer.Spec.Team,other.Position,other.Spec.BodyRadius,zone,scout);
        }

        private bool TeamSees(int team, Vector2 point, float radius, int zone,int excluded=-1,bool ignoreWatch=false)
        {
            float extra = Math.Max(0f, radius);
            float heroReach = heroSight + extra;
            float heroReachSq = heroReach * heroReach;
            for (int i = 0; i < hp.Length; i++)
            {
                if(i==excluded||hp[i]<=0f)continue;
                var scout = motion.HeroAt(i);
                if (scout.Spec.Team != team ||
                    !(Vector2.DistanceSquared(scout.Position, point) <= heroReachSq) ||
                    (zone >= 0 && BrushAt(scout.Position) != zone) ||
                    !motion.ClearSight(scout.Position,point)) continue;
                return true;
            }
            if(KitVisionSees(team,point,radius,zone))return true;
            if(!ignoreWatch&&Watch!=null&&zone<0&&WatchVision(team,point,radius))return true;
            // Passive tower and wave sight covers open ground only. A scout
            // inside this group or an explicit reveal is required in brush.
            if (Lanes == null) return false;
            if (zone < 0 && Lanes.StructureReveals(team, point, radius,motion)) return true;
            float creepReach = creepSight + extra;
            float creepReachSq = creepReach * creepReach;
            // The live list is read synchronously; indexed iteration avoids
            // boxing its IReadOnlyList enumerator in every sight query.
            var creeps=Lanes.Creeps;
            for(int i=0;i<creeps.Count;i++)
            {
                var creep=creeps[i];
                if(creep.Health<=0f||creep.Team!=team||(creep.IsSummon&&creep.SummonSight<=0f)||
                    !(Vector2.DistanceSquared(creep.Position,point)<=(creep.IsSummon?(creep.SummonSight+extra)*(creep.SummonSight+extra):creepReachSq)) ||
                    (zone>=0 && (!creep.IsSummon || BrushAt(creep.Position)!=zone)) ||
                    !motion.ClearSight(creep.Position,point)) continue;
                return true;
            }
            return false;
        }

        private void RevealHero(int index)
        {
            if(revealedThrough.Length<=index)return;
            revealedThrough[index] = TickIndex + revealTicks;
            // Offensive actions end the current ordinary invisibility.
            // A skill that grants it applies the effect after its own cast.
            invisibleThrough[index]=0;
        }

        #region River watch (local opt-in only)
        [Serializable]
        public sealed class RiverWatchRules
        {
            public bool enabled;
            public float[] post=Array.Empty<float>();
            public float radius,largest_body,leeway,sight,ally_range,health_fraction,path_seconds;
            public int period_seconds,last_seconds,window_seconds,claim_ticks,remove_ticks,duration_ticks;
            internal bool Valid=>post is {Length:2}&&Math.Abs(post[0])<35&&Math.Abs(post[1])<35&&
                radius>0&&largest_body>0&&leeway>0&&leeway<radius&&sight>=radius&&sight<=10&&
                health_fraction>0&&health_fraction<=1&&ally_range>0&&path_seconds>0&&
                period_seconds>0&&last_seconds>=period_seconds&&last_seconds<=1800&&
                window_seconds>0&&window_seconds<period_seconds&&claim_ticks>0&&remove_ticks>0&&
                claim_ticks<=window_seconds*MatchMotion.TickRate&&duration_ticks>remove_ticks&&
                duration_ticks<(period_seconds-window_seconds)*MatchMotion.TickRate;
        }

        internal sealed class RiverWatch
        {
            internal struct Channel
            {
                internal uint Start;
                internal int Site,Progress;
                internal Vector2 Anchor;
                internal bool Removing;
            }
            internal readonly RiverWatchRules Rules;
            internal readonly Vector2[] Sites;
            internal readonly bool Bots;
            internal readonly Channel[] Active=new Channel[10];
            internal readonly int[] Owner={-1,-1};
            internal readonly uint[] Until=new uint[2],Claimed=new uint[2],ClearedAt=new uint[2];
            internal readonly int[] Head=new int[4],Completing=new int[2];
            internal readonly int[] BotGoal=new int[10];
            internal readonly uint[] LeaveAt=new uint[10];
            internal readonly bool[,] Observed=new bool[2,10];
            internal int Attempts,Interruptions,Captures,Disabled,Contests,Contacts;
            internal int BotAttempts,BotStarts;
            internal uint BotTicks;
            internal float StructureCost;
            internal RiverWatch(RiverWatchRules rules,bool bots)
            {
                Rules=rules;Bots=bots;
                var point=new Vector2(rules.post[0],rules.post[1]);
                Sites=new[]{point,-point};
                Array.Fill(BotGoal,-1);
            }
            internal uint Period=>(uint)Rules.period_seconds*MatchMotion.TickRate;
            internal uint Window=>(uint)Rules.window_seconds*MatchMotion.TickRate;
            internal uint Cycle(uint now)=>now/Period*Period;
            internal bool Open(uint now)
            {
                uint cycle=Cycle(now);
                return cycle!=0&&cycle<=Rules.last_seconds*MatchMotion.TickRate&&now-cycle<Window;
            }
            internal bool Holding(int seat)=>Active[seat].Start>0;
            internal bool Live(int site,uint now)=>Owner[site]>=0&&Until[site]>now;
            internal bool Available(int team,int site,uint now)=>Live(site,now)?Owner[site]!=team:
                Open(now)&&Claimed[team]!=Cycle(now);
            internal void Stop(int i,bool interrupted=true)
            {
                if(interrupted&&Holding(i))Interruptions++;
                Active[i]=default;BotGoal[i]=-1;LeaveAt[i]=0;
            }
            internal void Write(System.IO.BinaryWriter w)
            {
                w.Write(Bots);
                for(int j=0;j<2;j++)
                {
                    w.Write(Sites[j].X);w.Write(Sites[j].Y);w.Write(Owner[j]);
                    w.Write(Until[j]);w.Write(Claimed[j]);w.Write(ClearedAt[j]);
                }
                for(int i=0;i<Active.Length;i++)
                {
                    var a=Active[i];
                    w.Write(a.Site);w.Write(a.Start);w.Write(a.Progress);w.Write(a.Removing);
                    w.Write(a.Anchor.X);w.Write(a.Anchor.Y);w.Write(BotGoal[i]);w.Write(LeaveAt[i]);
                }
            }
        }
        internal RiverWatch? Watch {get;private set;}

        // Squared distance to a filled ellipse. The closest point satisfies
        // x_i = a_i² p_i / (lambda + a_i²), with one nonnegative multiplier.
        private static float BrushClearanceSq(Brush zone,Vector2 point)
        {
            var p=Vector2.Abs(point-zone.Center);
            if(zone.Contains(point))return 0;
            Vector2 square=zone.Radii*zone.Radii;
            float lo=0,hi=Math.Max(zone.Radii.X,zone.Radii.Y)*p.Length();
            for(int n=0;n<28;n++)
            {
                float mid=(lo+hi)*.5f;
                if((zone.Radii*p/(square+new Vector2(mid))).LengthSquared()>1)lo=mid;
                else hi=mid;
            }
            return Vector2.DistanceSquared(p,square*p/(square+new Vector2(lo)));
        }

        internal bool WatchGround(Vector2 point,float clearance,ArenaRoute[] routes)
        {
            if(!motion.IsBodyLegal(point,clearance)||Lanes==null||Guardian==null||Neutrals==null)return false;
            if(Vector2.Distance(point,Guardian.Position)<=clearance+Guardian.LairRadius||
                Neutrals.NearSpiritSite(point,clearance+Neutrals.WatchLeash))return false;
            for(int i=0;i<Neutrals.CampSiteCount;i++)
                if(Vector2.Distance(point,Neutrals.CampSitePosition(i))<=clearance+Neutrals.WatchCampLeash)return false;
            for(int i=0;i<Lanes.Objectives.BuildingCount;i++)
                if(Vector2.Distance(point,Lanes.Objectives.BuildingAt(i).Position)<=clearance+Lanes.DefenseReach(i))return false;
            foreach(var route in routes)if(route.DistanceTo(point)<=route.width*.5f+clearance)return false;
            foreach(var zone in brush)if(BrushClearanceSq(zone,point)<=clearance*clearance)return false;
            return true;
        }

        // Derive the first valid symmetric pair once at setup. Do not silently
        // move a published post when a map edit invalidates its coordinates.
        internal Vector2? FindWatchPair(RiverWatchRules rules,ArenaRoute[] routes)
        {
            float clearance=rules.radius+rules.largest_body;
            if(!rules.Valid||routes==null||routes.Length!=3||!UsesTeamVision)return null;
            for(int i=0;i<PlayerCount;i++)if(motion.HeroAt(i).Spec.BodyRadius>rules.largest_body)return null;
            var choices=new List<(int d,int x,int z)>();
            for(int x=-12;x<=12;x++)
            for(int z=-12;z<=12;z++)
                if(x*x+z*z<=144)choices.Add((x*x+z*z,x,z));
            choices.Sort();
            foreach(var q in choices)
            {
                var point=new Vector2(6+.25f*q.x,-6+.25f*q.z);
                if(WatchGround(point,clearance,routes)&&WatchGround(-point,clearance,routes))return point;
            }
            return null;
        }
        internal bool ConfigureWatch(RiverWatchRules rules,ArenaRoute[] routes,bool bots=true)
        {
            if(rules==null||!rules.enabled||TickIndex!=0||Watch!=null||IsRecordingReplay||Training!=null||
                Expedition!=null||authorityInputs!=null||!rules.Valid||Lanes?.HasThreeRoutes!=true||
                FindWatchPair(rules,routes)!=new Vector2(rules.post[0],rules.post[1]))return false;
            var watch=Watch=new RiverWatch(rules,bots);
            Lanes.StructureDamaged+=hit=>
            {
                if(hit.Hp<=0||Watch==null)return;
                var b=Lanes.Objectives.BuildingAt(hit.Index);
                if(b.IsCore)return;
                for(int i=0;i<PlayerCount;i++)
                    if(watch.BotGoal[i]>=0&&motion.HeroAt(i).Spec.Team==b.Team)
                    {watch.StructureCost+=hit.Hp;break;}
            };
            return true;
        }
        internal void DisableWatch()=>Watch=null;
        private bool WatchVision(int team,Vector2 point,float radius)
        {
            if(Watch is not {} watch||BrushAt(point)>=0)return false;
            float range=watch.Rules.sight+Math.Max(0,radius);
            for(int s=0;s<2;s++)
                if(watch.Owner[s]==team&&watch.Until[s]>TickIndex&&
                    Vector2.DistanceSquared(watch.Sites[s],point)<=range*range&&motion.ClearSight(watch.Sites[s],point))
                    return true;
            return false;
        }
        private bool WatchBlocked(int i,uint now)=>hp[i]<=0||blockActionUntil[i]>now||
            rosterKits[i].Rooted>now||KitTaunter(i,now)>=0||KitCasting(i,now)||IsSuppressed(i)||recall?.Active(i)==true;
        internal int NearbyPost(int seat)
        {
            if(Watch is not {} watch||Ended||(uint)seat>=PlayerCount||WatchBlocked(seat,TickIndex))return -1;
            var actor=motion.HeroAt(seat);
            for(int j=0;j<2;j++)
                if(watch.Available(actor.Spec.Team,j,TickIndex)&&
                    Vector2.DistanceSquared(actor.Position,watch.Sites[j])<=watch.Rules.radius*watch.Rules.radius)return j;
            return -1;
        }
        internal bool ApplyWatchInput(int seat,int site,bool confirm)=>
            seat==humanIndex&&!BotScrimmage&&HoldWatch(seat,site,confirm);
        internal bool HoldWatch(int seat,int site,bool confirm=false)
        {
            if(Watch is not {} watch||Ended||(uint)seat>=PlayerCount)return false;
            if(site==-1)
            {
                if(!watch.Holding(seat))return false;
                watch.Stop(seat);
            }
            else
            {
                if((uint)site>=2||watch.Holding(seat)||NearbyPost(seat)!=site||
                    invisibleThrough[seat]>TickIndex&&!confirm)return false;
                // The participant is public only while voluntarily channeling.
                if(invisibleThrough[seat]>TickIndex)BreakVeil(seat,-3);
                watch.Active[seat]=new RiverWatch.Channel{Start=TickIndex+1,Site=site,
                    Anchor=motion.HeroAt(seat).Position,Removing=watch.Live(site,TickIndex)};
                watch.Attempts++;
                if(!IsControlled(seat))watch.BotAttempts++;
            }
            RecordLocalReplayAction(ReplayActionKind.Watch,seat,site,confirm?1:0);
            return true;
        }

        private void ObserveWatchWave(int team,Vector2 point)
        {
            var w=Watch!;
            if(!w.Bots||!w.Open(TickIndex)||!CanSeePoint(1-team,point))return;
            int side=1-team;
            if(w.Claimed[side]==w.Cycle(TickIndex))return;
            // Last visible death of a wave within the roamer's sight radius.
            for(int i=0;i<PlayerCount;i++)
            {
                var h=motion.HeroAt(i);
                if(h.Spec.Team!=side||IsControlled(i)||PositionRole(i)!=ArenaRole.Roam||hp[i]<=0||
                    Vector2.DistanceSquared(h.Position,point)>heroSight*heroSight)continue;
                foreach(var unit in Lanes!.Creeps)
                    if(unit.Team==team&&unit.Health>0&&!unit.IsSummon&&
                        Vector2.DistanceSquared(unit.Position,h.Position)<=heroSight*heroSight&&
                        CanSeePoint(side,unit.Position,unit.BodyRadius))return;
                w.ClearedAt[side]=TickIndex;
                return;
            }
        }
        private bool WatchTowerThreat(int team)
        {
            var board=Lanes!.Objectives;
            for(int i=0;i<board.BuildingCount;i++)
            {
                var b=board.BuildingAt(i);
                if(b.Team==team&&!b.IsCore&&b.Health>0&&Lanes.TryVisiblePush(this,team,b,out _))return true;
            }
            return false;
        }
        private bool WatchBotMove(int i,out Vector2 direction)
        {
            direction=Vector2.Zero;
            var w=Watch!;
            if(!w.Bots||PositionRole(i)!=ArenaRole.Roam||!w.Open(TickIndex))return false;
            var actor=motion.HeroAt(i);
            int team=actor.Spec.Team;
            var rules=w.Rules;
            bool waiting=w.BotGoal[i]<0;
            int budget=(int)(rules.path_seconds*MatchMotion.TickRate);
            if(WatchBlocked(i,TickIndex)||hp[i]<rules.health_fraction*MaxHealth(i)||
                w.Claimed[team]==w.Cycle(TickIndex)||waiting&&(w.ClearedAt[team]==0||TickIndex-w.ClearedAt[team]>budget)||
                !waiting&&TickIndex-w.LeaveAt[i]>budget+rules.claim_ticks||WatchTowerThreat(team))
            {
                if(!waiting)w.Stop(i);
                return false;
            }
            if(w.Holding(i)){w.BotTicks++;return true;}
            int site=-1;
            float speed=actor.Spec.MoveSpeed*speedFactors[i];
            float best=speed*rules.path_seconds+rules.radius;
            for(int j=0;j<2;j++)
            {
                if(!waiting&&w.BotGoal[i]!=j||w.Live(j,TickIndex))continue;
                var delta=w.Sites[j]-actor.Position;
                float length=delta.Length();
                if(length>best)continue;
                bool ally=false;
                for(int k=0;k<PlayerCount;k++)
                {
                    var friend=motion.HeroAt(k);
                    if(k!=i&&friend.Spec.Team==team&&hp[k]>0&&Vector2.DistanceSquared(friend.Position,w.Sites[j])
                        <=rules.ally_range*rules.ally_range){ally=true;break;}
                }
                if(!ally)continue;
                bool occupied=false;
                for(int k=0;k<PlayerCount;k++)
                    if(w.Holding(k)&&w.Active[k].Site==j){occupied=true;break;}
                if(occupied)continue;
                // A direct, traversable path provides an upper bound on travel time.
                if(length>rules.radius)
                {
                    var end=motion.ForceOtherBody(actor.Position,delta/length,length,actor.Spec.BodyRadius);
                    if(Vector2.Distance(end,w.Sites[j])>rules.radius)continue;
                }
                site=j;best=length;
            }
            if(site<0){if(!waiting)w.Stop(i);return false;}
            if(waiting)
            {
                w.LeaveAt[i]=TickIndex;w.BotGoal[i]=site;w.BotStarts++;
                w.ClearedAt[team]=0;
            }
            if(best<=rules.radius)
            {
                if(!HoldWatch(i,site,true)){w.Stop(i);return false;}
            }
            else direction=Vector2.Normalize(w.Sites[site]-actor.Position);
            w.BotTicks++;
            return true;
        }

        private void FinishWatchTick()
        {
            var w=Watch!;
            uint now=TickIndex;
            if(now<w.Period)return;
            var rules=w.Rules;
            for(int site=0;site<2;site++)
                if(w.Owner[site]>=0&&w.Until[site]<=now)w.Owner[site]=-1;
            Array.Fill(w.Head,-1);Array.Fill(w.Completing,-1);
            // Resolve contacts and control before granting even the last tick.
            for(int i=0;i<PlayerCount;i++)
            {
                if(!w.Holding(i))
                {
                    if(w.BotGoal[i]>=0&&(!w.Open(now)||hp[i]<=0||now-w.LeaveAt[i]>rules.path_seconds*MatchMotion.TickRate))
                        w.Stop(i);
                    continue;
                }
                ref var a=ref w.Active[i];
                var actor=motion.HeroAt(i);
                int team=actor.Spec.Team;
                if(WatchBlocked(i,now)||lastShot[i]==now||combatHitTick[i]==now||invisibleThrough[i]>now||
                    HeroSkillCue(i,1)==now||HeroSkillCue(i,2)==now||HeroSkillCue(i,3)==now||
                    Vector2.DistanceSquared(actor.Position,a.Anchor)>rules.leeway*rules.leeway||
                    Vector2.DistanceSquared(actor.Position,w.Sites[a.Site])>rules.radius*rules.radius||
                    a.Removing!=w.Live(a.Site,now)||!w.Available(team,a.Site,now))
                {w.Stop(i);continue;}
                ref int first=ref w.Head[a.Site*2+team];
                if(first<0||w.Active[first].Start>a.Start)first=i;
            }

            for(int i=0;i<PlayerCount;i++)
            {
                if(!w.Holding(i))continue;
                ref var a=ref w.Active[i];
                int team=motion.HeroAt(i).Spec.Team;
                if(w.Head[a.Site*2+team]!=i){a.Progress=0;continue;}
                if(w.Head[a.Site*2+1-team]>=0)
                {
                    if(a.Progress>0)w.Contests++;
                    a.Progress=0;continue;
                }
                if(++a.Progress<(a.Removing?rules.remove_ticks:rules.claim_ticks))continue;
                if(a.Removing)
                {
                    w.Owner[a.Site]=-1;w.Until[a.Site]=now;w.Disabled++;
                    w.Stop(i,false);
                    continue;
                }
                ref int candidate=ref w.Completing[team];
                if(candidate<0||a.Start<w.Active[candidate].Start||
                    a.Start==w.Active[candidate].Start&&(a.Site^team)<(w.Active[candidate].Site^team))candidate=i;
            }
            for(int team=0;team<2;team++)
            {
                int i=w.Completing[team];
                if(i<0)continue;
                int site=w.Active[i].Site;
                w.Owner[site]=team;w.Until[site]=now+(uint)rules.duration_ticks;w.Claimed[team]=w.Cycle(now);
                w.Captures++;
                for(int j=0;j<PlayerCount;j++)
                    if(w.Holding(j)&&!w.Active[j].Removing&&motion.HeroAt(j).Spec.Team==team)w.Stop(j,j!=i);
            }

            // Count first contacts for QA without attributing reveals to a hero.
            for(int site=0;site<2;site++)
            {
                int team=w.Owner[site];
                if(team<0)continue;
                for(int i=0;i<PlayerCount;i++)
                {
                    var target=motion.HeroAt(i);
                    if(target.Spec.Team==team||hp[i]<=0||invisibleThrough[i]>now||forcedRevealThrough[i]>now||
                        w.Holding(i)||w.Observed[site,i])continue;
                    if(!WatchVision(team,target.Position,target.Spec.BodyRadius)||
                        TeamSees(team,target.Position,target.Spec.BodyRadius,-1,ignoreWatch:true))continue;
                    w.Observed[site,i]=true;w.Contacts++;
                }
            }
        }
        #endregion

        // A camera bookmark has no input owner and never participates in vision.
        // Pin a formation by its birth tick, even when two waves share a lane.
        internal sealed class FallenView
        {
            internal int Ally {get;private set;}=-1;
            internal int Lane {get;private set;}=-1;
            internal bool Active {get;private set;}
            internal bool Lost {get;private set;}
            internal Vector2 Point {get;private set;}
            private uint birth;
            private bool spaceBlocked,returnOnAction;

            internal void Begin(Vector2 home)
            {
                if(Active)return;
                Active=returnOnAction=true;
                Focus(home);
            }
            internal void Focus(Vector2 point)
            {
                Ally=Lane=-1;
                Point=point;
                Lost=false;
                birth=0;
            }
            internal bool Observe(OfflineSkirmish scene,int seat)
            {
                if(!Active||(uint)seat>=scene.PlayerCount)return false;
                var player=scene.PlayerAt(seat);
                if(!player.Alive||player.Hero.Spec.Team!=scene.LocalTeam)return false;
                Focus(player.Hero.Position);
                Ally=seat;
                return true;
            }
            private static uint Front(OfflineSkirmish scene,int lane)
            {
                if(scene.Lanes==null||(uint)lane>=3)return 0;
                uint first=0;
                foreach(var c in scene.Lanes.Creeps)
                    if(c.Team==scene.LocalTeam&&c.Route==lane&&c.Health>0&&c.ReviewWave>0&&
                        (first==0||c.ReviewWave<first))first=c.ReviewWave;
                return first;
            }
            internal bool Available(OfflineSkirmish scene,int lane)=>Active&&Front(scene,lane)>0;
            internal bool WatchLane(OfflineSkirmish scene,int lane)
            {
                uint selected=Active?Front(scene,lane):0;
                if(selected==0)return false;
                Focus(Point);
                Lane=lane;
                birth=selected;
                Track(scene);
                return true;
            }
            internal Vector2 Track(OfflineSkirmish scene)
            {
                if(Ally>=0)
                {
                    if(!Observe(scene,Ally)){Ally=-1;Lost=true;}
                }
                else if(Lane>=0)
                {
                    Vector2 center=Vector2.Zero;
                    int count=0;
                    if(scene.Lanes!=null)
                        foreach(var c in scene.Lanes.Creeps)
                            if(c.Team==scene.LocalTeam&&c.Route==Lane&&c.Health>0&&c.ReviewWave==birth)
                            {center+=c.Position;count++;}
                    if(count>0)Point=center/count;
                    else {Lane=-1;Lost=true;}
                }
                return Point;
            }
            internal static bool ShowReturn(uint respawn,uint tick)=>
                respawn>tick&&respawn-tick<=2*MatchMotion.TickRate;
            internal bool Attack(bool alive,bool held)
            {
                if(!held)spaceBlocked=false;
                else if(!alive)spaceBlocked=true;
                return alive&&held&&!spaceBlocked;
            }
            internal bool FirstAction(bool playing,bool hasCommand)
            {
                if(!playing||!hasCommand||!returnOnAction)return false;
                returnOnAction=false;
                return true;
            }
            internal void Revive()
            {
                Active=false;
                Focus(default);
            }
        }

    }
}
