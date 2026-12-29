using System.Numerics;

namespace Rubezh.Simulation;

public sealed partial class OfflineSkirmish
{
    internal void CheckHammer(float factor)
    {
        var d=Training!;
        var skill=LocalKitSkill(1)!;
        float raw=skill.damage*factor*SkillDamagePower(d.Me)*(Upgrades?.Power(d.Me,0,skill.name_key)??1f);
        float expected=IncomingDamage(d.Enemy,raw,LocalTeam,d.Me,out _);
        var c=d.Battle!;
        Expect(c.HammerLanded&&MathF.Abs(c.HammerHit-expected)<.01f&&ResourceAmount(d.Me)==0,
            $"hammer base {raw}, expected {expected}, effective {c.HammerHit}");
    }

    internal static void FieldDiagnostics()
    {
        int count=0;
        var forward=Vector2.UnitY;
        void Check(string hero,Fault type,Action<OfflineSkirmish> action,int button)
        {
            var sim=FieldChecks.Scene(hero);
            var d=sim.Training!;
            var c=d.Battle!;
            action(sim);
            var clue=c.First;
            uint at=clue.At;
            Expect(at>0&&clue.Reason==type&&clue.Actual==button,
                $"{hero} expected {type}, got {clue.Reason} at {at}, button {clue.Actual}");
            if(type==Fault.Lost)Expect(clue.Expected==0&&clue.Actual==0,"hidden recipient privacy");
            sim.PracticeDenied(2,false);
            Expect(c.First.At==at&&c.First.Reason==type,"first feedback must survive follow-up failures");
            count++;
        }
        Check("granit",Fault.Order,s=>s.StepLab(3),3);
        Check("veya",Fault.Order,s=>s.StepLab(2,Vector2.UnitX),2);
        foreach(string hero in new[]{"granit","ratibor"})
        {
            Check(hero,Fault.Miss,s=>{s.StepLab(1,-forward);s.ToTick(40);},1);
            Check(hero,Fault.Early,s=>{s.StepLab(1,forward);s.StepLab(1,forward);},1);
        }
        Check("tikhon",Fault.Shortage,s=>{s.reserves[0].Amount=30;s.StepLab(2,forward);},2);
        Check("mgla",Fault.Shortage,s=>{s.reserves[0].Amount=25;s.StepLab(3);},3);
        foreach(string hero in new[]{"mgla","klin"})
            Check(hero,Fault.Lost,s=>
            {
                int target=s.Training!.Enemy;
                s.GrantInvisibility(target,3);
                s.StepLab(hero=="mgla"?2:3,forward,target);
            },0);

        // A previous refund must not make a shielded follow-up eligible.
        var old=FieldChecks.Scene("klin",variant:true);
        old.StepLab(1,forward*(3.2f/6f));
        var state=old.Training!.Battle!;
        state.Recovered=9;state.RefundTick=old.TickIndex;
        old.StepLab(attack:true);
        Expect(state.Stage==1&&state.First.Reason==Fault.Shield,"refund must belong to this basic attack");

        // Enemy interception spends the third charge even without a hero hit.
        var hammer=FieldChecks.Scene("gorn");
        hammer.StepLab(2);hammer.StepLab(3,forward*.375f);hammer.ToTick(14);
        hammer.Lanes!.PracticeMinion(1,forward*1.6f,CombatCheck.Limit);
        hammer.StepLab(1,forward);hammer.ToTick(25);
        var stopped=hammer.Training!.Battle!;
        Expect(hammer.ResourceAmount(0)==0&&stopped.Charged&&!stopped.HammerLanded&&
            !stopped.Passed&&hammer.Training.CreepDamage>0,"blocked charged hammer");

        var a=FieldChecks.Scene("granit").Training!.Battle!;
        var b=FieldChecks.Scene("granit",variant:true).Training!.Battle!;
        Expect(a.AttemptId(1)!=b.AttemptId(1)&&a.AttemptId(1)!=a.AttemptId(2),"attempt identity");
        var latency=new RetryTimings();
        uint p95=0;
        for(uint i=1;i<=100;i++)
        {
            p95=latency.Add(i*20);
            if(i==1||i==19||i==20)Expect(p95==(i==20?380:i*20),"nearest rank "+i);
        }
        Expect(p95==1900&&latency.Count==100&&latency.Add(9000)==1920&&latency.Count==100,"rolling p95");
        Console.WriteLine($"FIELD_DIAGNOSTICS_OK reasons={count} attempts=3 priorRefund=1 syntheticP95=1900");
    }
}
