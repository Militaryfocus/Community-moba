using System.Numerics;
using Rubezh.Preview;

namespace Rubezh.Simulation;

internal static class FieldChecks
{
    internal static OfflineSkirmish Scene(string name,int team=0,bool variant=false,bool lab=false)
    {
        var scene=new ArenaFixture(Array.IndexOf(ArenaFixture.Order,name),team,fieldCheck:true);
        var match=scene.Match;
        match.BeginPractice(OfflineSkirmish.Exercise.Dummy);
        match.BeginCombatCheck(variant,lab);
        if(match.PracticeRestore()||match.CanShop(0)||match.IsRecordingReplay)throw new Exception("Practice isolation");
        return match;
    }
    private static void TryCombo(string name,int team,bool variant)
    {
        var sim=Scene(name,team,variant);
        var d=sim.Training!;
        var check=d.Battle!;
        var f=team==0?Vector2.UnitY:-Vector2.UnitY;
        var x=Vector2.UnitX;
        var lockOn=new CombatTarget(AttackMode.Hero,d.Enemy);
        Vector2 Aim(float side,float distance)=>x*side+f*distance;
        Vector2 ToFoe()=>sim.PlayerAt(d.Enemy).Hero.Position-sim.PlayerAt(d.Me).Hero.Position;
        void Step(int slot=0,Vector2? aim=null,bool shot=false,Vector2 move=default)
        {
            if(check.End!=0)return;
            sim.Advance(move,shot,extraSkill:slot,extraAim:aim,target:lockOn,attackPressed:shot);
        }
        void Wait(int ticks)
        {
            for(int j=0;j<ticks;j++)Step();
        }
        switch(name)
        {
            case "granit":
                Step(1,f);Wait(20);Step(2);Wait(20);break;
            case "asteria":
                Step(shot:true);Wait(35);Step(shot:true);Wait(35);Step(shot:true);
                for(int i=0;i<15;i++)Step(move:x);
                Step(2,(ToFoe()+x*.8f)/9f);Wait(12);Step(3,(ToFoe()+x*.8f)/8.5f);Wait(40);
                break;
            case "iskra":
                Step(shot:true);Wait(35);Step(shot:true);Step(3,Aim(.6f,5)/10);Wait(11);Step(2,f);Wait(12);break;
            case "mgla":
                Step(3);for(int i=0;i<8;i++)Step(move:f);
                Step(2,f);Step(shot:true);Step(1,x*(4f/7f));break;
            case "klin":
                Step(1,f*(3.2f/6f));Step(shot:true);Step(3,f);Step(2,x);break;
            case "ratibor":
                Step(1,f);Wait(8);Step(2,f);Wait(8);Step(3);break;
            case "strizh":
                Step(3);Step(shot:true);for(int i=0;i<6;i++)Step(move:x);
                Step(1,ToFoe());Wait(35);Step(shot:true);Wait(33);Step(2,x);break;
            case "omela":
                Step(2,f*.32f);Wait(11);Step(1,f);Wait(16);Step(3,f*.32f);Wait(80);break;
            case "gorn":
                Step(2);Step(3,f*(3f/8f));Wait(12);
                if(check.End!=0||sim.ResourceAmount(d.Me)!=3)throw new Exception("Gorn lost hammer after placement");
                Step(1,Vector2.Normalize(Aim(-1.15f,4.8f)));Wait(12);
                if(!check.Charged||check.Extra==variant||check.End==0||
                    Math.Abs(check.HammerPower-(variant?1.18f:1.3216f))>.0001f||
                    variant&&check.First.Reason!=OfflineSkirmish.Fault.Wall)
                    throw new Exception($"Gorn impact B={variant}, end={check.End}, power={check.HammerPower}, fault={check.First.Reason}, damage={d.Damage}, creep={d.CreepDamage}");
                sim.CheckHammer(variant?1.18f:1.3216f);
                break;
            case "lada":
                Step(2,f);Step(1,-f*(4f/7f));Step(3);break;
            case "tikhon":
                Step(2,f);Wait(28);Step(3,f);Step(1);break;
            case "veya":
                Step(shot:true);Step(1,f);Wait(8);Step(3,Aim(.8f,5)/9f);Wait(21);Step(2,x);Step(shot:true);Wait(30);break;
        }
        bool success=!variant;
        if(success!=check.Passed)throw new Exception(
            $"{name}, team={team}, variant={variant}, stage={check.Stage}, t={sim.TickIndex}, fault={check.First.Reason}, "+
            $"hit={d.Hits}:{d.SecondHits}, masks={string.Join(",",d.Lesson!.Victims)}, charges={sim.ResourceAmount(d.Me)}, recovered={check.Recovered}, "+
            $"x={sim.PlayerAt(d.Me).Hero.Position}, enemy={sim.PlayerAt(d.Enemy).Hero.Position}, list={string.Join(",",d.Events)}");
        if(name is "mgla" or "klin")
        {
            if(check.SequenceCost!=107||Math.Abs(check.BaseBalance-(variant?-7:2))>.001||
                (variant?(check.Recovered!=0||check.Spent>=107):(Math.Abs(check.Recovered-9)>.001||check.Spent!=107)))
                throw new Exception($"Energy did not follow health {name}");
        }
        if(!variant&&!check.Response&&name!="asteria")throw new Exception($"No response {name} t={sim.TickIndex}");
        if(!variant&&name=="tikhon"&&(check.Initial!=150||check.Spent!=150||check.Regen<=0))throw new Exception("Prayer costs");
    }
    internal static void Run()
    {
        OfflineSkirmish.FieldDiagnostics();
        ProfileChecks.Run();
        ContractChecks.Run();
        int count=0;
        var problems=new List<Exception>();
        foreach(string name in ArenaFixture.Order)
        foreach(int team in new[]{0,1})
        foreach(bool variant in new[]{false,true})
        {
            try{TryCombo(name,team,variant);count++;}
            catch(Exception e){problems.Add(e);}
        }
        if(problems.Count>0)throw new AggregateException(problems);
        Console.WriteLine($"FIELD_COMBOS_OK scenarios={count}");
    }
}
