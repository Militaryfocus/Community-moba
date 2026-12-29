using System.Numerics;

namespace Rubezh.Simulation;

public sealed partial class OfflineSkirmish
{
    internal static void VisionChecks()
    {
        static void Expect(bool ok,string detail)
        {
            if(!ok)throw new InvalidOperationException(detail);
        }
        static OfflineSkirmish DrillMatch(int pass,int spot,string hero="iskra")
        {
            var scene=new ArenaFixture(Array.IndexOf(ArenaFixture.Order,hero),0).Match;
            scene.BeginPractice(Exercise.Cover,8);
            scene.BeginScouting(pass,spot);
            return scene;
        }
        for(int pass=0;pass<3;pass++)
        for(int spot=0;spot<3;spot++)
        {
            var scene=DrillMatch(pass,spot);
            var drill=scene.Training!;
            var lesson=drill.Scout!;
            var label=$"VIS-06 pass={pass} spot={spot}";
            Expect(!lesson.Done&&!lesson.Contact&&drill.Visible==(spot==2),label+" initial");
            scene.Advance(Vector2.Zero,false);
            Expect(!lesson.Done&&!scene.PracticeRestore(),label+" idle");
            var center=spot==1?lesson.Right:lesson.Left;
            if(pass==0)
            {
                Expect(scene.ScoutLook(1)&&!lesson.Done&&scene.ScoutLook(0),label+" distant");
                Expect(lesson.Result==(spot==2?ScoutResult.Outside:ScoutResult.Distant)&&!lesson.Contact,label+" distant result");
            }
            if(pass==1)
            {
                // Approach through the shoulder of the ellipse, not through the other body.
                Vector2 goal=center+new Vector2(0,1.45f);
                for(int tick=0;tick<120&&!lesson.Done;tick++)
                {
                    Vector2 to=goal-scene.PlayerAt(drill.Me).Hero.Position;
                    scene.Advance(to.LengthSquared()>.01f?Vector2.Normalize(to):Vector2.Zero,false);
                }
                Expect(lesson.Covered&&lesson.Result==(spot==2?ScoutResult.Entered:ScoutResult.Together),
                    label+" cover "+lesson.Result+" at "+scene.PlayerAt(drill.Me).Hero.Position);
            }
            if(pass==2)
            {
                scene.Advance(Vector2.Zero,false,extraSkill:1,extraAim:Vector2.UnitY);
                Expect(!lesson.Done&&drill.Casts==0,label+" no auto-selection");
                scene.Advance(Vector2.Zero,false,extraSkill:1,extraAim:Vector2.Normalize(center));
                Expect(!lesson.Done&&drill.Casts==1,label+" projectile in flight");
                for(int tick=0;tick<60&&!lesson.Done;tick++)scene.Advance(Vector2.Zero,false);
                Expect(lesson.Result==(spot==2?ScoutResult.NoContact:ScoutResult.Detected),
                    label+" shot "+lesson.Result);
            }
            Expect(lesson.Contact==(pass!=0&&spot!=2),label+" credit");
        }
        {
            var scene=DrillMatch(2,0,"strizh");
            var drill=scene.Training!;
            var lesson=drill.Scout!;
            scene.Advance(Vector2.Zero,false,extraSkill:1,extraAim:Vector2.Normalize(lesson.Left));
            for(int tick=0;tick<60&&!lesson.Done;tick++)scene.Advance(Vector2.Zero,false);
            Expect(drill.Hits>0&&lesson.Result==ScoutResult.NoEffect&&!lesson.Contact,"VIS-06 non-revealing hit");
        }
        {
            var scene=DrillMatch(1,1);
            var drill=scene.Training!;
            var lesson=drill.Scout!;
            scene.hp[drill.Ally]=0;
            scene.respawnAt[drill.Ally]=3000;
            scene.motion.PracticePlace(drill.Me,lesson.Left,Vector2.UnitY);
            scene.Advance(Vector2.Zero,false);
            Expect(!lesson.Covered&&!lesson.Done,"VIS-06 cannot credit uncovered entry");
        }
        Console.WriteLine("VIS-06 nine layouts, distant sight, covered entrance, projectile contact, miss, unsupported hit, absent cover");

        var battle=RiverChecks.Fixture(spectate:false).Match;
        var waves=battle.Lanes!;
        int owner=battle.humanIndex;
        int friend=Enumerable.Range(0,10).First(i=>i!=owner&&battle.PlayerAt(i).Hero.Spec.Team==battle.LocalTeam);
        int enemy=Enumerable.Range(0,10).First(i=>battle.PlayerAt(i).Hero.Spec.Team!=battle.LocalTeam);
        while(waves.Creeps.Count==0&&battle.TickIndex<1500)battle.Advance(Vector2.Zero,false);
        var viewer=new FallenView();
        battle.hp[owner]=0;
        viewer.Begin(battle.PlayerAt(owner).Hero.Position);
        Expect(!viewer.Observe(battle,enemy)&&!viewer.Observe(battle,owner),"CTL-06 foreign or fallen seat");
        for(int route=0;route<3;route++)
        {
            Expect(viewer.WatchLane(battle,route)&&viewer.Lane==route,"CTL-06 missing lane "+route);
            var group=waves.Creeps.Where(c=>c.Route==route&&c.Team==battle.LocalTeam&&c.ReviewWave>0).ToArray();
            group[0].Health=0;
            var last=viewer.Track(battle);
            Expect(!viewer.Lost,"CTL-06 wave still alive");
            foreach(var unit in group)unit.Health=0;
            Expect(viewer.Track(battle)==last&&viewer.Lost,"CTL-06 lost wave");
            group[0].Health=1;group[0].ReviewWave+=500;group[0].Position+=Vector2.One;
            Expect(viewer.Track(battle)==last,"CTL-06 no auto-jump");
        }
        Expect(viewer.Observe(battle,friend),"CTL-06 living friend");
        Vector2 anchor=viewer.Track(battle);
        battle.hp[friend]=0;
        Expect(viewer.Track(battle)==anchor&&viewer.Lost&&viewer.Ally<0,"CTL-06 last location");
        Expect(!FallenView.ShowReturn(100,39)&&FallenView.ShowReturn(100,40)&&!FallenView.ShowReturn(100,100),"CTL-06 deadline");
        Expect(!viewer.Attack(false,true)&&!viewer.FirstAction(false,true),"CTL-06 dead input");
        viewer.Revive();
        Expect(!viewer.Attack(true,true)&&!viewer.Attack(true,false)&&viewer.Attack(true,true),"CTL-06 old hold");
        Expect(viewer.FirstAction(true,true)&&!viewer.FirstAction(true,true)&&owner==battle.humanIndex,
            "CTL-06 one return and unchanged authority");
        Console.WriteLine("CTL-06 three formations, frozen points, ally loss, 60-tick return, held attack blocked until release");
    }
}
