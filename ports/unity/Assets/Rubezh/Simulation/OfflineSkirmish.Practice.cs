#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    // Local exercises only. No wire command can enter practice, grant currency
    // or change a match already in progress. A retry creates a new simulation.
    public sealed partial class OfflineSkirmish
    {
        internal const int PracticeBonusGold=20000;
        public enum Exercise { Dummy, Wave, Moving, Rescue, Cover, Siege }
        public enum DrillEvent { Cast, Hit, Control, Released, Trait, Cancel, Reject, Restore, Hide, Visible, Miss }
        public sealed class Drill
        {
            public readonly Exercise Mode;
            public readonly int Me, Ally, Enemy, Other;
            public int Hits, SecondHits, Casts, Cancels, Rejected, Traits, Misses, FollowUps;
            public float Damage, SecondaryDamage, LastRange, LastError, Cooldown;
            public uint FirstResponse, Preventive, ControlTicks, OverlapTicks;
            public int ConnectedZones;
            internal Trial? Lesson;
            internal Race? Racer;
            internal double HealAtPress,ShieldAtPress;
            internal double ProtectedAlly;
            public double HealedSelf, HealedAlly, Absorbed, CreepDamage, SiegeDamage;
            public bool Visible, StructureReady;
            internal bool WaveReady, Controlled;
            internal readonly uint[] LastStrike = new uint[10];
            internal Vector2 Origin, Prediction;
            internal readonly Vector2[] Starting = new Vector2[10], Facing = new Vector2[10];
            public readonly List<(uint Tick,DrillEvent Kind,int Value)> Events=new List<(uint,DrillEvent,int)>(24);
            internal Drill(Exercise mode,int me,int ally,int enemy,int other)
            { Mode=mode;Me=me;Ally=ally;Enemy=enemy;Other=other; }
            internal void Log(uint tick,DrillEvent kind,int value=0)
            {
                if(Events.Count>=24)Events.RemoveAt(0);
                Events.Add((tick,kind,value));
            }
        }
        // A trial advances on confirmed effects, never on a button press. Lowercase
        // markers require two different victims in the *same* cast. This state exists only in a local exercise.
        internal enum Mission { None, Pursuit, Rescue, Retreat }
        internal static Mission DailyMission(string id)=>id switch
        {
            "tikhon" or "lada"=>Mission.Rescue,
            "mgla" or "klin" or "strizh" or "veya"=>Mission.Retreat,
            _=>Mission.Pursuit
        };
        internal sealed class Trial
        {
            internal readonly string Steps;
            internal readonly int Tier;
            internal readonly bool Demo;
            internal readonly Mission Goal;
            internal bool Objective=>Goal!=Mission.None&&Progress==Steps.Length;
            internal int Strikes;
            internal uint ComboAt;
            internal bool Failed;
            internal uint Finished,NextDemo=22;
            internal int Progress;
            internal readonly byte[] Victims=new byte[3];
            internal int Wrong;
            internal bool AwaitHit,MovingHook;
            internal Trial(string steps,int tier,bool demo,Mission goal)
            { Steps=steps;Tier=tier;Demo=demo;Goal=goal; }
            internal char Current=>Progress<Steps.Length?Steps[Progress]:'-';
            internal int Slot=>Button(Current);
            internal static int Button(char c)=>c switch{'b'=>2,'c'=>3,_=>c-'0'};
            internal static int Seconds(int tier,bool daily=false)=>daily?50-tier*10:tier==0?24:tier==1?14:8;
            internal uint Limit=>(uint)(Seconds(Tier,Goal!=Mission.None)*MatchMotion.TickRate);
            internal int Stars=>Finished==0||Finished>Limit||Demo?0:
                1+(Finished<=Limit*3/4?1:0)+(Wrong==0?1:0);
            internal void Confirm(uint tick)
            {
                if(Finished!=0 || tick>Limit)return;
                Progress++;
                AwaitHit=false;
                NextDemo=tick+24;
                if(Progress==Steps.Length)
                {
                    ComboAt=tick;
                    if(Goal==Mission.None)Finished=tick;
                }
            }
        }

        // Every kit has an introduction, follow-up and three-step combination.
        // Tikhon's shield must absorb a real incoming strike; both healers must
        // restore a teammate. Iskra's bounce and area spells can require a pair.
        internal static string TrialCode(string hero,int index)
        {
            string book=hero switch
            {
                "granit"=>"1 12 123", "iskra"=>"1 b3 1b3", "asteria"=>"1 2c 12c",
                "omela"=>"2 21 21c", "gorn"=>"1 23 213", "ratibor"=>"2 23 123",
                "mgla"=>"1 12 312", "lada"=>"3 12 123", "tikhon"=>"1 23 231",
                "strizh"=>"1 21 321", "veya"=>"1 2c 12c", "klin"=>"1 12 123",
                _=>""
            };
            return book.Length==0||(uint)index>=3?"":book.Split(' ')[index];
        }

        internal static Exercise TrialMode(string hero,int index)
        {
            if(hero is "lada" or "tikhon")return Exercise.Rescue;
            if(index>0 && hero is "iskra" or "asteria" or "omela" or "veya")return Exercise.Moving;
            return Exercise.Dummy;
        }

        internal void SelectTrial(int index,int tier,bool demo,bool daily=false)
        {
            var d=Training??throw new InvalidOperationException("Trial requires practice");
            string id=HeroKey(d.Me),steps=TrialCode(id,index);
            if(TickIndex!=0||d.Lesson!=null||(uint)tier>=3||steps.Length==0||d.Mode!=TrialMode(id,index))
                throw new InvalidOperationException("Invalid trial");
            d.Lesson=new Trial(steps,tier,demo,daily?DailyMission(id):Mission.None){MovingHook=id=="granit"};
            if(daily&&d.Mode==Exercise.Rescue)hp[d.Ally]=MaxHealth(d.Ally)*.8f;
            // Give the hero room for a visible approach and a clear throwing line.
            // Fixed stations keep the console demo and the player's retry identical.
            var forward=LocalTeam==0?Vector2.UnitY:-Vector2.UnitY;
            float range=d.Mode==Exercise.Rescue?2.45f:id=="ratibor"?3.6f:5f;
            void Place(int seat,Vector2 point)
            {
                motion.PracticePlace(seat,point,-forward);
                d.Starting[seat]=motion.HeroAt(seat).Position;
            }
            Place(d.Enemy,forward*range);
            if(d.Mode==Exercise.Moving)Place(d.Other,forward*range+Vector2.UnitX*1.65f);
        }

        private AuthorityInput TrialDemo(Drill d,Trial t)
        {
            if(t.Finished>0||t.Failed)return default;
            if(t.Objective)
            {
                if(t.Goal==Mission.Retreat)
                    return new AuthorityInput((LocalTeam==0?-1f:1f)*Vector2.UnitY,false);
                var toward=motion.HeroAt(d.Enemy).Position-motion.HeroAt(d.Me).Position;
                return new AuthorityInput(toward.Length()>attacks[d.Me].Range?toward:Vector2.Zero,
                    true,target:new CombatTarget(AttackMode.Hero,d.Enemy));
            }
            if(TickIndex<t.NextDemo)return default;
            int slot=t.Slot;
            var kit=rosterKits[d.Me].Spec!.skills[slot-1];
            Vector2 delta=motion.HeroAt(d.Enemy).Position-motion.HeroAt(d.Me).Position;
            Vector2? aim=kit.kind switch
            {
                "aoe" when kit.place_frac>0f=>(delta+(t.Current=='c'?Vector2.UnitX*.8f:Vector2.Zero))/kit.range,
                "projectile"=>delta,
                "dash" when kit.damage==0f=>Vector2.UnitX,
                "dash"=>DashAim(kit,delta),
                "shield" when kit.target=="ally"=>motion.HeroAt(d.Ally).Position-motion.HeroAt(d.Me).Position,
                _=>null
            };
            t.NextDemo=TickIndex+30;
            return new AuthorityInput(Vector2.Zero,false,slot,aim);
        }

        private void ObserveTrial(Drill d,Trial t,int slot)
        {
            if(t.Finished!=0||t.Failed||TickIndex>t.Limit)return;
            if(t.Goal==Mission.Rescue&&hp[d.Ally]<=0f){t.Failed=true;return;}
            if(t.Goal!=Mission.None&&hp[d.Me]<=0f){t.Failed=true;return;}
            if(t.Objective)
            {
                // Only confirmed hero attacks after the combination count. Allied
                // summons, scenery and auto-attacks before the combo give no credit.
                if(lastShot[d.Me]==TickIndex&&shotTarget[d.Me]>0)t.Strikes++;
                var pos=motion.HeroAt(d.Me).Position;
                bool success=t.Goal switch
                {
                    Mission.Retreat=>(LocalTeam==0?-pos.Y:pos.Y)>=3f&&Vector2.Distance(pos,d.Starting[d.Me])<9f,
                    Mission.Rescue=>hp[d.Enemy]<=0f||TickIndex>=t.ComboAt+4*MatchMotion.TickRate,
                    _=>t.Strikes>=3||hp[d.Enemy]<=0f
                };
                if(success)t.Finished=TickIndex;
                return;
            }
            if(slot>0&&slot<=3&&SkillCue(slot)==TickIndex)
            {
                if(slot!=t.Slot)t.Wrong++;
                else
                {
                    var ability=rosterKits[d.Me].Spec!.skills[slot-1];
                    bool effect=ability.kind switch
                    {
                        "dash" when ability.damage==0f=>MathF.Abs(motion.HeroAt(d.Me).Position.X-d.Origin.X)>=2f,
                        "shield" when ability.target!="ally"=>ActiveSkillShield(d.Me)>0,
                        "warcry"=>rosterKits[d.Enemy].Taunted>TickIndex,
                        "haste" when ability.invisibility_sec>0=>invisibleThrough[d.Me]>TickIndex,
                        "haste"=>rosterKits[d.Me].Hasted>TickIndex,
                        "heal"=>d.HealedAlly>d.HealAtPress,
                        _=>false
                    };
                    if(effect){t.Confirm(TickIndex);return;}
                    t.AwaitHit=true;
                }
            }
            if(!t.AwaitHit)return;
            int required=t.Slot;
            bool pair=t.Current is 'b' or 'c';
            if((t.Victims[required-1]!=0&&(!pair||t.Victims[required-1]==3)) ||
               (required==2&&HeroKey(d.Me)=="tikhon"&&d.Absorbed>d.ShieldAtPress))
                t.Confirm(TickIndex);
        }

        // Time trials run only in fresh practice sessions. An opponent is driven by
        // normal skill inputs and checkpoints read the same creatures and lane paths.
        internal enum ShadowCourse { Forest, Lanes, Dodge, Targets }
        internal sealed class Race
        {
            internal readonly ShadowCourse Course;
            internal readonly Vector2[] Gates=new Vector2[3];
            internal readonly int[] Camps=new int[3];
            internal int Progress,Shooter=-1,Misses;
            internal bool Failed,Hit;
            internal uint Finished,Fired,Due,AttemptAt=30;
            internal Vector2 Origin,Direction;
            internal Race(ShadowCourse c){Course=c;}
            internal Vector2 Goal=>Gates[Math.Min(Progress,2)];
            internal uint Limit=>(uint)(Course==ShadowCourse.Forest?180:90)*MatchMotion.TickRate;
        }

        internal bool StartCourse(ShadowCourse course,ArenaRoute[] routes)
        {
            if(Training is not {} d||d.Mode!=Exercise.Dummy||TickIndex!=0||d.Lesson!=null||
                (uint)course>3||routes.Length!=3||Economy==null||Economy.OwnedCount(d.Me)>0)return false;
            var race=new Race(course);
            Vector2 forward=LocalTeam==0?Vector2.UnitY:-Vector2.UnitY;
            if(course==ShadowCourse.Forest)
            {
                if(Neutrals==null||Neutrals.CampSiteCount<3)return false;
                var origin=motion.HeroAt(d.Me).Position;
                for(int gate=0;gate<3;gate++)
                {
                    int nearest=-1;
                    float best=float.PositiveInfinity;
                    for(int i=0;i<Neutrals.CampSiteCount;i++)
                    {
                        if(Array.IndexOf(race.Camps,i,0,gate)>=0)continue;
                        var center=Neutrals.CampSitePosition(i);
                        if((center.X+center.Y)*(LocalTeam==0?1:-1)>=0)continue;
                        float dist=Vector2.DistanceSquared(origin,center);
                        if(dist<best){best=dist;nearest=i;}
                    }
                    if(nearest<0)return false;
                    race.Camps[gate]=nearest;
                    origin=race.Gates[gate]=Neutrals.CampSitePosition(nearest);
                }
            }
            else if(course==ShadowCourse.Lanes)
            {
                for(int i=0;i<3;i++)
                {
                    var route=routes[i];
                    if(route==null||route.Length<=0)return false;
                    race.Gates[i]=route.TeamAt(LocalTeam,route.Length*(i==1?.44f:.35f));
                }
            }
            else if(course==ShadowCourse.Dodge)
            {
                float cooldown=float.PositiveInfinity;
                for(int i=0;i<PlayerCount;i++)
                {
                    if(motion.HeroAt(i).Spec.Team==LocalTeam)continue;
                    var skill=rosterKits[i].Spec!.skills[0];
                    if(skill.kind!="projectile"||skill.range<7||skill.speed<=0||skill.cooldown>=cooldown)continue;
                    race.Shooter=i;cooldown=skill.cooldown;
                }
                if(race.Shooter<0)return false;
                for(int i=0;i<3;i++)race.Gates[i]=Vector2.Zero;
            }
            else
            {
                race.Gates[0]=forward*3f;
                race.Gates[1]=forward*2f+Vector2.UnitX*4f;
                race.Gates[2]=forward*2f-Vector2.UnitX*4f;
            }
            // Reserve the ordinary lesson gate. It closes the shop and free
            // restore commands for the full run, including the end panel.
            d.Lesson=new Trial("",0,false,Mission.None);
            d.Racer=race;
            motion.ResetHero(d.Enemy);
            if(course==ShadowCourse.Dodge)motion.PracticePlace(race.Shooter,forward*6.2f,-forward);
            if(course==ShadowCourse.Targets)PlaceRaceTarget(d,race);
            return true;
        }

        private void PlaceRaceTarget(Drill d,Race race)
        {
            d.Starting[d.Enemy]=race.Goal;
            if(hp[d.Enemy]<=0)return; // ordinary respawn moves the next target
            motion.PracticePlace(d.Enemy,race.Goal,-Vector2.Normalize(race.Goal));
        }

        private void FireCourseShot(Drill d,Race race)
        {
            if(race.Course!=ShadowCourse.Dodge||race.Failed||race.Finished!=0)return;
            int shooter=race.Shooter;
            authorityInputs![shooter]=default(AuthorityInput);
            if(race.Fired!=0||TickIndex<race.AttemptAt)return;
            var from=motion.HeroAt(shooter).Position;
            var origin=motion.HeroAt(d.Me).Position;
            var offset=origin-from;
            var spec=rosterKits[shooter].Spec!.skills[0];
            float length=offset.Length();
            if(length<3f||length>spec.range-.1f||origin.Length()>3.9f||!CanSeeHero(1-LocalTeam,d.Me))return;
            race.Origin=origin;race.Direction=offset/length;
            authorityInputs[shooter]=new AuthorityInput(Vector2.Zero,false,1,race.Direction);
        }

        private bool PracticeCampCleared(int site)
        {
            if(Neutrals==null)return false;
            int members=0;
            var center=Neutrals.CampSitePosition(site);
            foreach(var m in Neutrals.Monsters)
            {
                // A camp includes both of its starting monsters. The nearest
                // authored site is fixed even if the creature is chasing a hero.
                float distance=Vector2.DistanceSquared(m.Home,center);
                bool same=true;
                for(int i=0;i<Neutrals.CampSiteCount;i++)
                    if(Vector2.DistanceSquared(m.Home,Neutrals.CampSitePosition(i))<distance){same=false;break;}
                if(!same)continue;
                if(m.Phase!=NeutralObjectives.CampPhase.Dead)return false;
                members++;
            }
            return members>0;
        }

        private void ObserveCourse(Drill d,Race r)
        {
            if(r.Failed||r.Finished!=0)return;
            if(TickIndex>r.Limit||hp[d.Me]<=0f){r.Failed=true;return;}
            var pos=motion.HeroAt(d.Me).Position;
            if(r.Course==ShadowCourse.Lanes)
            {
                if(Vector2.DistanceSquared(pos,r.Goal)<=2.2f*2.2f)r.Progress++;
            }
            else if(r.Course==ShadowCourse.Forest)
            {
                if(PracticeCampCleared(r.Camps[r.Progress]))r.Progress++;
            }
            else if(r.Course==ShadowCourse.Targets)
            {
                if(hp[d.Enemy]<=0f&&r.Fired==0)
                {
                    r.Progress++;
                    r.Fired=TickIndex;
                    if(r.Progress<3)PlaceRaceTarget(d,r);
                }
                else if(hp[d.Enemy]>0f)r.Fired=0;
            }
            else
            {
                if(hp[r.Shooter]<=0f){r.Failed=true;return;}
                if(HeroSkillCue(r.Shooter,1)==TickIndex)
                {
                    var shot=rosterKits[r.Shooter].Spec!.skills[0];
                    r.Fired=TickIndex;r.Hit=false;
                    r.Due=TickIndex+SkillTiming.Ticks(shot.windup_sec+shot.range/shot.speed+.10f);
                }
                if(r.Fired>0&&TickIndex>=r.Due)
                {
                    var delta=pos-r.Origin;
                    float sidestep=Math.Abs(delta.X*r.Direction.Y-delta.Y*r.Direction.X);
                    if(!r.Hit&&sidestep>=1.15f)r.Progress++;
                    else r.Misses++;
                    r.Fired=0;r.AttemptAt=TickIndex+MatchMotion.TickRate;
                }
            }
            if(r.Progress==3)r.Finished=TickIndex;
        }

        // Local observer only. No counter is consulted by combat, bot policy or replays.
        internal sealed class Merits
        {
            internal uint LowSince,PullCast,HookCast,LastContact;
            internal int Saved,HookHits,Consecutive,HookBest,PullMask,Bunched,Claims;
            internal int Solutions;
            internal bool LowSurvived,LongShot;
            internal readonly uint[] RescueDue=new uint[10];
            internal readonly uint[] Spells=new uint[3];
            internal readonly uint[] TowerHits=new uint[32];
            internal static int Count(int bits)
            {
                int n=0;
                while(bits!=0){bits&=bits-1;n++;}
                return n;
            }
        }
        private Merits? honors;
        internal Merits? Honors=>honors;
        internal void BeginHonors()
        {
            if(honors!=null||Training!=null||BotScrimmage||!IsRecordingReplay||PlayerCount!=10||
               Lanes?.HasThreeRoutes!=true||heroAudit==null)return;
            honors=new Merits();
            Lanes.StructureDamaged+=ObserveMeritTower;
            TeamDecision+=ObserveMeritDecision;
        }
        private void ObserveMeritTower(LaneCombat.StructureHit strike)
        {
            if(honors is {} m&&strike.HeroIndex==humanIndex&&(uint)strike.Index<32&&strike.Hp+strike.Shield>0)
                m.TowerHits[strike.Index]=TickIndex;
        }
        private void ObserveMeritDecision(TeamEvent kind,int owner,int target)
        {
            if(honors is not {} m||owner!=humanIndex||kind!=TeamEvent.HookHit)return;
            if(m.HookCast==0||m.HookCast!=SkillCue(1))
            {
                m.HookCast=SkillCue(1);
                m.HookHits++;
                m.HookBest=Math.Max(m.HookBest,++m.Consecutive);
            }
        }
        private void ObserveMeritCamp(int killer)
        {
            if(honors is {} m&&killer==humanIndex)m.Claims++;
        }
        private void ObserveMeritSave(int owner,int target,float gained=0f)
        {
            if(honors is not {} m||owner!=humanIndex||owner==target||
                hp[target]<=0||hp[target]-gained>MaxHealth(target)*.40f||heroCombatUntil[target]<TickIndex)return;
            if(m.RescueDue[target]==0)m.RescueDue[target]=TickIndex+3*MatchMotion.TickRate;
        }
        private void ObserveMeritPull(int owner,int victim,KitSkill skill)
        {
            if(honors is not {} m||owner!=humanIndex||HeroKey(owner)!="asteria"||
                skill!=rosterKits[owner].Spec!.skills[2])return;
            uint cast=SkillCue(3);
            if(cast!=m.PullCast){m.PullCast=cast;m.PullMask=0;}
            m.PullMask|=1<<victim;
            m.Bunched=Math.Max(m.Bunched,Merits.Count(m.PullMask));
        }
        // A retreating shooter must not earn a long shot by moving away from a
        // close target after release. Recover the launch point from the active bolt.
        private void ObserveMeritProjectile(int owner,int victim,BoltMotion.State bolt,BoltMotion.Config cfg)
        {
            if(honors is not {} m||owner!=humanIndex||hp[victim]<=0)return;
            float flown=cfg.SpawnOffset+cfg.Range-(float)bolt.Life*cfg.Speed;
            var origin=bolt.Position-bolt.Direction*flown;
            if(Vector2.Distance(origin,motion.HeroAt(victim).Position)>=cfg.Range*.95f)m.LongShot=true;
        }
        private void ObserveMeritHit(int owner,int target,KitSkill? skill,float damage)
        {
            if(honors is not {} m)return;
            if(target==humanIndex&&damage>0&&hp[target]>damage&&hp[target]-damage<MaxHealth(target)*.05f)
                m.LowSince=TickIndex;
            if(owner!=humanIndex||skill==null)return;
            int slot=Array.IndexOf(rosterKits[owner].Spec!.skills,skill);
            if(slot<0||slot>=3)return;
            // Direct hits resolve before TryKit writes this cast's cue. A dash
            // or chain striking several heroes still contributes only once.
            uint cast=skill.kind=="target"||skill.kind=="dash"?TickIndex:SkillCue(slot+1);
            if(cast==0||m.Spells[slot]==cast)return;
            m.Spells[slot]=cast;
            uint first=Math.Min(m.Spells[0],Math.Min(m.Spells[1],m.Spells[2]));
            if(first>0&&TickIndex-first<=6*MatchMotion.TickRate&&first>m.LastContact)
            {m.Solutions++;m.LastContact=TickIndex;}
        }
        internal void ObserveHonors()
        {
            if(honors is not {} m)return;
            if(hp[humanIndex]<=0f)m.LowSince=0;
            if(m.LowSince>0&&TickIndex-m.LowSince>=3*MatchMotion.TickRate)m.LowSurvived=true;
            if(HeroKey(humanIndex)=="granit"&&SkillCue(1)==TickIndex)
            {
                if(m.HookCast==0)m.Consecutive=0;
                m.HookCast=0;
            }
            for(int i=0;i<PlayerCount;i++)
            {
                if(m.RescueDue[i]==0)continue;
                if(hp[i]<=0f)m.RescueDue[i]=0;
                else if(TickIndex>=m.RescueDue[i])
                {m.Saved|=1<<i;m.RescueDue[i]=0;}
            }
        }
        internal (int total,int assisted) HonorTowers()
        {
            int total=0,assisted=0;
            if(honors!=null&&Lanes!=null)
                for(int i=0;i<Lanes.Objectives.BuildingCount;i++)
                {
                    var tower=Lanes.Objectives.BuildingAt(i);
                    if(tower.Team==LocalTeam||tower.IsCore||tower.Health>0)continue;
                    total++;
                    if(i<32&&honors.TowerHits[i]>0)assisted++;
                }
            return(total,assisted);
        }

        public Drill? Training {get;private set;}
        private bool PracticeShop(int actor)=>Training!=null&&actor==humanIndex;

        internal void BeginPractice(Exercise mode,int level=1)
        {
            if(TickIndex!=0||Training!=null||IsRecordingReplay||BotScrimmage||authorityInputs!=null||
                !UsesTeamVision||Lanes?.HasThreeRoutes!=true||!AlternateMapCombat||rosterKits.Length!=10||
                mode>Exercise.Siege||(int)mode<0||level<1||level>MatchEconomy.LevelCap)
                throw new InvalidOperationException("Practice requires a new local three-lane match.");
            int ally=-1,enemy=-1,other=-1;
            for(int i=0;i<PlayerCount;i++)
            {
                if(i==humanIndex)continue;
                if(motion.HeroAt(i).Spec.Team==LocalTeam){if(ally<0)ally=i;}
                else if(enemy<0)enemy=i;
                else if(other<0)other=i;
            }
            if(ally<0||enemy<0||other<0)throw new InvalidOperationException("Missing practice players.");
            var d=new Drill(mode,humanIndex,ally,enemy,other);
            Training=d;
            Upgrades?.UnlockForPractice();
            EnableCombatAudit();
            // The same input path as private matches. Only the siege partner
            // keeps its normal bot policy; other seats receive explicit inputs.
            authorityInputs=new AuthorityInput?[PlayerCount];
            for(int i=0;i<PlayerCount;i++)
                if(i!=ally||mode!=Exercise.Siege)authorityInputs[i]=default(AuthorityInput);
            if(Economy!=null)
            {
                double xp=Economy.XpForLevel(level);
                if(!double.IsInfinity(xp)&&xp>0)Economy.GrantXp(humanIndex,xp);
                Economy.GrantMapGold(humanIndex,PracticeBonusGold);
                SyncEconomyHealth(humanIndex);
            }
            var facing=LocalTeam==0?Vector2.UnitY:-Vector2.UnitY;
            Vector2 origin=Vector2.Zero;
            if(mode==Exercise.Siege)
            {
                for(int j=0;j<Lanes.Objectives.BuildingCount;j++)
                {
                    var b=Lanes.Objectives.BuildingAt(j);
                    if(b.Team==LocalTeam||b.IsCore||b.Route!=1||b.Tier!=0)continue;
                    facing=Vector2.Normalize(b.Position);
                    origin=b.Position-facing*7.5f;
                    break;
                }
            }
            if(mode==Exercise.Cover&&brush.Length>0)
            {
                var area=brush[0];
                facing=Vector2.Normalize(area.Center);
                if(!ReplayFrame.Finite(facing))facing=Vector2.UnitY;
                origin=area.Center-facing*4.5f;
            }
            var cross=new Vector2(facing.Y,-facing.X);
            motion.PracticePlace(humanIndex,origin,facing);
            motion.PracticePlace(enemy,origin+facing*(mode==Exercise.Cover?4.5f:mode==Exercise.Moving?5f:2.75f),-facing);
            if(mode==Exercise.Moving||mode==Exercise.Siege)
                motion.PracticePlace(other,origin+facing*4.6f+cross*2.2f,-facing);
            if(mode==Exercise.Rescue||mode==Exercise.Siege)
                motion.PracticePlace(ally,origin+facing*1.35f+cross*.8f,facing);
            if(mode==Exercise.Rescue)
            {
                hp[ally]=MaxHealth(ally)*.55f;
                hp[humanIndex]=MaxHealth(humanIndex)*.75f;
            }
            if(mode==Exercise.Siege)
                TrySendTacticalSignal(humanIndex,TacticalSignalKind.Attack,motion.HeroAt(enemy).Position);
            for(int i=0;i<PlayerCount;i++)
            {
                var hero=motion.HeroAt(i);
                d.Starting[i]=hero.Position;
                d.Facing[i]=new Vector2(MathF.Cos(hero.Facing),MathF.Sin(hero.Facing));
            }
            d.Visible=CanSeeHero(LocalTeam,enemy);
        }

        private void ReturnToPractice(Drill d,int i)
        {
            motion.PracticePlace(i,d.Starting[i],d.Facing[i]);
            d.LastStrike[i]=0;
            if(i==d.Me||i==d.Ally)Array.Clear(d.LastStrike,0,d.LastStrike.Length);
        }

        // Rescue's attacker starts on the 31st tick. Keep early protection
        // separate from useful actions once the attack window has opened.
        private void RecordRescue(Drill d)
        {
            if(hp[d.Ally]<=0f)return;
            if(TickIndex<=MatchMotion.TickRate)
            { if(d.Preventive==0)d.Preventive=TickIndex; }
            else if(d.FirstResponse==0)d.FirstResponse=TickIndex;
        }

        public bool PracticeRestore()
        {
            if(Training is not {} d||d.Lesson!=null||Ended)return false;
            for(int i=0;i<PlayerCount;i++)
            {
                if(hp[i]<=0f)
                {
                    ReturnToPractice(d,i);
                    ResetKit(i);ResetVisionLife(i);respawnAt[i]=0;blockActionUntil[i]=0;
                    shields[i]=neutralShield[i]=0;controls?.Clear(i);
                }
                hp[i]=MaxHealth(i);cooldown[i]=0;
                d.LastStrike[i]=0;
                Array.Clear(rosterKits[i].Ready,0,3);
            }
            d.Log(TickIndex,DrillEvent.Restore);
            return true;
        }

        internal void PracticeCancel()
        {
            if(Training is not {} d)return;
            d.Cancels++;d.Log(TickIndex,DrillEvent.Cancel);
        }
        private void PracticeInput(Drill d,AuthorityInput input)
        {
            if(d.Racer is {} race)FireCourseShot(d,race);
            else if(d.Lesson is {} trial)
            {
                if(trial.Demo)input=TrialDemo(d,trial);
                if(input.Skill>=1&&input.Skill<=3&&SkillCooldown(input.Skill)<=0)
                {
                    trial.Victims[input.Skill-1]=0;
                    if(input.Skill==trial.Slot)
                    { d.HealAtPress=d.HealedAlly;d.ShieldAtPress=d.Absorbed; }
                }
            }
            authorityInputs![d.Me]=input;
            if(d.Lesson is {MovingHook:true} hook)
            {
                // A lateral opening tests the hook on a live target. The target
                // stops strafing after contact so the pull is not counter-steered.
                float sign=(TickIndex/30)%4 is 0 or 3?1f:-1f;
                float speed=hook.Progress==0?.14f+hook.Tier*.055f:0f;
                authorityInputs[d.Enemy]=new AuthorityInput(Vector2.UnitX*(speed*sign),false);
            }
            if(d.Mode==Exercise.Moving&&d.Lesson==null)
            {
                float dx=motion.HeroAt(d.Enemy).Position.X-d.Starting[d.Enemy].X;
                float sign=(TickIndex/30)%4 is 0 or 3?1f:-1f;
                if(MathF.Abs(dx)>2.7f&&MathF.Sign(dx)==sign)sign=0;
                authorityInputs[d.Enemy]=new AuthorityInput(Vector2.UnitX*(.5f*sign),false);
            }
            if(d.Mode==Exercise.Rescue)
                authorityInputs[d.Enemy]=new AuthorityInput(Vector2.Zero,TickIndex>=MatchMotion.TickRate,
                    target:new CombatTarget(AttackMode.Hero,d.Ally));
            d.Origin=motion.HeroAt(d.Me).Position;
            if(input.Skill>0&&input.Skill<=3)
            {
                if(!TryAimPreview(input.Skill,input.Aim??Vector2.Zero,out d.Prediction,out _,input.SkillTarget))
                    d.Prediction=d.Origin;
            }
        }
        private void PracticeHit(Drill d,int source,int victim,float amount,KitSkill? ability)
        {
            if(d.Racer is {Course:ShadowCourse.Dodge} race&&source==race.Shooter&&victim==d.Me&&ability!=null)
                race.Hit=true;
            if(victim!=d.Enemy&&victim!=d.Other)return;
            if(source==d.Ally&&d.LastStrike[victim]>0&&TickIndex-d.LastStrike[victim]<=60)
            { d.FollowUps++;d.LastStrike[victim]=0; }
            if(source!=d.Me)return;
            if(d.Lesson is {} trial&&ability!=null)
            {
                int index=Array.IndexOf(rosterKits[d.Me].Spec!.skills,ability);
                if(index>=0&&index<3)trial.Victims[index]|=(byte)(victim==d.Enemy?1:2);
            }
            if(victim==d.Enemy){d.Hits++;d.Damage+=amount;}
            else {d.SecondHits++;d.SecondaryDamage+=amount;}
            d.LastStrike[victim]=TickIndex;
            d.Log(TickIndex,DrillEvent.Hit,(int)Math.Round(amount));
        }
        // A wall has a visual impact but is still a miss. An arrow that has
        // pierced a minion already connected, even if its second leg expires.
        private void PracticeMiss(Drill d,KitBolt shot)
        {
            if(shot.Owner!=d.Me||shot.Pierced!=null)return;
            d.Misses++;
            d.Log(TickIndex,DrillEvent.Miss,Array.IndexOf(rosterKits[d.Me].Spec!.skills,shot.Skill)+1);
        }
        private void ObservePractice(Drill d,int slot)
        {
            if(d.Lesson?.Demo==true)slot=authorityInputs![d.Me]!.Value.Skill;
            if(!d.WaveReady&&(d.Mode==Exercise.Wave||d.Mode==Exercise.Siege))
            {
                int n=0;
                foreach(var c in Lanes!.Creeps)
                {
                    if(c.Route!=1||c.IsSummon||c.Team!=(d.Mode==Exercise.Wave?1-LocalTeam:LocalTeam))continue;
                    var direction=Vector2.Normalize(d.Starting[d.Enemy]-d.Starting[d.Me]);
                    var position=d.Starting[d.Me]+direction*(d.Mode==Exercise.Wave?1.35f:3.2f)+
                        new Vector2(direction.Y,-direction.X)*(n==0?0:(n%2==0?1:-1)*.8f*((n+1)/2));
                    if(motion.IsBodyLegal(position,c.BodyRadius))c.Position=position;
                    if(d.Mode==Exercise.Wave)
                    {
                        if(n==0)c.Health=Math.Min(c.Health,Math.Max(1f,BasicPreview(d.Me)*.6f));
                        c.StunnedUntil=TickIndex+4*MatchMotion.TickRate;
                    }
                    n++;
                }
                d.WaveReady=n>0;
            }
            var audit=CombatAuditAt(d.Me);
            if(d.Mode==Exercise.Rescue&&audit.HealAlly>d.HealedAlly)RecordRescue(d);
            d.HealedSelf=audit.HealSelf;d.HealedAlly=audit.HealAlly;
            d.Absorbed=d.Mode==Exercise.Rescue?d.ProtectedAlly:audit.ShieldAbsorbed;
            d.CreepDamage=audit.MinionDamage;d.SiegeDamage=audit.BuildingDamage;
            if(d.Traits!=audit.TraitProcs)
            {d.Traits=audit.TraitProcs;d.Log(TickIndex,DrillEvent.Trait,d.Traits);}
            if(slot>0&&slot<=3)
            {
                if(SkillCue(slot)==TickIndex)
                {
                    d.Casts++;d.Log(TickIndex,DrillEvent.Cast,slot);
                    d.Cooldown=SkillCooldown(slot);
                    var skill=rosterKits[d.Me].Spec!.skills[slot-1];
                    var p=motion.HeroAt(d.Me).Position;
                    d.LastRange=Vector2.Distance(d.Origin,skill.kind=="dash"?p:d.Prediction);
                    d.LastError=skill.kind=="dash"?Vector2.Distance(d.Prediction,p):
                        CanSeeHero(LocalTeam,d.Enemy)?Vector2.Distance(d.Prediction,motion.HeroAt(d.Enemy).Position):-1f;
                }
                else{d.Rejected++;d.Log(TickIndex,DrillEvent.Reject,slot);}
            }
            if(d.Racer!=null)ObserveCourse(d,d.Racer);
            else if(d.Lesson!=null)ObserveTrial(d,d.Lesson,slot);
            bool visible=CanSeeHero(LocalTeam,d.Enemy);
            if(visible!=d.Visible)
            { d.Visible=visible;d.Log(TickIndex,visible?DrillEvent.Visible:DrillEvent.Hide); }
            bool controlled=(VisualStatus(d.Enemy)&(KitVisualStatus.Stun|KitVisualStatus.Taunt|KitVisualStatus.Root))!=0;
            if(controlled)d.ControlTicks++;
            if(d.Mode==Exercise.Rescue&&controlled&&!d.Controlled)RecordRescue(d);
            if(controlled!=d.Controlled)
            {d.Controlled=controlled;d.Log(TickIndex,controlled?DrillEvent.Control:DrillEvent.Released);}
            if(d.Mode==Exercise.Siege)
                d.StructureReady=AttackPreview(d.Me,new CombatTarget(AttackMode.Building),out _,out bool ready)&&ready;
        }
    }
}

