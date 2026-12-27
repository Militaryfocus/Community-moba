using System.Numerics;
using System.Text.Json;
using Rubezh.Simulation;
using Kit = Rubezh.Simulation.OfflineSkirmish.KitSpec;
using Intent = Rubezh.Simulation.OfflineSkirmish.BotIntent;
using Order = Rubezh.Simulation.OfflineSkirmish.TeamTask;

internal static partial class LiveKitChecks
{
    private static NeutralObjectives DrillRiver(JsonElement map,JsonElement tuning,JsonSerializerOptions options)
    {
        Vector2 Point(JsonElement p)=>new(p[0].GetSingle(),p[1].GetSingle());
        var river=tuning.Deserialize<NeutralObjectives.RiverData>(options)!;
        river.first_sec=2f;
        var camp=map.GetProperty("side_camps");
        var sites=camp.GetProperty("sites").EnumerateArray().Select(c=>NeutralObjectives.CampSite.FromReward(
            Point(c.GetProperty("center")),c.GetProperty("members").EnumerateArray().Select(Point).ToArray(),
            c.GetProperty("reward").GetString()!)).ToArray();
        return new NeutralObjectives(river,new[]{Vector2.Zero,Vector2.UnitX*5},
            camp.Deserialize<NeutralObjectives.CampData>(options)!,sites,0,15f)
            {RiverTactics=tuning.GetProperty("bot").Deserialize<NeutralObjectives.RiverBot>(options)};
    }

    private static void CheckTeamBots(string balance,IReadOnlyDictionary<string,Kit> kits)
    {
        for(int team=0;team<=1;team++)
        {
            Duel Drill(bool pit=false,bool cover=false,bool wave=false,bool enabled=true,string ally="iskra")
                => new Duel(balance,kits,"granit",1,team,bot:true,wave:wave,allyId:ally,
                            teamDrill:true,riverDrill:pit,approachCover:cover,usePlans:enabled);
            static void Advance(Duel d,int ticks)
            {
                for(int k=0;k<ticks;k++)d.Sim.AdvanceAuthoritative();
            }

            // Same initial state. The old path suppresses the ready hit and the enabled path
            // must use exactly one ordinary attack, including the regular cooldown.
            foreach(bool plans in new[]{false,true})
            {
                var d=Drill(pit:true,enabled:plans);
                d.Sim.BotSkillPolicy=null;
                d.Place(d.Foe,d.Forward*2f);
                float before=d.Hp(d.Foe);
                Advance(d,1);
                d.Check(d.Sim.Intent(d.Me)==Intent.River && d.Sim.Neutrals!.Spirit==null,"pre-spawn assignment");
                d.Check((d.Hp(d.Foe)<before)==plans&&(d.Sim.PlayerAt(d.Me).LastShot==1)==plans,"first safe reply");
                float after=d.Hp(d.Foe);
                Advance(d,1);
                d.Check(d.Hp(d.Foe)==after,"second hit ignored cooldown");
            }
            var empty=Drill(pit:true);empty.Sim.BotSkillPolicy=null;
            Advance(empty,1);
            empty.Check(empty.Sim.PlayerAt(empty.Me).LastShot==0,"empty pit consumed attack");
            empty.Place(empty.Foe,empty.Forward*2f);Advance(empty,1);
            empty.Check(empty.Sim.PlayerAt(empty.Me).LastShot==2,"no immediate reply after waiting");
            var quiet=Drill(pit:true);quiet.Sim.BotSkillPolicy=null;
            quiet.Place(quiet.Foe,quiet.Forward*2f);
            quiet.Sim.GrantInvisibility(quiet.Me,1f);Advance(quiet,1);
            quiet.Check(quiet.Sim.PlayerAt(quiet.Me).LastShot==0,"approach broke stealth");

            var rescue=Drill(ally:"strizh");rescue.Sim.BotSkillPolicy=null;
            rescue.Place(rescue.Ally,rescue.Forward*2f);rescue.Place(rescue.Foe,rescue.Forward*3.5f);
            var prior=rescue.Pos(rescue.Ally);Advance(rescue,1);
            var plan=rescue.Sim.CurrentOrder(team);
            rescue.Check(plan.Task==Order.Intercept&&plan.Front==rescue.Me&&plan.Foe==rescue.Foe&&
                Vector2.Distance(rescue.Pos(rescue.Ally),Vector2.Zero)<prior.Length(),"intercept and kite");
            rescue.Sim.GrantInvisibility(rescue.Foe,2f);Advance(rescue,1);
            rescue.Check(rescue.Sim.CurrentOrder(team).Task!=Order.Intercept,"lost sight but kept intercept");

            var hook=Drill();uint hit=0,followed=0;
            hook.Sim.TeamDecision+=(kind,owner,victim)=>{
                if(kind==OfflineSkirmish.TeamEvent.HookHit&&owner==hook.Me&&victim==hook.Foe)hit=hook.Sim.TickIndex;
            };
            hook.Sim.TeamDamage+=(owner,victim)=>{
                if(hit!=0&&followed==0&&owner==hook.Ally&&victim==hook.Foe)followed=hook.Sim.TickIndex;
            };
            Advance(hook,65);
            hook.Check(hit>0&&followed>=hit&&followed-hit<=60,"independent ally did not follow actual pull");

            var wall=Drill();
            var blocker=new MapMotion.ObstacleRules {blocks_projectile=true,blocks_vision=false};
            wall.Check(wall.Motion.TryAddTemporaryBarrier(new MapMotion.Circle(wall.Forward*2.5f,.5f,blocker),30,0),
                "wall fixture");
            int linked=0;
            wall.Sim.TeamDecision+=(kind,owner,victim)=>{if(kind==OfflineSkirmish.TeamEvent.HookHit)linked++;};
            Advance(wall,4);
            wall.Check(linked==0&&wall.Sim.HeroSkillCue(wall.Me,1)==0,"blocked hook initiated follow-up");

            var vanished=Drill(cover:true);
            Advance(vanished,1);
            vanished.Sim.GrantInvisibility(vanished.Foe,2f);
            Advance(vanished,1);
            vanished.Check(vanished.Sim.CurrentOrder(team).Task==Order.Withdraw,"ambush pursued hidden target");
            var ambush=Drill(cover:true);
            Advance(ambush,1);
            ambush.Check(ambush.Sim.CurrentOrder(team).Task==Order.Ambush&&
                ambush.Sim.PlayerAt(ambush.Me).LastShot==0&&ambush.Sim.HeroSkillCue(ambush.Ally,2)==0,
                "approach failed to withhold companion attack");
            ambush.Sim.ApplyLaneDamage(ambush.Me,10000f,1-team);
            Advance(ambush,1);
            ambush.Check(ambush.Sim.Intent(ambush.Ally)==Intent.Retreat,"ambush outlived leader");
            var engage=Drill(cover:true);Advance(engage,1);
            engage.Place(engage.Me,engage.Forward*2.35f);Advance(engage,1);
            engage.Check(engage.Sim.CurrentOrder(team).Task==Order.Focus && engage.Sim.Intent(engage.Me)==Intent.Fight,
                "ambush did not engage");

            var first=Drill();var second=Drill();
            foreach(var d in new[]{first,second})d.Sim.GrantInvisibility(d.Foe,2f);
            second.Place(second.Foe,second.Forward*7f+2f*Vector2.UnitX);
            Advance(first,12); Advance(second,12);
            first.Check(first.Sim.CurrentOrder(team).Equals(second.Sim.CurrentOrder(team))&&
                first.Pos(first.Me)==second.Pos(second.Me)&&first.Pos(first.Ally)==second.Pos(second.Ally),
                "hidden movement influenced projected decisions");

            var call=Drill();call.Sim.BotSkillPolicy=null;
            var actor=call.Me+2;
            call.Place(actor,-3f*call.Forward);
            call.Check(call.Sim.TrySendTacticalSignal(actor,TacticalSignalKind.Attack,Vector2.Zero),"signal rejected");
            var start=call.Pos(actor);
            call.Sim.SetAuthorityInput(actor,new AuthorityInput(Vector2.UnitX,false));
            Advance(call,1);
            call.Check(call.Sim.Intent(call.Me)==Intent.Signal&&call.Sim.Intent(call.Ally)==Intent.Signal&&
                call.Pos(actor).X>start.X,"signal took manual control");
            Advance(call,31);
            call.Check(call.Sim.TrySendTacticalSignal(actor,TacticalSignalKind.Retreat,call.Pos(call.Me)),"retreat rejected");
            Advance(call,2);
            call.Check(call.Sim.Intent(call.Me)==Intent.Retreat,"premature return after retreat");

            var guard=Drill(wave:true);guard.Sim.BotSkillPolicy=null;
            guard.Place(guard.Foe,guard.Forward*22f);
            Advance(guard,30);
            var active=guard.Sim.Lanes!;
            int own=Enumerable.Range(0,active.Objectives.BuildingCount).Single(k=>{
                var b=active.Objectives.BuildingAt(k);
                return !b.IsCore&&b.Team==team&&b.Route==2&&b.Tier==0;
            });
            var location=active.Objectives.BuildingAt(own).Position;
            var inward=Vector2.Normalize(-location);
            var incoming=active.Creeps.First(c=>c.Team!=team&&c.Route==2);
            incoming.Position=location+inward*4f;
            guard.Place(guard.Me,location+inward*8.5f);
            Advance(guard,1);
            var assigned=guard.Sim.CurrentOrder(team);
            guard.Check(assigned.Task==Order.Defend&&assigned.Structure==own&&
                assigned.Members==(1<<guard.Me),"Gold tower must receive exactly one responder");

            // Check the decision-to-hit gap explicitly with an isolated last creep.
            int hostile=Enumerable.Range(0,active.Objectives.BuildingCount).Single(k=>{
                var b=active.Objectives.BuildingAt(k);
                return !b.IsCore&&b.Team!=team&&b.Route==2&&b.Tier==0;
            });
            var towerPoint=active.Objectives.BuildingAt(hostile).Position;
            var near=towerPoint-Vector2.Normalize(towerPoint)*2f;
            var escort=active.Creeps.First(c=>c.Team==team&&c.Route==2);
            escort.Position=near;
            guard.Check(active.TryBotWaveSiege(team,near,active.PositionRoleRoute(ArenaRole.Gold),7f,6f,out int plannedTower)
                &&plannedTower==hostile,"wave failed to schedule tower");
            active.DamageCreep(escort,10000f);
            var hitter=new MatchMotion.HeroState(guard.Motion.HeroAt(guard.Me).Spec,near,0f);
            float towerHp=active.Objectives.BuildingAt(hostile).Health;
            guard.Check(!active.TryBotWaveHit(hitter,hostile,4f,85f,guard.Sim.TickIndex,7f) &&
                active.Objectives.BuildingAt(hostile).Health==towerHp,"tower hit after wave vanished");

            // Open a lane with normal objective hits, then deliver a living wave.
            var end=Drill(wave:true);end.Sim.BotSkillPolicy=null;
            end.Place(end.Foe,end.Forward*22f);
            Advance(end,30);
            var lanes=end.Sim.Lanes!;
            int core=Enumerable.Range(0,lanes.Objectives.BuildingCount).Single(k=>
                lanes.Objectives.BuildingAt(k).IsCore&&lanes.Objectives.BuildingAt(k).Team!=team);
            end.Check(lanes.Objectives.IsProtected(core),"unbreached core vulnerable");
            for(int tier=0;tier<3;tier++)
            {
                int tower=Enumerable.Range(0,lanes.Objectives.BuildingCount).Single(k=>{
                    var b=lanes.Objectives.BuildingAt(k);
                    return !b.IsCore&&b.Team!=team&&b.Route==1&&b.Tier==tier;
                });
                lanes.Objectives.Hit(tower,team,10000f,true,true,end.Sim.TickIndex);
            }
            var goal=lanes.Objectives.BuildingAt(core);
            end.Check(!lanes.Objectives.IsProtected(core),"breached core protected");
            var wave=lanes.Creeps.First(c=>c.Team==team&&c.Route==1);
            wave.Position=goal.Position-end.Forward*5f;
            end.Place(end.Me,goal.Position-end.Forward*2f);
            Advance(end,1);
            end.Check(end.Sim.Intent(end.Me)==Intent.Siege &&
                lanes.Objectives.BuildingAt(core).Health<goal.Health,"safe open core received no real hero hit");
            lanes.DamageCreep(wave,10000f);Advance(end,1);
            end.Check(end.Sim.CurrentOrder(team).Task==Order.Withdraw,"lost wave did not cancel siege");
        }
        Console.WriteLine("PASS both teams: river baseline and reply, stealth, hook follow-up, marksman rescue, ambush, fog, human ping, Gold rotation, wave recheck, core siege.");
    }
}
