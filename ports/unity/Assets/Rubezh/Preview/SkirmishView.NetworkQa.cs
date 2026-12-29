using System;
using System.Collections.Generic;
using Rubezh.Simulation;
using UnityEngine;
using N2=System.Numerics.Vector2;

namespace Rubezh.Preview
{
    // Private QA entry point for the actual Unity scene. This branch does
    // not construct OfflineSkirmish or any authoritative opponent state.
    // The usual Android lobby/offline mode is unchanged.
    public sealed partial class SkirmishView
    {
        private MapQaClientSession projectedQa;
        private readonly MapSnapshotPlayback projectedPlayback=new MapSnapshotPlayback();
        private bool projectedAwaitRelease,projectedDown;
        private int projectedGeneration=-1,projectedStick=-1,projectedAimPointer=-1,projectedAimSkill;
        private Vector2 projectedAimOrigin,projectedAimTouch;
        private SkillUpgradeState projectedUpgrades;
        private CombatTarget ProjectedRecipient(MapSnapshot frame,MapEntityView own,OfflineSkirmish.KitSkill skill,
            N2 aim,CombatTarget choice)
        {
            if(skill==null)return default;
            if(skill.kind!="target")return aim==N2.Zero&&OfflineSkirmish.UsesTapLock(skill)?choice:default;
            var direction=aim.LengthSquared()>.000001f?N2.Normalize(aim):N2.Zero;
            CombatTarget pick=default;
            float best=float.NegativeInfinity;
            foreach(var e in frame.Entities)
            {
                if(e.Team==frame.Team||e.Health<=0)continue;
                var c=EntitySelection(e);
                if(!c.Active||choice.Active&&(c.Mode!=choice.Mode||c.Id!=choice.Id))continue;
                int mask=c.Mode==AttackMode.Hero?1:c.Mode==AttackMode.Creep?2:c.Mode==AttackMode.Structure?8:4;
                if((skill.map_target_mask&mask)==0)continue;
                int priority=mask==1?4:mask==2?2:mask==8?0:c.Mode==AttackMode.Camp?1:3;
                float score=OfflineSkirmish.AimScore(e.Position-own.Position,skill.range+(mask==1?0:e.Radius),direction,priority,choice.Active);
                if(score<=best)continue;
                best=score;pick=c;
            }
            return pick;
        }
        private Vector2 projectedTouch,projectedDirection;
        private float projectedAt;
        private readonly Dictionary<(MapEntityKind,int),GameObject> projectedActors=new Dictionary<(MapEntityKind,int),GameObject>();
        private readonly List<(MapEntityKind,int)> projectedRemove=new List<(MapEntityKind,int)>();
        private readonly HashSet<(MapEntityKind,int)> projectedSeen=new HashSet<(MapEntityKind,int)>();
        private readonly Dictionary<int,uint> projectedAttacks=new Dictionary<int,uint>();

        [Serializable] private sealed class PublicShores
        {
            public BattleMinimap.Point[] river_sites=Array.Empty<BattleMinimap.Point>();
        }

        private bool TryStartProjectedQa()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            // Explicit QA environment only. The token must be supplied by
            // the private organizer, never embedded in the build or logs.
            string portText=Environment.GetEnvironmentVariable("RUBEZH_QA_NETWORK_PORT");
            if(string.IsNullOrEmpty(portText))return false;
            if(!int.TryParse(portText,out int port))throw new InvalidOperationException("Invalid private QA port.");
            string token=Environment.GetEnvironmentVariable("RUBEZH_QA_NETWORK_TOKEN");
            string pinText=Environment.GetEnvironmentVariable("RUBEZH_QA_NETWORK_PIN");
            byte[] pin=null;
            if(!string.IsNullOrEmpty(pinText))
            {
                if(pinText.Length!=64)throw new InvalidOperationException("Invalid QA certificate pin.");
                pin=new byte[32];for(int i=0;i<32;i++)pin[i]=Convert.ToByte(pinText.Substring(i*2,2),16);
            }
            var map=JsonUtility.FromJson<Map>(mapJson.text);
            lightGroves=map.brushes;
            var creep=JsonUtility.FromJson<LaneCombat.CreepData>(creepJson.text);
            arenaCamera=map.camera??new CameraConfig();
            N2? spring=null,grotto=null;
            if(map.routes?.Length==3)
            {
                var sites=JsonUtility.FromJson<PublicShores>(neutralView.neutralLayout.text).river_sites;
                if(sites?.Length==2)spring=new N2(sites[0].x+sites[1].x,sites[0].y+sites[1].y)*.5f;
                grotto=new N2(map.strazh.pos[0],map.strazh.pos[1]);
            }
            minimap=new BattleMinimap(new N2(map.half_width,map.half_length),creep.lanes,minimapJson.text,map.routes,arenaCamera,
                new[]{PositionLabel(ArenaRole.Exp),PositionLabel(ArenaRole.Mid),PositionLabel(ArenaRole.Gold)},
                spring,grotto);
            EndLobbyPreview();guardianModel.SetActive(false);combatAudio?.BeginProjected();skillPaint=new MaterialPropertyBlock();
            string rallyProfile=Environment.GetEnvironmentVariable("RUBEZH_QA_NETWORK_RALLIES");
            if(!string.IsNullOrEmpty(rallyProfile)&&rallyProfile!="6/6")
                throw new InvalidOperationException("Unsupported private QA rally profile.");
            projectedQa=new MapQaClientSession(port,token,pin,rallies:rallyProfile=="6/6");environmentAudio?.Begin(map);
            Debug.Log("RUBEZH_NETWORK_QA_CLIENT_READY (private loopback, projected state only)");
            return true;
#else
            return false;
#endif
        }

        private void DisposeProjectedQa()
        {
            projectedQa?.Dispose();projectedQa=null;
            if(projectedActors.Count>0)ClearProjectedActors();
        }
        private void ClearProjectedActors()
        {
            ResetCombatTouch();
            ResetJadeSpires();
            foreach(var obj in projectedActors.Values){if(obj!=null){obj.SetActive(false);Destroy(obj);}}
            projectedActors.Clear();projectedAttacks.Clear();projectedPlayback.Reset();projectedSeen.Clear();
            if(guardianModel!=null)guardianModel.SetActive(false);
        }

        private void UpdateProjectedQa()
        {
            if(!projectedQa.Connected)
            {
                projectedAwaitRelease=true;
                if(projectedPlayback.Current!=null)ClearProjectedActors();
                else ResetCombatTouch();
                return;
            }
            if(projectedQa.TakeSnapshot(out var packet,out int generation))
            {
                if(projectedGeneration!=generation){ClearProjectedActors();projectedGeneration=generation;projectedAwaitRelease=true;}
                if(projectedPlayback.Accept(packet,projectedQa.Rallies))
                {
                    projectedAt=Time.unscaledTime;
                    ProjectedActors(projectedPlayback.Current);
                    foreach(var effect in projectedPlayback.NewEffects)
                    {
                        var e=effect.Cue;
                        if(e.Kind==OfflineSkirmish.SkillVisualKind.Cast&&e.HasOrigin&&e.Owner>=0&&e.Slot>=1&&e.Slot<=3&&
                            projectedActors.TryGetValue((MapEntityKind.Hero,e.Owner),out var root))
                        {
                            var entity=Array.Find(projectedPlayback.Current.Entities,h=>h.Kind==MapEntityKind.Hero&&h.Id==e.Owner);
                            string[] clips=OriginalSkillClips(MapMatchWire.HeroId((MapHeroKind)entity.Variant));
                            var anim=root.GetComponentInChildren<Animation>();
                            if(anim!=null&&clips.Length>=e.Slot&&anim.GetClip(clips[e.Slot-1])!=null)anim.Play(clips[e.Slot-1]);
                            var listener=Array.Find(projectedPlayback.Current.Entities,h=>h.Kind==MapEntityKind.Hero&&h.Id==projectedPlayback.Current.Seat);
                            if(e.Kind==OfflineSkirmish.SkillVisualKind.Cast&&listener.Kind==MapEntityKind.Hero&&N2.DistanceSquared(listener.Position,e.Origin)<=17f*17f)
                                combatAudio?.PlayProjectedCue(MapMatchWire.HeroId((MapHeroKind)entity.Variant)+"_skill_"+e.Slot);
                        }
                    }
                }
            }
            var frame=projectedPlayback.Current;if(frame==null)return;
            if(projectedAwaitRelease)
            {
                if(Input.touchCount>0||Input.GetMouseButton(0)||Input.anyKey)return;
                ResetCombatTouch();projectedAwaitRelease=false;
            }
            if(frame.Ended){ResetCombatTouch();environmentAudio?.End();return;}
            var own=Array.Find(frame.Entities,e=>e.Kind==MapEntityKind.Hero&&e.Id==frame.Seat);
            bool alive=own.Kind==MapEntityKind.Hero&&(own.Flags&1)!=0;
            var flags=(OfflineSkirmish.KitVisualStatus)(own.Flags>>2);
            bool Rejected(int slot,bool target=true)
            {
                bool control=(flags&(OfflineSkirmish.KitVisualStatus.Stun|OfflineSkirmish.KitVisualStatus.Taunt))!=0;
                if(alive&&!control&&(flags&OfflineSkirmish.KitVisualStatus.Root)!=0)
                {
                    string id=MapMatchWire.HeroId((MapHeroKind)own.Variant);
                    control=Array.Find(heroKits,h=>h.id==id)?.skills[slot-1]?.kind=="dash";
                }
                return ShowRefusal(slot,ArenaPresentation.Refusal(alive,control,frame.SkillUnlocked(slot),
                    frame.SkillCooldowns[slot-1],frame.CanFund(slot),target));
            }
            // Clear held combat input on death once. Repeating this every
            // frame would erase a fallen player's ordinary warning ping.
            if(!alive&&!projectedDown)ResetCombatTouch();
            projectedDown=!alive;
            if(selectedTarget.Active&&!ProjectedLock(frame,selectedTarget,out _,out _))ClearInvisibleLock();
            if(frame.RallyProfile)
            {
                if(frame.Rally.HasValue&&(rallyMenu||placingRally!=RallyAction.None))
                {minimap.ArmSignal(TacticalSignalKind.None);ResetRallyGesture();}
                TrackRallyPress(!alive);
            }
            bool attackSeen=false;
            int releasedSlot=0;
            N2 releasedDrag=N2.Zero;
            SampleQaFrame();ApplyMobileQualityFallback();
            Vector2 direction=new Vector2((Input.GetKey(KeyCode.D)?1:0)-(Input.GetKey(KeyCode.A)?1:0),
                (Input.GetKey(KeyCode.W)?1:0)-(Input.GetKey(KeyCode.S)?1:0));
            bool fire=Input.GetKey(KeyCode.Space),seenStick=false,mapSeen=false,aimSeen=false;
            var bounds=BattleMinimap.Bounds(Scale,minimap.Expanded);
            void QuickCast(byte slot)
            {
                if(projectedAimPointer>=0||releasedSlot!=0||Rejected(slot))return;
                skillBuffer.Cancel();gestureTarget=selectedTarget;
                releasedSlot=slot;releasedDrag=N2.Zero;
            }
            if(Input.GetKeyDown(KeyCode.Q))QuickCast(1);
            if(Input.GetKeyDown(KeyCode.E))QuickCast(2);
            if(Input.GetKeyDown(KeyCode.R))QuickCast(3);
            bool requestRecall=Input.GetKeyDown(KeyCode.B);
            void QueueUtility(MapCommandAction action, uint ready)
            {
                if (alive && ready != uint.MaxValue && frame.Tick >= ready)
                    projectedQa.Queue(action:action,recipient:action==MapCommandAction.BattleSpell &&
                        frame.BattleSpell==0 ? selectedTarget : default);
            }
            bool UtilityAt(Vector2 point)
            {
                if (frame.BattleSpell >= 0 && RetributionButton.Contains(point))
                    QueueUtility(MapCommandAction.BattleSpell, frame.SpellReady);
                else if (frame.RegenReady != uint.MaxValue && Fight.Recovery.Contains(point.x,point.y))
                    QueueUtility(MapCommandAction.Regenerate, frame.RegenReady);
                else if (frame.VeilReady != uint.MaxValue && Fight.Cloak.Contains(point.x,point.y))
                    QueueUtility(MapCommandAction.Cloak, frame.VeilReady);
                else return false;
                return true;
            }
            if (Input.GetKeyDown(KeyCode.T) && frame.BattleSpell >= 0)
                QueueUtility(MapCommandAction.BattleSpell, frame.SpellReady);
            if (Input.GetKeyDown(KeyCode.G)) QueueUtility(MapCommandAction.Regenerate, frame.RegenReady);
            if (Input.GetKeyDown(KeyCode.V)) QueueUtility(MapCommandAction.Cloak, frame.VeilReady);
            if (Input.touchCount == 0 && Input.GetMouseButtonDown(0))
                UtilityAt(new Vector2(Input.mousePosition.x,Screen.height-Input.mousePosition.y));
            if(Input.GetKeyDown(KeyCode.F))minimap.FollowHero();
            if(frame.CanShop)
                for(int item=1;item<=9;item++)
                    if(Input.GetKeyDown((KeyCode)((int)KeyCode.Alpha0+item)))
                        projectedQa.Queue(action:MapCommandAction.Buy,arg:item);
            if(frame.UpgradeLevel>0)
            {
                if(Input.GetKeyDown(KeyCode.Z))projectedQa.Queue(action:MapCommandAction.Upgrade,arg:frame.UpgradeLevel,value:1);
                if(Input.GetKeyDown(KeyCode.X))projectedQa.Queue(action:MapCommandAction.Upgrade,arg:frame.UpgradeLevel,value:2);
            }
            int contacts=CollectTouches(projectedAimPointer);
            for(int i=0;i<contacts;i++)
            {
                var touch=orderedTouches[i];var gui=new Vector2(touch.position.x,Screen.height-touch.position.y);
                bool released=touch.phase==TouchPhase.Ended||touch.phase==TouchPhase.Canceled;
                if(touch.phase==TouchPhase.Began&&projectedAimPointer>=0&&Fight.CancelAt(gui.x,gui.y))
                {
                    projectedAimPointer=-1;skillBuffer.Cancel();bufferedRecipient=default;
                    continue;
                }
                if(attackPointer.Owns(touch.fingerId))
                {
                    if(released)attackPointer.End(touch.fingerId);
                    else {DragAttack(gui,frame);fire=attackSeen=true;}
                    continue;
                }
                if(minimap.Owns(touch.fingerId))
                {
                    mapSeen=true;
                    if(released)minimap.End(touch.fingerId,gui,bounds,Scale,0,touch.phase==TouchPhase.Canceled);
                    else if(touch.phase==TouchPhase.Moved)minimap.Move(touch.fingerId,gui,bounds,Scale);
                    continue;
                }
                if(touch.fingerId==projectedAimPointer)
                {
                    projectedAimTouch=touch.position;
                    aimSeen=!released;
                    if(released)
                    {
                        if(touch.phase==TouchPhase.Ended&&!Fight.CancelAt(gui.x,gui.y))
                        {
                            releasedSlot=projectedAimSkill;
                            releasedDrag=AimVector(touch.position-projectedAimOrigin,projectedAimOrigin);
                        }
                        projectedAimPointer=-1;
                    }
                    continue;
                }
                if(touch.fingerId==projectedStick)
                {
                    seenStick=!released;
                    if(released)projectedStick=-1;
                    else direction=BattleHud.StickInput(touch.position-projectedTouch,ref thumbEngaged);
                    continue;
                }
                if(touch.phase==TouchPhase.Began)
                {
                    if(frame.UpgradeLevel>0&&EconomyOverlay.UpgradePanel(Scale).Contains(gui))continue;
                    if(frame.RallyProfile&&PickRallyAction(gui))continue;
                    if(bounds.Contains(gui)){mapSeen=minimap.Begin(touch.fingerId,gui,bounds,0)||mapSeen;continue;}
                    if(CameraReturnButton.Contains(gui)){minimap.FollowHero();continue;}
                    if(MapExpandButton.Contains(gui))
                    {
                        if(minimap.ToggleExpanded())bounds=BattleMinimap.Bounds(Scale,minimap.Expanded);
                        continue;
                    }
                    bool mapControl=false;
                    for(int kind=1;kind<=3;kind++)if(MapSignalButton((TacticalSignalKind)kind).Contains(gui))
                    {
                        if(minimap.ArmSignal((TacticalSignalKind)kind)&&frame.RallyProfile)
                            BeginSignalHold(touch.fingerId,(TacticalSignalKind)kind);
                        mapControl=true;break;
                    }
                    if(mapControl)continue;
                    int slot=SkillButtonAt(gui);
                    if(slot>0)
                    {
                        // All skills can be cancelled before release, including a self cast.
                        if(projectedAimPointer<0&&releasedSlot==0&&!Rejected(slot))
                        {
                            skillBuffer.Cancel();
                            gestureTarget=selectedTarget;
                            projectedAimPointer=touch.fingerId;projectedAimSkill=slot;projectedAimOrigin=projectedAimTouch=touch.position;aimSeen=true;aimStarted=Time.unscaledTime;
                        }
                        continue;
                    }
                    if(RecallButton.Contains(gui)){requestRecall=true;continue;}
                    if(UtilityAt(gui))continue;
                    if(alive&&StartAttack(touch.fingerId,gui)){fire=attackSeen=true;continue;}
                    if(alive&&projectedStick<0&&Fight.Move.Contains(gui.x,gui.y))
                    {thumbEngaged=false;projectedStick=touch.fingerId;projectedTouch=touch.position;seenStick=true;continue;}
                    if(alive)SelectVisibleUnit(gui,frame);
                }
            }
            if(projectedStick>=0&&!seenStick)projectedStick=-1;
            if(minimap.Pointer.HasValue&&!mapSeen)minimap.End(minimap.Pointer.Value,Vector2.zero,bounds,Scale,0,true);
            if(projectedAimPointer>=0&&!aimSeen)projectedAimPointer=-1;
            if(minimap.ConsumeSignal() is {} ping)
            {
                if(frame.RallyProfile&&placingRally!=RallyAction.None)
                {
                    SendRallyAction(placingRally,point:ping.Point);
                    placingRally=RallyAction.None;
                }
                else projectedQa.Queue(action:MapCommandAction.Signal,arg:(int)ping.Kind,point:ping.Point);
            }
            projectedDirection=Vector2.ClampMagnitude(direction,1f);
            var movement=alive?new N2(projectedDirection.x,projectedDirection.y):N2.Zero;
            if(!attackSeen)attackPointer.Reset();
            projectedQa.SetMotion(movement,fire&&alive,attackSeen?pressedTarget:selectedTarget);
            if(requestRecall)projectedQa.Queue(recall:true);
            // Read the stick after processing both touches, regardless of finger order.
            if(releasedSlot>0)
            {
                bool directional=(frame.AimMask&(1<<(releasedSlot-1)))!=0;
                string id=MapMatchWire.HeroId((MapHeroKind)own.Variant);
                var kit=Array.Find(heroKits,h=>h.id==id);
                var skill=kit?.skills[releasedSlot-1];
                bool roll=skill!=null&&skill.kind=="dash"&&skill.damage<=0f;
                var aim=ArenaPresentation.ReleasedAim(directional,releasedDrag,roll,movement);
                var pick=ProjectedRecipient(frame,own,skill,aim??N2.Zero,gestureTarget);
                if(!Rejected(releasedSlot,skill!=null&&(skill.kind!="target"||pick.Active))&&
                    skillBuffer.Begin(releasedSlot,aim,frame.Tick,Time.unscaledTimeAsDouble,frame.SkillCooldowns[releasedSlot-1]))
                    bufferedRecipient=pick;
            }
            // The projected and offline modes are mutually exclusive. Wait for
            // the authoritative cooldown instead of spending the gesture early.
            if(skillBuffer.Slot!=0)
            {
                float remaining=frame.SkillCooldowns[skillBuffer.Slot-1];
                bool cancel=requestRecall||Rejected(skillBuffer.Slot);
                uint origin=skillBuffer.OriginTick;
                long started=skillBuffer.OriginClock;
                int ready=skillBuffer.Poll(frame.Tick,Time.unscaledTimeAsDouble,remaining,false,cancel,out var pointAim);
                if(ready!=0&&!projectedQa.QueuePrepared((byte)ready,pointAim,bufferedRecipient,origin,started))
                    ShowRefusal(ready,"FIELD_EXPIRED");
            }
            if(direction.sqrMagnitude>.001f)minimap.FollowOnMovement();
            // The latest packet determines membership; interpolation can only
            // operate on entities present in both filtered snapshots.
            float fraction=Mathf.Clamp01((Time.unscaledTime-projectedAt)*15f);
            foreach(var e in frame.Entities)
            {
                if(!projectedActors.TryGetValue((e.Kind,e.Id),out var obj))continue;
                if(projectedPlayback.TryPosition(e.Kind,e.Id,fraction,out var p))
                    obj.transform.position=new Vector3(p.X,obj.transform.position.y,p.Y);
            }
            if(own.Kind!=MapEntityKind.Hero)return;
            N2? ally=null;
            if((own.Flags&1)==0)
                foreach(var e in frame.Entities)
                    if(e.Kind==MapEntityKind.Hero&&e.Team==frame.Team&&(e.Flags&1)!=0){ally=e.Position;break;}
            var follow=projectedPlayback.TryPosition(own.Kind,own.Id,fraction,out var displayed)?displayed:own.Position;
            N2? aimEnd=null;
            if(projectedAimPointer>=0&&!Fight.CancelAt(projectedAimTouch.x,Screen.height-projectedAimTouch.y))
            {
                var aim=AimVector(projectedAimTouch-projectedAimOrigin,projectedAimOrigin);
                string id=MapMatchWire.HeroId((MapHeroKind)own.Variant);
                var skill=Array.Find(heroKits,h=>h.id==id)?.skills[projectedAimSkill-1];
                if(skill!=null&&aim.LengthSquared()>.000001f&&OfflineSkirmish.UsesTapLock(skill))
                {
                    aimEnd=own.Position+(skill.kind=="projectile"?N2.Normalize(aim):aim)*skill.range;
                    minimap.Viewport=AimBounds;
                }
            }
            var focus=minimap.ResolveFocus(follow,(own.Flags&1)!=0,ally,aimEnd,Time.unscaledDeltaTime);
            environmentAudio?.Follow(own.Position);
            PositionBattleCamera(focus);
        }

        private void ProjectedActors(MapSnapshot frame)
        {
            projectedSeen.Clear();bool lord=false;
            foreach(var e in frame.Entities)
            {
                if(e.Kind==MapEntityKind.Building)
                {
                    if(e.Id>=0&&e.Id<structureMarkers.Length)
                    {
                        structureMarkers[e.Id].SetActive((e.Flags&1)!=0);
                        PresentJadeSpire(e,frame.Tick);
                    }
                    continue;
                }
                if(e.Kind==MapEntityKind.Lord)
                {
                    lord=true;guardianModel.transform.SetPositionAndRotation(new Vector3(e.Position.X,guardianModel.transform.position.y,e.Position.Y),
                        Quaternion.LookRotation(new Vector3(Mathf.Cos(e.Facing),0,Mathf.Sin(e.Facing))));
                    continue;
                }
                if(e.Kind==MapEntityKind.Hero&&(e.Flags&1)==0)continue;
                var key=(e.Kind,e.Id);projectedSeen.Add(key);
                if(!projectedActors.TryGetValue(key,out var obj))
                {
                    obj=CreateProjectedActor(e);if(obj==null)continue;projectedActors.Add(key,obj);
                    obj.SetActive(true);
                }
                if(e.Kind==MapEntityKind.Barrier){PlaceMapBarrierActor(obj,e.Position,e.Radius);continue;}
                var prior=obj.transform.position;
                float floor=e.Kind==MapEntityKind.Camp||e.Kind==MapEntityKind.Turtle
                    ?NeutralObjectiveView.CreatureFloor:.02f;
                var p=new Vector3(e.Position.X,e.Kind==MapEntityKind.Projectile?.9f:e.Kind==MapEntityKind.Zone?.04f:floor,e.Position.Y);
                obj.transform.SetPositionAndRotation(p,Quaternion.LookRotation(new Vector3(Mathf.Cos(e.Facing),0,Mathf.Sin(e.Facing))));
                if(e.Kind==MapEntityKind.Zone)
                {
                    obj.transform.localScale=new Vector3(e.Radius*2,1,e.Radius*2);
                    PaintSkill(obj,-1,e.Team!=frame.Team,SkillFieldRingLayout.Opacity((e.Flags&2)!=0));
                }
                if(e.Kind==MapEntityKind.Projectile)PaintSkill(obj,-1,e.Team!=frame.Team);
                if(e.Kind==MapEntityKind.Camp||e.Kind==MapEntityKind.Turtle)
                {
                    var phase=(NeutralObjectives.CampPhase)e.Flags;
                    var animation=obj.GetComponentInChildren<Animation>();
                    NeutralObjectiveView.ConfirmCreaturePose(animation,phase,animation!=null&&animation.IsPlaying("attack")?
                        NeutralObjectives.CampPhase.Windup:NeutralObjectives.CampPhase.Guard,.62f);
                }
                if(e.Kind==MapEntityKind.Minion)
                {
                    var anim=obj.GetComponentInChildren<Animation>();
                    if(anim!=null&&!anim.IsPlaying("attack"))
                    {
                        string clip=(p-prior).sqrMagnitude>.0001f?"run":"idle";
                        if(anim.GetClip(clip)!=null&&!anim.IsPlaying(clip))anim.CrossFade(clip,.1f);
                    }
                }
                if(e.Kind==MapEntityKind.Hero)
                {
                    if(e.Id==frame.Seat && obj.TryGetComponent<HeroChoreography>(out var rig))
                        rig.SetRecall(e.Health>0?ArenaPresentation.RecallPhase(frame.Tick,frame.RecallEnd,frame.RecallDuration):-1f);
                    var anim=obj.GetComponentInChildren<Animation>();
                    if(anim!=null)
                    {
                        projectedAttacks.TryGetValue(e.Id,out uint last);
                        if(e.AttackAt>last&&anim.GetClip("attack")!=null)
                        {
                            anim.Play("attack");projectedAttacks[e.Id]=e.AttackAt;
                            var listener=Array.Find(frame.Entities,h=>h.Kind==MapEntityKind.Hero&&h.Id==frame.Seat);
                            if(listener.Kind==MapEntityKind.Hero&&N2.DistanceSquared(listener.Position,e.Position)<=17f*17f)combatAudio?.PlayProjectedCue("attack");
                        }
                        else if(!anim.IsPlaying("attack")&&!anim.IsPlaying("hit"))
                        {
                            bool casting=false;
                            foreach(string cast in OriginalSkillClips(MapMatchWire.HeroId((MapHeroKind)e.Variant)))if(anim.IsPlaying(cast))casting=true;
                            string clip=(p-prior).sqrMagnitude>.0001f?"run":"idle";
                            if(!casting&&anim.GetClip(clip)!=null&&!anim.IsPlaying(clip))anim.CrossFade(clip,.1f);
                        }
                    }
                }
            }
            guardianModel.SetActive(lord);
            projectedRemove.Clear();
            foreach(var node in projectedActors)if(!projectedSeen.Contains(node.Key))
            {node.Value.SetActive(false);Destroy(node.Value);projectedRemove.Add(node.Key);}
            foreach(var key in projectedRemove){projectedActors.Remove(key);if(key.Item1==MapEntityKind.Hero)projectedAttacks.Remove(key.Item2);}
        }

        private GameObject CreateProjectedActor(MapEntityView e)
        {
            GameObject prefab=null;
            float heroScale=HeroArtScale;
            if(e.Kind==MapEntityKind.Hero)
            {
                string id=MapMatchWire.HeroId((MapHeroKind)e.Variant);
                int slot=Array.FindIndex(heroKits,h=>h.id==id);
                if(slot<0)return null;prefab=avatars[slot];
                heroScale=MatchArtScale(id);
            }
            else if(e.Kind==MapEntityKind.Minion)prefab=e.Variant==(int)LaneCombat.CreepKind.Lord&&lordPrefabs!=null&&lordPrefabs.Length==2?
                lordPrefabs[e.Team]:creepPrefabs[e.Team];
            else if(e.Kind==MapEntityKind.Camp)prefab=neutralView.PrefabForCamp((NeutralObjectives.CampKind)e.Variant);
            else if(e.Kind==MapEntityKind.Turtle)return neutralView.CreateProjectedSpirit();
            else if(e.Kind==MapEntityKind.Barrier)return CreateMapBarrierActor();
            else if(e.Kind==MapEntityKind.Zone)prefab=fieldMarker;
            else if(e.Kind==MapEntityKind.Projectile)prefab=boltOrb;
            if(prefab==null)return null;
            var obj=Instantiate(prefab,transform);
            if(e.Kind==MapEntityKind.Hero)
            {
                obj.transform.localScale*=heroScale;
                var anim=obj.GetComponentInChildren<Animation>();
                CullOffscreenAnimation(obj,anim);
                var modelId=MapMatchWire.HeroId((MapHeroKind)e.Variant);
                if(modelId=="asteria")ConfigureChannelAnimation(anim,Array.Find(heroKits,h=>h.id==modelId));
                HeroChoreography.Attach(obj, anim, modelId);
                if(anim!=null)foreach(AnimationState clip in anim)
                    clip.wrapMode=clip.name=="idle"||clip.name=="run"?WrapMode.Loop:WrapMode.Once;
            }
            if(e.Kind==MapEntityKind.Minion)
            {
                if(e.Variant!=(int)LaneCombat.CreepKind.Lord)
                {
                    obj.transform.localScale*=CreepArtScale;
                    DressVanguard(obj.GetComponentInChildren<SkinnedMeshRenderer>(true),e.Team,(LaneCombat.CreepKind)e.Variant);
                }
                NeutralObjectiveView.PrepareCreatureAnimation(obj)?.Play("idle");
            }
            if(e.Kind==MapEntityKind.Camp)NeutralObjectiveView.PrepareCreatureAnimation(obj)?.Play("idle");
            return obj;
        }

        private void DrawProjectedQa()
        {
            var frame=projectedPlayback.Current;
            if(frame==null)
            {
                double age=projectedQa.LastSnapshotAge;
                BattleHud.Text(BattleHud.SafeArea,Label("FIELD_CONNECT")+(age<0?"":" · "+Label("FIELD_ACK")+$" {age:0.0} s"),24,Color.white);
                return;
            }
            var bounds=BattleMinimap.Bounds(Scale,minimap.Expanded);
            var mapBase=GUI.color;
            GUI.color=BattleHud.ControlTint(mapBase,8);
            minimap.DrawProjected(bounds,Scale,frame,frame.Seat,Blue,Red,battleCamera);
            BattleHud.Dial(CameraReturnButton,"↩",BattleHud.Cyan);
            BattleHud.Dial(MapExpandButton,minimap.Expanded?"−":"+",BattleHud.Cyan);
            for(int kind=1;kind<=3;kind++)DrawSignalDial((TacticalSignalKind)kind);
            GUI.color=mapBase;
            var safe=BattleHud.SafeArea;
            BattleHud.Text(new Rect(safe.center.x-150*Scale,safe.y,300*Scale,45*Scale),
                $"QA · {frame.BlueScore}:{frame.RedScore}  {frame.Tick/30/60:00}:{frame.Tick/30%60:00}  {qaFpsLabel}",18,Color.white);
            if(frame.Ended)
            {
                BattleHud.Text(safe,frame.Winner==frame.Team?"VICTORY":frame.Winner<0?"DRAW":"DEFEAT",32,Color.white);return;
            }
            if(frame.RallyProfile&&!projectedAwaitRelease)
            {
                DrawRallyPanel();
                if(placingRally!=RallyAction.None)PickerText(RallyRow(0,1),Label("RALLY_PLACE"),15,Scale,BattleHud.Amber,TextAnchor.MiddleCenter);
            }
            string owned=null;
            bool seatAlive=false;
            heroBars.Begin();
            foreach(var e in frame.Entities)
            {
                if(e.Kind==MapEntityKind.Zone && e.Variant>0 && e.Variant<=6*MatchMotion.TickRate)
                    DrawVortex(e.Position,e.Radius,frame.Tick,e.AttackAt,e.AttackAt==0?uint.MaxValue:e.AttackAt+(uint)e.Variant);
                if(e.Kind!=MapEntityKind.Hero)continue;
                if(e.Id==frame.Seat)
                {
                    owned=MapMatchWire.HeroId((MapHeroKind)e.Variant);
                    seatAlive=(e.Flags&1)!=0;
                }
                if(e.Health<=0||e.MaxHealth<=0||!projectedActors.TryGetValue((e.Kind,e.Id),out var root))continue;
                var world=battleCamera.WorldToScreenPoint(root.transform.position+Vector3.up*2.15f);
                QueueHeroBar(e.Id,world,Scale);
            }
            PackHeroBars(frame.Seat,Scale);
            foreach(var e in frame.Entities)
            {
                if(e.Kind!=MapEntityKind.Hero || e.MaxHealth<=0 || !heroBars.Get(e.Id,out var pos))continue;
                var hp=new Rect((pos.X-42)*Scale,pos.Y*Scale,84*Scale,8*Scale);
                BattleHud.Health(hp,e.Health/e.MaxHealth,e.Id==frame.Seat?
                    new Color(.55f,.94f,.27f):e.Team==frame.Team?Blue:Red,Scale);
                // Bit zero is life and bit one is cover. Higher bits
                // carry the filtered authority status for this hero only.
                BattleHud.StatusBadges(hp,Scale,(OfflineSkirmish.KitVisualStatus)(e.Flags>>2));
                if(e.Shield>0f)
                    BattleHud.Fill(new Rect(hp.x,hp.y-5*Scale,hp.width*Mathf.Clamp01(e.Shield/e.MaxHealth),3*Scale),
                        new Color(.75f,.9f,1f));
                if(ArenaPresentation.ProjectedVeil(frame.Seat,frame.Team,e.Id,e.Team,e.Flags,e.Health))
                    CoverBadge(hp,Scale,heroBars.CoverBadgeSlot(e.Id,safe.yMin/Scale,safe.yMax/Scale),true);
            }
            var originalColor=GUI.color;
            GUI.color=BattleHud.ControlTint(originalColor,7);
            BattleHud.Stick(projectedTouch,projectedDirection,projectedStick>=0,academyLeft);
            GUI.color=originalColor;
            DrawTargetActions(frame);
            var activeKit=Array.Find(heroKits,h=>h.id==owned);
            if(projectedAimPointer>=0&&activeKit!=null)
            {
                bool cancel=Fight.CancelAt(projectedAimTouch.x,Screen.height-projectedAimTouch.y);
                GUI.color=BattleHud.ControlTint(originalColor,6);
                BattleHud.Dial(CancelAimButton,"×",Red,cancel);
                GUI.color=originalColor;
                var skill=activeKit.skills[projectedAimSkill-1];
                var aim=AimVector(projectedAimTouch-projectedAimOrigin,projectedAimOrigin);
                if(!cancel&&Event.current.type==EventType.Repaint)
                {
                    var mine=Array.Find(frame.Entities,e=>e.Kind==MapEntityKind.Hero&&e.Id==frame.Seat);
                    var recipient=ProjectedRecipient(frame,mine,skill,aim,gestureTarget);
                    if(recipient.Active&&ProjectedLock(frame,recipient,out var at,out _))
                        BattleHud.Text(BattleHud.Centered(AimScreen(at),60*Scale),"◎",Mathf.RoundToInt(46*Scale),BattleHud.Cyan);
                    if(aim.LengthSquared()>.000001f&&OfflineSkirmish.UsesTapLock(skill))
                    {
                        var origin=AimScreen(mine.Position);
                        var end=AimScreen(mine.Position+(skill.kind=="projectile"?N2.Normalize(aim):aim)*skill.range);
                        if(!DrawAimEdge(origin,end))DrawAimLine(origin,end);
                    }
                    if(aim.LengthSquared()<.000001f&&Time.unscaledTime-aimStarted>=.36f)
                    {
                        var hint=new Rect(safe.center.x-242*Scale,safe.y+85*Scale,484*Scale,72*Scale);
                        BattleHud.Fill(hint,new Color(.02f,.08f,.11f,.88f));
                        LobbyText(hint,Label(skill.name_key)+" · "+Label(skill.desc_key),16,Scale,Color.white);
                    }
                }
            }
            if(frame.UpgradeLevel>0&&activeKit!=null&&frame.UpgradeSlot>=0&&frame.UpgradeSlot<activeKit.skills.Length)
            {
                projectedUpgrades??=new SkillUpgradeState(JsonUtility.FromJson<SkillUpgradeState.Rules>(upgradeJson.text),1,0,ranked:true);
                var key=activeKit.skills[frame.UpgradeSlot].name_key;
                int rank=projectedUpgrades.OfferedRank(frame.UpgradeSlot,frame.Level);
                EconomyOverlay.DrawChoices(Scale,Label,Label(key),frame.UpgradeUntil,frame.Tick,
                    frame.UpgradeSlot,frame.Level,rank,projectedUpgrades.MaxRank(frame.UpgradeSlot),
                    projectedUpgrades.FinalLevel(frame.UpgradeSlot),projectedUpgrades.RemainingGrowth(frame.UpgradeSlot,rank),
                    projectedUpgrades.PowerPreview(frame.UpgradeSlot,key,rank),projectedUpgrades.TempoPreview(frame.UpgradeSlot,rank),
                    choice=>{if(!projectedAwaitRelease)projectedQa.Queue(action:MapCommandAction.Upgrade,arg:frame.UpgradeLevel,value:(int)choice);},
                    projectedUpgrades.AutomaticChoice(heroStats[Array.IndexOf(heroKits,activeKit)].role),
                    EconomyOverlay.PowerLabel(activeKit.skills[frame.UpgradeSlot]));
            }
            if(frame.VeilTicks!=0)BattleHud.Text(new Rect(safe.center.x-110*Scale,safe.y+52*Scale,220*Scale,26*Scale),
                VeilLabel(frame.VeilTicks),Mathf.RoundToInt(19*Scale),BattleHud.Cyan);
            GUI.color=BattleHud.ControlTint(originalColor,0);
            DrawSigil(AttackButton,ArenaPresentation.Attack,BattleHud.Amber);
            for(int slot=1;slot<=3;slot++)
            {
                GUI.color=BattleHud.ControlTint(originalColor,slot+2);
                var rect=slot==1?BoltButton:slot==2?ChainButton:FieldButton;
                var tint=slot==3?BattleHud.Amber:BattleHud.Cyan;
                float cd=frame.SkillCooldowns[slot-1];
                int icon=owned==null?-1:ArenaPresentation.SkillIcon(owned,slot);
                if(icon<0)BattleHud.Dial(rect,cd>0?Mathf.CeilToInt(cd).ToString():slot.ToString(),tint);
                else DrawSigil(rect,icon,tint,(projectedAimPointer>=0&&projectedAimSkill==slot)||skillBuffer.Slot==slot,cd,0);
                DrawRefusal(slot,rect);
                if (!frame.SkillUnlocked(slot)) DrawLockedSkill(rect,frame.SkillUnlockLevels[slot-1]);
                else if(cd<=0&&!frame.CanFund(slot))DrawSkillShortage(rect,frame.Pool);
            }
            GUI.color=originalColor;
            DrawSigil(BattleHud.Centered(RecallButton.center,54*Scale),ArenaPresentation.Recall,BattleHud.Cyan);
            if (seatAlive)
                DrawResourceBar(new Rect(safe.center.x-135*Scale,safe.yMax-115*Scale,270*Scale,28*Scale),
                    Scale,frame.Pool,frame.Reserve,frame.Capacity);
            if (seatAlive)
                DrawPlanUtilities(frame.BattleSpell, frame.Tick, frame.SpellReady, frame.RegenReady, frame.VeilReady);
        }
    }
}
