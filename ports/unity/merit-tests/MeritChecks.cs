using System.Numerics;
using Rubezh.Preview;
using Course = Rubezh.Simulation.OfflineSkirmish.ShadowCourse;

namespace Rubezh.Simulation;

internal static class MeritChecks
{
    private enum Input { Demo, Commands, Idle, WrongSlot }

    private static void Check(bool success,string context)
    {
        if(!success)throw new InvalidOperationException(context);
    }

    private static void CheckIsolation(OfflineSkirmish sim)
    {
        sim.BeginHonors();
        Check(!sim.IsRecordingReplay&&sim.Honors==null&&sim.Expedition==null,"training isolation");
        Check(!sim.PracticeRestore()&&!sim.CanShop(0)&&!sim.TryBuyItem(0,sim.Economy!.Items[0].id),
            "restores and shop must be disabled in lessons and time trials");
    }

    private static void Lesson(int hero,int side,int challenge,int tier,bool daily,Input control)
    {
        var scene=new ArenaFixture(hero,side);
        var sim=scene.Match;
        bool demo=control==Input.Demo;
        sim.BeginPractice(OfflineSkirmish.TrialMode(scene.Name,challenge),8);
        sim.SelectTrial(challenge,tier,demo,daily);
        CheckIsolation(sim);
        var drill=sim.Training!;
        var lesson=drill.Lesson!;
        int wrong=lesson.Slot%3+1;
        string context=$"{scene.Name} side={side} lesson={challenge} tier={tier} daily={daily} control={control}";
        while(!sim.Ended&&sim.TickIndex<lesson.Limit&&lesson.Finished==0&&!lesson.Failed)
        {
            if(control==Input.Commands)
            {
                // Use the example's commands on the normal player input path.
                var command=sim.NextExample(drill,lesson);
                sim.Advance(command.Move,command.Attack,extraSkill:command.Skill,extraAim:command.Aim);
            }
            else
            {
                bool spam=control==Input.WrongSlot;
                sim.Advance(Vector2.Zero,spam,extraSkill:spam&&sim.TickIndex%15==0?wrong:0,attackPressed:spam&&sim.TickIndex==0);
            }
        }
        if(control is Input.Idle or Input.WrongSlot)
        {
            Check(lesson.Finished==0&&lesson.Progress==0&&lesson.Stars==0,"unearned progress: "+context);
            return;
        }
        Check(lesson.Finished>0&&lesson.Stars==(demo?0:3),
            $"step {lesson.Progress} stars={lesson.Stars}: {context}");
        Check(!daily||lesson.Goal!=OfflineSkirmish.Mission.None&&lesson.Finished>lesson.ComboAt,
            "daily needs a separate tactical objective: "+context);
    }

    private static void Race(int hero,int side,Course kind)
    {
        var scene=new ArenaFixture(hero,side);
        var sim=scene.Match;
        sim.BeginPractice(OfflineSkirmish.Exercise.Dummy,8);
        string context=$"{scene.Name} side={side} course={kind}";
        Check(sim.StartCourse(kind,scene.Routes),"cannot start: "+context);
        CheckIsolation(sim);
        var d=sim.Training!;
        var race=d.Racer!;
        var route=new ShadowTrail(context);
        while(!sim.Ended&&sim.TickIndex<race.Limit&&!race.Failed&&race.Finished==0)
        {
            var pos=sim.PlayerAt(0).Hero.Position;
            var goal=race.Goal;
            if(kind==Course.Dodge&&race.Fired!=0)
                goal=race.Origin+new Vector2(race.Direction.Y,-race.Direction.X)*2.65f;
            if(kind==Course.Targets&&sim.PlayerAt(d.Enemy).Alive)goal=sim.PlayerAt(d.Enemy).Hero.Position;
            if(kind==Course.Forest&&Vector2.Distance(pos,goal)<4.5f)
            {
                foreach(var mob in scene.Jungle.Monsters)
                    if(mob.Alive&&Vector2.Distance(mob.Home,race.Goal)<2.9f){goal=mob.Position;break;}
            }
            var move=goal-pos;
            if(kind!=Course.Dodge)move=scene.World.SteerBot(0,move,1,17);
            if(Vector2.Distance(goal,pos)<.5f)move=Vector2.Zero;
            sim.Advance(move,kind is Course.Targets or Course.Forest);
            pos=sim.PlayerAt(0).Hero.Position;
            Check(route.Push((int)sim.TickIndex,pos.X,pos.Y,0,0,race.Progress),context);
        }
        Check(race.Finished>0,$"unfinished after {race.Progress} gates: {context}");
        byte[] raw=route.Encode();
        var copy=ShadowTrail.Decode(raw,context,3);
        Check(copy!=null&&copy.Ticks==race.Finished&&copy.Split(2)==race.Finished&&
            copy.At(copy.Ticks).X==route.At(route.Ticks).X&&copy.At(copy.Ticks).Y==route.At(route.Ticks).Y,
            "ghost roundtrip: "+context);
        Check(ShadowTrail.Decode(raw,context+" different loadout",3)==null,"ghost context isolation");
    }

    private static string RunObservedMatch(int hero,int side,bool observe)
    {
        var scene=new ArenaFixture(hero,side,false);
        var sim=scene.Match;
        sim.EnableCombatAudit();
        sim.BeginHonors();
        Check(sim.Honors==null,"non-recorded match earned credit");
        sim.EnableReplayRecording(new ReplayTape(ArenaFixture.Seed,hero,scene.Roster,"QA",false));
        if(observe)sim.BeginHonors();
        for(int tick=0;tick<600;tick++)
        {
            sim.Advance(new Vector2(.8f,.3f),true);
            if(observe)sim.ObserveHonors();
        }
        var result=sim.ReplayDigest();
        if(observe)sim.AssertMerits();
        return result;
    }

    private static void Main(string[] args)
    {
        if(args.Contains("--field-checks")){FieldChecks.Run();return;}
        if(args.Contains("--lab-only")){OfflineSkirmish.TestLabControls();return;}
        if(args.Contains("--retreat-only")){OfflineSkirmish.TestRetreat();return;}
        if(args.Contains("--contacts-only")){OfflineSkirmish.TestContacts();return;}
        OfflineSkirmish.TestEconomy();
        if(args.Contains("--shop-only"))return;
        OfflineSkirmish.TestContacts();
        OfflineSkirmish.TestRetreat();
        OfflineSkirmish.TestLabControls();
        FieldChecks.Run();
        if(args.Contains("--field-only"))return;
        MasteryChecks.Run(Check);
        Check(ArenaFixture.Order.Length==12,"expected the full hero roster");
        int positive=0,negative=0,races=0,observers=0;
        for(int hero=0;hero<ArenaFixture.Order.Length;hero++)
        {
            for(int side=0;side<2;side++)
            {
                Check(RunObservedMatch(hero,side,false)==RunObservedMatch(hero,side,true),
                    "achievement observer altered gameplay: "+ArenaFixture.Order[hero]);
                observers++;
                foreach(var kind in Enum.GetValues<Course>()){Race(hero,side,kind);races++;}
                for(int trial=0;trial<3;trial++)
                for(int tier=0;tier<3;tier++)
                foreach(bool daily in new[]{false,true})
                foreach(var input in Enum.GetValues<Input>())
                {
                    Lesson(hero,side,trial,tier,daily,input);
                    if(input is Input.Idle or Input.WrongSlot)negative++;else positive++;
                }
            }
            Console.WriteLine($"PASS {ArenaFixture.Order[hero]} · both sides");
        }
        Console.WriteLine($"MERIT_CHECKS_OK positive={positive} negative={negative} races={races} observerPairs={observers}");
    }
}
