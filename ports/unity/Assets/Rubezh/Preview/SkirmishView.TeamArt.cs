using Rubezh.Simulation;
using UnityEngine;
using Cut=Rubezh.Preview.ArenaSkillLight.Cut;
using FlashKind=Rubezh.Simulation.OfflineSkirmish.SkillVisualKind;
using Cue=Rubezh.Simulation.OfflineSkirmish.SkillVisualCue;
using Status=Rubezh.Simulation.OfflineSkirmish.KitVisualStatus;
using N2=System.Numerics.Vector2;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private static Color MasterworkTint(string hero)=>hero switch
        {
            "granit"=>new Color(.19f,1f,.79f), "asteria"=>new Color(1f,.57f,.89f),
            "mgla"=>new Color(1f,.36f,.15f), "iskra"=>new Color(.81f,.42f,1f),
            "ratibor"=>new Color(1f,.54f,.22f), "strizh"=>new Color(.24f,1f,.57f),
            "omela"=>new Color(1f,.46f,.64f), "gorn"=>new Color(1f,.29f,.08f),
            "lada"=>new Color(.63f,1f,.97f), "tikhon"=>new Color(1f,.91f,.52f),
            "veya"=>new Color(.42f,.84f,1f), "klin"=>new Color(1f,.13f,.31f),
            _=>Sunlight
        };

        private static Cut MasterworkCut(string hero,int slot)
        {
            (Cut a,Cut b,Cut c)=hero switch
            {
                "granit"=>(Cut.Obelisk,Cut.Seal,Cut.Flint),
                "asteria"=>(Cut.Nova,Cut.Mirror,Cut.Eclipse),
                "mgla"=>(Cut.Sabre,Cut.Claw,Cut.Flame),
                "iskra"=>(Cut.Ray,Cut.Bolt,Cut.Corona),
                "ratibor"=>(Cut.Flame,Cut.Seal,Cut.Plume),
                "strizh"=>(Cut.Ray,Cut.Vine,Cut.Fan),
                "omela"=>(Cut.Petal,Cut.Vine,Cut.Claw),
                "gorn"=>(Cut.Obelisk,Cut.Flame,Cut.Flint),
                "lada"=>(Cut.Claw,Cut.Mirror,Cut.Wolf),
                "tikhon"=>(Cut.Ray,Cut.Seal,Cut.Corona),
                "veya"=>(Cut.Plume,Cut.Wisp,Cut.Ray),
                "klin"=>(Cut.Sabre,Cut.Claw,Cut.Wisp),
                _=>(Cut.Seal,Cut.Corona,Cut.Nova)
            };
            return slot==1?a:slot==2?b:c;
        }

        // All evidence comes from the current team's filtered view. A single
        // unseen tick invalidates the association, including between frames.
        private enum Duet { None, Capture, Roots, Standard, Pursuit }
        private struct PairLight
        {
            public Duet Effect;
            public int First,Second,Subject;
            public uint Tick;
            public N2 Point;
        }
        private readonly PairLight[] pairLights=new PairLight[4];
        private readonly SkillFlash[] witnessedActions=new SkillFlash[12];
        private int actionCursor;
        private uint entranceTick;
        private bool arrived;
        private bool SeenActor(int seat)=>seat>=0 && seat<sim.PlayerCount &&
            sim.CanSeeHero(sim.LocalTeam,seat) && sim.PlayerAt(seat).Alive;
        private bool SameSide(int a,int b)=>sim.PlayerAt(a).Hero.Spec.Team==sim.PlayerAt(b).Hero.Spec.Team;
        private void ForgetPairs()
        {
            System.Array.Clear(pairLights,0,pairLights.Length);
            System.Array.Clear(witnessedActions,0,witnessedActions.Length);
            arrived=false;
            entranceTick=0;
        }

        private void RememberAction(Cue c,uint tick)
        {
            if(!c.HasOrigin || !SeenActor(c.Owner) || !sim.CanSeePoint(sim.LocalTeam,c.Origin) ||
                !sim.CanSeePoint(sim.LocalTeam,c.Point) || c.Slot<1 || c.Slot>3)return;
            string clip=ArtClip(c.Owner,c.Slot);
            bool hit=c.Kind is FlashKind.Impact or FlashKind.Link;
            if(hit && SeenActor(c.Target) && !SameSide(c.Owner,c.Target))
            {
                var rig=performanceRigs?[c.Target];
                if(rig!=null)
                {
                    Vector3 from=Quaternion.Inverse(rig.transform.rotation)*Raised(c.Origin-c.Point,0);
                    float hold=c.Target==playerIndex || c.Owner==playerIndex?HitPause:0;
                    rig.React(from.normalized.x,hold);
                }
            }
            if(!(clip switch
            {
                "ram"=>c.Kind==FlashKind.Link,
                "binds" or "mire" or "poison_thorn"=>c.Kind==FlashKind.Control,
                "warcry"=>c.Kind==FlashKind.Cast,
                _=>false
            }))return;
            witnessedActions[actionCursor]=new SkillFlash{Cue=c,Tick=tick};
            actionCursor=(actionCursor+1)%witnessedActions.Length;
        }

        private void Pair(Duet effect,int a,int b,int subject,N2 point,uint tick)
        {
            if(!SeenActor(a) || !SeenActor(b) || !SeenActor(subject) || !SameSide(a,b) ||
                !sim.CanSeePoint(sim.LocalTeam,point))return;
            ref var glow=ref pairLights[(int)effect-1];
            if(glow.Effect!=Duet.None && tick-glow.Tick<15)return;
            glow=new PairLight{First=a,Second=b,Subject=subject,Point=point,Tick=tick,Effect=effect};
        }

        private void ReadDuets(uint tick)
        {
            if(!ReadOnlyView)
            {
                bool live=sim.PlayerAt(playerIndex).Alive;
                if(live && !arrived)entranceTick=tick;
                arrived=live;
            }
            for(int j=0;j<pairLights.Length;j++)
            {
                ref var f=ref pairLights[j];
                if(f.Effect!=Duet.None && (tick-f.Tick>=15 || !SeenActor(f.First) ||
                    !SeenActor(f.Second) || !SeenActor(f.Subject) || !sim.CanSeePoint(sim.LocalTeam,f.Point)))f=default;
            }
            for(int j=0;j<witnessedActions.Length;j++)
            {
                ref var trace=ref witnessedActions[j];
                ref var cue=ref trace.Cue;
                if(!cue.HasOrigin)continue;
                int a=cue.Owner,target=cue.Target;
                if(tick-trace.Tick>2*MatchMotion.TickRate || !TeamView.Refresh(sim,sim.LocalTeam,ref cue) ||
                    !cue.HasOrigin || !SeenActor(a) || !SeenActor(target))
                {trace=default;continue;}
                string clip=ArtClip(a,cue.Slot);
                if(clip=="ram")
                {
                    if(tick-trace.Tick>20){trace=default;continue;}
                    var point=sim.PlayerAt(target).Hero.Position;
                    for(int i=0;i<sim.HookVisualCount;i++)
                    {
                        if(!sim.TryHookVisual(i,sim.LocalTeam,out int owner,out var tip) ||
                            owner!=a || N2.DistanceSquared(tip,point)>.01f)continue;
                        for(int k=0;k<sim.KitFieldCount;k++)
                        {
                            if(!sim.KitFieldVisible(k,sim.LocalTeam) || !sim.KitFieldVortex(k) ||
                                !sim.KitFieldDealingDamage(k))continue;
                            int b=sim.KitFieldVisualOwner(k,sim.LocalTeam).Owner;
                            var field=sim.KitFieldAt(k);
                            if(!sim.CanSeePoint(sim.LocalTeam,field.Center) ||
                                N2.DistanceSquared(point,field.Center)>field.Radius*field.Radius)continue;
                            Pair(Duet.Capture,a,b,target,point,tick);
                        }
                    }
                    continue;
                }
                bool taunt=clip=="warcry";
                if(!taunt && (sim.VisualStatus(target)&Status.Root)==0){trace=default;continue;}
                for(int k=0;k<sim.SkillVisuals.Count;k++)
                {
                    var c=sim.SkillVisuals[k];
                    if(!c.HasOrigin || c.Target!=target || !SeenActor(c.Owner) ||
                        !TeamView.Refresh(sim,sim.LocalTeam,ref c) || !c.HasOrigin)continue;
                    string attack=ArtClip(c.Owner,c.Slot);
                    if(!taunt && attack is "bolt" or "chain" or "field" &&
                        c.Kind is FlashKind.Impact or FlashKind.Link)
                        Pair(Duet.Roots,a,c.Owner,target,c.Point,tick);
                    if(taunt && attack=="ward" && c.Kind==FlashKind.Shield)
                    {
                        for(int i=0;i<sim.PlayerCount;i++)
                            if(SeenActor(i) && !SameSide(a,i) && (sim.VisualStatus(i)&Status.Taunt)!=0 &&
                                N2.DistanceSquared(sim.PlayerAt(i).Hero.Position,cue.Point)<36f)
                            {Pair(Duet.Standard,a,c.Owner,target,c.Point,tick);break;}
                    }
                }
            }
            // Only a successful visible barrier qualifies. The fleeing actor
            // must be between the wolf and the obstacle, with Lada facing it.
            for(int j=0;j<sim.SkillVisuals.Count;j++)
            {
                var c=sim.SkillVisuals[j];
                if(c.Kind!=FlashKind.Zone || !c.HasOrigin || !SeenActor(c.Owner) ||
                    ArtClip(c.Owner,c.Slot)!="anvil" || !sim.CanSeePoint(sim.LocalTeam,c.Point))continue;
                for(int k=0;k<sim.MapBarrierCount;k++)
                {
                    var wall=sim.MapBarrierAt(k);
                    if(N2.DistanceSquared(wall.Position,c.Point)>.04f)continue;
                    for(int wolf=0;wolf<sim.PlayerCount;wolf++)
                    {
                        if(!SeenActor(wolf) || ArtClip(wolf,1)!="wolf_leap" || !SameSide(c.Owner,wolf))continue;
                        var h=sim.PlayerAt(wolf).Hero;
                        var forward=new N2(Mathf.Cos(h.Facing),Mathf.Sin(h.Facing));
                        for(int foe=0;foe<sim.PlayerCount;foe++)
                        {
                            if(!SeenActor(foe) || SameSide(c.Owner,foe))continue;
                            var p=sim.PlayerAt(foe).Hero.Position;
                            var chase=p-h.Position;var escape=wall.Position-p;
                            if(chase.LengthSquared()>36 || escape.LengthSquared()>16 ||
                                N2.Dot(forward,chase)<.7f*chase.Length() || N2.Dot(chase,escape)<=0)continue;
                            Pair(Duet.Pursuit,c.Owner,wolf,foe,wall.Position,tick);
                        }
                    }
                }
            }
        }

        private void DuetLight(uint tick,float extra)
        {
            if(!RichLight || CrowdedFight || !ArtMotion || !MotifRoom)return;
            if(!ReadOnlyView && epochBattleLevel>=3 && arrived && tick-entranceTick<38)
            {
                var p=proxies[playerIndex].transform.position;
                if(InShot(p))
                {
                    float t=(tick-entranceTick+extra)/38;
                    var dye=MasterworkTint(epochBattleArt);
                    dye.a=1f-t*t;
                    for(int j=0;j<5 && MotifRoom;j++)
                    {
                        float a=1.256637f*j+t*3.1f;
                        Motif(p+Heading17(a)*(.41f+.55f*t)+Vector3.up*(1.9f*t),
                            MasterworkCut(epochBattleArt,3),dye,.37f,a);
                    }
                }
            }
            for(int j=0;j<pairLights.Length && MotifRoom;j++)
            {
                var f=pairLights[j];
                if(f.Effect==Duet.None || tick-f.Tick>=15 || !SeenActor(f.First) ||
                    !SeenActor(f.Second) || !SeenActor(f.Subject) || !sim.CanSeePoint(sim.LocalTeam,f.Point))continue;
                float t=(tick-f.Tick+extra)/15f;
                var p=Raised(f.Point,.89f);
                if(!InShot(p))continue;
                var dye=MasterworkTint(actorArtKits[f.First].id);
                var light=MasterworkTint(actorArtKits[f.Second].id);
                dye.a=light.a=1f-t*t;
                if(f.Effect==Duet.Capture)
                {
                    Motif(p,Cut.Eclipse,light,1.12f-.41f*t,3*t);
                    for(int s=-1;s<=1;s+=2)
                        Motif(p+rayRight*s*(.61f-.39f*t),Cut.Obelisk,dye,.47f,s*1.57f);
                }
                else if(f.Effect==Duet.Roots)
                {
                    for(int s=-1;s<=1;s+=2)
                    {
                        var v=p+rayRight*s*.19f;
                        Motif(v,Cut.Vine,dye,.93f,s*.36f);
                        Motif(v+rayUp*(t-.5f),Cut.Bolt,light,.57f,s*.21f);
                    }
                }
                else if(f.Effect==Duet.Standard)
                {
                    Motif(p,Cut.Seal,dye,1.22f,0);
                    Motif(p,Cut.Corona,light,1.06f+.32f*t,.47f*t);
                    Motif(p+rayUp*.61f,Cut.Plume,dye,.59f,0);
                }
                else
                {
                    Motif(p,Cut.Wolf,light,1.1f+.27f*t,0);
                    for(int s=-1;s<=1;s+=2)
                        Motif(p+rayRight*s*.54f,Cut.Flame,dye,.58f,s*.57f);
                }
            }
        }
    }
}

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private int? rallyFinger;
        private double rallyPressedAt;
        private bool rallyMenu;
        private RallyAction placingRally;
        private TacticalSignalKind rallyButton;
        private void ResetRallyGesture()
        {
            rallyFinger=null;rallyMenu=false;placingRally=RallyAction.None;
        }
        private bool RallyControls=>projectedQa!=null?projectedPlayback.Current?.RallyProfile==true:sim!=null&&sim.LocalRallies;
        private TeamRally? ShownRally=>projectedQa!=null?projectedPlayback.Current?.Rally:sim.LocalRally;
        private int RallySeat=>projectedQa!=null?projectedPlayback.Current.Seat:playerIndex;
        private uint RallyClock=>projectedQa!=null?projectedPlayback.Current.Tick:sim.TickIndex;
        private bool CanOpenRally()
        {
            if(!RallyControls)return false;
            if(projectedQa==null)return sim.MayProposeRally(playerIndex);
            var frame=projectedPlayback.Current;
            if(frame.Ended||frame.Rally.HasValue||frame.RallyReadyAt>frame.Tick)return false;
            foreach(var e in frame.Entities)
                if(e.Kind==MapEntityKind.Hero&&e.Id==frame.Seat)return (e.Flags&1)!=0;
            return false;
        }
        private bool SendRallyAction(RallyAction action,int key=0,N2 point=default)=>
            projectedQa!=null?projectedQa.Queue(action:MapCommandAction.Rally,arg:(int)action,value:key,point:point):
                sim.TryLocalRally(action,point,key);
        private void BeginSignalHold(int finger,TacticalSignalKind button)
        {
            ResetRallyGesture();
            if(CanOpenRally())
            {
                rallyFinger=finger;rallyPressedAt=Time.unscaledTimeAsDouble;rallyButton=button;
            }
        }
        private void TrackRallyPress(bool muted)
        {
            if(muted||ReadOnlyView){ResetRallyGesture();return;}
            if(!rallyFinger.HasValue)return;
            bool held=false;
            if(rallyFinger==BattleMinimap.Mouse)
                held=(Input.GetMouseButton(0)||Input.GetMouseButtonUp(0))&&MapSignalButton(rallyButton).Contains(
                    new Vector2(Input.mousePosition.x,Screen.height-Input.mousePosition.y));
            else
                for(int n=0;n<Input.touchCount;n++)
                {
                    var t=Input.GetTouch(n);
                    if(t.fingerId!=rallyFinger)continue;
                    held=t.phase!=TouchPhase.Canceled&&
                        MapSignalButton(rallyButton).Contains(new Vector2(t.position.x,Screen.height-t.position.y));
                    break;
                }
            if(!held){rallyFinger=null;return;}
            if(!RallyGesture.Opens((int)((Time.unscaledTimeAsDouble-rallyPressedAt)*1000)))return;
            rallyFinger=null;
            if(!CanOpenRally())return;
            minimap.ArmSignal(TacticalSignalKind.None);rallyMenu=true;
        }
        private Rect RallyPanel
        {
            get
            {
                float w=272*Scale;
                var safe=BattleHud.SafeArea;
                var map=BattleMinimap.Bounds(Scale,minimap.Expanded);
                float left=map.xMax+83*Scale;
                if(left+w>safe.xMax)left=map.x-w-10*Scale;
                return new Rect(Mathf.Clamp(left,safe.x,safe.xMax-w),
                    Mathf.Clamp(map.y+118*Scale,safe.y,safe.yMax-156*Scale),w,156*Scale);
            }
        }
        private Rect RallyRow(int n,int count)
        {
            var p=RallyPanel;
            float w=p.width/count;
            return new Rect(p.x+w*n+2*Scale,p.y+42*Scale,w-4*Scale,56*Scale);
        }
        private int RallyActions(TeamRally state)=>projectedQa==null&&state.Alternative>=0&&!state.Switched&&
            state.Remaining(sim.TickIndex)>0&&sim.TickIndex-state.Opened<sim.RallyVoteWindow?3:2;
        private bool PickRallyAction(Vector2 point)
        {
            if(ReadOnlyView||!RallyControls)return false;
            if(rallyMenu)
            {
                rallyMenu=false;
                for(int n=0;n<3;n++)if(RallyRow(n,3).Contains(point))
                {
                    placingRally=(RallyAction)(n+1);
                    minimap.ArmSignal(TacticalSignalKind.Attention);return true;
                }
                return RallyPanel.Contains(point);
            }
            if(ShownRally is not {} state)return false;
            int count=RallyActions(state);
            for(int n=0;n<count;n++)if(RallyRow(n,count).Contains(point))
            {
                SendRallyAction(n==0?RallyAction.Join:n==1?RallyAction.Busy:RallyAction.Siege,key:state.Key);
                return true;
            }
            if(state.Author==RallySeat&&RallyCancel.Contains(point))
            {SendRallyAction(RallyAction.Cancel,key:state.Key);return true;}
            return false;
        }
        private Rect RallyCancel=>new Rect(RallyPanel.x,RallyPanel.y+102*Scale,RallyPanel.width,48*Scale);
        private void DrawRallyPanel()
        {
            if(!RallyControls||ReadOnlyView)return;
            var state=ShownRally;
            if(!rallyMenu&&!state.HasValue)return;
            var box=RallyPanel;
            BattleHud.Fill(box,new Color(.02f,.06f,.105f,.96f));
            var item=state.GetValueOrDefault();
            string intent=item.Switched?"RALLY_SIEGE":item.Intent==RallyAction.Defend?"RALLY_DEFEND":
                item.Intent==RallyAction.Objective?"RALLY_RIVER":"RALLY_WAVE";
            string title=rallyMenu?Label("RALLY_TITLE"):Label(item.Gathering?"RALLY_READY":intent)+
                "  "+item.Participants+"/5   "+(item.Remaining(RallyClock)/(float)MatchMotion.TickRate).ToString("0.0");
            PickerText(new Rect(box.x,box.y,box.width,40*Scale),title,16,Scale,
                item.Gathering?BattleHud.Cyan:BattleHud.Amber,TextAnchor.MiddleCenter);
            int count=rallyMenu?3:RallyActions(item);
            for(int n=0;n<count;n++)
            {
                var cell=RallyRow(n,count);
                bool active=!rallyMenu&&((n==0?item.Accepted:n==1?item.Busy:item.Votes)&(1<<RallySeat))!=0;
                BattleHud.Fill(cell,active?new Color(.03f,.42f,.39f):new Color(.08f,.18f,.24f));
                string key=rallyMenu?(n==0?"RALLY_DEFEND":n==1?"RALLY_RIVER":"RALLY_WAVE"):
                    n==0?"RALLY_JOIN":n==1?"RALLY_BUSY":"RALLY_SIEGE";
                PickerText(cell,Label(key),14,Scale,Color.white,TextAnchor.MiddleCenter);
            }
            if(rallyMenu||item.Author==RallySeat)
                PickerText(RallyCancel,Label("RALLY_CANCEL"),15,Scale,BattleHud.Amber,TextAnchor.MiddleCenter);
        }
    }
}

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private CombatTarget lockedSiege,executeTarget,queuedExecute;
        private int? executeFinger;
        private bool executeCanceled;
        private void ResetTeamHolds()
        {
            lockedSiege=executeTarget=queuedExecute=default;
            executeFinger=null;executeCanceled=false;
        }

        // The resolver receives only a normal, explicit creep command. A wait
        // does not generate an attack command, reserve a cooldown or pan.
        private bool HeldSiegeInput(bool requested,int slot)
        {
            if(!lockedSiege.Active)return requested;
            var state=sim.ManualSiege(playerIndex,lockedSiege);
            if(!attackPointer.Active||slot!=0||aimingFinger>=0||!requested||
                state==OfflineSkirmish.SiegeHold.Canceled||pressedTarget.Mode!=AttackMode.Creep||
                pressedTarget.Id!=lockedSiege.Id)
            {
                attackPointer.Reset();attackPressed=false;lockedSiege=default;pressedTarget=default;
                return false;
            }
            return state==OfflineSkirmish.SiegeHold.Strike;
        }
        private bool StartExecute(int finger,Vector2 point)
        {
            if(!RetributionButton.Contains(point)||sim.BattleSpell(playerIndex)!=0)return false;
            // Consume concurrent taps instead of forwarding them to the
            // automatic utility button while a deliberate execute is held.
            if(executeFinger.HasValue||queuedExecute.Active)return true;
            var target=selectedTarget;
            if(!sim.PreviewExecute(playerIndex,target,out _))
            {
                if(target.Active)return false;
                target=new CombatTarget(AttackMode.Spirit);
                if(!sim.PreviewExecute(playerIndex,target,out var preview)||!preview.InRange)
                {
                    target=new CombatTarget(AttackMode.Guardian);
                    if(!sim.PreviewExecute(playerIndex,target,out preview)||!preview.InRange)return false;
                }
            }
            battleSpellPressed=false;
            executeFinger=finger;executeTarget=target;executeCanceled=false;
            return true;
        }

        private bool TrackExecute(int finger,Vector2 point,bool release,bool cancel)
        {
            if(finger!=executeFinger)return false;
            bool known=sim.PreviewExecute(playerIndex,executeTarget,out var data);
            if(cancel||!known)executeCanceled=true;
            if(release||cancel)
            {
                if(!executeCanceled&&data.InRange&&data.Cooldown==0&&
                    Vector2.Distance(point,AimScreen(data.Position))<=48*Scale)
                {
                    queuedExecute=executeTarget;battleSpellPressed=true;
                }
                executeFinger=null;executeTarget=default;
            }
            return true;
        }
        private bool CommitBattleSpell()
        {
            if(!queuedExecute.Active)return !executeFinger.HasValue&&sim.TryBattleSpell(playerIndex,selectedTarget);
            // Vision can change between the release and the next simulation tick.
            // Never re-enter automatic targeting for a lost explicit order.
            var target=queuedExecute;
            queuedExecute=default;
            return sim.PreviewExecute(playerIndex,target,out var data)&&data.InRange&&
                data.Cooldown==0&&sim.TryBattleSpell(playerIndex,target);
        }
        private void DrawExecute()
        {
            if(!executeFinger.HasValue||executeCanceled||!sim.PreviewExecute(playerIndex,executeTarget,out var data))return;
            var center=AimScreen(data.Position);var safe=BattleHud.SafeArea;
            float w=230*Scale;
            var box=new Rect(Mathf.Clamp(center.x-w*.5f,safe.x,safe.xMax-w),
                Mathf.Clamp(center.y-92*Scale,safe.y,safe.yMax-66*Scale),w,66*Scale);
            BattleHud.Fill(box,new Color(.015f,.04f,.07f,.96f));
            var bar=new Rect(box.x+6*Scale,box.y+6*Scale,w-12*Scale,11*Scale);
            BattleHud.Fill(bar,new Color(.2f,.18f,.18f));
            float max=Mathf.Max(1f,data.Maximum);
            BattleHud.Fill(new Rect(bar.x,bar.y,bar.width*data.Health/max,bar.height),data.Lethal?BattleHud.Cyan:BattleHud.Amber);
            float threshold=bar.x+bar.width*Mathf.Min(1f,data.Damage/max);
            BattleHud.Fill(new Rect(threshold-Scale,bar.y-Scale,2*Scale,bar.height+2*Scale),Color.white);
            string caption=Label("OBJECTIVE_THRESHOLD").Replace("{0}",Mathf.FloorToInt(data.Damage).ToString())
                .Replace("{1}",Mathf.CeilToInt(data.Gap).ToString());
            PickerText(new Rect(box.x,bar.yMax,w,22*Scale),caption,14,Scale,Color.white,TextAnchor.MiddleCenter);
            string info=Label(data.InRange?"EXEC_IN":"EXEC_OUT")+" · "+
                (data.Cooldown>0?(data.Cooldown/30f).ToString("0.0"):Label("EXEC_RELEASE"));
            PickerText(new Rect(box.x,bar.yMax+22*Scale,w,22*Scale),info,13,Scale,
                data.Lethal?BattleHud.Cyan:Color.white,TextAnchor.MiddleCenter);
        }

        private int selectedCamp=-1,secondCamp=-1,wardPreview=-1;
        private string mapForecast;
        private double nextForecast;
        private bool declineOpening;
        private Rect AssignmentCancel=>new Rect(BattleMinimap.Bounds(Scale,true).x,
            BattleMinimap.Bounds(Scale,true).y,42*Scale,42*Scale);

        private void ResetMapPlan()
        {
            selectedCamp=secondCamp=wardPreview=-1;mapForecast=null;nextForecast=0;
            declineOpening=false;
        }
        private void SelectCampStop(N2 point)
        {
            if(sim.Neutrals==null||!minimap.Expanded||sim.PositionRole(playerIndex)!=ArenaRole.Jungle)return;
            int pick=-1;float best=3f;
            for(int site=0;site<sim.Neutrals.CampSiteCount;site++)
            {
                float distance=N2.Distance(sim.Neutrals.CampSitePosition(site),point);
                if(distance>=best)continue;
                best=distance;pick=site;
            }
            if(pick<0)return;
            if(selectedCamp==pick){selectedCamp=secondCamp;secondCamp=-1;}
            else if(secondCamp==pick)secondCamp=-1;
            else if(selectedCamp<0)selectedCamp=pick;
            else secondCamp=pick;
            minimap.CampA=selectedCamp;minimap.CampB=secondCamp;
        }
        private string CampReturn(int site,int number)
        {
            var river=sim.Neutrals;
            uint at=river.SeenCampReturn(sim,site);
            string back=at==0?"?":at<=sim.TickIndex?Label("CAMP_CHECK"):SecondsLeft(at);
            var kind=river.CampSiteKind(site);
            uint bonus=kind==NeutralObjectives.CampKind.Purple?river.PurpleUntil(playerIndex):
                kind==NeutralObjectives.CampKind.Orange?river.OrangeUntil(playerIndex):0;
            return number+" · "+Label("CAMP_RESPAWN")+" "+back+"  ·  "+Label("CAMP_BUFF")+" "+SecondsLeft(bonus);
        }
        private string SecondsLeft(uint at)=>((at>sim.TickIndex?at-sim.TickIndex:0)/(float)MatchMotion.TickRate).ToString("0.0");
        private string WalkingTime(N2 from,N2 to,float stop=0)
        {
            int steps=sim.EstimateWalk(from,to,stop);
            return steps<0?Label("WALK_UNKNOWN"):Label("WALK_TIME").Replace("{0}",(steps/(float)MatchMotion.TickRate).ToString("0.0"));
        }
        private string CampPlan()
        {
            string text=CampReturn(selectedCamp,1);
            var river=sim.Neutrals;
            var a=river.CampSitePosition(selectedCamp);
            var b=secondCamp>=0?river.CampSitePosition(secondCamp):a;
            if(secondCamp>=0)text+="\n"+CampReturn(secondCamp,2);
            var exit=river.NextSpiritPosition(sim.TickIndex,river.RiverTactics?.approach_notice_sec??0f)??river.SpiritBasinCenter;
            int first=sim.EstimateWalk(sim.PlayerAt(playerIndex).Hero.Position,a);
            int next=sim.EstimateWalk(a,b);
            int end=sim.EstimateWalk(b,exit,1f);
            var estimate=first<0||next<0||end<0?Label("WALK_UNKNOWN"):
                Label("WALK_TIME").Replace("{0}",((first+next+end)/(float)MatchMotion.TickRate).ToString("0.0"));
            int ready=Mathf.CeilToInt(sim.TickIndex/(float)MatchMotion.TickRate+sim.SpellCooldownSeconds(playerIndex));
            return text+"\n"+estimate+"\n"+Label("CAMP_READY_AT").Replace("{0}",(ready/60)+":"+(ready%60).ToString("00"));
        }

        private string ForecastAt(N2 point)
        {
            var self=sim.PlayerAt(playerIndex).Hero;
            var river=sim.Neutrals;
            var pit=river?.NextSpiritPosition(sim.TickIndex,river.RiverTactics?.approach_notice_sec??0f);
            if(river?.Spirit is {Alive:true} monster&&sim.CanSeePoint(sim.LocalTeam,monster.Position,monster.Radius))pit=monster.Position;
            bool late=sim.Guardian!=null&&N2.Distance(point,sim.Guardian.Position)<=3.5f;
            if(late||pit.HasValue&&N2.Distance(point,pit.Value)<=3.5f)
            {
                var site=late?sim.Guardian.Position:pit.Value;
                string eta=WalkingTime(self.Position,site,late?sim.Guardian.Radius+self.Spec.BodyRadius+.2f:1f);
                return eta+"\n"+Label("WAVE_NEXT").Replace("{0}",SecondsLeft(lanes.NextWaveAfter(sim.TickIndex)));
            }
            for(int i=0;i<lanes.Objectives.BuildingCount;i++)
            {
                var b=lanes.Objectives.BuildingAt(i);
                if(N2.Distance(point,b.Position)>3f||!sim.KnowsBuilding(i))continue;
                if(sim.WardReady(i))
                {
                    wardPreview=i;var detail=lanes.WardStats;
                    return Label("WARD_TITLE")+" · "+detail.Reach.ToString("0.0")+"\n"+
                        Label("WARD_HIT").Replace("{0}",detail.Push.ToString("0.0"))
                            .Replace("{1}",Mathf.RoundToInt(detail.Wave*100).ToString())
                            .Replace("{2}",Mathf.RoundToInt(detail.Lord*100).ToString());
                }
                var repair=sim.RepairForecast(i);
                if(repair.Ticks>0)return Label("CORE_REPAIR").Replace("{0}",(repair.Ticks/30f).ToString("0.0"))
                    .Replace("{1}",Mathf.CeilToInt(repair.Amount).ToString());
            }
            int route=minimap.ReviewLane(point);
            if(route<0)return null;
            var wave=lanes.ForecastWave(sim.LocalTeam,route,point,sim.TickIndex);
            if(wave.Spawn==0)return null;
            return Label("WAVE_NEXT").Replace("{0}",SecondsLeft(wave.Spawn))+"\n"+
                Label(wave.Size==4?"WAVE_FOUR":wave.Super?"WAVE_SUPER":"WAVE_THREE")+"\n"+
                Label("WAVE_ARRIVE").Replace("{0}",SecondsLeft(wave.Arrival));
        }
        private void DrawForecast(string text)
        {
            var box=RallyPanel;box.height=126*Scale;box.width=322*Scale;
            BattleHud.Fill(box,new Color(.015f,.045f,.075f,.96f));
            PickerText(box,text,15,Scale,Color.white,TextAnchor.MiddleCenter);
        }
        private bool ChooseMarch(Vector2 point)
        {
            if(ReadOnlyView||!minimap.Expanded||rallyMenu||sim.LocalRally.HasValue)return false;
            if(!declineOpening&&sim.FirstAssignment().HasValue&&AssignmentCancel.Contains(point))
            {declineOpening=true;minimap.OpeningPoint=null;return true;}
            if(sim.Guardian==null||!sim.Guardian.ShowMarch(sim))return false;
            for(int n=0;n<3;n++)if(RallyRow(n,3).Contains(point))
                return sim.Guardian.Indicate(sim,playerIndex,n);
            return false;
        }
        private void DrawMarch()
        {
            var guardian=sim.Guardian;int route=guardian.Reward(sim.LocalTeam).Route;
            var box=RallyPanel;
            BattleHud.Fill(box,new Color(.02f,.06f,.105f,.96f));
            PickerText(new Rect(box.x,box.y,box.width,40*Scale),
                PositionLabel(LaneCombat.LaneRole(route))+" · "+MarchClock(guardian.FirstMarch)+" / "+MarchClock(guardian.SecondMarch),
                14,Scale,BattleHud.Amber,TextAnchor.MiddleCenter);
            for(int n=0;n<3;n++)
            {
                var cell=RallyRow(n,3);
                BattleHud.Fill(cell,guardian.Indicated(sim,playerIndex)==n?new Color(.03f,.42f,.39f):new Color(.08f,.18f,.24f));
                int count=0;
                for(int seat=0;seat<sim.PlayerCount;seat++)if(guardian.Indicated(sim,seat)==n)count++;
                string text=n==route?Label("LORD_LEAD"):PositionLabel(LaneCombat.LaneRole(n));
                PickerText(cell,text+"\n"+count,13,Scale,Color.white,TextAnchor.MiddleCenter);
            }
            PickerText(RallyCancel,Label("LORD_PRESS"),14,Scale,Color.white,TextAnchor.MiddleCenter);
        }
        private static string MarchClock(uint tick)=>(tick/1800)+":"+((tick/30)%60).ToString("00");
        private void DrawTeamHints()
        {
            if(ReadOnlyView||sim.Training!=null||sim.Expedition!=null)return;
            DrawExecute();
            var me=sim.PlayerAt(playerIndex);
            if(me.LastShot>0||sim.RecentAlliedHeroCombat(sim.LocalTeam,playerIndex))declineOpening=true;
            minimap.OpeningPoint=declineOpening?null:sim.FirstAssignment();
            if(minimap.Expanded&&minimap.OpeningPoint.HasValue)
                BattleHud.Dial(AssignmentCancel,"×",BattleHud.Amber,false);
            if(rallyMenu||sim.LocalRally.HasValue)return;
            bool holding=minimap.Holding&&minimap.Focus.HasValue;
            if(!holding&&wardPreview>=0){wardPreview=-1;minimap.WardIndex=-1;}
            if(holding)
            {
                if(Time.unscaledTimeAsDouble>=nextForecast)
                {
                    nextForecast=Time.unscaledTimeAsDouble+.25;
                    wardPreview=-1;mapForecast=ForecastAt(minimap.Focus.Value);
                    minimap.WardIndex=wardPreview;
                }
                if(wardPreview>=0&&!sim.WardReady(wardPreview))mapForecast=null;
                if(!string.IsNullOrEmpty(mapForecast)){DrawForecast(mapForecast);return;}
            }
            else{mapForecast=null;nextForecast=0;}
            if(sim.FinalMinute)
            {
                int? lead=sim.KnownCoreLead();
                string status=lead.HasValue?Label(lead>0?"CORE_LEAD":lead<0?"CORE_BEHIND":"CORE_EQUAL")+"\n":"";
                DrawForecast(status+MarchClock(sim.MatchTicksLeft)+" · "+Label("CORE_TIMEOUT"));return;
            }
            if(minimap.Expanded&&sim.Guardian!=null&&sim.Guardian.ShowMarch(sim)){DrawMarch();return;}
            if(sim.Neutrals?.RecentSplitAward(sim) is {} award&&
                sim.PositionRole(award.Holder) is ArenaRole owner&&sim.PositionRole(award.Recipient) is ArenaRole primary)
            {
                DrawForecast(Label("CAMP_BUFF")+" · "+PositionLabel(owner)+"\n"+
                    Label("CAMP_MAIN_REWARD")+" · "+PositionLabel(primary));return;
            }
            if(selectedTarget.Mode==AttackMode.Camp&&sim.Neutrals.LastVisibleBuffMember(sim,selectedTarget.Id))
            {
                var config=sim.Neutrals.RetributionRules;
                string hint=Label(sim.Neutrals.KindAt(selectedTarget.Id)==NeutralObjectives.CampKind.Purple?"CAMP_PURPLE":"CAMP_ORANGE");
                DrawForecast(Label("CAMP_OWNER").Replace("{0}",config.buff_duration_sec.ToString("0"))+"\n"+hint);return;
            }
            if(minimap.Expanded&&selectedCamp>=0)DrawForecast(CampPlan());
        }
    }
}
