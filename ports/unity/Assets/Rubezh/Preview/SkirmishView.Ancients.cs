using Rubezh.Simulation;
using UnityEngine;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private GuardianEncounter ancient;
        private int ancientTeam;
        private uint ancientTick, ancientRise;
        private bool ancientAlive, ancientDying, ancientSeen;
        private Vector3 ancientScale;
        private Transform ancientDiadem;
        private bool ancientBound;
        private float ancientPower,ancientRoar,ancientSink;

        private void BindAncient(GuardianEncounter boss)
        {
            if(!ancientBound)
            {
                ancientBound=true;
                ancientScale=guardianModel.transform.localScale;
                if(guardianHead!=null)ancientDiadem=guardianHead.Find("Guardian diadem");
            }
            if(ancient==boss && ancientTeam==sim.LocalTeam && ancientTick<=sim.TickIndex)return;
            ancient=boss;
            ancientTeam=sim.LocalTeam;
            ancientAlive=ancientDying=ancientSeen=false;
            ancientRise=0;
            ancientPower=ancientRoar=ancientSink=0;
            guardianModel.transform.localScale=ancientScale;
            if(ancientDiadem!=null)ancientDiadem.localScale=Vector3.one;
        }

        // Applied to freshly sampled rest poses and authoritative swings.
        // Reacquiring a boss through fog does not replay its entrance.
        private void PresentAncient(GuardianEncounter boss)
        {
            BindAncient(boss);
            uint tick=sim.TickIndex;
            if(boss.Alive && !ancientAlive && ancientSeen && tick-ancientTick<=4)
                ancientRise=tick;
            ancientAlive=boss.Alive;
            ancientSeen=true;
            ancientDying=false;
            ancientTick=tick;
            ancientSink=0;
            bool waiting=boss.Phase==GuardianEncounter.Stance.Absent;
            bool evolved=boss.LordMode && tick>=boss.Balance.lord_evolve_sec*MatchMotion.TickRate;
            float age=ancientRise==0?1:Mathf.Clamp01((tick-ancientRise)/(float)MatchMotion.TickRate);
            float fury=waiting?0:Mathf.Clamp01((.44f-boss.Health/Mathf.Max(1f,boss.MaxHealth))*2.28f);
            ancientPower=evolved?1f:fury*.56f;
            ancientRoar=ArtMotion && !waiting && age<1?Mathf.Sin(Mathf.PI*age):0;
            if(ancientDiadem!=null)
                ancientDiadem.localScale=Vector3.one*(1f+.24f*ancientPower+.09f*ancientRoar);
            if(!ArtMotion)
            {
                guardianModel.transform.localScale=ancientScale;
                return;
            }
            // Curl up into the dormant statue. During a real wind-up the
            // attack silhouette always takes priority over the entrance.
            float sleeping=waiting?1f:boss.Phase==GuardianEncounter.Stance.Sleeping?.23f:0;
            float roar=boss.Phase is GuardianEncounter.Stance.Windup or GuardianEncounter.Stance.Impact?
                0:ancientRoar;
            float rage=Mathf.Sin(tick*.31f)*fury;
            float extend=.073f*roar-.17f*sleeping+.012f*rage;
            guardianModel.transform.localScale=new Vector3(ancientScale.x,
                ancientScale.y*(1+extend),ancientScale.z);
            if(guardianChest!=null)guardianChest.localRotation*=Quaternion.Euler(
                13f*sleeping-21f*roar,0,2.4f*rage);
            if(guardianHead!=null)guardianHead.localRotation*=Quaternion.Euler(
                16f*sleeping-19f*roar,4.7f*rage,0);
            if(guardianArm!=null)guardianArm.localRotation*=Quaternion.Euler(
                -19f*roar,3f*rage,-27f*roar+7f*sleeping);
            if(guardianLeft!=null)guardianLeft.localRotation*=Quaternion.Euler(
                -16f*roar,-3f*rage,29f*roar-7f*sleeping);
        }

        // Keep only the body the player just saw. A distant capture or a
        // new observer must never reveal an enemy's pose or reward.
        private bool PresentAncientFall(GuardianEncounter boss)
        {
            if(boss==null || !guardianModel)return false;
            BindAncient(boss);
            uint tick=sim.TickIndex;
            bool recent=(ancientSeen && ancientAlive || ancientDying) && tick-ancientTick<=4;
            bool seen=recent && boss.RecentCapture(tick,1) && ArtMotion &&
                guardianModel.activeSelf && (!sim.UsesTeamVision ||
                    sim.CanSeePoint(sim.LocalTeam,boss.Position,boss.Radius));
            ancientTick=tick;
            ancientAlive=ancientSeen=false;
            ancientRoar=0;
            ancientRise=0;
            ancientSink=seen?Mathf.Clamp01((tick-boss.PhaseStart)/(.82f*MatchMotion.TickRate)):0;
            ancientDying=seen && ancientSink<1;
            if(!ancientDying)
            {
                guardianModel.transform.localScale=ancientScale;
                // Continue watching an empty lair for a real respawn.
                ancientSeen=!boss.Alive && (!sim.UsesTeamVision ||
                    sim.CanSeePoint(sim.LocalTeam,boss.Position,boss.Radius));
                return false;
            }
            float t=ancientSink;
            float lean=Mathf.SmoothStep(0f,1f,t);
            var position=guardianModel.transform.position;
            position.y=guardianFloor-1.6f*t*t;
            guardianModel.transform.position=position;
            guardianModel.transform.localScale=new Vector3(ancientScale.x,
                ancientScale.y*(1f-.76f*t*t),ancientScale.z);
            if(guardianHead!=null)guardianHead.localRotation=restHead*Quaternion.Euler(23f*lean,0,-13f*lean);
            if(guardianChest!=null)guardianChest.localRotation=restChest*Quaternion.Euler(37f*lean,0,17f*lean);
            if(guardianArm!=null)guardianArm.localRotation=restArm*Quaternion.Euler(11f*lean,0,-28f*lean);
            if(guardianLeft!=null)guardianLeft.localRotation=restLeft*Quaternion.Euler(14f*lean,0,19f*lean);
            return true;
        }

        // Three facets and one dark fold read as a crystal even from
        // above. All rewards, eyes and fragments share the fauna batch.
        private void RelicSpark(Vector3 at,Vector3 axis,float span,Color tint)
        {
            var edge=Vector3.Cross(axis,battleCamera.transform.forward).normalized*span*.44f;
            var point=axis*span;
            var bright=Color.Lerp(tint,Color.white,.72f);
            bright.a=tint.a;
            var shadow=tint*.46f;
            WildFace(at-point,at+edge,at,shadow,tint,bright);
            WildFace(at-point,at-edge,at,shadow,shadow,bright);
            WildFace(at+point,at-edge,at,bright,tint,bright);
            WildFace(at+point,at+edge,at,tint,shadow,bright);
        }

        private void AncientReward(Vector3 origin,float t,int team)
        {
            if(team!=sim.LocalTeam || t<0 || t>=1 || proxies==null)return;
            var gold=new Color(1f,.77f,.24f,Mathf.Sin(Mathf.PI*t));
            int remaining=CrowdedFight?1:3;
            for(int i=0;i<proxies.Length && remaining>0;i++)
            {
                int seat=(i+CameraSubjectIndex)%proxies.Length;
                if(seat<0 || !proxies[seat] || !proxies[seat].activeInHierarchy ||
                    !sim.PlayerAt(seat).Alive || sim.PlayerAt(seat).Hero.Spec.Team!=team ||
                    !sim.CanSeeHero(team,seat))continue;
                var end=proxies[seat].transform.position+Vector3.up*1.14f;
                if((end-origin).sqrMagnitude>64f || !InShot(end))continue;
                --remaining;
                for(int j=0;j<4;j++)
                {
                    float u=t-.037f*j;
                    if(u<0)break;
                    var point=Vector3.Lerp(origin,end,u)+Vector3.up*(5.2f*u*(1-u));
                    if(sim.UsesTeamVision && !sim.CanSeePoint(team,
                        new System.Numerics.Vector2(point.x,point.z)))continue;
                    RelicSpark(point,Vector3.up,.138f-.026f*j,gold);
                }
            }
        }

        private void DrawAncients(uint tick,float extra,float time)
        {
            if(sim==null || projectedQa!=null || !ArtMotion)return;
            var boss=sim.Guardian;
            if(boss!=null && ancient==boss && ancientTeam==sim.LocalTeam && ancientTick==tick &&
                guardianModel && guardianModel.activeInHierarchy && InShot(guardianModel.transform.position))
            {
                var origin=guardianModel.transform.position;
                if(ancientDying)
                {
                    WaterBreak(origin,ancientSink,1.71f,true);
                    AncientReward(origin+Vector3.up*1.34f,ancientSink,boss.LastWinningTeam);
                }
                else if(ancientAlive && sim.CanSeeGuardian(sim.LocalTeam))
                {
                    var eye=Color.Lerp(new Color(.37f,.94f,1f),new Color(1f,.285f,.081f),ancientPower);
                    if(guardianHead!=null)
                    {
                        for(int sign=-1;sign<=1;sign+=2)
                            RelicSpark(guardianHead.TransformPoint(new Vector3(.139f*sign,.122f,.422f)),
                                guardianHead.right,.094f+.043f*ancientRoar,eye);
                    }
                    if(ancientRoar>.025f)
                        WaterBreak(origin,Mathf.Clamp01((tick-ancientRise+extra)/MatchMotion.TickRate),1.51f,true);
                    if(ancientPower>.1f || ancientRoar>.025f)
                        for(int i=0;i<(CrowdedFight?3:7);i++)
                        {
                            float t=Mathf.Repeat(time*.71f+i*.41f,1f);
                            var at=origin+Heading17(i*2.39f+.55f*time)*(1.03f+.29f*t);
                            eye.a=(1f-t)*Mathf.Max(ancientPower,ancientRoar);
                            RelicSpark(at+Vector3.up*(.45f+t*2.3f),Vector3.up,.14f*(1-t*t),eye);
                        }
                }
            }
            if(neutralView==null || !neutralView.Turtle || !neutralView.Turtle.activeInHierarchy)return;
            var turtle=neutralView.Turtle.transform;
            if(!InShot(turtle.position))return;
            if(neutralView.TurtleSinking)
            {
                WaterBreak(turtle.position,neutralView.TurtleDive,1.21f,true);
                AncientReward(turtle.position+Vector3.up*.89f,neutralView.TurtleDive,neutralView.TurtleVictor);
            }
            else
            {
                float wake=neutralView.TurtleRise;
                if(wake<1 || neutralView.TurtleMoving)
                    WaterBreak(turtle.position-turtle.forward*.51f,wake<1?wake:
                        Mathf.Repeat(time*1.28f,1f),wake<1?1.18f:.71f,wake<1);
            }
        }
    }
}
