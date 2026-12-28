using System.Numerics;
using Rubezh.Simulation;
using Intent = Rubezh.Simulation.OfflineSkirmish.BotIntent;
using Order = Rubezh.Simulation.OfflineSkirmish.TeamTask;

// In-memory fixtures only. These helpers are never built into the APK.
namespace Rubezh.Simulation
{
    public sealed partial class OfflineSkirmish
    {
        internal void CheckSquadInputs(int seat,int ally,int foe,Action<int,Vector2> place)
        {
            int side=motion.HeroAt(seat).Spec.Team;
            void Require(bool ok,string detail)
            {
                if(!ok)throw new InvalidOperationException($"Squad {side}: {detail}");
            }
            Require(Squad(side) && Squad(1-side),"both teams opted in");
            Require(ReadyForCall(ally,side),"healthy responder missing");
            blockActionUntil[ally]=TickIndex+10;
            Require(!ReadyForCall(ally,side),"disabled responder took a slot");
            blockActionUntil[ally]=0;

            var origin=motion.HeroAt(seat).Position;
            var target=motion.HeroAt(foe).Position;
            var aim=Vector2.Normalize(target-origin);
            var shot=new KitSkill{kind="projectile",map_target_mask=1,stun_sec=1f,speed=20f,radius=.15f};
            var path=new BoltMotion.State(target-aim*2f,aim,1);
            kitBolts.Add(new KitBolt(ally,shot,path,1,origin));
            Require(IncomingControl(side,foe,TickIndex+6),"allied control missed");
            Require(!IncomingControl(side,foe,TickIndex+60),"expired control blocked follow-up");
            int blocker=foe+1;
            place(blocker,target-aim*1.5f);
            Require(IncomingControl(side,blocker,TickIndex+6),"first visible enemy ignored");
            Require(!IncomingControl(side,foe,TickIndex+6),"control reserved through another hero");
            GrantInvisibility(blocker,2f);
            Require(IncomingControl(side,foe,TickIndex+6),"hidden blocker leaked into prediction");
            kitBolts.Clear();
            kitBolts.Add(new KitBolt(foe,shot,path,1,origin));
            Require(!IncomingControl(side,foe,TickIndex+6),"rival counted as ally");
            kitBolts.Clear();

            // Force a dodge decision, then place a second bolt in the chosen lane.
            var weights=(side==0?blueModel:redModel)!;
            Array.Clear(weights,40,8);
            weights[40]=3f;
            void Fire(Vector2 offset)=>kitBolts.Add(new KitBolt(foe,shot,
                new BoltMotion.State(origin+aim*3f+offset,-aim,1),1,origin));
            Fire(Vector2.Zero);
            Require(TryLearnedDodge(seat,tactics!,out var step),"no initial dodge");
            Fire(step*(2f*motion.HeroAt(seat).Spec.BodyRadius));
            Require(TryLearnedDodge(seat,tactics!,out var revised) && Vector2.Dot(step,revised)<0f,
                "dodged into second bolt");
            kitBolts.Clear();

            var area=SkillTiming.Field.Place(TickIndex,origin,0f,5f,0f,1f,1f,0f,1f,
                motion.HalfExtent,0f,Vector2.Zero);
            kitZones.Add(new KitZone(foe,new KitSkill {map_target_mask=1},area,true));
            Require(!SafeFlank(seat,area.Center,tactics!),"flank through visible hazard");
            kitZones.Clear();
            float score=0f;
            bool veto=false;
            hp[seat]=1f;
            SquadPriority(side,seat,-1,foe,1,1,tactics!,ref veto,ref score);
            Require(veto,"wounded initiator chased");
            veto=false;
            SquadPriority(side,seat,ally,foe,1,1,tactics!,ref veto,ref score);
            Require(!veto,"defensive intercept was vetoed");
            ConfigureBotMix(CombatPreset);
            Require(!Squad(side)&&!Squad(1-side),"squad rules leaked into II");
        }
    }
}

internal static partial class LiveKitChecks
{
    private static void CheckSquadBots(int team,Func<Duel> create)
    {
        var fixture=create();
        fixture.Sim.CheckSquadInputs(fixture.Me,fixture.Ally,fixture.Foe,fixture.Place);

        var priority=create();
        priority.Check(priority.Sim.TrySendTacticalSignal(priority.Me+2,TacticalSignalKind.Retreat,Vector2.Zero) &&
            priority.Sim.TrySendTacticalSignal(priority.Me+3,TacticalSignalKind.Attack,Vector2.Zero),"conflicting signals");
        priority.Sim.AdvanceAuthoritative();
        priority.Check(priority.Sim.Intent(priority.Me)==Intent.Retreat,"new attack overrode retreat");

        var help=create();
        help.Check(help.Sim.TrySendTacticalSignal(help.Me+2,TacticalSignalKind.Attention,Vector2.Zero),"request help");
        help.Sim.AdvanceAuthoritative();
        help.Check(help.Sim.Intent(help.Me)==Intent.Signal && help.Sim.Intent(help.Ally)!=Intent.Signal,"support roles");

        var rescue=create();
        rescue.Place(rescue.Ally,rescue.Forward*2f);
        rescue.Place(rescue.Foe,rescue.Forward*3.5f);
        rescue.Sim.ApplyLaneDamage(rescue.Ally,rescue.Hp(rescue.Ally)*.5f,1-team);
        rescue.Sim.AdvanceAuthoritative();
        var order=rescue.Sim.CurrentOrder(team);
        rescue.Check(order.Task==Order.Intercept&&order.Foe==rescue.Foe,"ignored threatened ally");
        rescue.Sim.GrantInvisibility(rescue.Foe,2f);
        rescue.Sim.AdvanceAuthoritative();
        rescue.Check(rescue.Sim.CurrentOrder(team).Task!=Order.Intercept,"followed hidden enemy");
        Console.WriteLine($"PASS squad {team}: target, rescue, control, crossfire, flank, calls and profile isolation");
    }
}
