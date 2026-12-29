using System.Numerics;

namespace Rubezh.Simulation;

// Pair each experiment with an independent control. This catches accidental
// changes to ordinary taps, unlocked cooldowns and position-dependent effects.
public sealed partial class OfflineSkirmish
{
    internal static void TestLabControls()
    {
        var problems=new List<Exception>();
        int cases=0;
        void Run(string hero,int index,Action<OfflineSkirmish> action,bool lab=true)
        {
            try
            {
                var sim=FieldChecks.Scene(hero,lab:lab);
                if(!lab)sim.Training!.Battle!.End=1; // disable the scripted lesson only
                for(int i=0;i<sim.plans.Length;i++)sim.plans[i].Recovery=sim.plans[i].Rate=0f;
                action(sim);
                Expect(sim.Training!.Lesson!.Stars==0&&!sim.Training.Battle!.Passed,"experiment reward");
                cases++;
            }
            catch(Exception e)
            {
                Console.WriteLine($"FAIL {hero}/{index}: {e}");
                problems.Add(e);
            }
        }
        foreach(int i in new[]{0,1,2})Run("granit",i,s=>s.ChainRelease(i));
        foreach(int i in new[]{0,1,2,3})Run("asteria",i,s=>s.CancelChannel(i),i!=0);
        foreach(int i in new[]{0,1,2,3})Run("mgla",i,s=>s.MarkGroup(i));
        foreach(int i in new[]{0,1,2})Run("iskra",i,s=>s.ForkArc(i));
        foreach(int i in new[]{0,1,2,3,4})Run("ratibor",i,s=>s.ScaledRush(i));
        foreach(int i in new[]{0,1})Run("strizh",i,s=>s.ScoutRepeat(i==1),i==1);
        foreach(int i in new[]{0,1})Run("omela",i,s=>s.QuietVision(i==1),i==1);
        Run("gorn",0,s=>s.OpenPath());
        foreach(int i in new[]{0,1})Run("lada",i,s=>s.HealingEcho(i==1));
        foreach(int i in new[]{0,1})Run("tikhon",i,s=>s.BudgetSplit(i==1));
        foreach(int i in new[]{0,1})Run("veya",i,s=>s.FixedVolley(i==1),i==1);
        foreach(int i in new[]{0,1,2})Run("klin",i,s=>s.PhaseBack(i));
        if(problems.Count!=0)throw new AggregateException(problems);
        Console.WriteLine($"LAB_CONTROLS_OK cases={cases} heroes=12");
    }
    private void ChainRelease(int variant)
    {
        int enemy=Training!.Enemy;
        StepLab(1,Vector2.UnitY);
        while(TickIndex<20&&!IsSuppressed(enemy))StepLab();
        Expect(IsSuppressed(enemy),"contact");
        StepLab();StepLab();
        float start=motion.HeroAt(enemy).Position.Y;
        uint ready=rosterKits[0].Ready[0];
        if(variant==2)ApplyKitControl(enemy,new KitSkill{stun_sec=2f},owner:Training.Ally);
        uint stun=blockActionUntil[enemy];
        StepLab(variant==0?0:1);
        ToTick(30);
        float end=motion.HeroAt(enemy).Position.Y;
        Expect(start>1&&(variant==0?end<start:Rough(start,end))&&rosterKits[0].Ready[0]==ready&&
            !IsSuppressed(enemy)&&(variant!=2||stun==blockActionUntil[enemy]&&stun>TickIndex),
            $"chain {start}/{end} control={stun}/{blockActionUntil[enemy]}");
    }
    private void CancelChannel(int variant)
    {
        var d=Training!;
        Clock(99);StepLab(3,Vector2.UnitY*(5/8.5f));
        uint ready=rosterKits[0].Ready[2];
        ToTick(111);Expect(d.Hits==0,"wind-up");
        StepLab();Expect(d.Hits==1,"112");
        ToTick(126);Expect(d.Hits==1,"126");
        StepLab();Expect(d.Hits==2,"127");
        ToTick(129);
        if(variant==2)ApplyKitControl(0,new KitSkill{stun_sec=1},owner:d.Enemy);
        if(variant==3)
        {
            // Projectile contact and cancel are due on the same tick.
            var stun=new KitSkill{kind="projectile",map_target_mask=1,range=10,speed=30,
                radius=.25f,damage=20,stun_sec=1,cooldown=10};
            var start=Vector2.UnitY*1.25f;
            kitBolts.Add(new KitBolt(d.Enemy,stun,BoltMotion.Launch(start,0,-Vector2.UnitY,stun.Bolt),20,start));
        }
        StepLab(3);
        if(variant==3)Expect(blockActionUntil[0]>130&&rosterKits[0].CastingUntil==0,"projectile interrupted voluntary exit");
        Expect((d.Battle!.Repeated==130)==(variant==1)&&KitFieldCount==(variant==0?1:0)&&
            rosterKits[0].Ready[2]==ready,"130 cancel");
        ToTick(138);if(variant==1)Expect(HeroCastLocked(0),"still recovering");
        StepLab();if(variant==1)Expect(!HeroCastLocked(0),"139 recovered");
        ToTick(142);Expect(d.Hits==(variant==0?3:2),"142 normal third pulse");
    }
    private void MarkGroup(int variant)
    {
        var d=Training!;
        if(variant==3)GrantInvisibility(d.Other,1);
        StepLab(3);
        int target=variant switch{1=>d.Enemy,2 or 3=>d.Other,_=>-1};
        StepLab(1,Vector2.UnitY*(4/7f),target);
        Expect(d.Hits==1&&d.SecondHits==1&&d.Traits==1&&
            (d.SecondaryDamage>d.Damage)==(variant==2)&&Rough(motion.HeroAt(0).Position.Y,4),
            $"mark {d.Damage}/{d.SecondaryDamage}");
    }
    private void ForkArc(int variant)
    {
        var d=Training!;
        int third=d.Battle!.Responder;
        if(variant==2)Place(third,4,8);
        StepLab(2,variant==0?null:Vector2.UnitY,d.Enemy);
        Expect(d.Hits==1&&d.SecondHits==(variant==0?1:0)&&
            (hp[third]<MaxHealth(third))==(variant==1)&&blockActionUntil[third]==0&&blockActionUntil[d.Other]==0&&
            d.Battle.Spent>0,"fork contacts");
    }
    private void ScaledRush(int variant)
    {
        motion.ResetHero(Training!.Enemy);
        motion.FaceHero(0,Vector2.UnitX);
        if(variant>=3)Wall(new(1.5f+motion.HeroAt(0).Spec.BodyRadius,0),.5f);
        Vector2? aim=variant is 2 or 4?null:Vector2.UnitX*(variant==0?.2f:.8f);
        StepLab(2,aim);
        float distance=motion.HeroAt(0).Position.X;
        Expect(Rough(distance,variant switch{0=>2,1=>4,2=>5,_=>1})&&
            rosterKits[0].Ready[1]==1+SkillTiming.Ticks(LocalKitSkill(2)!.cooldown),"rush "+distance);
    }
    private void ScoutRepeat(bool recall)
    {
        StepLab(3);
        var scout=Lanes!.Creeps.Single(x=>x.IsSummon);
        ToTick(39);uint last=scout.AttackTick;
        StepLab(3);ToTick(110);
        Expect(scout.SummonSight==2.5f&&Training!.Battle!.Recall==recall&&
            (recall?scout.AttackTick==last:scout.AttackTick>last),"scout "+last+"/"+scout.AttackTick);
        ToTick(150);Expect(Lanes.Creeps.Contains(scout),"still available");
        StepLab();Expect(!Lanes.Creeps.Contains(scout)&&!CanRepeatLab(3),"same lifetime");
        if(recall)
        {
            ToTick(rosterKits[0].Ready[2]-1);StepLab(3);
            Expect(Lanes.Creeps.Any(x=>x.IsSummon)&&CanRepeatLab(3)&&!ScoutReturning(0),"new scout starts hunting");
            StepLab(3);Expect(ScoutReturning(0),"new scout can be called back");
        }
    }
    private void QuietVision(bool quiet)
    {
        var point=new Vector2(2.7f,3.2f);
        ConfigureBrush(new[]{new Brush(point,Vector2.One)},1,14,4);
        StepLab(2,new(0,.32f));ToTick(20);
        var trap=kitZones.Single();
        Expect(trap.Quiet==quiet&&trap.Scouting(TickIndex)!=quiet&&CanSeePoint(0,point)!=quiet,"brush visibility");
        ToTick(182);
        Expect((kitZones.Count==1)==quiet,"wait 170");
    }
    private void OpenPath()
    {
        StepLab(3,new(0,.375f));ToTick(25);
        var c=Training!.Battle!;
        uint ready=rosterKits[0].Ready[2];
        Expect(c.BarrierAt>0&&motion.TemporaryBarriers.Count==1,"raised");
        StepLab(3);Expect(c.Repeated==0,"14 blocked");
        StepLab();StepLab(3);
        Expect(c.Repeated==28&&motion.TemporaryBarriers.Count==0&&rosterKits[0].Ready[2]==ready&&
            progress[0].BarrierUntil==0&&ResourceAmount(0)==2&&KitFieldCount==1,"16 open");
        StepLab(1,Vector2.UnitY);ToTick(38);
        Expect(Training.Hits>0&&ResourceAmount(0)==3,"hammer after open");
    }
    private void HealingEcho(bool dies)
    {
        var d=Training!;
        int first=d.Ally,other=d.Battle!.Partner;
        Place(other,-1,1);
        hp[first]=MaxHealth(first)-300;hp[other]=MaxHealth(other)-300;hp[0]=MaxHealth(0)-300;
        StepLab(3,Vector2.UnitY);
        var ready=rosterKits[0].Ready[2];
        ToTick(30);Expect(Rough(MaxHealth(first)-hp[first],180),"echo 60%");
        Place(other,-7);
        if(dies){hp[0]=0;respawnAt[0]=uint.MaxValue;}
        StepLab();
        Expect(Rough(MaxHealth(first)-hp[first],dies?180:100)&&Rough(MaxHealth(other)-hp[other],180)&&
            ready==rosterKits[0].Ready[2]&&ResourceAmount(0)==2,"echo 40%");
    }
    private void BudgetSplit(bool direct)
    {
        var d=Training!;
        int a=d.Ally,b=d.Battle!.Partner;
        hp[a]=MaxHealth(a)-250;hp[b]=MaxHealth(b)-250;
        StepLab(1,direct?Vector2.UnitY:null);
        Expect(Rough(MaxHealth(a)-hp[a],direct?0:100)&&Rough(MaxHealth(b)-hp[b],direct?200:100)&&
            Rough((float)d.HealedAlly,300)&&d.Battle.Spent==32,"same healing budget");
    }
    private void FixedVolley(bool drift)
    {
        StepLab(3,Vector2.UnitY*((drift?8.5f:6f)/9f));
        Expect(DriftLane(LocalTeam,out _,out var end,out _)==drift&&(!drift||Rough(end.Y,9)),"drift guide clamped");
        for(uint i=0;i<5;i++)
        {
            ToTick(13+i*9);
            Expect(Rough(kitZones[0].Field.Center.Y,drift?i==0?8.5f:9:6),"drift center "+i);
        }
    }
    private void PhaseBack(int variant)
    {
        var d=Training!;
        StepLab(1,Vector2.UnitY);ToTick(variant==1?46u:30u);
        if(variant==0)rosterKits[0].Rooted=50;
        Place(d.Enemy,variant==2?4:0,variant==2?6:2);
        float life=hp[d.Enemy],spent=d.Battle!.Spent;
        StepLab(2,variant==2?Vector2.UnitX:-Vector2.UnitY);
        Expect(variant==0?life==hp[d.Enemy]&&d.Battle.Spent==spent&&SkillCooldown(2)==0:
            life>hp[d.Enemy]&&rosterKits[d.Enemy].Slowed>TickIndex&&Rough(d.Battle.Spent-spent,29),
            "root or normal phase hit");
    }
}
