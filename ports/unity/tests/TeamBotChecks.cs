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
            CheckSquadBots(team,()=>{var d=Drill();d.Sim.ConfigureBotMix(OfflineSkirmish.SquadPreset);d.Sim.BotSkillPolicy=null;return d;});
            static void Advance(Duel d,int ticks)
            {
                for(int k=0;k<ticks;k++)d.Sim.AdvanceAuthoritative();
            }
            static int[] TeamBias(Duel d,int output,float value)
            {
                var model=new OfflineSkirmish.BotModel {schema=2,weights=new float[64]};
                model.weights[32+8*output]=value;
                d.Sim.ConfigureBotModels(d.Team==0?model:null,d.Team==1?model:null);
                d.Sim.BotSkillPolicy=null;
                return d.Sim.CombatChoices=new int[8];
            }

            // Hold the map, lineup and all other units fixed. The neutral bias
            // must retain the usual 65% ambush threshold and 70% rally distance.
            foreach(float bias in new[]{-3f,0f,3f})
            {
                foreach(float health in new[]{.60f,.70f})
                {
                    var flank=Drill(cover:true);
                    var changes=TeamBias(flank,2,bias);
                    flank.Sim.ApplyLaneDamage(flank.Me,flank.Hp(flank.Me)*(1f-health),1-team);
                    Advance(flank,1);
                    bool hide=bias>0f || (bias==0f && health>.65f);
                    var flankOrder=flank.Sim.CurrentOrder(team);
                    bool changed=bias!=0f && (hide || health>.65f);
                    flank.Check(flankOrder.Task==(hide?Order.Ambush:Order.Focus) &&
                        changes[team*4+2]==(changed?1:0),
                        $"learned ambush {bias} at {health} selected {flankOrder.Task}");
                    if(!hide)continue;
                    flank.Check(Vector2.Distance(flankOrder.Point,flank.Forward*2.35f)<.95f,
                        "ambush waypoint outside cover");
                    flank.Sim.GrantInvisibility(flank.Foe,2f);
                    Advance(flank,1);
                    flank.Check(flank.Sim.CurrentOrder(team).Task==Order.Withdraw,"learned ambush tracked invisible target");
                }

                foreach(float gap in new[]{.62f,.78f})
                {
                    var ping=Drill();
                    var changes=TeamBias(ping,3,bias);
                    var point=ping.Forward*(ping.Sim.BasicReach(ping.Me)*gap);
                    ping.Check(ping.Sim.TrySendTacticalSignal(ping.Me+2,TacticalSignalKind.Attention,point),"learned help ping");
                    var startAt=ping.Pos(ping.Me);
                    Advance(ping,1);
                    bool approach=bias>0f || (bias==0f && gap>.7f);
                    ping.Check(ping.Sim.Intent(ping.Me)==Intent.Signal &&
                        (Vector2.Dot(ping.Pos(ping.Me)-startAt,ping.Forward)>0f)==approach &&
                        (changes[team*4+3]>0)==(approach!=(gap>.7f)), $"learned rally {bias} at {gap}");
                }

                // Equal targets in opposite directions. A third enemy covers
                // the first one only while visible to our team.
                foreach(bool hidden in new[]{false,true})
                {
                    var focus=Drill();
                    var changes=TeamBias(focus,3,bias);
                    focus.Place(focus.Foe+1,-focus.Forward*focus.Distance);
                    focus.Place(focus.Foe+2,focus.Forward*10.8f);
                    if(hidden)focus.Sim.GrantInvisibility(focus.Foe+2,2f);
                    Advance(focus,1);
                    bool switchFoe=bias>0f&&!hidden;
                    var order=focus.Sim.CurrentOrder(team);
                    focus.Check(order.Task==Order.Focus && order.Foe==focus.Foe+(switchFoe?1:0) &&
                        changes[team*4+3]==(switchFoe?1:0),
                        $"learned focus {bias} hidden={hidden} selected {order.Task} / {order.Foe}");
                }
            }
            Console.WriteLine($"PASS team {team}: positive, neutral and negative combat weights, ambush, rally and visible focus.");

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
            // Outnumbered at the announced pit: make space towards home but
            // still shoot, then regroup when an ally reaches the river.
            var screen=Drill(pit:true);
            screen.Sim.BotSkillPolicy=null;
            screen.Place(screen.Ally,-screen.Forward*15f);
            screen.Place(screen.Foe,screen.Forward*2f);
            screen.Place(screen.Foe+1,screen.Forward*4f);
            Advance(screen,1);
            screen.Check(Vector2.Dot(screen.Pos(screen.Me),screen.Forward)<0f &&
                screen.Sim.Intent(screen.Me)==Intent.River && screen.Sim.PlayerAt(screen.Me).LastShot==1,
                "outnumbered river approach failed to screen and reply");
            screen.Place(screen.Ally,Vector2.UnitX*2f);
            var held=screen.Pos(screen.Me);
            Advance(screen,1);
            screen.Check(Vector2.Dot(screen.Pos(screen.Me)-held,screen.Forward)>=0f,
                "continued to retreat after reinforcements arrived");

            var empty=Drill(pit:true);empty.Sim.BotSkillPolicy=null;
            Advance(empty,1);
            empty.Check(empty.Sim.PlayerAt(empty.Me).LastShot==0,"empty pit consumed attack");
            empty.Place(empty.Foe,empty.Forward*2f);Advance(empty,1);
            empty.Check(empty.Sim.PlayerAt(empty.Me).LastShot==2,"no immediate reply after waiting");
            var quiet=Drill(pit:true);quiet.Sim.BotSkillPolicy=null;
            quiet.Place(quiet.Foe,quiet.Forward*2f);
            quiet.Sim.GrantInvisibility(quiet.Me,1f);Advance(quiet,1);
            quiet.Check(quiet.Sim.PlayerAt(quiet.Me).LastShot==0,"approach broke stealth");

            foreach(bool stun in new[]{true,false})
            {
                var lockout=new Duel(balance,kits,"granit",1,team,bot:true,teamDrill:true,riverDrill:true,
                    foeId:stun?"tikhon":"mgla");
                lockout.Sim.BotSkillPolicy=null;
                lockout.Place(lockout.Foe,lockout.Forward*2f);
                lockout.Sim.SetAuthorityInput(lockout.Foe,new AuthorityInput(Vector2.Zero,false,stun?3:2,
                    skillTarget:new CombatTarget(AttackMode.Hero,lockout.Me)));
                float victim=lockout.Hp(lockout.Foe);
                Advance(lockout,1);
                var status=stun?OfflineSkirmish.KitVisualStatus.Stun:OfflineSkirmish.KitVisualStatus.Root;
                lockout.Check(lockout.Sim.Intent(lockout.Me)==Intent.River&&lockout.Sim.VisualStatus(lockout.Me).HasFlag(status),
                    "river control setup");
                lockout.Check((lockout.Sim.PlayerAt(lockout.Me).LastShot==1)==!stun&&
                    (lockout.Hp(lockout.Foe)<victim)==!stun,"stun blocks an attack, root permits it");
            }
            var retreat=Drill(pit:true);retreat.Sim.BotSkillPolicy=null;
            retreat.Place(retreat.Foe,retreat.Forward*2f);
            retreat.Sim.ApplyLaneDamage(retreat.Me,retreat.Hp(retreat.Me)*.9f,1-team);
            Advance(retreat,1);
            retreat.Check(retreat.Sim.Intent(retreat.Me)==Intent.Retreat&&retreat.Sim.PlayerAt(retreat.Me).LastShot==0,
                "river answer interrupted withdrawal");

            // Put a real jungler a little beyond attack range at spawn. A nearby
            // enemy should not consume the attack needed to secure the Spirit.
            var jungle=new Duel(balance,kits,"mgla",1,team,bot:true,riverDrill:true);
            var json=new JsonSerializerOptions {IncludeFields=true};
            T Load<T>(string file)=>JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(balance,file+".json")),json)!;
            var roles=new[]{"assassin","mage","fighter","marksman","tank"};
            jungle.Sim.ConfigureEconomy(new MatchEconomy.Config(Load<MatchEconomy.EconomyRules>("economy"),
                Load<MatchEconomy.ProgressionRules>("progression"),Load<MatchEconomy.ItemRules>("items")),
                Enumerable.Range(1,10).ToDictionary(j=>j,j=>roles[(j-1)%5]),25f,4.5f);
            jungle.Sim.ConfigureMapRoles(90f,30f,3.5f);
            jungle.Sim.BotSkillPolicy=null;
            int reserved=0;
            jungle.Sim.TeamDecision+=(kind,who,_)=>{
                if(kind==OfflineSkirmish.TeamEvent.RiverReserve&&who==jungle.Me)reserved++;
            };
            Advance(jungle,59);
            jungle.Place(jungle.Me,-jungle.Forward*4.4f);
            jungle.Place(jungle.Foe,jungle.Pos(jungle.Me)+Vector2.UnitX*5f);
            Advance(jungle,1);
            var neutrals=jungle.Sim.Neutrals!;
            var spirit=neutrals.Spirit!;
            float smite=neutrals.RetributionDamage(jungle.Sim.TickIndex);
            jungle.Place(jungle.Ally,spirit.Position+Vector2.UnitX);
            jungle.Check(neutrals.TryAttackObjective(jungle.Sim,jungle.Motion.HeroAt(jungle.Ally),spirit,2f,
                spirit.Health-smite-25f),"ally failed to prepare Spirit");
            jungle.Place(jungle.Foe,jungle.Pos(jungle.Me)+Vector2.UnitX*1.8f);
            float enemyHp=jungle.Hp(jungle.Foe);
            Advance(jungle,1);
            jungle.Check(reserved==1&&jungle.Sim.PlayerAt(jungle.Me).LastShot==0&&enemyHp==jungle.Hp(jungle.Foe),
                "jungler spent reserved attack");
            jungle.Place(jungle.Me,spirit.Position-jungle.Forward*2f);
            Advance(jungle,1);
            jungle.Check(jungle.Sim.PlayerAt(jungle.Me).LastShot==62&&spirit.Alive&&spirit.Health<smite,
                "reserved strike failed to put Spirit in execute range");
            Advance(jungle,1);
            jungle.Check(!spirit.Alive&&neutrals.SpiritKills(team)==1&&neutrals.RetributionReadyAt(jungle.Me)>63&&
                jungle.Sim.PlayerAt(jungle.Me).LastShot==62,"Spirit finish missed or double attack");

            var chain=new Duel(balance,kits,"ratibor",2,team,bot:true,teamDrill:true,allyId:"iskra",foeId:"granit");
            chain.Place(chain.Ally,Vector2.UnitX);
            Advance(chain,1);
            chain.Check(chain.Sim.HeroSkillCue(chain.Me,2)==1&&
                chain.Sim.VisualStatus(chain.Foe).HasFlag(OfflineSkirmish.KitVisualStatus.Stun)&&
                chain.Sim.HeroSkillCue(chain.Ally,3)==1,"stun and field did not open together");
            int stunTicks=(int)SkillTiming.Ticks(chain.Skill.stun_sec);
            Advance(chain,stunTicks);
            chain.Check(chain.Sim.HeroSkillCue(chain.Ally,2)==0&&chain.Sim.HeroSkillCue(chain.Me,3)==0,
                "second control overlapped a normal stun");
            Advance(chain,1);
            chain.Check(chain.Sim.HeroSkillCue(chain.Me,3)==chain.Sim.TickIndex&&
                chain.Sim.VisualStatus(chain.Foe).HasFlag(OfflineSkirmish.KitVisualStatus.Taunt)&&
                chain.Sim.HeroSkillCue(chain.Ally,2)==0,"taunt did not extend the opening control");

            var interrupt=new Duel(balance,kits,"tikhon",3,team,bot:true,teamDrill:true,foeId:"granit");
            var policy=interrupt.Sim.BotSkillPolicy;
            interrupt.Sim.BotSkillPolicy=null;
            interrupt.Place(interrupt.Ally,-interrupt.Forward*18f);
            interrupt.Place(interrupt.Foe,interrupt.Forward*3f);
            interrupt.Place(interrupt.Foe+1,Vector2.UnitX*1.8f);
            interrupt.Sim.SetAuthorityInput(interrupt.Foe,new AuthorityInput(Vector2.Zero,false,3,Vector2.Zero));
            Advance(interrupt,1);
            interrupt.Check(interrupt.Sim.HeroSkillCue(interrupt.Foe,3)==1,"channel did not start");
            interrupt.Sim.BotSkillPolicy=policy;
            float hpBeforeChannel=interrupt.Hp(interrupt.Me);
            Advance(interrupt,1);
            interrupt.Check(interrupt.Sim.HeroSkillCue(interrupt.Me,3)==2&&
                interrupt.Sim.VisualStatus(interrupt.Foe).HasFlag(OfflineSkirmish.KitVisualStatus.Stun)&&
                !interrupt.Sim.VisualStatus(interrupt.Foe+1).HasFlag(OfflineSkirmish.KitVisualStatus.Stun),
                "support stunned a closer idle foe instead of interrupting");
            Advance(interrupt,(int)SkillTiming.Ticks(kits["granit"].skills[2].windup_sec));
            interrupt.Check(interrupt.Hp(interrupt.Me)==hpBeforeChannel,"interrupted channel still hit");

            var rescue=Drill(ally:"strizh");rescue.Sim.BotSkillPolicy=null;
            rescue.Place(rescue.Ally,rescue.Forward*2f);rescue.Place(rescue.Foe,rescue.Forward*3.5f);
            var prior=rescue.Pos(rescue.Ally);Advance(rescue,1);
            var plan=rescue.Sim.CurrentOrder(team);
            rescue.Check(plan.Task==Order.Intercept&&plan.Front==rescue.Me&&plan.Foe==rescue.Foe&&
                Vector2.Distance(rescue.Pos(rescue.Ally),Vector2.Zero)<prior.Length(),"intercept and kite");
            rescue.Sim.GrantInvisibility(rescue.Foe,2f);Advance(rescue,1);
            rescue.Check(rescue.Sim.CurrentOrder(team).Task!=Order.Intercept,"lost sight but kept intercept");

            var protect=Drill();
            protect.Sim.BotSkillPolicy=null;
            protect.Place(protect.Ally,protect.Forward*2f);
            protect.Place(protect.Foe,protect.Forward*3.5f);
            protect.Sim.ApplyLaneDamage(protect.Ally,protect.Hp(protect.Ally)*.5f,1-team);
            Advance(protect,1);
            var mageGuard=protect.Sim.CurrentOrder(team);
            protect.Check(mageGuard.Task==Order.Intercept&&mageGuard.Front==protect.Me&&mageGuard.Foe==protect.Foe,
                "ignored a diver on the wounded mage");

            foreach(bool visible in new[]{true,false})
            {
                var response=new Duel(balance,kits,"granit",1,team,bot:true,teamDrill:true,foeId:"granit");
                response.Sim.BotSkillPolicy=null;
                if(!visible)response.Place(response.Foe,response.Forward*18f);
                response.Sim.SetAuthorityInput(response.Foe,new AuthorityInput(Vector2.Zero,false,3,Vector2.Zero));
                Advance(response,1);
                response.Check(response.Sim.HeroSkillCue(response.Foe,3)==1&&
                    !response.Sim.CanCounterUltimate(team,response.Foe),"counter during channel");
                var ult=kits["granit"].skills[2];
                Advance(response,(int)SkillTiming.Ticks(Math.Max(ult.cast_lock_sec,Math.Max(ult.windup_sec+ult.dot_sec,ult.duration_sec)))+1);
                response.Place(response.Foe,response.Forward*3f);
                response.Check(response.Sim.CanCounterUltimate(team,response.Foe)==visible,"counter visibility");
                Advance(response,3*MatchMotion.TickRate);
                response.Check(!response.Sim.CanCounterUltimate(team,response.Foe),"counter never expired");
            }

            var anvil=new Duel(balance,kits,"gorn",3,team);
            var center=anvil.Forward*4f;
            anvil.Check(anvil.Sim.CanPreviewBarrier(3,center)&& !anvil.Sim.CanPreviewBarrier(3,Vector2.Zero)&&
                !anvil.Sim.CanPreviewBarrier(1,center)&&anvil.Sim.MapBarrierCount==0,"barrier preview mutated or ignored geometry");
            anvil.Place(anvil.Foe,center);
            anvil.Check(!anvil.Sim.CanPreviewBarrier(3,center),"preview ignored visible body");
            anvil.Sim.GrantInvisibility(anvil.Foe,3f);
            anvil.Check(anvil.Sim.CanPreviewBarrier(3,center),"preview leaked hidden body");
            anvil.Step(3);
            anvil.Wait(SkillTiming.Ticks(anvil.Skill.windup_sec)+2);
            anvil.Check(anvil.Sim.HeroSkillCue(anvil.Me,3)==1&&anvil.Sim.MapBarrierCount==0,
                "authoritative impact skipped hidden occupant");

            anvil.Place(anvil.Ally,-center);
            anvil.Sim.ApplyLaneDamage(anvil.Ally,10000f,1-team);
            anvil.Check(!anvil.Sim.CanPreviewBarrier(3,-center),"ignored a fallen ally before respawn");

            var isolated=Drill();
            isolated.Place(isolated.Ally,-isolated.Forward*17f);
            Advance(isolated,1);
            isolated.Check(isolated.Sim.HeroSkillCue(isolated.Me,1)==0,"unassisted hook opened a fight");
            isolated.Place(isolated.Ally,Vector2.UnitX*3f);
            Advance(isolated,1);
            isolated.Check(isolated.Sim.HeroSkillCue(isolated.Me,1)==2,"hook still withheld after partner arrived");

            var pendingTrap=new Duel(balance,kits,"omela",2,team,bot:true,teamDrill:true,allyId:"iskra");
            pendingTrap.Place(pendingTrap.Foe,pendingTrap.Forward*4f);
            Advance(pendingTrap,1);
            pendingTrap.Check(pendingTrap.Sim.HeroSkillCue(pendingTrap.Me,2)==1 && pendingTrap.Sim.HeroSkillCue(pendingTrap.Ally,2)==0 &&
                pendingTrap.Sim.HeroSkillCue(pendingTrap.Ally,3)==1,"stun stacked on the pending allied trap");
            int overlaps=0;
            pendingTrap.Sim.TeamDecision+=(kind,_,_)=>{if(kind==OfflineSkirmish.TeamEvent.Overlap)overlaps++;};
            Advance(pendingTrap,55);
            pendingTrap.Check(overlaps==0&&pendingTrap.Sim.HeroSkillCue(pendingTrap.Ally,2)>1,
                "allied stun failed to follow the root cleanly");

            // The slightly healthier ally is facing a melee attack. Make a
            // directed cast instead of tapping the lowest-health fraction.
            var exposed=new Duel(balance,kits,"tikhon",2,team,bot:true,teamDrill:true,allyId:"strizh");
            exposed.Place(exposed.Ally,exposed.Forward*4f);
            exposed.Place(exposed.Foe,exposed.Forward*5.5f);
            exposed.Sim.ApplyLaneDamage(exposed.Me,exposed.Hp(exposed.Me)*.38f,1-team);
            exposed.Sim.ApplyLaneDamage(exposed.Ally,exposed.Hp(exposed.Ally)*.36f,1-team);
            Advance(exposed,1);
            exposed.Check(exposed.Sim.PlayerAt(exposed.Ally).Shield>0f && exposed.Sim.PlayerAt(exposed.Me).Shield==0f,
                "shield ignored immediate threat to nearby marksman");

            var volley=new Duel(balance,kits,"granit",1,team,bot:true,teamDrill:true,allyId:"strizh",foeId:"veya");
            volley.Place(volley.Me,-volley.Forward*17f);
            volley.Place(volley.Ally,Vector2.Zero);
            volley.Place(volley.Foe,volley.Forward*6f);
            volley.Sim.SetAuthorityInput(volley.Foe,new AuthorityInput(Vector2.Zero,false,3,-volley.Forward*(6f/9f)));
            Advance(volley,3);
            volley.Check(volley.Sim.HeroSkillCue(volley.Foe,3)==1 && volley.Sim.HeroSkillCue(volley.Ally,2)>0 &&
                Math.Abs(volley.Pos(volley.Ally).X)>1f && !volley.Sim.KitFieldAt(0).Contains(volley.Pos(volley.Ally)),
                "Gold marksman failed to sidestep a visible volley");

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

            var dodged=Drill();
            int misses=0;
            dodged.Sim.TeamDecision+=(kind,owner,_)=>{
                if(kind==OfflineSkirmish.TeamEvent.HookMiss&&owner==dodged.Me)misses++;
            };
            Advance(dodged,1);
            dodged.Check(dodged.Sim.HeroSkillCue(dodged.Me,1)==1,"hook wind-up never started");
            dodged.Place(dodged.Foe,dodged.Forward*18f+Vector2.UnitX*5f);
            Advance(dodged,35);
            dodged.Check(misses==1&&dodged.Sim.HeroSkillCue(dodged.Ally,3)==0&&
                dodged.Sim.CurrentOrder(team).Task!=Order.Focus,"field or stale focus after missed hook");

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

            var pings=new Duel(balance,kits,"granit",1,team,bot:true,teamDrill:true,local:true);
            pings.Sim.BotSkillPolicy=null;
            for(int offset=1;offset<=4;offset++)pings.Place(pings.Me+offset,Vector2.UnitX*offset);
            pings.Check(pings.Sim.TrySendTacticalSignal(pings.Me,TacticalSignalKind.Attack,Vector2.Zero),"attack ping");
            pings.Sim.Advance(Vector2.UnitX,false);
            pings.Check(pings.Pos(pings.Me).X>0f&&pings.Sim.Intent(pings.Me+1)==Intent.Signal&&
                pings.Sim.Intent(pings.Me+2)==Intent.Signal&&pings.Sim.Intent(pings.Me+3)!=Intent.Signal&&
                pings.Sim.Intent(pings.Me+4)!=Intent.Signal,"attack ping ignored distance, cap or manual movement");
            var expiring=Drill();expiring.Sim.BotSkillPolicy=null;
            expiring.Check(expiring.Sim.TrySendTacticalSignal(expiring.Me+2,TacticalSignalKind.Attack,Vector2.Zero),
                "short-lived attack ping");
            Advance(expiring,1);
            expiring.Check(expiring.Sim.Intent(expiring.Me)==Intent.Signal,"attack ping not assigned");
            Advance(expiring,OfflineSkirmish.TacticalSignalLifetimeTicks);
            expiring.Check(!expiring.Sim.Ended&&expiring.Sim.TacticalSignals(team).Count==0&&
                expiring.Sim.Intent(expiring.Me)!=Intent.Signal&&expiring.Sim.Intent(expiring.Ally)!=Intent.Signal,
                "expired attack ping remained active");
            var attention=Drill();attention.Sim.BotSkillPolicy=null;
            attention.Sim.GrantInvisibility(attention.Foe,2f);
            attention.Check(attention.Sim.TrySendTacticalSignal(attention.Me+2,TacticalSignalKind.Attention,
                attention.Pos(attention.Foe)),"attention ping");
            Advance(attention,1);
            attention.Check(attention.Sim.Intent(attention.Me)==Intent.Signal&&
                attention.Sim.Intent(attention.Ally)!=Intent.Signal&&!attention.Sim.CanSeeHero(team,attention.Foe)&&
                attention.Sim.CurrentOrder(team).Task==Order.None,"attention leaked fog or reassigned a laner");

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

            // Repeat with a healthy defender already present and a visible
            // attacker on Mid. The roamer can strike without leaving Mid.
            var covered=Drill(wave:true,ally:"strizh");covered.Sim.BotSkillPolicy=null;
            covered.Place(covered.Foe,covered.Forward*22f);
            covered.Place(covered.Ally,-covered.Forward*18f);
            Advance(covered,30);
            covered.Check(covered.Sim.PlayerAt(covered.Ally).LastShot==0,"Gold defender already spent its attack");
            var map=covered.Sim.Lanes!;
            var mid=Enumerable.Range(0,map.Objectives.BuildingCount).Select(k=>map.Objectives.BuildingAt(k))
                .Single(b=>!b.IsCore&&b.Route==1&&b.Tier==0&&b.Team==team).Position;
            covered.Place(covered.Ally,location+inward*3f);
            covered.Place(covered.Me,mid+covered.Forward);
            covered.Place(covered.Foe,mid+covered.Forward*3f);
            var push=map.Creeps.First(c=>c.Team!=team&&c.Route==2);
            push.Position=location+inward*5f;
            float midFoe=covered.Hp(covered.Foe),creepHp=push.Health;
            Advance(covered,1);
            covered.Check(covered.Sim.CurrentOrder(team).Task!=Order.Defend&&covered.Hp(covered.Foe)<midFoe&&
                push.Health<creepHp,"defended Gold still drew the Mid responder");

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

            // Both cores have live hostile waves. Leave one bot near the home
            // core and another in firing range of the hostile core.
            foreach(bool lethal in new[]{false,true})
            {
                var race=Drill(wave:true);race.Sim.BotSkillPolicy=null;
                race.Place(race.Foe,race.Forward*22f);
                Advance(race,30);
                var field=race.Sim.Lanes!;
                var objectives=field.Objectives;
                int Core(int side)=>Enumerable.Range(0,objectives.BuildingCount).Single(k=>
                    objectives.BuildingAt(k).IsCore&&objectives.BuildingAt(k).Team==side);
                int home=Core(team),enemy=Core(1-team);
                var startHome=objectives.BuildingAt(home);
                var startEnemy=objectives.BuildingAt(enemy);
                race.Check(!field.KitHitBuilding(enemy,team,55f,race.Sim.TickIndex,race.Me,race.Sim)&&
                    objectives.BuildingAt(enemy).Health==startEnemy.Health,"attempt at a protected core did damage");
                for(int side=0;side<=1;side++)
                for(int tier=0;tier<3;tier++)
                {
                    int tower=Enumerable.Range(0,objectives.BuildingCount).Single(k=>{
                        var b=objectives.BuildingAt(k);
                        return b.Team==side&&!b.IsCore&&b.Route==1&&b.Tier==tier;
                    });
                    objectives.Hit(tower,1-side,10000f,true,true,race.Sim.TickIndex);
                }
                field.Creeps.First(c=>c.Route==1&&c.Team==team).Position=startEnemy.Position-race.Forward*5f;
                field.Creeps.First(c=>c.Route==1&&c.Team!=team).Position=startHome.Position+race.Forward*5f;
                race.Place(race.Me,startEnemy.Position-race.Forward*2f);
                race.Place(race.Ally,startHome.Position+race.Forward);
                if(lethal)objectives.Hit(enemy,team,startEnemy.Health-10f,true,true,race.Sim.TickIndex);
                Advance(race,1);
                var order=race.Sim.CurrentOrder(team);
                if(lethal)race.Check(order.Task==Order.Siege&&order.Structure==enemy&&
                    objectives.Winner==team&&race.Sim.PlayerAt(race.Me).LastShot==31,
                    $"lethal siege abandoned for a distant threat ({order.Task})");
                else race.Check(order.Task==Order.Defend&&order.Structure==home&&order.Front==race.Ally&&
                    !race.Sim.Ended,$"no home responder to the open core ({order.Task})");
            }
        }
        Console.WriteLine("PASS both teams: river screen, hook partner, trap/stun sequencing, threatened ally shield, Gold sidestep.");
        Console.WriteLine("PASS both teams: river baseline and reply, stealth, hook follow-up, marksman rescue, ambush, fog, human ping, Gold rotation, wave recheck, core siege.");
        Console.WriteLine("PASS both teams: stun versus root at river, retreat, reserved strike and jungle execute, ping limit and expiry, protected core and two-core race.");
        Console.WriteLine("PASS both teams: dodge after hook wind-up, stun to taunt, urgent interrupt, fog attention, defended Gold and threatened Mid.");
    }
}
