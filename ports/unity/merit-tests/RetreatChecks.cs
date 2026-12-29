using System.Numerics;

namespace Rubezh.Simulation;

public sealed partial class OfflineSkirmish
{
    internal static void TestRetreat()
    {
        static OfflineSkirmish Scene(string id,int team=0)
        {
            var sim=new ArenaFixture(Array.IndexOf(ArenaFixture.Order,id),team).Match;
            sim.BeginPractice(Exercise.Dummy,8);
            Expect(sim.Training!.Retreat==null,"no automatic experiment");
            return sim;
        }
        static OfflineSkirmish Start(string id,int team=0,int pass=0)
        {
            var sim=Scene(id,team);
            sim.BeginRetreat(pass,team==0?Vector2.UnitY:-Vector2.UnitY);
            sim.BeginHonors();
            var d=sim.Training!;
            Expect(!sim.PracticeRestore()&&!sim.CanShop(d.Me)&&!sim.IsRecordingReplay&&sim.Honors==null&&
                sim.Expedition==null&&d.Battle==null&&d.Racer==null&&d.Retreat?.Pass==pass&&d.Lesson!.Stars==0,
                "separate unscored practice");
            return sim;
        }
        static void Reject(OfflineSkirmish sim,int pass,Vector2 bearing)
        {
            try{sim.BeginRetreat(pass,bearing);}
            catch(InvalidOperationException){return;}
            throw new Exception("Invalid retreat session accepted");
        }
        int count=0,misses=0;
        foreach(string id in ArenaFixture.Order)
        {
            int slot=id switch{"klin" or "lada" or "mgla"=>1,"strizh" or "ratibor" or "veya"=>2,_=>0};
            if(slot==0){Reject(Scene(id),0,Vector2.UnitX);continue;}
            for(int team=0;team<2;team++)
            for(int pass=0;pass<3;pass++)
            {
                string context=$"REV-08 hero={id} team={team} pass={pass}";
                var sim=Start(id,team,pass);
                var d=sim.Training!;
                var run=d.Retreat!;
                var toward=d.Starting[d.Enemy]-d.Starting[d.Me];
                var f=team==0?Vector2.UnitY:-Vector2.UnitY;
                Expect(Rough(toward.Length(),3.6f)&&Rough(Vector2.Dot(Vector2.Normalize(toward),f),pass==0?1:.5f)&&
                    (pass==0||Math.Sign(toward.X*f.Y)==(pass==1?-1:1)),context+" approach");
                float initial=sim.ResourceAmount(d.Me);
                sim.ToTick(6);
                Expect(run.Slot==slot&&run.ReadyTicks==6&&Vector2.Dot(run.Guide,run.Away)>=1.5f&&
                    sim.PlayerAt(d.Enemy).Hero.Position.Length()<toward.Length(),context+" open");
                int button=id=="klin"&&pass==2?2:slot;
                sim.StepLab(button,run.Away);
                Expect(run.Passed&&run.End==7&&run.Distance>=1.5f&&run.Cast==button&&d.Lesson!.Stars==0&&
                    d.Lesson.Progress==0&&sim.SkillCooldown(button)>0,context+" "+run.Result+" distance="+run.Distance);
                if(id is "mgla" or "klin")Expect(initial>sim.ResourceAmount(d.Me),context+" energy");
                if(id=="lada")Expect(sim.ResourceAmount(d.Me)==1,context+" charge");
                sim.StepLab();Expect(run.Passed&&run.End==7,context+" result changed");
                count++;
                var reverse=Start(id,team,pass);
                reverse.ToTick(6);
                var back=reverse.Training!.Retreat!;
                reverse.StepLab(button,-back.Away);
                Expect(back.Result==RetreatResult.Toward&&!back.Passed&&back.End==7,context+" forward dash "+back.Result);
                misses++;
            }
        }
        var invalid=Scene("veya");
        Reject(invalid,-1,Vector2.UnitY);Reject(invalid,3,Vector2.UnitY);
        Reject(invalid,1,new Vector2(float.NaN,0));
        invalid.BeginRetreat(0,Vector2.Zero);
        Reject(invalid,2,Vector2.UnitX);
        var idle=Start("ratibor");
        idle.ToTick(RetreatSession.Limit);
        Expect(idle.Training!.Retreat!.Result==RetreatResult.Late&&idle.CombatAuditAt(0).Taken>0,"idle cannot earn success");
        var early=Start("strizh");
        early.ToTick(5);early.StepLab(2,-Vector2.UnitY);
        Expect(early.Training!.Retreat!.Result==RetreatResult.TooSoon,"five available ticks");
        var late=Start("strizh");
        late.ToTick(RetreatSession.Limit-1);late.StepLab(2,-Vector2.UnitY);
        Expect(late.Training!.Retreat!.Passed&&late.Training.Retreat.End==RetreatSession.Limit,"closing tick");
        var rooted=Start("veya");
        rooted.ToTick(6);
        rooted.rosterKits[0].Rooted=25;
        rooted.StepLab(2,-Vector2.UnitY);
        Expect(rooted.Training!.Retreat!.ReadyTicks==0&&rooted.Training.Retreat.End==0&&rooted.SkillCooldown(2)==0,
            "rejected command");
        var hidden=Start("mgla");
        hidden.ToTick(6);hidden.GrantInvisibility(hidden.Training!.Enemy,1);hidden.StepLab();
        Expect(hidden.Training.Retreat!.ReadyTicks==0&&hidden.Training.Retreat.Slot==0,"hidden enemy cannot reveal a direction");
        var empty=Start("klin");
        empty.reserves[0].Amount=0;empty.ToTick(7);empty.StepLab(1,-Vector2.UnitY);
        Expect(empty.Training!.Retreat!.ReadyTicks==0&&empty.Training.Retreat.End==0,"empty energy");
        var wall=Start("klin");
        wall.Wall(-Vector2.UnitY*2.15f,.5f);
        wall.ToTick(6);
        wall.StepLab(1,-Vector2.UnitY);
        Expect(wall.Training!.Retreat!.Result==RetreatResult.Short&&wall.Training.Retreat.Distance<1.5f,
            "physical landing before wall "+wall.Training.Retreat.Result+" "+wall.Training.Retreat.Distance);
        Console.WriteLine($"RETREAT_OK passed={count} wrong_way={misses} heroes=6 mirrored=2 approaches=3");
    }
}
