using System;
using System.Collections.Generic;
using System.Numerics;
using System.Linq;

namespace Rubezh.Simulation
{
    // Fixtures live in the test assembly only. Advance the clock without other
    // actors when testing a single contact at an exact boundary.
    public sealed partial class OfflineSkirmish
    {
        private static void Expect(bool condition,string detail)
        {
            if(!condition)throw new Exception(detail);
        }
        private void Until(uint tick)
        {
            var idle=new Dictionary<int,Vector2>();
            while(TickIndex<tick)motion.Advance(idle);
        }
        private void Idle(uint tick)
        {
            while(!Ended&&TickIndex<tick)Advance(Vector2.Zero,false);
            Expect(TickIndex==tick,"unexpected early end");
        }
        internal static void CheckCourseEdges(Func<CourseKind,string,int,int,bool,OfflineSkirmish> make)
        {
            for(int tier=0;tier<3;tier++)
            for(int team=0;team<2;team++)
            {
                var sim=make(CourseKind.Duel,"veya",team,tier,false);
                var c=sim.Expedition!;
                var e=sim.Economy!;
                var lanes=sim.Lanes!;
                Expect(sim.hp.Count(h=>h>0)==2&&e.Level(c.Me)==6&&e.Level(c.Rival)==6&&
                    e.Gold(c.Me)==e.Gold(c.Rival)&&e.Gold(c.Me)==e.RoleRules.starting_gold+950,"DUE-01 initial equality");
                Expect(!sim.RecallEnabled&&sim.CanShop(c.Me)&&sim.CanShop(c.Rival),"DUE-01 services");
                int[] count=new int[2];
                lanes.CourseSpawned+=(owner,tick,kind)=>
                {
                    Expect((tick==1||tick==481)&&kind!=LaneCombat.CreepKind.Summon,"DUE-01 cadence");
                    count[owner]++;
                };
                sim.Idle(481);
                Expect(count[0]==6&&count[1]==6,"DUE-01 six per side");
            }
            for(int team=0;team<2;team++)
            foreach(bool reversed in new[]{false,true})
            for(int scene=0;scene<3;scene++)
            {
                var sim=make(CourseKind.Duel,"veya",team,0,reversed);
                var c=sim.Expedition!;var b=sim.Lanes!.Objectives;
                void Tower(int i,float left)
                {
                    var t=b.BuildingAt(i);
                    b.Hit(i,1-t.Team,t.Health-left,false,true,9000);
                }
                sim.Until(9000);
                if(scene==0){Tower(c.HomeTower,0);Tower(c.AwayTower,0);}
                if(scene==1){Tower(c.HomeTower,120);Tower(c.AwayTower,119);}
                if(scene==2)Tower(c.AwayTower,0);
                sim.kills[team]=scene==1?3:scene==2?0:2;
                sim.kills[1-team]=scene==1?3:2;
                sim.AdvanceCourse(c);
                Expect(c.Finished&&c.Reason==(scene==0?CourseEnd.Draw:scene==1?CourseEnd.Health:CourseEnd.Tower)
                    &&(scene==0?c.Winner==null:c.Winner==team),"DUE-02 order independence");
                sim.FinishCourse(c,false,CourseEnd.Time);
                Expect(c.Reason!=CourseEnd.Time,"DUE-02 immutable result");
            }
            Expect(DuelStanding(120,120,1,1).why==CourseEnd.Draw&&DuelStanding(120,119.5f,1,1).gap==.5f&&
                   DuelStanding(120,119.5f,1,2).leader==-1,"DUE-03 standings");
            for(int tier=1;tier<=2;tier++)
            {
                var sim=make(CourseKind.Duel,"veya",0,tier,false);
                var c=sim.Expedition!;var lanes=sim.Lanes!;
                var tower=lanes.Objectives.BuildingAt(c.HomeTower);
                sim.hp[c.Me]=0;sim.respawnAt[c.Me]=100;
                sim.motion.PracticePlace(c.Rival,tower.Position+CourseAxis*4,-CourseAxis);
                lanes.CourseWave(1,1,1,1,false,0);
                lanes.Creeps[0].Position=tower.Position+CourseAxis*2;
                int shots=0;
                lanes.StructureDamaged+=hit=>{if(hit.HeroIndex==c.Rival&&hit.Index==c.HomeTower)shots++;};
                sim.Advance(Vector2.Zero,false);
                Expect(shots==1,"DUE-04 covered attack");
                foreach(var unit in lanes.Creeps)if(unit.Team==1)unit.Health=0;
                sim.cooldown[c.Rival]=0;
                sim.Advance(Vector2.Zero,false);
                var step=sim.authorityInputs![c.Rival]!.Value;
                Expect(shots==1&&step.Target.Mode!=AttackMode.Structure&&Vector2.Dot(step.Move,CourseAxis)>0,"DUE-04 retreat");
            }
            for(int tier=1;tier<=2;tier++)
            for(int team=0;team<2;team++)
            {
                var sim=make(CourseKind.Duel,"veya",team,tier,false);
                var c=sim.Expedition!;var lanes=sim.Lanes!;
                var tower=lanes.Objectives.BuildingAt(c.HomeTower);
                var axis=sim.CourseForward;
                sim.motion.PracticePlace(c.Rival,tower.Position+axis*4,-axis);
                var actor=sim.motion.HeroAt(c.Rival);
                Expect(sim.DuelOrders(c,actor,false,out var orders)&&!orders.Attack&&Vector2.Dot(orders.Move,axis)>0,
                    "DUE-04 no initial wave");
                lanes.CourseWave(1-team,1,1,1,false,0);
                lanes.Creeps[0].Position=tower.Position+axis*2;
                sim.motion.PracticePlace(c.Me,tower.Position+axis*2,axis);
                Expect(sim.CanSeeHero(1-team,c.Me)&&sim.DuelOrders(c,actor,true,out orders)&&!orders.Attack&&
                    Vector2.Dot(orders.Move,axis)>0,"DUE-04 hero returns to defend");
                sim.hp[c.Me]=1;
                sim.hp[c.Rival]=lanes.DuelTowerRisk+1;
                Expect(sim.DuelOrders(c,actor,true,out orders)&&orders.Attack&&orders.Target.Mode==AttackMode.Hero&&
                    orders.Target.Id==c.Me,"DUE-04 lethal and can survive");
                sim.hp[c.Rival]=lanes.DuelTowerRisk;
                Expect(sim.DuelOrders(c,actor,true,out orders)&&!orders.Attack,"DUE-04 avoid fatal retaliation");
            }
            {
                var first=make(CourseKind.Duel,"veya",0,2,false);
                first.Advance(Vector2.Zero,false,extraSkill:1,extraAim:CourseAxis);
                Expect(first.KitProjectileCount>0&&first.SkillCooldown(1)>0,"DUE-05 live action before result");
                var ended=first.Expedition!;
                first.FinishCourse(ended,true,CourseEnd.Tower);
                Expect(ended.FasterWin(0,0,500)&&!ended.FasterWin(0,500,500)&&!ended.FasterWin(0,500,600),
                    "DUE-05 first record only");
                var fresh=make(ended.Mode,ended.Hero,0,ended.Difficulty,false);
                var rematch=fresh.Expedition!;
                Expect(fresh.TickIndex==0&&fresh.KitProjectileCount==0&&fresh.SkillCooldown(1)==0&&
                    !rematch.Finished&&rematch.Me==ended.Me&&fresh.HeroKey(rematch.Rival)==first.HeroKey(ended.Rival),
                    "DUE-05 fresh rematch");
                fresh.FinishCourse(rematch,false,CourseEnd.Draw);
                Expect(!rematch.FasterWin(0,500,300)&&!rematch.FasterWin(1,500,300),"DUE-05 no draw record");
            }
            Expect(SeriesPoints(0,0)+SeriesPoints(0,1)==2&&SeriesPoints(0,0)+SeriesPoints(null,1)==3&&
                SeriesPoints(null,0)+SeriesPoints(null,1)==2,"DUE-06 series");
            Console.WriteLine("DUE mirrors, cadence, reversed boards, simultaneous results, siege and series OK");

            foreach(bool afterClear in new[]{false,true})
            foreach(bool before in new[]{false,true})
            {
                var sim=make(CourseKind.Fortress,"veya",0,0,false);
                var c=sim.Expedition!;
                if(afterClear)
                {
                    sim.Idle(240);
                    foreach(var u in sim.Lanes!.Creeps)u.Health=0;
                    sim.Idle(241);
                    Expect(c.PrepareUntil==481&&c.Rewards==1,"DEF-02 break starts on clear");
                }
                sim.Idle(c.PrepareUntil-1);
                int item=sim.ShopDecision(0,out var reason);
                Expect(item!=0,"DEF-02 affordable");
                if(!before)sim.Idle(c.PrepareUntil);
                var e=sim.Economy!;
                int gold=e.Gold(0);
                Expect(sim.TryBuyItem(0,item,reason)==before,"DEF-02 shop request");
                Expect(before?e.Gold(0)<gold&&e.EquipmentAt(0,0)==item:e.Gold(0)==gold&&e.EquipmentAt(0,0)==0,
                    "DEF-02 purchase atomicity");
            }
            {
                var sim=make(CourseKind.Fortress,"strizh",0,2,false);
                var c=sim.Expedition!;var lanes=sim.Lanes!;
                int rewards=0;
                c.WavePaid+=(wave,gold,xp)=>Expect(++rewards==wave&&gold==320+wave*12&&xp==160,"DEF-03 award");
                for(int wave=1;wave<=20;wave++)
                {
                    sim.Idle(c.PrepareUntil);
                    var units=lanes.Creeps.Where(u=>!u.IsSummon).ToArray();
                    Expect(c.Wave==wave&&units.Length==3+wave/4,"DEF-01 composition "+wave);
                    Expect(units.Count(u=>u.Kind==LaneCombat.CreepKind.Enhanced)==(wave%4==0?1:0),"DEF-01 enhanced");
                    if(wave%5==0)Expect(c.RivalHp==(wave==20?7300:760+110*wave),"DEF-01 leader health");
                    if(wave==20)
                    {
                        Expect(c.Required==9,"DEF-05 announced");
                        units[0].Health=units[1].Health=0;sim.ResolveFortress(c);
                        Expect(c.Required==7,"DEF-05 losses");
                        sim.hp[c.Rival]=1500;sim.AdvanceGiant(c);sim.ResolveFortress(c);
                        Expect(c.Required==10&&c.Phase==3&&c.Windup==23,"DEF-05 reinforcement");
                    }
                    foreach(var u in lanes.Creeps)u.Health=0;
                    if(wave==5)
                    {
                        Expect(lanes.TrySummon(sim,sim.motion,c.Rival,sim.LocalKitSkill(3)!),"DEF-03 helper");
                        sim.ResolveFortress(c);
                        Expect(c.Required==1&&c.Clear==4&&rewards==4,"DEF-03 living commander");
                    }
                    sim.hp[c.Rival]=0;sim.respawnAt[c.Rival]=uint.MaxValue;sim.Advance(Vector2.Zero,false);
                    Expect(c.Clear==wave&&rewards==Math.Min(wave,19),"DEF-03 clear "+wave);
                    if(wave==5)foreach(var u in lanes.Creeps)u.Health=0;
                }
                Expect(c.Reason==CourseEnd.Cleared&&!c.InBreak&&sim.WinningTeam==0,"DEF-04 complete");
            }
            foreach(bool loss in new[]{false,true})
            {
                var sim=make(CourseKind.Fortress,"veya",0,2,false);
                var c=sim.Expedition!;var b=sim.Lanes!.Objectives;
                c.Wave=20;c.PrepareUntil=0;c.Clear=19;
                sim.Until(52200);
                b.Hit(c.HomeCore,1,b.BuildingAt(c.HomeCore).Health-(loss?0:1),false,true,sim.TickIndex);
                sim.AdvanceCourse(c);
                Expect(c.Winner==(loss?1:0)&&c.Clear==(loss?19:20)&&c.Reason==(loss?CourseEnd.Core:CourseEnd.Cleared)&&
                    c.Rewards==0,"DEF-04 priority");
            }
            {
                var sim=make(CourseKind.Fortress,"veya",0,1,false);
                var c=sim.Expedition!;c.Wave=8;
                sim.Idle(240);
                sim.ApplyLaneDamage(c.Me,99999,1);
                uint revive=sim.respawnAt[c.Me];
                Expect(revive>240&&sim.hp[c.Me]==0,"DEF-04 death");
                sim.Idle(revive);
                Expect(sim.hp[c.Me]>0&&c.Wave==9,"DEF-04 respawn");
            }
            {
                var sim=make(CourseKind.Fortress,"veya",0,1,false);
                sim.Idle(240);
                var c=sim.Expedition!;
                var lanes=sim.Lanes!;var b=lanes.Objectives;
                b.Hit(c.HomeCore,1,2900,false,true,240);
                void Apply(int index,float raw)
                {
                    float hp=b.Hit(c.HomeCore,1,raw,false,true,240,out var shield);
                    sim.RecordCoreHit(c,new LaneCombat.StructureHit(c.HomeCore,240,-1,lanes.Creeps[index],hp,shield,0));
                }
                Apply(0,30);Apply(2,100);
                Expect(c.LastSource==2&&c.LastDamage==70&&c.CoreLoss[0]==30&&c.CoreLoss[2]==70,"DEF-06 actual loss");
            }
            Console.WriteLine("DEF 20 waves, 19 awards, shop, core priority, respawn, reinforcement, capped damage OK");
            for(int tier=0;tier<3;tier++)
            {
                var sim=make(CourseKind.Colossus,"veya",0,tier,false);
                var c=sim.Expedition!;
                Expect(c.RivalHp==3900+1050*tier&&!c.Longer,"BOS-01 hp");
                c.Rules.giant_long_warning=true;c.Phase=3;
                Expect(c.Windup==(tier==2?29:23),"BOS-07 tier isolation");
            }
            {
                var sim=make(CourseKind.Colossus,"veya",0,2,false);
                var c=sim.Expedition!;
                foreach(var test in new[]{(4021,1,72),(4020,2,86),(1981,2,86),(1980,3,100)})
                {
                    sim.hp[c.Rival]=test.Item1;
                    sim.AdvanceGiant(c);
                    sim.Damage(c.Rival,100,0,pure:true);
                    Expect(c.Phase==test.Item2&&Math.Abs(test.Item1-sim.hp[c.Rival]-test.Item3)<.001f,"BOS-01 armour");
                }
                sim.hp[c.Rival]=6000;sim.AdvanceGiant(c);
                Expect(c.Phase==3&&sim.Lanes!.Creeps.Count==3,"BOS-01 one-way phases");
                c.Origin=Vector2.Zero;c.Heading=CourseAxis;
                foreach(var shape in new[]{StoneAttack.Cleave,StoneAttack.Sweep,StoneAttack.Wave,StoneAttack.Quake,StoneAttack.Barrage})
                {
                    c.Warning=shape;float radius=c.Rules.giant_radius[(int)shape];
                    bool line=shape is StoneAttack.Cleave or StoneAttack.Wave;
                    var offset=line?c.Heading*9:Vector2.Zero;
                    c.Marks=1;c.Stones[0]=Vector2.Zero;
                    Expect(InDanger(c,offset+CourseCross*radius)&&!InDanger(c,offset+CourseCross*(radius+.01f)),"BOS-02 "+shape);
                    if(line)Expect(!InDanger(c,c.Heading*9.01f)&&!InDanger(c,-c.Heading*.01f),"BOS-02 ends");
                }
            }
            for(int scene=0;scene<6;scene++)
            {
                var sim=make(CourseKind.Colossus,scene==5?"ratibor":"veya",0,0,false);
                var c=sim.Expedition!;
                sim.Until(10);
                c.Phase=2;sim.hp[c.Rival]=1800;
                var point=sim.motion.HeroAt(c.Me).Position;
                var target=scene==3?point+CourseAxis*5:point;
                sim.WindUp(c,point-CourseAxis,CourseAxis,target);
                Expect(c.StrikeDamage==131&&c.Warning==StoneAttack.Barrage&&c.Marks==3&&
                    InDanger(c,target+CourseCross*1.325f),"BOS-03 locked barrage");
                sim.Until(c.StrikeAt-1);sim.hp[c.Rival]=scene==4?0:1000;
                sim.AdvanceGiant(c);
                if(scene==4)
                {
                    Expect(c.Cancelled==1&&c.Attempts.Single().Result==StrikeResult.Cancelled,"BOS-05 cancellation");
                    continue;
                }
                Expect(c.Phase==3&&c.StrikePhase==2&&c.StrikeDamage==131&&c.AnnouncedWindup==36,"BOS-03 carry-over");
                if(scene==0)sim.motion.PracticePlace(c.Me,point+CourseAxis*4,CourseAxis);
                if(scene==1)sim.motion.PracticePlace(c.Me,point+CourseCross*1.325f,CourseAxis);
                if(scene==2)sim.GrantNeutralShield(c.Me,500,c.StrikeAt+2);
                if(scene==5)
                {
                    sim.hp[c.Me]=sim.MaxHealth(c.Me)*.4f;
                    sim.GrantNeutralShield(c.Me,10,c.StrikeAt+2);
                }
                sim.Until(c.StrikeAt);
                float before=sim.hp[c.Me];
                sim.AdvanceGiant(c);
                Expect(c.NextStrike==sim.TickIndex+26&&c.AnnouncedWindup==23,"BOS-03 interval");
                var record=c.Attempts.Single();
                Expect(record.Result==(scene==0?StrikeResult.Dodge:scene==3?StrikeResult.Safe:StrikeResult.Hit),"BOS-05 outcome");
                if(scene==2)Expect(c.Blocked>0&&sim.hp[c.Me]==before,"BOS-05 full shield");
                if(scene==5)Expect(c.Blocked==10&&record.Absorbed==10&&sim.hp[c.Me]<before&&
                    sim.ActiveSkillShield(c.Me)>10,"BOS-05 absorbed before Ratibor passive");
                if(scene==1)Expect(before-sim.hp[c.Me]>0&&before-sim.hp[c.Me]<=131.001f,"BOS-02 overlap");
                sim.WindUp(c,point,CourseAxis,point);
                Expect(c.WindupFraction(c.WarningAt)==0&&c.WindupFraction(c.WarningAt+11)==11f/23&&
                    c.WindupFraction(c.WarningAt+23)==1,"BOS-06 clock");
            }
            for(int scene=0;scene<3;scene++)
            {
                var sim=make(CourseKind.Colossus,"veya",0,0,false);
                var c=sim.Expedition!;
                sim.Until(10);
                var origin=sim.motion.HeroAt(c.Rival).Position;
                var target=sim.motion.HeroAt(c.Me).Position;
                void Obscure()
                {
                    var wall=new MapMotion.Circle(Vector2.Zero,.65f,new MapMotion.ObstacleRules{blocks_vision=true});
                    Expect(sim.motion.TryAddTemporaryBarrier(wall,300,sim.TickIndex)&&!sim.CanSeeHero(0,c.Rival),
                        "BOS-04 blocked sight");
                }
                if(scene!=0)Obscure();
                sim.WindUp(c,origin,-CourseAxis,target);
                var shape=c.Warning;
                Expect(c.SeenWarning==(scene==0),"BOS-04 initial observation");
                if(scene==2)
                {
                    sim.Until(15);
                    Expect(sim.motion.RemoveTemporaryBarrier(Vector2.Zero,300)&&sim.CanSeeHero(0,c.Rival),
                        "BOS-04 witness in mid-cast");
                    sim.AdvanceGiant(c);
                }
                if(scene!=1)Obscure();
                sim.motion.PracticePlace(c.Rival,origin+CourseAxis,-CourseAxis);
                sim.Until(c.StrikeAt-1);
                sim.AdvanceGiant(c);
                var shown=scene==1?StoneAttack.Rest:shape;
                Expect(c.ObservedContour(sim.TickIndex)==shown&&!sim.CanSeeHero(0,c.Rival)&&
                    c.Origin==origin&&c.Target==target&&c.Heading==-CourseAxis&&c.WindupFraction(sim.TickIndex)>.9f,
                    "BOS-04 no tracking through fog");
                sim.Until(c.StrikeAt);
                sim.AdvanceGiant(c);
                Expect(c.ObservedContour(c.StrikeAt)==shown&&c.ObservedContour(c.StrikeAt+9)==shown&&
                    c.ObservedContour(c.StrikeAt+10)==StoneAttack.Rest,"BOS-04 impact lifetime");
            }
            Console.WriteLine("BOS hp, armour, thresholds, five contours, strength, fog, cancellation, shields and countdown OK");

            foreach(uint at in new[]{3588u,3589u,3510u})
            {
                var sim=make(CourseKind.Chapter,at==3510?"ratibor":"iskra",0,0,false);
                var c=sim.Expedition!;
                c.Confirm(c.Rival,2,at,at,true);
                sim.Until(3599);sim.UpdateChapter(c);Expect(!c.Finished,"STO-01 early end");
                if(c.AllyActive)sim.hp[c.Ally]=0;
                sim.Until(3600);sim.UpdateChapter(c);
                Expect(c.Reason==(at==3510?CourseEnd.Ally:at==3588?CourseEnd.Chapter:CourseEnd.Time),"STO-01 boundary");
            }
            foreach(int team in new[]{0,1})
            {
                var sim=make(CourseKind.Chapter,"mgla",team,0,false);
                var c=sim.Expedition!;
                c.Confirm(c.Rival,2,2,2,true);
                sim.Until(15);
                sim.motion.PracticePlace(c.Me,sim.CourseForward*(-4),sim.CourseForward);
                sim.UpdateChapter(c);Expect(!c.Finished,"STO-04 on line");
                sim.motion.PracticePlace(c.Me,sim.CourseForward*(-4.01f),sim.CourseForward);
                sim.UpdateChapter(c);Expect(c.Winner==team,"STO-04 across line");
            }
            CheckChapterEdges(make);
            Console.WriteLine("STO ordered confirmations, timing, same cast/target, survival and mirrored retreat OK");
        }

        private static void CheckChapterEdges(Func<CourseKind,string,int,int,bool,OfflineSkirmish> make)
        {
            OfflineSkirmish Chapter(string hero)
            {
                var sim=make(CourseKind.Chapter,hero,0,0,false);
                sim.Until(100);sim.BeginChapterTick(sim.Expedition!);
                return sim;
            }
            void Accept(OfflineSkirmish s,int slot,uint tick)
            {
                s.rosterKits[s.humanIndex].Cue[slot-1]=tick;
            }
            foreach(int delay in new[]{35,61})
            {
                var sim=Chapter("granit");var c=sim.Expedition!;
                c.Confirm(c.Rival,1,80,100);
                sim.Until((uint)(100+delay));
                sim.BeginChapterTick(c);
                Accept(sim,2,sim.TickIndex-15);
                c.HitSlots=2;
                sim.blockActionUntil[c.Rival]=sim.TickIndex+1;
                sim.UpdateChapter(c);
                Expect(c.Goal==(delay==35),"STO-02 hook window");
            }
            {
                var sim=Chapter("granit");var c=sim.Expedition!;
                Accept(sim,2,100);sim.UpdateChapter(c);
                Expect(c.StepCount==0&&c.Hint=="EX3_FIRST","STO-02 reversed order");
            }
            {
                var sim=Chapter("asteria");var c=sim.Expedition!;
                Accept(sim,3,80);var skill=sim.LocalKitSkill(3)!;
                sim.ChapterPulse(c,skill);sim.ChapterImpact(c,c.Rival,skill);
                sim.Until(115);sim.ChapterPulse(c,skill);sim.ChapterImpact(c,c.Second,skill);
                Expect(!c.Goal&&c.StepCount==1,"STO-03 separate pulses");
                sim.ChapterImpact(c,c.Rival,skill);
                Expect(c.Goal&&c.Steps[0].Confirmed==c.Steps[1].Confirmed,"STO-03 same pulse");
            }
            {
                var sim=Chapter("mgla");var c=sim.Expedition!;
                sim.ChapterImpact(c,c.Rival,sim.LocalKitSkill(2)!);
                Accept(sim,2,100);sim.UpdateChapter(c);
                Expect(!c.Goal&&c.Hint=="EX3_HIDE","STO-04 unhidden hit");
            }
            {
                var sim=Chapter("ratibor");var c=sim.Expedition!;
                Accept(sim,3,100);sim.blockActionUntil[c.Rival]=120;sim.UpdateChapter(c);
                Expect(!c.Goal,"STO-05 stun is not a taunt");
                sim.Until(101);sim.BeginChapterTick(c);
                Accept(sim,3,101);sim.rosterKits[c.Rival].Taunted=132;sim.rosterKits[c.Rival].Taunter=c.Me;
                sim.UpdateChapter(c);sim.Until(190);sim.UpdateChapter(c);
                Expect(!c.Finished&&c.HoldLeft(190)==1,"STO-05 guard 89");
                sim.Until(191);sim.UpdateChapter(c);Expect(c.Winner==0,"STO-05 guard 90");
            }
            {
                var sim=Chapter("iskra");var c=sim.Expedition!;var skill=sim.LocalKitSkill(2)!;
                sim.ChapterImpact(c,c.Rival,skill);sim.Until(400);sim.ChapterImpact(c,c.Second,skill);
                Expect(!c.Goal&&c.StepCount==1,"STO-06 different casts");
                sim.ChapterImpact(c,c.Rival,skill);
                Expect(c.Goal&&c.Steps[0].Cast==400&&c.Steps[1].Cast==400,"STO-06 single arc");
            }
            foreach(uint tick in new[]{299u,300u})
            {
                var sim=Chapter("omela");var c=sim.Expedition!;
                c.Confirm(c.Rival,2,230,264);sim.rosterKits[c.Rival].Rooted=300;
                Accept(sim,1,260);sim.Until(tick);
                sim.ChapterImpact(c,c.Rival,sim.LocalKitSkill(1)!);sim.UpdateChapter(c);
                Expect(c.Goal==(tick==299),"STO-07 contact before expiry");
            }
            foreach(bool occupied in new[]{false,true})
            {
                var sim=Chapter("gorn");var c=sim.Expedition!;var skill=sim.LocalKitSkill(3)!;
                c.Confirm(c.Me,2,65,65);
                c.PendingCast=85;Accept(sim,3,85);
                var center=sim.motion.HeroAt(c.Rival).Position+CourseAxis*(occupied?0:2);
                sim.BarrierPlaced(c.Me,center,skill,sim.TryCreateMapBarrier(center,skill));
                sim.ChapterPulse(c,skill);sim.ChapterImpact(c,c.Rival,skill);
                sim.UpdateChapter(c);Expect(c.Goal!=occupied,"STO-08 placement");
            }
            foreach(int gap in new[]{4,6})
            {
                var sim=Chapter("lada");var c=sim.Expedition!;
                c.DashSlot=1;c.DashLength=2;c.LandingGap=gap;
                Accept(sim,1,100);sim.UpdateChapter(c);
                sim.Until(150);sim.BeginChapterTick(c);Accept(sim,3,150);
                sim.AuditHealing(c.Me,gap==4?c.Ally:c.Me,20);sim.UpdateChapter(c);
                Expect(c.Goal==(gap==4),"STO-09 landing + actual ally restoration");
                if(c.Goal)
                {
                    sim.Until(239);sim.hp[c.Ally]=0;sim.UpdateChapter(c);
                    Expect(c.Reason==CourseEnd.Ally&&c.HoldLeft(239)==1,"STO-09 loss at 89");
                }
            }
            foreach(float distance in new[]{.9f,1f})
            foreach(uint cast in new[]{95u,105u})
            {
                var sim=Chapter("strizh");var c=sim.Expedition!;
                Accept(sim,2,100);c.DashSlot=2;c.DashLength=distance;
                sim.UpdateChapter(c);
                Accept(sim,1,cast);
                sim.Until(105);sim.BeginChapterTick(c);
                // Emulate the launched projectile in flight on tick 105.
                if(cast==105&&c.StepCount>0)c.PendingCast=cast;
                sim.Until(110);c.HitSlots=1;sim.UpdateChapter(c);
                Expect(c.Goal==(distance>=1&&cast>100),"STO-10 roll and shot order");
            }
            foreach(bool hit in new[]{false,true})
            {
                var sim=Chapter("tikhon");var c=sim.Expedition!;
                Accept(sim,2,100);sim.AuditShield(c.Me,c.Ally);
                sim.shields[c.Ally]=100;sim.shieldUntil[c.Ally]=110;
                if(hit)sim.ApplyLaneDamage(c.Ally,30,1);
                sim.UpdateChapter(c);
                sim.Until(111);sim.BeginChapterTick(c);Accept(sim,1,111);
                sim.AuditHealing(c.Me,c.Ally,10);sim.UpdateChapter(c);
                Expect(c.Goal==hit&&c.StepCount==(hit?2:1),"STO-11 credited absorption before heal");
            }
            {
                var sim=Chapter("veya");var c=sim.Expedition!;
                var field=sim.LocalKitSkill(3)!;
                Accept(sim,3,80);sim.ChapterImpact(c,c.Rival,field);sim.ChapterImpact(c,c.Second,field);
                Expect(!c.Goal,"STO-12 volley before step");
                c.Confirm(c.Me,2,100,100);
                c.PendingCast=125;Accept(sim,3,125);
                sim.Until(137);sim.ChapterPulse(c,field);sim.ChapterImpact(c,c.Rival,field);
                sim.Until(173);sim.ChapterPulse(c,field);sim.ChapterImpact(c,c.Rival,field);
                Expect(!c.Goal&&c.StepCount==2,"STO-12 no duplicate hero");
                sim.ChapterImpact(c,c.Second,field);
                Expect(c.Goal&&c.Steps[1].Confirmed==137&&c.Steps[2].Confirmed==173,"STO-12 pulse 1 and 5");
            }
            for(int scene=0;scene<4;scene++)
            {
                var sim=Chapter("klin");var c=sim.Expedition!;
                void Dash(int slot)
                {
                    Accept(sim,slot,sim.TickIndex);
                    c.DashSlot=slot;c.DashLength=1.5f;c.Approached=true;
                    if(scene!=1&&slot==2)c.HitSlots=2;
                    sim.UpdateChapter(c);
                }
                Dash(2);sim.Until(146);sim.BeginChapterTick(c);
                if(scene!=2)Dash(1);
                sim.Until(scene==3?221u:180u);sim.BeginChapterTick(c);
                Accept(sim,3,sim.TickIndex);c.HitSlots=4;sim.UpdateChapter(c);
                Expect(c.Goal==(scene==0),"STO-13 two dashes, one hit, finisher within 120");
            }
        }
    }
}

