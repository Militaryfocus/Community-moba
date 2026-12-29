#nullable enable
using System;
using System.Numerics;

namespace Rubezh.Simulation
{
    // Private offline sessions reuse the regular damage, skill, lane and shop rules.
    // No serialized action, replay header or network command can start one.
    public sealed partial class OfflineSkirmish
    {
        public enum CourseKind { Duel, Fortress, Colossus, Chapter }
        internal enum StoneAttack { Rest, Sweep, Cleave, Wave, Barrage, Quake }
        [Serializable]
        public sealed class CourseRules
        {
            public int[] round_seconds=Array.Empty<int>(),entry_level=Array.Empty<int>(),entry_gold=Array.Empty<int>();
            public int duel_kills,duel_cadence,trade_seconds,wave_gold,gold_per_wave,wave_xp;
            public float wave_heal,creep_life,life_per_wave,creep_damage,damage_per_wave;
            public float leader_life,leader_per_wave,story_life,giant_life,last_wave_life,life_per_tier,tier_bonus;
            public float[] giant_damage=Array.Empty<float>(),giant_armour=Array.Empty<float>(),giant_radius=Array.Empty<float>();
            public int[] giant_interval=Array.Empty<int>(),windup_ticks=Array.Empty<int>(),tier_cast_interval=Array.Empty<int>();
            internal bool Valid=>round_seconds is { Length:4 } && entry_level is { Length:4 } && entry_gold is { Length:4 } &&
                giant_damage is { Length:3 } && giant_armour is { Length:3 } && giant_radius is { Length:6 } &&
                giant_interval is { Length:3 } && windup_ticks is { Length:3 } && tier_cast_interval is { Length:3 } &&
                Array.TrueForAll(tier_cast_interval,x=>x>0) && Array.TrueForAll(windup_ticks,x=>x>0) &&
                Array.TrueForAll(round_seconds,x=>x>0 && x<=1800) && Array.TrueForAll(giant_armour,x=>x>=0f && x<1f) &&
                duel_kills>0 && duel_cadence>0 && trade_seconds>0 && giant_life>0 && last_wave_life>0;
        }
        internal sealed class Course
        {
            internal readonly CourseRules Rules;
            internal readonly CourseKind Mode;
            internal readonly int Me,Rival,Ally,Second,Difficulty;
            internal readonly string Hero;
            internal int Phase=1,Wave,Clear,Hits,Victims,CastMask,Threats;
            internal int? Winner;
            internal uint Limit,PrepareUntil,NextStrike,StrikeAt,WarningAt,LastImpact,RetreatAt,DoubleTick;
            internal Vector2 Origin,Target,Heading;
            internal readonly Vector2[] Stones=new Vector2[5];
            internal int Marks;
            internal float RivalHp;
            internal bool Finished,AllyActive,SecondActive,Goal,Stealthed;
            internal StoneAttack Warning,Impact;
            internal bool Giant=>Mode==CourseKind.Colossus || Mode==CourseKind.Fortress&&Wave==20;
            internal bool Defence=>Mode==CourseKind.Fortress;
            internal bool OpenSide=>Mode==CourseKind.Duel||Defence;
            internal bool Participates(int i)=>i==Me||i==Rival||i==Ally&&AllyActive||i==Second&&SecondActive;
            internal bool RivalInWave=>!Defence || Wave>0&&Wave%5==0;
            internal bool InBreak=>Defence&&PrepareUntil>0;
            internal Course(CourseKind mode,int me,int rival,int ally,int other,int difficulty,string hero,CourseRules rules)
            {
                Mode=mode;Me=me;Rival=rival;Ally=ally;Second=other;Difficulty=difficulty;Hero=hero;
                Rules=rules;Limit=(uint)rules.round_seconds[(int)mode]*MatchMotion.TickRate;
                AllyActive=mode==CourseKind.Chapter&&hero is "tikhon" or "lada" or "ratibor";
                SecondActive=mode==CourseKind.Chapter&&hero is "asteria" or "iskra" or "veya";
            }
        }

        internal Course? Expedition {get;private set;}
        internal static readonly Vector2 CourseAxis=Vector2.Normalize(Vector2.One);
        internal static readonly Vector2 CourseCross=new Vector2(CourseAxis.Y,-CourseAxis.X);
        private const uint CourseHz=MatchMotion.TickRate;
        private bool CourseShopOpen(int index)=>Expedition==null ||
            (index==humanIndex||index==Expedition.Rival&&Expedition.Mode==CourseKind.Duel) &&
            (!Expedition.Defence || Expedition.InBreak);
        private Vector2 CourseForward=>LocalTeam==0?CourseAxis:-CourseAxis;

        internal void StartCourse(CourseKind mode,int rival,int difficulty,CourseRules rules)
        {
            if(rules==null||!rules.Valid||TickIndex!=0||Expedition!=null||IsRecordingReplay||Training!=null||BotScrimmage||
                authorityInputs!=null||Lanes?.HasThreeRoutes!=true||!AlternateMapCombat||Economy==null||
                (uint)mode>3||(uint)difficulty>2||(uint)rival>=PlayerCount||motion.HeroAt(rival).Spec.Team==LocalTeam)
                throw new InvalidOperationException("Expected a fresh local scenario with a legal opponent.");
            int ally=-1,other=-1;
            for(int i=0;i<PlayerCount;i++)
            {
                if(i==rival||i==humanIndex)continue;
                if(motion.HeroAt(i).Spec.Team==LocalTeam){if(ally<0)ally=i;}
                else if(other<0)other=i;
            }
            if(ally<0||other<0)throw new InvalidOperationException("Incomplete local roster.");
            var c=new Course(mode,humanIndex,rival,ally,other,difficulty,HeroKey(humanIndex),rules);
            Expedition=c;
            authorityInputs=new AuthorityInput?[PlayerCount];
            Upgrades?.UnlockForPractice();
            EnableCombatAudit();
            Lanes.PrepareCourseTowers(c.OpenSide,motion);
            for(int i=0;i<PlayerCount;i++)
            {
                authorityInputs[i]=default(AuthorityInput);
                if(!c.Participates(i)||i==rival&&c.Defence)
                {
                    hp[i]=0;respawnAt[i]=uint.MaxValue;
                    continue;
                }
                int level=rules.entry_level[(int)mode];
                double xp=Economy.XpForLevel(level);
                if(!double.IsInfinity(xp)&&xp>0)Economy.GrantXp(i,xp);
                Economy.GrantMapGold(i,rules.entry_gold[(int)mode]);
                SyncEconomyHealth(i);
                hp[i]=MaxHealth(i);
                PlaceOnCourse(c,i);
            }
            if(c.AllyActive)hp[ally]=MaxHealth(ally)*.48f;
            if(mode==CourseKind.Chapter)
            {
                // A forgiving opening lets the player land a combo before finishing.
                c.RivalHp=Math.Max(rules.story_life,MaxHealth(rival));
                effectiveMaxHp![rival]=hp[rival]=c.RivalHp;
            }
            if(mode==CourseKind.Colossus)WakeChampion(c,true);
            if(c.Defence)c.PrepareUntil=(uint)rules.trade_seconds*CourseHz;
        }
        private void PlaceOnCourse(Course c,int i)
        {
            var axis=CourseForward;
            Vector2 point=i==c.Me?-axis*(c.Defence?9:c.Mode==CourseKind.Duel?10:c.Giant?3:2):
                i==c.Ally?-axis*.25f+CourseCross*.6f:i==c.Second?axis*2.7f+CourseCross*1.25f:
                axis*(c.Defence?6:c.Mode==CourseKind.Duel?10:c.Giant?2:2.5f);
            motion.PracticePlace(i,point,i==c.Me||i==c.Ally?axis:-axis);
        }
        private void WakeChampion(Course c,bool giant)
        {
            int j=c.Rival;
            var r=c.Rules;
            c.RivalHp=giant?(c.Defence?r.last_wave_life:r.giant_life)+c.Difficulty*r.life_per_tier:
                r.leader_life+r.leader_per_wave*c.Wave;
            effectiveMaxHp![j]=hp[j]=c.RivalHp;
            respawnAt[j]=0;cooldown[j]=0;lastShot[j]=blockActionUntil[j]=0;
            slowUntil[j]=shieldUntil[j]=0;shields[j]=0;
            ResetKit(j);RefillSkillPool(j);ResetVisionLife(j);
            PlaceOnCourse(c,j);
            c.Phase=1;c.NextStrike=TickIndex+CourseHz*2;c.Warning=StoneAttack.Rest;
        }
        private void PrepareCourse(Course c,AuthorityInput input)
        {
            var seats=authorityInputs!;
            seats[humanIndex]=input;
            if(c.Defence&&c.InBreak&&TickIndex+1>=c.PrepareUntil)
            {
                c.PrepareUntil=0;c.Wave++;
                int count=3+c.Wave/4;
                Lanes!.CourseWave(1-LocalTeam,count,c.Rules.creep_life+c.Wave*c.Rules.life_per_wave,
                    c.Rules.creep_damage+c.Wave*c.Rules.damage_per_wave,c.Wave%4==0,TickIndex+1);
                if(c.RivalInWave)WakeChampion(c,c.Giant);
            }
            if(c.Mode==CourseKind.Duel&&TickIndex%((uint)c.Rules.duel_cadence*CourseHz)==0)
                for(int team=0;team<2;team++)Lanes!.CourseWave(team,3,.8f,.8f,false,TickIndex+1,true);
            if(c.AllyActive)seats[c.Ally]=new AuthorityInput(Vector2.Zero,true);
            if(c.SecondActive)seats[c.Second]=new AuthorityInput(Vector2.Zero,
                TickIndex>4*CourseHz && TickIndex%(3*CourseHz)==0);
            int k=c.Rival;
            if(hp[k]<=0){seats[k]=default(AuthorityInput);return;}
            var bot=motion.HeroAt(k);
            int mark=c.AllyActive&&hp[c.Ally]>0?c.Ally:c.Me;
            bool seen=hp[mark]>0&&CanSeeHero(1-LocalTeam,mark);
            var toward=seen?motion.HeroAt(mark).Position-bot.Position:
                (c.Defence?-CourseForward*40:Vector2.Zero)-bot.Position;
            float distance=toward.Length();
            var dir=distance>.001f?toward/distance:Vector2.Zero;
            if(c.Giant)
            {
                // Telegraph locks its target at wind-up. No tracking through concealment.
                if(seen && TickIndex>=c.NextStrike&&c.Warning==StoneAttack.Rest)
                    WindUp(c,bot.Position,dir,bot.Position+toward);
                float pace=c.Phase==3?.88f:.51f;
                seats[k]=new AuthorityInput(c.Warning!=StoneAttack.Rest||distance<2.1f?Vector2.Zero:dir*pace,false);
                return;
            }
            bool chapter=c.Mode==CourseKind.Chapter;
            bool sparring=chapter&&TickIndex<2*CourseHz;
            int period=chapter?90:c.Rules.tier_cast_interval[c.Difficulty];
            float preferred=Math.Max(1f,attacks[k].Range*.85f);
            Vector2 move=distance>preferred?dir:Vector2.Zero;
            if(c.Difficulty>0&&seen&&distance<preferred*.67f&&preferred>2f)move=-dir;
            if(c.Mode==CourseKind.Duel)
            {
                if(TickIndex%CourseHz==0)
                {
                    int buy=ShopDecision(k,out var why);
                    if(buy>0)TryBuyItem(k,buy,why);
                }
                if(!seen)move=-CourseForward;
                if(c.Difficulty==2&&seen&&distance<preferred&&distance>2f)
                    move+=((TickIndex/42)%2==0?1:-1)*new Vector2(-dir.Y,dir.X)*.55f;
            }
            if(chapter)move*=c.Hero=="granit"?.18f:.52f;
            int slot=0;
            if(!sparring&&seen&&TickIndex%period==0&&distance<6f)
            {
                int preferredSlot=(int)((TickIndex/period)%3)+1;
                for(int n=0;n<3;n++)
                {
                    int s=(preferredSlot+n-1)%3+1;
                    if(rosterKits[k].Ready[s-1]<=TickIndex&&CanFundSkill(k,s)){slot=s;break;}
                }
            }
            bool swing=!sparring&&(chapter?TickIndex%(2*CourseHz)==0:c.Difficulty>0||TickIndex%24==0);
            seats[k]=new AuthorityInput(sparring?Vector2.Zero:move,swing,slot,seen?dir:null);
        }

        private void WindUp(Course c,Vector2 origin,Vector2 dir,Vector2 point)
        {
            int order=c.Threats++;
            c.Warning=c.Phase==3&&order%2==0?StoneAttack.Quake:c.Phase==2&&order%2==0?StoneAttack.Barrage:
                (order%3) switch {0=>StoneAttack.Sweep,1=>StoneAttack.Cleave,_=>StoneAttack.Wave};
            c.Origin=origin;c.Target=point;c.Heading=dir==Vector2.Zero?-CourseForward:dir;
            c.WarningAt=TickIndex;c.StrikeAt=TickIndex+(uint)c.Rules.windup_ticks[c.Phase-1];
            c.Marks=0;
            if(c.Warning==StoneAttack.Barrage)
            {
                c.Stones[c.Marks++]=point;
                c.Stones[c.Marks++]=point+CourseCross*2.65f;
                c.Stones[c.Marks++]=point-CourseCross*2.65f;
            }
        }
        internal static float HazardRadius(StoneAttack type)=>type switch
        {StoneAttack.Sweep=>3.6f,StoneAttack.Quake=>5.9f,StoneAttack.Barrage=>1.35f,StoneAttack.Wave=>1.6f,_=>1f};
        internal static bool InDanger(Course c,Vector2 pos)
        {
            var from=pos-c.Origin;
            float radius=c.Rules.giant_radius[(int)c.Warning];
            if(c.Warning==StoneAttack.Barrage)
            {
                for(int i=0;i<c.Marks;i++)if(Vector2.DistanceSquared(pos,c.Stones[i])<=radius*radius)return true;
                return false;
            }
            if(c.Warning is StoneAttack.Cleave or StoneAttack.Wave)
            {
                float along=Vector2.Dot(from,c.Heading);
                return along>=0 && along<=9f && Math.Abs(from.X*c.Heading.Y-from.Y*c.Heading.X)<=radius;
            }
            return c.Warning!=StoneAttack.Rest && from.LengthSquared()<=radius*radius;
        }
        private void AdvanceGiant(Course c)
        {
            float ratio=hp[c.Rival]/c.RivalHp;
            int next=ratio>.67f?1:ratio>.33f?2:3;
            if(next>c.Phase)
            {
                if(c.Phase==1)
                {
                    Lanes!.CourseWave(1-LocalTeam,3,.75f,.63f,false,TickIndex,false,true);
                    var root=motion.HeroAt(c.Rival).Position;
                    for(int sign=-1;sign<=1;sign+=2)
                        motion.TryAddTemporaryBarrier(new MapMotion.Circle(root+CourseCross*(sign*2.6f),.68f),TickIndex+CourseHz*5,TickIndex);
                }
                c.Phase=next;
                if(c.Warning==StoneAttack.Rest)c.NextStrike=TickIndex+12;
            }
            if(c.Warning==StoneAttack.Rest||TickIndex<c.StrikeAt)return;
            if(hp[c.Me]>0&&InDanger(c,motion.HeroAt(c.Me).Position))
            {
                float damage=c.Rules.giant_damage[c.Phase-1]*(1f+c.Rules.tier_bonus*c.Difficulty);
                Damage(c.Me,damage,1-LocalTeam,source:c.Rival);
                if(c.Warning==StoneAttack.Wave&&hp[c.Me]>0)
                    motion.ForceHero(c.Me,c.Heading,1.35f);
            }
            c.Impact=c.Warning;c.LastImpact=TickIndex;c.Warning=StoneAttack.Rest;
            c.NextStrike=TickIndex+(uint)c.Rules.giant_interval[c.Phase-1];
        }

        private void ChapterImpact(Course c,int victim,KitSkill skill)
        {
            int slot=Array.IndexOf(rosterKits[humanIndex].Spec!.skills,skill)+1;
            if(slot<1||slot>3)return;
            c.Hits++;
            c.CastMask|=1<<(slot-1);
            if(c.Hero=="asteria"&&slot!=3||c.Hero=="iskra"&&slot!=2||c.Hero=="veya"&&slot!=3)return;
            uint cast=HeroSkillCue(humanIndex,slot);
            if(c.DoubleTick!=cast){c.DoubleTick=cast;c.Victims=0;}
            c.Victims|=1<<victim;
        }
        private void UpdateChapter(Course c)
        {
            var audit=CombatAuditAt(c.Me);
            bool Cast(int slot)=>HeroSkillCue(c.Me,slot)>0;
            bool pair=(c.Victims&(c.Victims-1))!=0;
            bool struck=c.Hits>0;
            if(invisibleThrough[c.Me]>=TickIndex)c.Stealthed=true;
            bool goal=c.Hero switch
            {
                "granit"=>(c.CastMask&3)==3 && audit.ControlExtensionTicks>0,
                "asteria" or "iskra" or "veya"=>pair&&(c.Hero!="veya"||Cast(2)),
                "mgla"=>c.Stealthed&&struck&&Cast(2),
                "ratibor"=>Cast(3)&&audit.ControlExtensionTicks>0&&hp[c.Ally]>0,
                "omela"=>(c.CastMask&3)==3&&audit.ControlExtensionTicks>0,
                "gorn"=>Cast(2)&&Cast(3)&&struck,
                "lada"=>Cast(1)&&audit.HealAlly>0,
                "tikhon"=>audit.HealAlly>0&&audit.ShieldAlly>0,
                "strizh"=>Cast(2)&&(c.CastMask&1)!=0,
                "klin"=>Cast(1)&&Cast(2)&&Cast(3)&&struck,
                _=>false
            };
            c.Goal|=goal;
            if(hp[c.Me]<=0||c.AllyActive&&hp[c.Ally]<=0){FinishCourse(c,false);return;}
            if(c.Goal)
            {
                if(c.RetreatAt==0)c.RetreatAt=TickIndex;
                bool safe=c.Hero!="mgla"||Vector2.Dot(motion.HeroAt(c.Me).Position,CourseForward)<-4;
                if(safe&&TickIndex-c.RetreatAt>=(c.AllyActive?3u*CourseHz:12u))FinishCourse(c,true);
            }
        }
        private void FinishCourse(Course c,bool won)
        {
            if(c.Finished)return;
            c.Finished=true;c.Winner=won?LocalTeam:1-LocalTeam;
        }
        private void AdvanceCourse(Course c)
        {
            var axis=CourseForward;
            for(int i=0;i<PlayerCount;i++)
            {
                if(hp[i]<=0f)continue;
                var state=motion.HeroAt(i);
                float side=Vector2.Dot(state.Position,CourseCross);
                float along=Vector2.Dot(state.Position,axis);
                float low=c.Defence?-43:c.Mode==CourseKind.Duel?-15:-8;
                float high=c.Defence?10:c.Mode==CourseKind.Duel?15:8;
                if(Math.Abs(side)>5.8f||along<low||along>high)
                    motion.PracticePlace(i,axis*Math.Clamp(along,low+.25f,high-.25f)+CourseCross*Math.Clamp(side,-5.5f,5.5f),
                        new Vector2(MathF.Cos(state.Facing),MathF.Sin(state.Facing)));
            }
            if(c.Mode==CourseKind.Duel)
            {
                var board=Lanes!.Objectives;
                float gap=0;
                for(int i=0;i<board.BuildingCount;i++)
                {
                    var b=board.BuildingAt(i);
                    if(b.IsCore||b.Route!=1||b.Tier!=0)continue;
                    gap+=(b.Team==LocalTeam?1:-1)*b.Health;
                    if(b.Health<=0){FinishCourse(c,b.Team!=LocalTeam);return;}
                }
                int mine=Score(LocalTeam),theirs=Score(1-LocalTeam);
                if(mine>=c.Rules.duel_kills||theirs>=c.Rules.duel_kills){FinishCourse(c,mine>theirs);return;}
                if(TickIndex>=c.Limit)
                {
                    c.Finished=true;
                    c.Winner=mine==theirs&&gap==0?null:(mine!=theirs?mine>theirs:gap>0)?LocalTeam:1-LocalTeam;
                }
                return;
            }
            if(c.Mode==CourseKind.Chapter)UpdateChapter(c);
            if(c.Giant&&hp[c.Rival]>0)AdvanceGiant(c);
            if(c.Mode==CourseKind.Colossus)
            {
                if(hp[c.Me]<=0)FinishCourse(c,false);
                else if(hp[c.Rival]<=0)FinishCourse(c,true);
            }
            if(c.Defence&&!c.InBreak)
            {
                if(hp[c.Rival]<=0)respawnAt[c.Rival]=uint.MaxValue;
                bool left=false;
                foreach(var creep in Lanes!.Creeps)
                    if(creep.Team!=LocalTeam&&creep.Health>0&&!creep.IsSummon){left=true;break;}
                if(!left && (!c.RivalInWave||hp[c.Rival]<=0))
                {
                    c.Clear=c.Wave;
                    if(c.Wave==20)FinishCourse(c,true);
                    else
                    {
                        c.PrepareUntil=TickIndex+CourseHz*(uint)c.Rules.trade_seconds;
                        Economy!.GrantMapGold(humanIndex,c.Rules.wave_gold+c.Rules.gold_per_wave*c.Wave);
                        Economy.GrantXp(humanIndex,c.Rules.wave_xp);
                        SyncEconomyHealth(humanIndex);
                        GrantNeutralHeal(humanIndex,MaxHealth(humanIndex)*c.Rules.wave_heal);
                    }
                }
            }
            if(TickIndex>=c.Limit&&!c.Finished)FinishCourse(c,false);
        }
    }

    public sealed partial class LaneCombat
    {
        internal void PrepareCourseTowers(bool keep,MatchMotion motion)
        {
            Objectives.KeepCentreTowers(keep);
            // Disabled towers never existed in this arena. No gold, collision,
            // reveal or destruction event may be generated for them.
            for(int i=0;i<towerRewarded.Length;i++)
            {
                var b=Objectives.BuildingAt(i);
                if(b.IsCore||b.Health>0)continue;
                towerRewarded[i]=true;
                motion.RemoveObstacle(b.Position,KitBuildingRadius(i));
            }
        }

        internal void CourseWave(int team,int count,float life,float damage,bool strong,uint tick,bool duel=false,bool minions=false)
        {
            var path=routes[1];
            float mid=path.Length*.5f;
            for(int i=0;i<count;i++)
            {
                var kind=strong&&i==0?CreepKind.Enhanced:i%3==2?CreepKind.Siege:i%3==1?CreepKind.Ranged:CreepKind.Melee;
                float distance=mid-(duel?9:minions?3:6)-(i*.87f);
                var spawn=new LaneObjectives.WaveSpawn(team,path.lane,path.TeamAt(team,distance),cfg.hp_max*life,damage,1,i);
                creeps.Add(new Creep(++lastId,spawn,cfg,kind,RulesFor(kind),1,1));
            }
        }
    }
}
