#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    // Private offline sessions reuse the regular damage, skill, lane and shop rules.
    // No serialized action, replay header or network command can start one.
    public sealed partial class OfflineSkirmish
    {
        public enum CourseKind { Duel, Fortress, Colossus, Chapter }
        internal enum CourseEnd { None, Tower, Kills, Health, Draw, Core, Cleared, Time, Hero, Ally, Giant, Chapter, Retreat }
        internal enum StoneAttack { Rest, Sweep, Cleave, Wave, Barrage, Quake }
        internal enum StrikeResult { Hit, Dodge, Safe, Cancelled }
        internal readonly struct StoneAttempt
        {
            internal readonly int Phase;
            internal readonly StoneAttack Shape;
            internal readonly uint Start,At;
            internal readonly bool InsideStart,InsideFinish;
            internal readonly StrikeResult Result;
            internal readonly float Absorbed;
            internal StoneAttempt(Course c,bool inside,bool cancelled,float absorbed)
            {
                Phase=c.StrikePhase;Shape=c.Warning;Start=c.WarningAt;At=c.StrikeAt;
                InsideStart=c.InsideStart;InsideFinish=inside;Absorbed=absorbed;
                Result=cancelled?StrikeResult.Cancelled:inside?StrikeResult.Hit:InsideStart?StrikeResult.Dodge:StrikeResult.Safe;
            }
        }
        // One accepted cast per seat per tick. The slot and cue tick identify
        // a cast even when a delayed bolt lands after a different skill.
        internal readonly struct ChapterStep
        {
            internal readonly int Actor,Target,Slot;
            internal readonly uint Cast,Confirmed;
            internal ChapterStep(int actor,int target,int slot,uint cast,uint tick)
            {Actor=actor;Target=target;Slot=slot;Cast=cast;Confirmed=tick;}
        }
        [Serializable]
        public sealed class CourseRules
        {
            public int[] round_seconds=Array.Empty<int>(),entry_level=Array.Empty<int>(),entry_gold=Array.Empty<int>();
            public int duel_kills,duel_cadence,trade_seconds,wave_gold,gold_per_wave,wave_xp;
            public bool duel_series,giant_long_warning;
            public int duel_forecast_ticks,giant_test_windup,hook_window,combo_window,klin_window,story_hold,ally_hold;
            public float roll_distance,step_distance,retreat_line,giant_reach,stone_spacing,wave_push;
            public float wave_heal,creep_life,life_per_wave,creep_damage,damage_per_wave;
            public float leader_life,leader_per_wave,story_life,giant_life,last_wave_life,life_per_tier,tier_bonus;
            public float[] giant_damage=Array.Empty<float>(),giant_armour=Array.Empty<float>(),giant_radius=Array.Empty<float>();
            public int[] giant_interval=Array.Empty<int>(),windup_ticks=Array.Empty<int>(),tier_cast_interval=Array.Empty<int>();
            internal bool Valid=>round_seconds is { Length:4 } && entry_level is { Length:4 } && entry_gold is { Length:4 } &&
                giant_damage is { Length:3 } && giant_armour is { Length:3 } && giant_radius is { Length:6 } &&
                giant_interval is { Length:3 } && windup_ticks is { Length:3 } && tier_cast_interval is { Length:3 } &&
                Array.TrueForAll(tier_cast_interval,x=>x>0) && Array.TrueForAll(windup_ticks,x=>x>0) &&
                Array.TrueForAll(round_seconds,x=>x>0 && x<=1800) && Array.TrueForAll(giant_armour,x=>x>=0f && x<1f) &&
                duel_kills>0 && duel_cadence>0 && trade_seconds>0 && giant_life>0 && last_wave_life>0 &&
                duel_forecast_ticks>0 && giant_test_windup>0 && hook_window>0 && combo_window>0 && klin_window>0 &&
                story_hold>0 && ally_hold>0 && roll_distance>0 && step_distance>0 && retreat_line<0 &&
                giant_reach>0 && stone_spacing>0 && wave_push>0;
        }
        // A separate assessment for the optional company in Granit's chapter.
        // Its tighter deadline never changes the ordinary chapter's hook window.
        internal enum GuardResult { Ready, Hooked, Miss, Target, Late, Alone, Covered, Passed }
        internal sealed class GuardAssessment
        {
            internal const uint Window=45;
            internal GuardResult Result;
            internal int Target=-1;
            internal uint HookAt,HitAt,PriorControl;
            internal bool Protected,Extended;

            internal void Reset()
            {
                Result=GuardResult.Ready;Target=-1;
                HookAt=HitAt=PriorControl=0;
                Protected=Extended=false;
            }
            internal void Attach(int seat,uint now)
            {
                Target=seat;HookAt=now;Result=GuardResult.Hooked;
            }
            internal void Resolve(uint now,bool hitSomeone,bool chapterCombo)
            {
                if(Result!=GuardResult.Hooked)return;
                Result=now-HookAt>Window?GuardResult.Late:
                    !hitSomeone?GuardResult.Miss:HitAt!=now?GuardResult.Target:
                    !Extended||!chapterCombo?GuardResult.Covered:
                    !Protected?GuardResult.Alone:GuardResult.Passed;
            }
        }

        internal sealed class Course
        {
            internal readonly CourseRules Rules;
            internal readonly CourseKind Mode;
            internal readonly int Me,Rival,Ally,Second,Difficulty;
            internal readonly string Hero;
            internal int Phase=1,Wave,Clear,Hits,Victims,CastMask,Threats;
            internal int HomeTower=-1,AwayTower=-1,HomeCore=-1;
            internal CourseEnd Reason;
            internal int Required,Rewards;
            internal float LastDamage,CoreHealth,Recovered;
            internal uint LastDamageAt;
            internal int LastSource=-1;
            internal readonly float[] CoreLoss=new float[5];
            internal static int Fighters(int wave)=>3+wave/4;
            internal event Action<int,int,int>? WavePaid;
            internal void Pay(int gold,int xp){Rewards++;WavePaid?.Invoke(Wave,gold,xp);}
            internal int StrikePhase,HitsTaken,SafeStarts,Cancelled;
            internal bool SeenWarning,InsideStart;
            internal float StrikeDamage,Blocked;
            internal readonly int[] Dodged=new int[3];
            internal readonly List<StoneAttempt> Attempts=new();
            internal bool Longer=>Mode==CourseKind.Colossus&&Difficulty==2&&Rules.giant_long_warning;
            internal int Windup=>Phase==3&&Longer?Rules.giant_test_windup:Rules.windup_ticks[Phase-1];
            internal int AnnouncedWindup=>Warning==StoneAttack.Rest?Windup:(int)(StrikeAt-WarningAt);
            internal float WindupFraction(uint now)=>StrikeAt<=WarningAt||now<WarningAt?0:
                Math.Min(1f,(now-WarningAt)/(float)(StrikeAt-WarningAt));
            internal StoneAttack ObservedContour(uint now)
            {
                if(!Giant||!SeenWarning)return StoneAttack.Rest;
                if(Warning!=StoneAttack.Rest)return Warning;
                return LastImpact>0&&now>=LastImpact&&now-LastImpact<10?Impact:StoneAttack.Rest;
            }
            internal GuardAssessment? Guard;
            internal bool GuardAwarded(int team)=>Finished&&Winner==team&&Reason==CourseEnd.Chapter&&
                Guard?.Result==GuardResult.Passed;
            internal readonly ChapterStep[] Steps=new ChapterStep[4];
            internal int StepCount,HitSlots,DashSlot;
            internal uint BeforeStun,BeforeRoot,BeforeTaunt,BarrierCast,PendingCast;
            internal double BeforeHealing,BeforeAbsorb;
            internal float DashLength,LandingGap;
            internal bool HiddenHit,RootContact,Approached;
            internal string Hint="";
            internal uint Hold=>(uint)(AllyActive?Rules.ally_hold:Rules.story_hold);
            internal uint HoldLeft(uint now)=>Goal&&now>=RetreatAt?Hold-Math.Min(now-RetreatAt,Hold):Hold;
            internal void ResetCombo(string reason)
            {
                if(Goal)return;
                Hint=reason;StepCount=0;Victims=0;BarrierCast=0;PendingCast=0;
                Array.Clear(Steps,0,Steps.Length);
            }
            internal void Confirm(int target,int slot,uint cast,uint tick,bool complete=false)
            {
                if(Goal||cast==0||StepCount==Steps.Length)return;
                Steps[StepCount++]=new ChapterStep(Me,target,slot,cast,tick);
                Hint="";
                if(complete){Goal=true;RetreatAt=tick;}
            }
            internal int? Winner;
            internal uint Limit,PrepareUntil,NextStrike,StrikeAt,WarningAt,LastImpact,RetreatAt,DoubleTick;
            internal Vector2 Origin,Target,Heading;
            internal readonly Vector2[] Stones=new Vector2[5];
            internal int Marks;
            internal float RivalHp;
            internal bool Finished,AllyActive,SecondActive,Goal;
            internal StoneAttack Warning,Impact;
            internal bool Giant=>Mode==CourseKind.Colossus || Mode==CourseKind.Fortress&&Wave==20;
            internal bool Defence=>Mode==CourseKind.Fortress;
            internal bool OpenSide=>Mode==CourseKind.Duel||Defence;
            internal bool Participates(int i)=>i==Me||i==Rival||i==Ally&&(AllyActive||Guard!=null)||
                i==Second&&(SecondActive||Guard!=null);
            internal bool RivalInWave=>!Defence || Wave>0&&Wave%5==0;
            internal bool InBreak=>Defence&&PrepareUntil>0;
            internal bool FasterWin(int team,int current,int elapsed)=>Finished&&Winner==team&&elapsed>0&&
                (current<=0||elapsed<current);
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
            if(rules==null||!rules.Valid||TickIndex!=0||Expedition!=null||Watch!=null||IsRecordingReplay||Training!=null||BotScrimmage||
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
            var board=Lanes.Objectives;
            for(int i=0;i<board.BuildingCount;i++)
            {
                var b=board.BuildingAt(i);
                if(b.IsCore&&b.Team==LocalTeam){c.HomeCore=i;c.CoreHealth=b.Health;}
                if(b.IsCore||b.Route!=1||b.Tier!=0)continue;
                if(b.Team==LocalTeam)c.HomeTower=i;else c.AwayTower=i;
            }
            if(c.Defence)
            {
                // Core loss ends the parent match before its normal end-of-tick
                // callback. Settle this verdict synchronously, before any payout.
                board.BuildingDestroyed+=index=>{if(index==c.HomeCore)FinishCourse(c,false,CourseEnd.Core);};
                Lanes.StructureDamaged+=hit=>RecordCoreHit(c,hit);
            }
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
        // Called only for a separately selected attempt before the first tick.
        // The extra heroes hold their ground. Neither is a mandatory escort
        // and the standard 12-tick survival condition remains in force.
        internal bool EnableGuardAssessment()
        {
            if(TickIndex!=0||Expedition is not {Mode:CourseKind.Chapter,Hero:"granit",Guard:null} c||
                c.Finished||c.AllyActive||c.SecondActive||Economy==null)return false;
            c.Guard=new GuardAssessment();
            void Activate(int seat)
            {
                respawnAt[seat]=0;
                double xp=Economy.XpForLevel(c.Rules.entry_level[(int)c.Mode]);
                if(!double.IsInfinity(xp)&&xp>0)Economy.GrantXp(seat,xp);
                SyncEconomyHealth(seat);
                hp[seat]=MaxHealth(seat);
                PlaceOnCourse(c,seat);
            }
            Activate(c.Ally);Activate(c.Second);
            return true;
        }

        private void PlaceOnCourse(Course c,int i)
        {
            var axis=CourseForward;
            Vector2 point=i==c.Me?-axis*(c.Defence?9:c.Mode==CourseKind.Duel?10:c.Giant?3:2):
                i==c.Ally?-axis*.25f+CourseCross*.6f:i==c.Second?axis*2.7f+CourseCross*1.25f:
                axis*(c.Defence?6:c.Mode==CourseKind.Duel?10:c.Giant?2:2.5f);
            if(c.Guard!=null)
            {
                if(i==c.Ally)point=-axis*7f;
                if(i==c.Second)point=-axis*2f+CourseCross*(LocalTeam==0?4.5f:-4.5f);
            }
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
            if(c.Mode==CourseKind.Chapter)BeginChapterTick(c);
            if(c.Defence&&c.InBreak&&TickIndex+1>=c.PrepareUntil)
            {
                c.PrepareUntil=0;c.Wave++;
                int count=Course.Fighters(c.Wave);
                c.LastDamage=c.Recovered=0;c.LastSource=-1;c.LastDamageAt=0;
                Array.Clear(c.CoreLoss,0,c.CoreLoss.Length);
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
                if(c.Difficulty>0 && DuelOrders(c,bot,seen,out var orders))
                {
                    seats[k]=orders;
                    return;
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

        private bool DuelOrders(Course c,MatchMotion.HeroState bot,bool seen,out AuthorityInput orders)
        {
            orders=default;
            int team=bot.Spec.Team;
            var lanes=Lanes!;
            var tower=lanes.Objectives.BuildingAt(c.HomeTower);
            var offset=tower.Position-bot.Position;
            float distance=offset.Length();
            float reach=lanes.TowerReach+bot.Spec.BodyRadius;
            bool exposed=distance<=reach+.4f;
            bool covered=lanes.BotHasTowerCover(team,tower.Position,lanes.TowerReach);
            bool focused=lanes.FocusedTower(c.Rival,bot)>=0;
            bool ready=cooldown[c.Rival]<=1d/CourseHz+AttackReadyThreshold;
            if(seen)
            {
                if(!exposed)return false;
                var target=new CombatTarget(AttackMode.Hero,c.Me);
                bool lethal=ready&&AttackPreview(c.Rival,target,out _,out bool close)&&close&&
                    IncomingDamage(c.Me,BasicPreview(c.Rival),team,c.Rival,out _,true,team)>=
                    hp[c.Me]+Math.Max(ActiveSkillShield(c.Me),ActiveNeutralShield(c.Me));
                if(lethal&&hp[c.Rival]+Math.Max(ActiveSkillShield(c.Rival),ActiveNeutralShield(c.Rival))>lanes.DuelTowerRisk)
                {orders=new AuthorityInput(Vector2.Zero,true,target:target);return true;}
            }
            else if(covered&&!focused&&CanSeePoint(team,tower.Position,lanes.KitBuildingRadius(c.HomeTower)))
            {
                var target=new CombatTarget(AttackMode.Structure,c.HomeTower);
                if(AttackPreview(c.Rival,target,out _,out bool close))
                {
                    var move=close?Vector2.Zero:motion.SteerBot(c.Rival,Vector2.Normalize(offset),1f,(int)BotIntent.Escort);
                    orders=new AuthorityInput(move,ready&&close,target:target);
                    return true;
                }
            }
            // Escort only friendly, visible units. An unseen player is never
            // used as a destination. With no cover, stay outside tower range.
            Vector2 goal=tower.Position+CourseForward*(reach+1);
            float best=float.PositiveInfinity;
            foreach(var unit in lanes.Creeps)
            {
                if(unit.Team!=team||unit.Health<=0||unit.IsSummon||!CanSeePoint(team,unit.Position,unit.BodyRadius))continue;
                float d=Vector2.DistanceSquared(bot.Position,unit.Position);
                if(d>=best)continue;
                best=d;
                var behind=unit.Position+CourseForward;
                if(Vector2.Dot(behind-goal,CourseForward)>0)goal=behind;
            }
            if(exposed&&(seen||focused))goal=bot.Position+CourseForward;
            var step=goal-bot.Position;
            if(step.LengthSquared()>.01f)step=Vector2.Normalize(step);else step=Vector2.Zero;
            if(seen){orders=new AuthorityInput(step,false);return true;}
            // Explicit creep selection prevents an auto-attack on an uncovered tower.
            foreach(var unit in lanes.Creeps)
            {
                if(unit.Team==team||unit.Health<=0||!CanSeePoint(team,unit.Position,unit.BodyRadius))continue;
                var target=new CombatTarget(AttackMode.Creep,unit.Id);
                if(!AttackPreview(c.Rival,target,out _,out bool close)||!close)continue;
                orders=new AuthorityInput(step,ready,target:target);
                return true;
            }
            orders=new AuthorityInput(step,false);return true;
        }

        private void WindUp(Course c,Vector2 origin,Vector2 dir,Vector2 point)
        {
            int order=c.Threats++;
            c.Warning=c.Phase==3&&order%2==0?StoneAttack.Quake:c.Phase==2&&order%2==0?StoneAttack.Barrage:
                (order%3) switch {0=>StoneAttack.Sweep,1=>StoneAttack.Cleave,_=>StoneAttack.Wave};
            c.Origin=origin;c.Target=point;c.Heading=dir==Vector2.Zero?-CourseForward:dir;
            c.StrikePhase=c.Phase;
            c.StrikeDamage=c.Rules.giant_damage[c.Phase-1]*(1f+c.Rules.tier_bonus*c.Difficulty);
            c.WarningAt=TickIndex;c.StrikeAt=TickIndex+(uint)c.Windup;
            c.SeenWarning=CanSeeHero(LocalTeam,c.Rival);
            c.Marks=0;
            if(c.Warning==StoneAttack.Barrage)
            {
                c.Stones[c.Marks++]=point;
                c.Stones[c.Marks++]=point+CourseCross*c.Rules.stone_spacing;
                c.Stones[c.Marks++]=point-CourseCross*c.Rules.stone_spacing;
            }
            c.InsideStart=InDanger(c,motion.HeroAt(c.Me).Position);
        }
        internal static bool InDanger(Course c,Vector2 pos)
        {
            var from=pos-c.Origin;
            // Absorb projection roundoff at the inclusive diagonal boundary.
            const float epsilon=.000005f;
            float radius=c.Rules.giant_radius[(int)c.Warning]+epsilon;
            if(c.Warning==StoneAttack.Barrage)
            {
                for(int i=0;i<c.Marks;i++)if(Vector2.DistanceSquared(pos,c.Stones[i])<=radius*radius)return true;
                return false;
            }
            if(c.Warning is StoneAttack.Cleave or StoneAttack.Wave)
            {
                float along=Vector2.Dot(from,c.Heading);
                return along>=-epsilon && along<=c.Rules.giant_reach+epsilon && Math.Abs(from.X*c.Heading.Y-from.Y*c.Heading.X)<=radius;
            }
            return c.Warning!=StoneAttack.Rest && from.LengthSquared()<=radius*radius;
        }
        private void AdvanceGiant(Course c)
        {
            if(hp[c.Rival]<=0f)
            {
                CancelStrike(c);
                return;
            }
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
            if(c.Warning==StoneAttack.Rest)return;
            if(TickIndex<c.StrikeAt)
            {
                c.SeenWarning|=CanSeeHero(LocalTeam,c.Rival);
                return;
            }
            if(hp[c.Me]<=0f){CancelStrike(c);c.NextStrike=TickIndex+(uint)c.Rules.giant_interval[c.Phase-1];return;}
            bool inside=InDanger(c,motion.HeroAt(c.Me).Position);
            float absorbed=0;
            if(inside)
            {
                // A low-health passive can grant a replacement shield during Damage.
                double prior=CombatAuditAt(c.Me).WardAbsorbed;
                Damage(c.Me,c.StrikeDamage,1-LocalTeam,source:c.Rival);
                absorbed=(float)(CombatAuditAt(c.Me).WardAbsorbed-prior);
                c.HitsTaken++;c.Blocked+=absorbed;
                if(c.Warning==StoneAttack.Wave&&hp[c.Me]>0)
                    motion.ForceHero(c.Me,c.Heading,c.Rules.wave_push);
            }
            else if(c.InsideStart)c.Dodged[c.StrikePhase-1]++;
            else c.SafeStarts++;
            c.Attempts.Add(new StoneAttempt(c,inside,false,absorbed));
            c.Impact=c.Warning;c.LastImpact=TickIndex;c.Warning=StoneAttack.Rest;
            c.NextStrike=TickIndex+(uint)c.Rules.giant_interval[c.Phase-1];
        }

        private static void CancelStrike(Course c)
        {
            if(c.Warning==StoneAttack.Rest)return;
            c.Attempts.Add(new StoneAttempt(c,false,true,0));c.Cancelled++;
            c.Warning=StoneAttack.Rest;c.SeenWarning=false;
        }

        internal uint ChapterRootLeft(Course c)=>Math.Max(rosterKits[c.Rival].Rooted,TickIndex)-TickIndex;
        private void BeginChapterTick(Course c)
        {
            c.HitSlots=0;c.DashSlot=0;c.HiddenHit=c.RootContact=false;
            c.BeforeStun=blockActionUntil[c.Guard is {Target:>=0} guard?guard.Target:c.Rival];
            c.BeforeRoot=rosterKits[c.Rival].Rooted;
            c.BeforeTaunt=rosterKits[c.Rival].Taunted;
            var audit=CombatAuditAt(c.Me);
            c.BeforeHealing=audit.HealAlly;c.BeforeAbsorb=audit.ShieldAlly;
        }

        // Capture the solved displacement, without the walk earlier in the tick
        // or a subsequent enemy knockback. No attempt exists for a rejected cast.
        private void ChapterDash(Course c,int slot,Vector2 from,Vector2 to)
        {
            c.DashSlot=slot;c.DashLength=Vector2.Distance(from,to);
            var target=motion.HeroAt(c.AllyActive?c.Ally:c.Rival).Position;
            c.LandingGap=Vector2.Distance(target,to);
            c.Approached=c.LandingGap<Vector2.Distance(target,from);
        }
        private void ChapterPulse(Course c,KitSkill skill)
        {
            if(c.Goal||skill!=LocalKitSkill(3))return;
            if(c.Hero=="asteria")
            {
                c.DoubleTick=TickIndex;
                c.Victims=0;c.StepCount=0;
            }
            if(c.Hero=="gorn"&&progress[c.Me].BarrierNotice==TickIndex+2*CourseHz)
            {
                if(progress[c.Me].BarrierResult==1)c.BarrierCast=HeroSkillCue(c.Me,3);
                else c.ResetCombo("EX3_SPACE");
            }
        }
        private void ChapterImpact(Course c,int victim,KitSkill skill)
        {
            if(c.Goal||!(victim==c.Rival||(c.SecondActive||c.Guard!=null)&&victim==c.Second))return;
            int slot=Array.IndexOf(rosterKits[c.Me].Spec!.skills,skill)+1;
            if(slot<1||slot>3)return;
            c.Hits++;
            c.HitSlots|=1<<(slot-1);
            c.CastMask|=c.HitSlots;
            if(slot==2&&c.Guard is {} guard&&guard.Target==victim)
            {
                // Capture protection at contact. Neither a later move nor
                // another actor's control in this tick may earn the mark.
                guard.HitAt=TickIndex;
                guard.Protected=TeamGuardActive(c.Me);
                guard.PriorControl=Math.Max(blockActionUntil[victim],
                    KitTaunter(victim,TickIndex)>=0?rosterKits[victim].Taunted:0);
            }
            if(c.Hero=="mgla"&&slot==2)
                c.HiddenHit=invisibleThrough[c.Me]>TickIndex&&forcedRevealThrough[c.Me]<=TickIndex;
            if(c.Hero=="omela"&&slot==1)c.RootContact=rosterKits[victim].Rooted>TickIndex;
            // Direct chain damage is resolved before the cast cue is published.
            // Channels already have a cue and may deal damage over many ticks.
            bool chain=c.Hero=="iskra"&&slot==2;
            if(!chain&&!((c.Hero=="asteria"||c.Hero=="veya")&&slot==3))return;
            uint cast=chain?TickIndex:HeroSkillCue(c.Me,3);
            if(chain&&c.DoubleTick!=cast){c.ResetCombo("");c.DoubleTick=cast;}
            if(c.Hero=="veya"&&(c.PendingCast!=cast||c.StepCount==0))return;
            int mask=1<<victim;
            if((c.Victims&mask)!=0)return;
            c.Confirm(victim,slot,cast,TickIndex,c.Victims!=0);
            c.Victims|=mask;
        }

        private bool OutstandingChapterSkill(Course c,int slot)
        {
            var skill=LocalKitSkill(slot);
            foreach(var bolt in kitBolts)if(bolt.Owner==c.Me&&bolt.Skill==skill)return true;
            foreach(var hook in pendingHooks)if(hook.Owner==c.Me&&hook.Skill==skill)return true;
            foreach(var zone in kitZones)if(zone.Owner==c.Me&&zone.Skill==skill)return true;
            return false;
        }
        private void CheckChapterSteps(Course c)
        {
            uint now=TickIndex;
            uint Cue(int slot)=>HeroSkillCue(c.Me,slot);
            bool Cast(int slot)=>Cue(slot)==now;
            bool Hit(int slot)=>(c.HitSlots&(1<<(slot-1)))!=0;
            bool Timely(int ticks)=>c.StepCount>0&&now-c.Steps[0].Confirmed<=ticks;
            void Confirm(int slot,int target,bool done=false)=>c.Confirm(target,slot,Cue(slot),now,done);
            int window=c.Rules.combo_window;
            var audit=CombatAuditAt(c.Me);
            var target=rosterKits[c.Rival];
            switch(c.Hero)
            {
                case "granit":
                {
                    var grade=c.Guard;
                    if(Cast(1)){c.ResetCombo("");c.PendingCast=now;grade?.Reset();}
                    if(Hit(1))
                    {
                        foreach(var pull in hookPulls)
                            if(pull.Owner==c.Me&&(pull.Target==c.Rival||grade!=null&&pull.Target==c.Second))
                            {
                                Confirm(1,pull.Target);
                                grade?.Attach(pull.Target,now);
                                c.PendingCast=0;
                                break;
                            }
                    }
                    if(c.PendingCast!=0&&!OutstandingChapterSkill(c,1))c.ResetCombo("EX3_HOOK");
                    if(c.StepCount>0&&!Timely(c.Rules.hook_window))c.ResetCombo("EX3_LATE");
                    if(Cast(2)&&c.StepCount==0)c.ResetCombo("EX3_FIRST");
                    if(Hit(2))
                    {
                        int victim=c.StepCount>0?c.Steps[0].Target:c.Rival;
                        bool complete=Timely(c.Rules.hook_window)&&Cue(2)>c.Steps[0].Confirmed&&
                            (grade==null||grade.HitAt==now)&&blockActionUntil[victim]>Math.Max(c.BeforeStun,now);
                        grade?.Resolve(now,true,complete);
                        if(complete)Confirm(2,victim,true);
                        else if(c.Hint!="EX3_LATE")c.ResetCombo("EX3_FIRST");
                    }
                    else if(grade is {Result:GuardResult.Hooked}&&
                        (now-grade.HookAt>GuardAssessment.Window||
                         Cue(2)>grade.HookAt&&now==Cue(2)+SkillTiming.Ticks(LocalKitSkill(2)!.windup_sec)))
                        grade.Resolve(now,false,false);
                    break;
                }
                case "asteria":
                    if(Cast(3)){c.ResetCombo("");c.PendingCast=now;}
                    if(c.PendingCast!=0&&!OutstandingChapterSkill(c,3))c.ResetCombo("EX3_CENTER");
                    break;
                case "mgla":
                    if(Cast(3)&&invisibleThrough[c.Me]>now)
                    {c.ResetCombo("");Confirm(3,c.Me);}
                    if(Hit(2))
                    {
                        if(c.StepCount==1&&c.HiddenHit&&Cue(2)>c.Steps[0].Cast)Confirm(2,c.Rival,true);
                        else c.ResetCombo("EX3_HIDE");
                    }
                    else if(c.StepCount>0&&invisibleThrough[c.Me]<=now)c.ResetCombo("EX3_HIDE");
                    break;
                case "ratibor":
                    if(Cast(3))
                    {
                        // The rival in this chapter is assigned to the scout.
                        if(target.Taunter==c.Me&&target.Taunted>Math.Max(now,c.BeforeTaunt))Confirm(3,c.Rival,true);
                        else c.ResetCombo("EX3_NEAR");
                    }
                    break;
                case "iskra":
                    if(Cast(2)&&c.Victims!=0)c.Hint="EX3_CHAIN";
                    break;
                case "omela":
                    if(Cast(2)){c.ResetCombo("");c.PendingCast=now;}
                    if(Hit(2)&&target.Rooted>Math.Max(c.BeforeRoot,now))
                    {
                        c.PendingCast=0;Confirm(2,c.Rival);
                    }
                    if(c.PendingCast!=0&&!OutstandingChapterSkill(c,2))c.ResetCombo("EX3_TRAP");
                    if(Hit(1)&&c.StepCount==1&&c.RootContact)Confirm(1,c.Rival,true);
                    else if(Hit(1)||c.StepCount>0&&target.Rooted<=now)c.ResetCombo("EX3_EARLY");
                    break;
                case "gorn":
                    if(Cast(2)&&ActiveSkillShield(c.Me)>0)
                    {c.ResetCombo("");Confirm(2,c.Me);}
                    if(Cast(3))
                    {
                        if(c.StepCount!=1||ActiveSkillShield(c.Me)<=0)c.ResetCombo("EX3_SHIELD");
                        else c.PendingCast=now;
                    }
                    if(c.StepCount==1&&c.PendingCast==0&&ActiveSkillShield(c.Me)<=0)c.ResetCombo("EX3_SHIELD");
                    if(c.PendingCast!=0)
                    {
                        if(Hit(3)&&c.BarrierCast==c.PendingCast)Confirm(3,c.Rival,true);
                        else if(!OutstandingChapterSkill(c,3))c.ResetCombo("EX3_FIELD");
                    }
                    break;
                case "lada":
                    if(c.DashSlot==1)
                    {
                        c.ResetCombo("");
                        if(c.DashLength>0&&c.LandingGap<=LocalKitSkill(3)!.radius&&hp[c.Ally]<MaxHealth(c.Ally))Confirm(1,c.Ally);
                        else c.ResetCombo("EX3_NEAR");
                    }
                    if(Cast(3))
                    {
                        if(Timely(window)&&audit.HealAlly>c.BeforeHealing)Confirm(3,c.Ally,true);
                        else c.ResetCombo("EX3_LEAP");
                    }
                    else if(c.StepCount>0&&!Timely(window))c.ResetCombo("EX3_LATE");
                    break;
                case "strizh":
                case "veya":
                    bool volley=c.Hero=="veya";
                    int slot=volley?3:1;
                    string hint=volley?"EX3_STEP":"EX3_ROLL";
                    if(c.DashSlot==2)
                    {
                        c.ResetCombo("");
                        if(c.DashLength>=(volley?c.Rules.step_distance:c.Rules.roll_distance))Confirm(2,c.Me);
                        else c.ResetCombo(hint);
                    }
                    if(Cast(slot))
                    {
                        if(Timely(window)&&now>c.Steps[0].Cast)c.PendingCast=now;
                        else c.ResetCombo(hint);
                    }
                    if(!volley&&Hit(1)&&Timely(window)&&c.PendingCast==Cue(1)&&Cue(1)>c.Steps[0].Cast)
                        Confirm(1,c.Rival,true);
                    else if(c.PendingCast!=0&&!OutstandingChapterSkill(c,slot))c.ResetCombo(hint);
                    else if(c.StepCount>0&&!Timely(window)&&(!volley||c.PendingCast==0))c.ResetCombo("EX3_LATE");
                    break;
                case "tikhon":
                    // The only living ally in this chapter is the patient.
                    // ShieldAlly credits the actual shield owner on absorption.
                    if(Cast(1)&&audit.HealAlly>c.BeforeHealing&&(c.StepCount==0||c.Steps[0].Slot!=1))
                        Confirm(1,c.Ally,c.StepCount>0);
                    if(audit.ShieldAlly>c.BeforeAbsorb&&Cue(2)>0&&(c.StepCount==0||c.Steps[0].Slot!=2))
                        Confirm(2,c.Ally,c.StepCount>0);
                    break;
                case "klin":
                    if(c.StepCount>0&&!Timely(c.Rules.klin_window))c.ResetCombo("EX3_LATE");
                    if(c.DashSlot!=0)
                    {
                        if(c.StepCount>0&&c.Steps[0].Slot==c.DashSlot)c.ResetCombo("");
                        if(c.DashLength>0&&c.Approached)
                        {
                            Confirm(c.DashSlot,c.Rival);
                            if(Hit(c.DashSlot))c.Victims|=1<<c.Rival;
                            if(c.StepCount==2&&c.Victims==0)c.ResetCombo("EX3_DASH");
                        }
                        else c.ResetCombo("EX3_DASH");
                    }
                    if(Hit(3))
                    {
                        if(c.StepCount==2&&c.Victims!=0&&Timely(c.Rules.klin_window))Confirm(3,c.Rival,true);
                        else if(c.Hint!="EX3_LATE")c.ResetCombo("EX3_DASH");
                    }
                    break;
            }
        }
        private void UpdateChapter(Course c)
        {
            if(hp[c.Me]<=0){FinishCourse(c,false,CourseEnd.Hero);return;}
            if(c.AllyActive&&hp[c.Ally]<=0){FinishCourse(c,false,CourseEnd.Ally);return;}
            if(!c.Goal)CheckChapterSteps(c);
            bool returning=c.Hero=="mgla"&&c.Goal;
            if(c.Goal&&c.HoldLeft(TickIndex)==0&&(!returning||
                Vector2.Dot(motion.HeroAt(c.Me).Position,CourseForward)<c.Rules.retreat_line))
                FinishCourse(c,true,CourseEnd.Chapter);
            else if(TickIndex>=c.Limit)FinishCourse(c,false,returning?CourseEnd.Retreat:CourseEnd.Time);
        }

        internal static (int leader,CourseEnd why,float gap) DuelStanding(float mine,float theirs,int ownKills,int otherKills)
        {
            if((mine<=0)!=(theirs<=0))return (mine>0?1:-1,CourseEnd.Tower,0);
            if(ownKills!=otherKills)return (ownKills.CompareTo(otherKills),CourseEnd.Kills,Math.Abs(ownKills-otherKills));
            if(mine!=theirs)return (mine.CompareTo(theirs),CourseEnd.Health,Math.Abs(mine-theirs));
            return (0,CourseEnd.Draw,0);
        }
        internal (int leader,CourseEnd why,float gap) DuelForecast(Course c)
        {
            var board=Lanes!.Objectives;
            return DuelStanding(board.BuildingAt(c.HomeTower).Health,board.BuildingAt(c.AwayTower).Health,
                Score(LocalTeam),Score(1-LocalTeam));
        }
        private void ResolveDuel(Course c)
        {
            var board=Lanes!.Objectives;
            if(board.BuildingAt(c.HomeTower).Health>0&&board.BuildingAt(c.AwayTower).Health>0&&
               Score(LocalTeam)<c.Rules.duel_kills&&Score(1-LocalTeam)<c.Rules.duel_kills&&TickIndex<c.Limit)return;
            var result=DuelForecast(c);
            FinishCourse(c,result.leader>0,result.why);
        }
        internal static int SeriesPoints(int? winner,int team)=>winner==null?1:winner==team?2:0;

        private void RecordCoreHit(Course c,LaneCombat.StructureHit hit)
        {
            if(hit.Index!=c.HomeCore||hit.Hp<=0)return;
            int source=4;
            if(hit.CreepId!=0)
                foreach(var creep in Lanes!.Creeps)
                    if(creep.Id==hit.CreepId)
                    {
                        source=creep.Kind switch {LaneCombat.CreepKind.Melee=>0,LaneCombat.CreepKind.Ranged=>1,
                            LaneCombat.CreepKind.Siege=>2,LaneCombat.CreepKind.Enhanced=>3,_=>4};
                        break;
                    }
            c.LastSource=source;c.LastDamage=hit.Hp;c.LastDamageAt=hit.Tick;
            c.CoreLoss[source]+=hit.Hp;
            c.CoreHealth=Lanes!.Objectives.BuildingAt(c.HomeCore).Health;
        }
        private void ResolveFortress(Course c)
        {
            var core=Lanes!.Objectives.BuildingAt(c.HomeCore);
            if(core.Health<=0){FinishCourse(c,false,CourseEnd.Core);return;}
            c.Recovered+=Math.Max(0,core.Health-c.CoreHealth);c.CoreHealth=core.Health;
            if(c.InBreak)return;
            if(hp[c.Rival]<=0)respawnAt[c.Rival]=uint.MaxValue;
            c.Required=c.RivalInWave&&hp[c.Rival]>0?1:0;
            foreach(var unit in Lanes.Creeps)
                if(unit.Team!=LocalTeam&&unit.Health>0&&!unit.IsSummon)c.Required++;
            if(c.Required>0)return;
            c.Clear=c.Wave;
            if(c.Wave==20){FinishCourse(c,true,CourseEnd.Cleared);return;}
            if(TickIndex>=c.Limit)return;
            c.PrepareUntil=TickIndex+CourseHz*(uint)c.Rules.trade_seconds;
            int gold=c.Rules.wave_gold+c.Rules.gold_per_wave*c.Wave;
            Economy!.GrantMapGold(humanIndex,gold);
            Economy.GrantXp(humanIndex,c.Rules.wave_xp);
            SyncEconomyHealth(humanIndex);
            GrantNeutralHeal(humanIndex,MaxHealth(humanIndex)*c.Rules.wave_heal);
            c.Pay(gold,c.Rules.wave_xp);
        }
        private void FinishCourse(Course c,bool won,CourseEnd reason)
        {
            if(c.Finished)return;
            CancelStrike(c);
            c.Finished=true;c.Reason=reason;
            c.Winner=reason==CourseEnd.Draw?null:won?LocalTeam:1-LocalTeam;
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
            if(c.Finished)return;
            if(c.Mode==CourseKind.Duel){ResolveDuel(c);return;}
            if(c.Mode==CourseKind.Chapter){UpdateChapter(c);return;}
            if(c.Giant)AdvanceGiant(c);
            if(c.Defence)ResolveFortress(c);
            else if(hp[c.Me]<=0)FinishCourse(c,false,CourseEnd.Hero);
            else if(hp[c.Rival]<=0)FinishCourse(c,true,CourseEnd.Giant);
            if(TickIndex>=c.Limit&&!c.Finished)FinishCourse(c,false,CourseEnd.Time);
        }
    }

    public sealed partial class LaneCombat
    {
        internal float DuelTowerRisk=>tower.attack_damage*Math.Max(1f,tower.hero_ramp_max);
        internal event Action<int,uint,CreepKind>? CourseSpawned;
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
                CourseSpawned?.Invoke(team,tick,kind);
            }
        }
    }
}
