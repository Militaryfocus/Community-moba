using System;
using System.Linq;
using System.Numerics;

namespace Rubezh.Simulation
{
    public sealed partial class OfflineSkirmish
    {
        private enum GuardScene { Inside, Outside, Covered, Replaced, Both, Second, Late, Last, After, Fallen, Miss }
        internal static void CheckGuardAssessment(Func<CourseKind,string,int,int,bool,OfflineSkirmish> fresh)
        {
            int runs=0;
            foreach(int team in new[]{0,1})
            foreach(int tier in new[]{0,1,2})
            {
                var old=fresh(CourseKind.Chapter,"granit",team,tier,false);
                var baseChapter=old.Expedition!;
                Expect(baseChapter.Guard==null&&old.hp.Count(v=>v>0)==2&&baseChapter.Hold==12&&
                    !baseChapter.Participates(baseChapter.Ally),"GRA-05 default chapter unchanged");
                old.Advance(Vector2.Zero,false);
                Expect(!old.EnableGuardAssessment(),"GRA-05 no delayed enrollment");
                foreach(GuardScene variant in Enum.GetValues(typeof(GuardScene)))
                {
                    var sim=fresh(CourseKind.Chapter,"granit",team,tier,false);
                    try{sim.CheckGuardScene(variant);}
                    catch(Exception failure)
                    {
                        throw new Exception($"GRA-05 team={team} difficulty={tier} scene={variant} tick={sim.TickIndex}",failure);
                    }
                    runs++;
                }
            }
            Expect(!fresh(CourseKind.Duel,"granit",0,0,false).EnableGuardAssessment()&&
                !fresh(CourseKind.Chapter,"veya",0,0,false).EnableGuardAssessment(),"GRA-05 wrong mode or hero");
            Console.WriteLine($"GRA-05 guard passed scenes={runs} sides=2 difficulties=3");
        }
        private void CheckGuardScene(GuardScene scene)
        {
            var c=Expedition!;
            Expect(EnableGuardAssessment()&&!EnableGuardAssessment(),"one opt-in");
            var grade=c.Guard!;
            Expect(c.Participates(c.Ally)&&c.Participates(c.Second)&&hp.Count(v=>v>0)==4&&c.Hold==12&&
                TeamGuardActive(c.Me)&&!c.AllyActive,"passive companions");
            bool other=scene==GuardScene.Second;
            int victim=other?c.Second:c.Rival;
            int alternate=other?c.Rival:c.Second;
            Vector2 here=motion.HeroAt(c.Me).Position;
            Vector2 axis=CourseForward;
            Vector2 cross=CourseCross*(LocalTeam==0?1:-1);
            Vector2 aim=Vector2.Normalize(motion.HeroAt(victim).Position-here);
            Advance(Vector2.Zero,false,extraSkill:1,extraAim:aim);
            while(TickIndex<24&&c.StepCount==0)Advance(Vector2.Zero,false);
            Expect(c.StepCount==1&&grade.Result==GuardResult.Hooked&&grade.Target==victim&&
                c.Steps[0].Target==victim&&grade.HookAt==TickIndex&&IsSuppressed(victim),"actual chain contact");
            uint delay=scene switch {GuardScene.Late=>46u,GuardScene.Last=>60u,GuardScene.After=>61u,_=>45u};
            uint impact=TickIndex+delay;
            Idle(impact-16);
            Advance(Vector2.Zero,false,extraSkill:2);
            Expect(SkillCue(2)==impact-15,"actual slam command");
            Idle(impact-1);
            // Change the situation one tick before contact. The decision must
            // use the collision and the current position, never cast-time data.
            if(scene==GuardScene.Outside)motion.PracticePlace(c.Ally,here-axis*6,axis);
            if(scene is GuardScene.Replaced or GuardScene.Miss)motion.PracticePlace(victim,here+axis*5,-axis);
            if(scene is GuardScene.Replaced or GuardScene.Both)motion.PracticePlace(alternate,here+cross*1.7f,-cross);
            if(scene==GuardScene.Covered)
                ApplyKitControl(victim,new KitSkill{stun_sec=5},owner:c.Ally);
            Advance(Vector2.Zero,false);
            GuardResult expected=scene switch
            {
                GuardScene.Covered=>GuardResult.Covered, GuardScene.Replaced=>GuardResult.Target,
                GuardScene.Outside=>GuardResult.Alone, GuardScene.Miss=>GuardResult.Miss,
                GuardScene.Late or GuardScene.Last or GuardScene.After=>GuardResult.Late,
                _=>GuardResult.Passed
            };
            bool baseWin=scene is not (GuardScene.Covered or GuardScene.Replaced or GuardScene.Miss or GuardScene.After);
            Expect(grade.Result==expected&&c.Goal==baseWin&&!c.GuardAwarded(LocalTeam),
                $"grade {grade.Result} expected {expected}, chapter={c.Goal}, hit={grade.HitAt}, prior={grade.PriorControl}, stun={blockActionUntil[victim]}");
            if(!baseWin)return;
            Expect(c.Steps[1].Target==victim&&c.Steps[1].Confirmed==impact&&c.Steps[1].Cast==impact-15,"confirmed target");
            Idle(impact+11);
            Expect(!c.Finished&&!c.GuardAwarded(LocalTeam),"survival not complete");
            if(scene==GuardScene.Fallen){hp[c.Me]=0;respawnAt[c.Me]=uint.MaxValue;}
            Advance(Vector2.Zero,false);
            bool award=expected==GuardResult.Passed&&scene!=GuardScene.Fallen;
            Expect(c.Finished&&c.GuardAwarded(LocalTeam)==award&&!c.GuardAwarded(1-LocalTeam)&&
                c.Winner==(scene==GuardScene.Fallen?1-LocalTeam:LocalTeam),"grade after 12-tick survival");
        }
    }
}
