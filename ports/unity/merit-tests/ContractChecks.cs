using System.Numerics;
using Rubezh.Preview;

namespace Rubezh.Simulation;

internal static class ContractChecks
{
    internal static void Run()
    {
        var failures=new List<Exception>();
        foreach(string name in ArenaFixture.Order)
        {
            var regular=FieldChecks.Scene(name);
            if(regular.Training!.Battle!.Experiment!=OfflineSkirmish.KitExperiment.None)throw new Exception("Lab leaked");
            try{regular.KitBoundary(name);}catch(Exception e){failures.Add(e);}
            try{FieldChecks.Scene(name).ContactBoundaries(name);}catch(Exception e){failures.Add(e);}
            try{FieldChecks.Scene(name,lab:true).LabBoundary(name);}catch(Exception e){failures.Add(e);}
        }
        if(failures.Count>0)throw new AggregateException(failures);
        var normal=new OfflineSkirmish.Trial("1",2,false,OfflineSkirmish.Mission.None);
        foreach(var (tick,fault,stars) in new[]{(180u,0,3),(181u,0,2),(240u,0,2),(241u,0,0),(180u,1,2)})
        {
            normal.Finished=tick;normal.Wrong=fault;
            if(normal.Stars!=stars)throw new Exception("Unexpected star boundary");
        }
        Console.WriteLine("KIT_BOUNDARIES_OK heroes=12 labs=12 stars=5");
    }
}
public sealed partial class OfflineSkirmish
{
    private static void Expect(bool value,string label)
    {
        if(!value)throw new Exception(label);
    }
    private static bool Rough(float x,float y)=>MathF.Abs(x-y)<.02f;
    private void StepLab(int slot=0,Vector2? aim=null,int target=-1,bool attack=false)
    {
        Advance(Vector2.Zero,attack,extraSkill:slot,extraAim:aim,
            target:new CombatTarget(AttackMode.Hero,Training!.Enemy),
            skillTarget:target<0?default:new CombatTarget(AttackMode.Hero,target));
    }
    private void ToTick(uint tick)
    {
        while(TickIndex<tick)StepLab();
    }
    internal void LabBoundary(string key)
    {
        // Neutralize the starter emblem for base-value contract tests.
        for(int i=0;i<plans.Length;i++)plans[i].Recovery=plans[i].Rate=0f;
        var d=Training!;
        var c=d.Battle!;
        int me=d.Me,enemy=d.Enemy;
        var f=Vector2.UnitY;
        var x=Vector2.UnitX;
        void Require(bool expected)=>Expect(expected,$"Lab {key} at {TickIndex}, stage={c.Stage}, spent={c.Spent}");
        Require(c.Experiment!=KitExperiment.None);
        switch(key)
        {
            case "granit":
                StepLab(1,f);
                ToTick(16);
                Require(IsSuppressed(enemy));
                uint stun=blockActionUntil[enemy],ready=rosterKits[me].Ready[0];
                var before=motion.HeroAt(enemy).Position;
                StepLab(1);
                Require(!IsSuppressed(enemy)&&blockActionUntil[enemy]==stun&&before==motion.HeroAt(enemy).Position&&
                    rosterKits[me].Ready[0]==ready&&c.Repeated==TickIndex);
                break;
            case "asteria":
                StepLab(3,f*(5f/8.5f));ToTick(30);
                Require(d.Hits==2);
                StepLab(3);Require(KitFieldCount==0&&HeroCastLocked(me)&&c.Spent==70);
                ToTick(39);Require(HeroCastLocked(me));ToTick(40);Require(!HeroCastLocked(me)&&d.Hits==2);
                break;
            case "mgla":
                StepLab(3);StepLab(1,f*(4f/7f),d.Other);
                Require(d.SecondaryDamage>d.Damage&&d.Hits==1&&d.SecondHits==1&&d.Traits==1);
                break;
            case "iskra":
                StepLab(2,f,enemy);
                Require(hp[c.Responder]<MaxHealth(c.Responder)&&hp[d.Other]==MaxHealth(d.Other)&&blockActionUntil[c.Responder]==0);
                break;
            case "ratibor":
                StepLab(2,x*.2f);Require(Rough(motion.HeroAt(me).Position.X,2f));break;
            case "strizh":
                StepLab(3);ToTick(39);
                var scout=Lanes!.Creeps.Single(m=>m.IsSummon);
                Require(!c.Recall);
                uint shot=scout.AttackTick;
                StepLab(3);ToTick(150);
                Require(c.Recall&&scout.AttackTick==shot&&Lanes.Creeps.Contains(scout));
                ToTick(151);Require(!Lanes.Creeps.Contains(scout));break;
            case "omela":
                StepLab(2,f*.32f);ToTick(182);
                Require(kitZones.Count==1&&!kitZones[0].Scouting(TickIndex)&&kitZones[0].Armed(TickIndex));
                motion.PracticePlace(enemy,f*3,-f);StepLab();Require(kitZones[0].TrapTriggered&&d.Hits==1);break;
            case "gorn":
                StepLab(3,f*.375f);ToTick(25);StepLab(3);
                Require(motion.TemporaryBarriers.Count==1);
                ToTick(27);StepLab(3);Require(motion.TemporaryBarriers.Count==0&&progress[me].BarrierUntil==0&&KitFieldCount==1&&ResourceAmount(me)==2);
                break;
            case "lada":
                float hp1=hp[d.Ally],hp2=hp[c.Partner];
                StepLab(3,x);Require(Rough(hp[d.Ally]-hp1,120f));
                motion.PracticePlace(me,-f*4,x);motion.PracticePlace(d.Ally,f*3,x);
                ToTick(31);Require(Rough(hp[c.Partner]-hp2,80f)&&Rough(hp[d.Ally]-hp1,120f)&&ResourceAmount(me)==2);
                break;
            case "tikhon":
                float lost=hp[d.Ally],other=hp[c.Partner];
                Require(Rough(PrayerEstimate(d.Ally,f),250)&&Rough(PrayerEstimate(c.Partner,f),50));
                StepLab(1,-f);Require(c.Spent==0);StepLab(1,f);
                Require(Rough(hp[d.Ally]-lost,250)&&Rough(hp[c.Partner]-other,50)&&c.Spent==32);
                break;
            case "veya":
                StepLab(3,f*(6f/9f));
                Require(DriftLane(LocalTeam,out var start,out var finish,out var width)&&Rough(start.Y,6)&&Rough(finish.Y,8)&&Rough(width,2.7f));
                for(uint wave=0;wave<5;wave++)
                {
                    if(wave==2)StepLab(2,x);
                    ToTick(13+wave*9);
                    Require(Rough(kitZones[0].Field.Center.Y,6+wave*.5f)&&Rough(kitZones[0].Field.Center.X,0));
                }
                break;
            case "klin":
                StepLab(1,f);ToTick(30);float victim=hp[enemy];
                StepLab(2,-f);Require(Rough(motion.HeroAt(me).Position.Y,2)&&c.Spent==63&&victim==hp[enemy]&&rosterKits[enemy].Slowed==0);
                break;
        }
    }

    internal void KitBoundary(string key)
    {
        // Neutralize the starter emblem for base-value contract tests.
        for(int i=0;i<plans.Length;i++)plans[i].Recovery=plans[i].Rate=0f;
        var d=Training!;
        int me=d.Me,foe=d.Enemy;
        var f=Vector2.UnitY;
        var x=Vector2.UnitX;
        var state=rosterKits[me];
        void Require(bool expected)=>Expect(expected,$"Kit {key} at {TickIndex}, shots={d.Hits}, reserve={ResourceAmount(me)}");
        float Strike(bool basic=true)=>OnHeroStrike(me,foe,100,basic,out _);
        void Set(uint tick)=>motion.Advance(new Dictionary<int,Vector2>()); // clock-only checks below avoid mutating cooldowns
        void Clock(uint tick){while(TickIndex<tick)Set(tick);}
        switch(key)
        {
            case "granit":
                motion.PracticePlace(d.Ally,x*5.5f,f);Require(Rough(TeamGuardDamageFactor(me,foe),.7f)&&TeamGuardDamageFactor(me,-1)==1);
                motion.PracticePlace(d.Ally,x*5.51f,f);Require(TeamGuardDamageFactor(me,foe)==1);
                ToTick(99);StepLab(1,f);ToTick(108);Require(KitProjectileCount==0);
                ToTick(109);Require(KitProjectileCount==1);ToTick(116);Require(EarliestSlam()==135);
                break;
            case "asteria":
                Clock(10);Strike();Clock(129);Strike();Clock(248);Strike();
                Require(state.Hasted==293&&Rough(state.MovementFactor(292),1.18f)&&state.MovementFactor(293)==1);
                Clock(368);Strike();Require(progress[me].Stacks==1);
                break;
            case "mgla":
                StepLab(3,attack:true);Require(invisibleThrough[me]==37&&state.Hasted==76);
                motion.PracticePlace(foe,f*2,-f);
                for(int i=0;i<4;i++)StepLab(attack:true);
                Require(lastShot[me]==0);StepLab();StepLab(attack:true);Require(lastShot[me]==7&&d.Traits==1&&state.Hasted==76);
                break;
            case "iskra":
                Require(Strike()==100&&Strike()==100&&Rough(Strike(false),115));
                Strike();Strike();Clock(120);Require(Strike(false)==100);
                motion.PracticePlace(d.Other,f*5+x*3.5f,-f);Require(ChainPreview(2,f)!=null);
                motion.PracticePlace(d.Other,f*5+x*3.51f,-f);Require(ChainPreview(2,f)==null);
                break;
            case "ratibor":
                hp[me]=560;KitAfterDamage(me);Require(ActiveSkillShield(me)==0);
                hp[me]=559;KitAfterDamage(me);Require(Rough(ActiveSkillShield(me),168)&&shieldUntil[me]==120&&state.PassiveReady==900);
                StepLab(1,f);ToTick(6);Require(SpearWindow(f*5).Intersects);
                GrantInvisibility(foe,1);StepLab();Require(SpearWindow(f*5).Ticks==0);
                break;
            case "strizh":
                Clock(100);Strike();Clock(189);motion.PracticePlace(me,x,f);Require(Rough(Strike(),107));
                Clock(279);motion.PracticePlace(me,2*x,f);Require(Strike()==100);
                Clock(310);motion.PracticePlace(me,2.99f*x,f);Require(Strike()==100);
                break;
            case "omela":
                StepLab(2,.32f*f);ToTick(11);Require(!KitFieldArmed(0));ToTick(12);Require(KitFieldArmed(0));
                ToTick(146);Require(TrapWindow(f*3).Spare==1);StepLab();Require(TrapWindow(f*3).Spare==0);
                ToTick(162);Require(KitFieldCount==0);break;
            case "gorn":
                Require(Rough(WardEstimate().Amount,240));reserves[me].Amount=3;
                Require(Rough(WardEstimate().Amount,283.2f)&&Rough(WardEstimate().Bonus,43.2f));
                shields[me]=300;shieldUntil[me]=100;StepLab(2);Require(ResourceAmount(me)==3&&SkillCue(2)==0);
                break;
            case "lada":
                for(int i=0;i<5;i++){Clock((uint)(10+i*35));Require(Rough(Strike(),100+2.5f*Math.Min(i+1,4)));}
                Clock(240);Require(Rough(Strike(),102.5f)&&ResourceAmount(me)==1);
                Require(AlliesAtLanding(-4*f)==2&&AlliesAtLanding(4*f)==0);
                break;
            case "tikhon":
                int second=d.Battle!.Partner;
                motion.PracticePlace(second,x*4,f);hp[me]=MaxHealth(me)-250;hp[d.Ally]=MaxHealth(d.Ally)-150;hp[second]=MaxHealth(second)-100;
                Require(Rough(PrayerEstimate(me),150)&&Rough(PrayerEstimate(d.Ally),90)&&Rough(PrayerEstimate(second),60));
                progress[d.Ally].WoundUntil=200;progress[d.Ally].AntiHeal=.2f;
                Require(Rough(PrayerEstimate(d.Ally),72));float prior=hp[d.Ally];StepLab(1);Require(Rough(hp[d.Ally]-prior,72));
                break;
            case "veya":
                for(int i=0;i<5;i++)Strike();
                Require(Rough(AttackInterval(me),.86f/1.35f));Clock(90);Require(Rough(AttackInterval(me),.86f));
                Require(ShotStop(1,f,out _)==StopKind.Hero);
                break;
            case "klin":
                hp[foe]=.301f*MaxHealth(foe);Require(Strike()==100&&!ExecutionForecast(f,default).Execute);
                hp[foe]=.3f*MaxHealth(foe);shields[foe]=350;shieldUntil[foe]=90;
                motion.PracticePlace(foe,f*3,-f);
                Require(Rough(Strike(false),118)&&ExecutionForecast(f,default)==(true,true,true));
                GrantInvisibility(foe,1);StepLab(3,f,foe);Require(ResourceAmount(me)==100&&d.Battle!.First.Reason==Fault.Lost);
                break;
        }
    }
}
