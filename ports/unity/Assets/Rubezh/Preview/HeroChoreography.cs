using UnityEngine;

namespace Rubezh.Preview
{
    // Additive pose pass on the displayed skeleton. Animation still controls
    // every clip, its transitions, the event clock and the actor's world pose.
    // Restore before animation sampling even on frames Unity culls a renderer.
    [DefaultExecutionOrder(-75)]
    public sealed class HeroChoreography : MonoBehaviour
    {
        private const float Tau=2f*Mathf.PI;
        private const float Support=.11f;
        private Transform root,hips,chest,head,armL,armR,cloth,tail,hair;
        private Transform forearm,hand,staff;
        private Vector3 staffTip;
        private float tipRadius;
        private Transform[] joints;
        private Quaternion[] originals;
        private Vector3 hipOrigin,rootOrigin;
        private Leg left,right;
        private SkinnedMeshRenderer[] skins;
        private AnimationState idle,run,attack,hit,death,one,two,three;
        private bool portrait,saved,continuous;
        private float heft,release,stagger,gesture,grip,periodOffset;
        private bool leap,roll;
        private float previousHeading,delay,speed,scale;
        private Vector3 previousPosition;
        private float recallPhase=-1f;
        internal void SetRecall(float phase) => recallPhase=phase;

        private struct Leg
        {
            public Transform Thigh,Knee,Foot;
            public float Upper,Lower,Lateral,Ankle;
            public Quaternion Flat;

            public void Measure(Transform actor)
            {
                Vector3 p=actor.InverseTransformPoint(Thigh.position);
                Vector3 k=actor.InverseTransformPoint(Knee.position);
                Vector3 f=actor.InverseTransformPoint(Foot.position);
                Upper=(k-p).magnitude;
                Lower=(f-k).magnitude;
                Lateral=Mathf.Lerp(p.x,f.x,.28f);
                Ankle=f.y;
                Flat=Quaternion.Inverse(actor.rotation)*Foot.rotation;
            }
        }

        // Every caller has just instantiated a prefab, before the first sample.
        public static void Attach(GameObject actor,Animation player,string id,bool portrait=false)
        {
            if(player==null || actor==null)return;
            var skins=actor.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if(skins.Length==0)return;
            var clips=SkirmishView.OriginalSkillClips(id);
            if(clips.Length!=3)return;
            var bones=skins[0].bones;
            Transform Find(string name,string alternate=null)
            {
                foreach(var bone in bones)
                    if(bone!=null && (bone.name==name || bone.name==alternate))return bone;
                return null;
            }
            var l=new Leg {Thigh=Find("Thigh.L","thigh.L"),Knee=Find("Shin.L","shin.L"),Foot=Find("Foot.L","foot.L")};
            var r=new Leg {Thigh=Find("Thigh.R","thigh.R"),Knee=Find("Shin.R","shin.R"),Foot=Find("Foot.R","foot.R")};
            Transform origin=Find("Root","root"),pelvis=Find("Hips","hips"),trunk=Find("Chest","chest");
            if(origin==null || origin==actor.transform || pelvis==null || trunk==null ||
               l.Thigh==null || l.Knee==null || l.Foot==null || r.Thigh==null || r.Knee==null || r.Foot==null)return;
            l.Measure(actor.transform); r.Measure(actor.transform);
            if(l.Upper<.1f || l.Lower<.1f || r.Upper<.1f || r.Lower<.1f)return;
            var pass=actor.AddComponent<HeroChoreography>();
            pass.left=l;pass.right=r;
            pass.root=origin;pass.hips=pelvis;pass.chest=trunk;pass.head=Find("Head","head");
            pass.armL=Find("Upper.L","UpperArm.L")??Find("arm.L");
            pass.armR=Find("Upper.R","UpperArm.R")??Find("arm.R");
            pass.cloth=Find("CapeTop","Mantle")??Find("cloak","ApronTop");
            pass.tail=Find("CapeHem","MantleHem")??Find("hem","ApronHem");
            pass.hair=Find("Braid","plume")??Find("Towel");
            if(id=="tikhon" || id=="omela")
            {
                pass.forearm=Find("Fore.R");
                pass.hand=Find("Hand.R");
                pass.staff=Find("Staff");
                // Bounding spheres of the two ferrules in Staff bone space.
                // The curved branch and the straight shaft have distinct pivots.
                pass.staffTip=id=="tikhon"?new Vector3(.25935f,-.92788f,.35612f)
                    :new Vector3(.10809f,-1.05155f,-.41021f);
                pass.tipRadius=id=="tikhon"?.057f:.038f;
            }
            pass.skins=skins;pass.portrait=portrait;
            pass.idle=player["idle"];pass.run=player["run"];pass.attack=player["attack"];
            pass.hit=player["hit"];pass.death=player["death"];
            pass.one=player[clips[0]];pass.two=player[clips[1]];pass.three=player[clips[2]];
            pass.scale=Mathf.Max(.01f,actor.transform.lossyScale.y);
            pass.joints=new[]{origin,trunk,pass.head,pass.armL,pass.armR,pass.cloth,pass.tail,pass.hair,
                l.Thigh,l.Knee,l.Foot,r.Thigh,r.Knee,r.Foot,pass.forearm,pass.hand};
            pass.originals=new Quaternion[pass.joints.Length];
            // Contact times follow each weapon's release in the source clip.
            // Keep the bow hand and string together. Heavy rigs lead from the chest.
            pass.heft=id switch {"granit"=>1f,"gorn"=>.93f,"ratibor"=>.74f,"tikhon"=>.53f,_=>.16f};
            pass.release=id switch {"ratibor"=>.50f,"granit" or "gorn"=>.45f,"lada" or "mgla"=>.35f,_=>.4f};
            pass.gesture=id switch {"iskra" or "omela" or "tikhon"=>.66f,"strizh"=>.35f,"ratibor"=>.54f,_=>1f};
            pass.grip=id=="strizh"?0f:id=="ratibor"?.35f:1f;
            pass.periodOffset=id switch {"ratibor"=>.23f,"granit"=>.075f,_=>.124f};
            pass.roll=id=="strizh";pass.leap=id=="lada";
        }

        private void Update() => Restore();

        private void Restore()
        {
            if(!saved)return;
            for(int i=0;i<joints.Length;i++)
                if(joints[i]!=null)joints[i].localRotation=originals[i];
            if(hips!=null)hips.localPosition=hipOrigin;
            if(root!=null)root.localPosition=rootOrigin;
            saved=false;
        }

        private void ResetMotion()
        {
            if(continuous && run!=null)run.speed=1f;
            speed=delay=stagger=0;
            continuous=false;
        }

        private void OnDisable()
        {
            Restore();
            recallPhase=-1f;
            ResetMotion();
        }

        private bool InFrame()
        {
            if(portrait)return true;
            foreach(var skin in skins)
                if(skin!=null && skin.isVisible)return true;
            return false;
        }

        private static float Weight(AnimationState state) =>
            state!=null && state.enabled ? Mathf.Clamp01(state.weight) : 0f;

        // C1 pulse with compact support. No residual offset at a loop seam.
        private static float Beat(float time,float center,float span)
        {
            float x=Mathf.Clamp01(1f-Mathf.Abs(time-center)/span);
            return x*x*(3f-2f*x);
        }

        private static void Action(AnimationState state,float contact,float w,ref float coil,ref float strike)
        {
            if(w<=0f)return;
            float t=state.normalizedTime;
            coil+=w*Beat(t,contact*.48f,contact*.48f);
            strike+=w*(Beat(t,contact+.055f,.19f)-.26f*Beat(t,contact+.32f,.16f));
        }

        // Use the parent's axes, since each forelimb has a different bind roll.
        private static void Offset(Transform part,float pitch,float yaw,float bank)
        {
            if(part!=null)part.localRotation=Quaternion.Euler(pitch,yaw,bank)*part.localRotation;
        }

        private void LateUpdate()
        {
            if(joints==null || !InFrame()){ResetMotion();return;}
            float runWeight=Weight(run),still=Weight(idle),dying=Weight(death),wound=Weight(hit);
            float skillA=Weight(one),skillB=Weight(two),skillC=Weight(three),swing=Weight(attack);
            if(runWeight+still+dying+wound+swing+skillA+skillB+skillC<.001f){ResetMotion();return;}
            for(int i=0;i<joints.Length;i++)
                if(joints[i]!=null)originals[i]=joints[i].localRotation;
            hipOrigin=hips.localPosition;
            rootOrigin=root.localPosition;
            saved=true;

            float dt=Time.deltaTime;
            Vector3 p=transform.position;
            float heading=transform.eulerAngles.y;
            Vector3 step=p-previousPosition;
            if(continuous && dt>0f && dt<.12f && step.sqrMagnitude<1f)
            {
                float turn=Mathf.DeltaAngle(previousHeading,heading);
                float rate=Mathf.Min(7f,step.magnitude/(dt*scale));
                speed=Mathf.Lerp(speed,rate,1f-Mathf.Exp(-16f*dt));
                // Visual inertia is confined to the rig. The actor pivot, aim,
                // position, and hit validation are never redirected by it.
                delay=Mathf.Clamp((delay-turn)*Mathf.Exp(-(23f-5f*heft)*dt),-32f,32f);
                stagger=Mathf.Lerp(stagger,Mathf.Clamp(turn/(360f*dt),-1f,1f),1f-Mathf.Exp(-12f*dt));
            }
            else
            {
                delay=stagger=0f;
                speed=0f;
            }
            previousPosition=p;previousHeading=heading;continuous=true;
            float gait=0f,cycle=0f;
            if(runWeight>.001f)
            {
                float length=run.length*speed;
                float tempo=Mathf.Clamp(length/(2.14f+.19f*heft),.82f,1.67f);
                run.speed=tempo;
                cycle=Mathf.Clamp(length/tempo,1.25f,2.52f);
                gait=(run.normalizedTime-periodOffset)*Tau;
            }
            float race=Mathf.Sin(gait)*runWeight,press=Mathf.Cos(gait)*runWeight;
            float breath=still>0f?Mathf.Sin(idle.normalizedTime*Tau)*still:0f;
            float watch=still>0f?Mathf.Cos(idle.normalizedTime*Tau)*still:0f;
            float turning=stagger*(1f-dying)*(portrait?.32f:1f);
            float coil=0f,strike=0f;
            Action(attack,release,swing,ref coil,ref strike);
            Action(one,.43f,skillA*(leap?.25f:1.12f),ref coil,ref strike);
            Action(two,.39f,roll?0f:skillB*.88f,ref coil,ref strike);
            Action(three,.55f,skillC*1.18f,ref coil,ref strike);
            float tuck=roll && skillB>0f?skillB*Beat(two.normalizedTime,.42f,.38f):0f;
            float flinch=0f,fall=0f,land=0f;
            if(wound>0f)
            {
                float t=hit.normalizedTime;
                flinch=wound*(Beat(t,.22f,.22f)-.32f*Beat(t,.63f,.28f));
            }
            if(dying>0f)
            {
                float t=death.normalizedTime;
                fall=dying*Beat(t,.31f,.30f);
                land=dying*Beat(t,.73f,.13f);
            }
            // The arm follows the torso, then the cloak and hair settle.
            // Weight the corrections by the source clips during cross-fades.
            float recover=swing>0f?swing*Beat(attack.normalizedTime,release+.29f,.19f):0f;
            float settle=dying>0f?dying*Beat(death.normalizedTime,.86f,.14f):0f;
            float channel=0f;
            if(!portrait && recallPhase>=0f && still>0f)
            {
                float lift=Mathf.SmoothStep(0f,1f,Mathf.Clamp01(recallPhase*6f));
                channel=still*lift*(.82f+.18f*Mathf.Cos(Tau*recallPhase*3f));
            }
            float drag=runWeight*Mathf.Sin(gait-.68f);
            float heave=strike-coil;
            float torque=heave*gesture;
            float twist=portrait?0f:delay*(1f-dying)*Mathf.Clamp01(1f-strike);
            if(roll && skillB>0f)Roll(two.normalizedTime,skillB);
            Offset(root,0f,twist,0f);
            Offset(chest,tuck*8f+breath*1.6f+runWeight*(6f-2f*heft)+heave*(6f+2f*heft)-flinch*10f+fall*8f,
                watch*2.7f+race*6f+turning*8f-torque*13f-flinch*5f,
                press*2.4f-turning*6.5f+torque*4f+fall*5f);
            Offset(head,tuck*6f-breath*2f-runWeight*3f+heave*1.8f+flinch*6f-land*8f,
                -watch*5f-race*5f+turning*9f+torque*7f,-press*2f+turning*4.5f);
            float pump=(race*15f+breath*2.5f)*(1f-heft*.4f)*grip;
            Offset(armR,pump-heave*grip*12f+flinch*7f,0f,(coil*8f+breath*2f)*grip+fall*8f);
            Offset(armL,-pump+torque*grip*6f+flinch*7f,0f,-(coil*7f+breath*2f)*grip-fall*8f);
            Offset(cloth,runWeight*10f+drag*5f+breath*2f+heave*5f,0f,turning*9f+drag*5f);
            Offset(tail,runWeight*6f-race*4f+watch*3f+flinch*8f,0f,drag*7f+turning*6f);
            Offset(hair,drag*5f+breath*2f-flinch*8f,0f,watch*3f-race*6f+turning*11f);
            // Settle into a low guard, brace for landing, or bring the
            // empty hand towards the chest during the return channel.
            if(recover+land+settle+channel>0f)
            {
                Offset(chest,-3f*recover+3.5f*land+5f*channel,4f*recover*gesture,1.8f*settle);
                Offset(head,7f*channel+2f*settle,-4f*channel,0f);
                Offset(armL,-23f*channel*grip+4f*settle,8f*channel*grip,15f*channel*grip);
                Offset(armR,5f*recover*grip,0f,-4f*settle);
                Offset(cloth,-8f*recover+10f*land-3f*settle-9f*channel,0f,4f*channel);
                Offset(tail,-9f*settle+8f*channel,0f,6f*recover);
                Offset(hair,5f*recover-7f*settle,0f,5f*land);
            }
            if(runWeight>.001f)Stride(gait,cycle,runWeight,press);
            else if(dying==0f && still<.999f && (!roll || skillB==0f))
            {
                Ground(left);
                Ground(right);
            }
            // A banking turn can put the tip below the floor even after the
            // run clip has faded out. Follow both contributors continuously.
            if(staff!=null && forearm!=null && hand!=null && armR!=null)
                CarryStaff(Mathf.Clamp01(runWeight+Mathf.Abs(turning)+channel+recover));
        }

        // Raise the arm as the tip approaches the ground. Counter-rotate the
        // hand to keep the authored staff angle and the grip rigidly connected.
        private void CarryStaff(float weight)
        {
            if(weight<.001f)return;
            float y=transform.InverseTransformPoint(staff.TransformPoint(staffTip)).y;
            float gap=tipRadius-y;
            float cushion=.102f*weight;
            float lift=.5f*(gap+Mathf.Sqrt(gap*gap+cushion*cushion));
            lift=Mathf.Min(lift,.2f*weight);
            if(lift<.0001f)return;

            Quaternion gripPose=hand.rotation;
            float target=transform.InverseTransformPoint(hand.position).y+lift;
            // Open the shoulder before flexing the elbow. Both bone lengths
            // stay fixed even while blending into a strike or changing heading.
            Offset(armR,-72f*lift,0f,72f*lift);
            Vector3 elbow=transform.InverseTransformPoint(forearm.position);
            Vector3 lower=transform.InverseTransformPoint(hand.position)-elbow;
            float horizontal=lower.x*lower.x+lower.z*lower.z;
            if(horizontal>.000001f)
            {
                float limit=lower.magnitude*.96f;
                float height=Mathf.Clamp(target-elbow.y,Mathf.Min(lower.y,-limit),Mathf.Max(lower.y,limit));
                float factor=Mathf.Sqrt(Mathf.Max(0f,lower.sqrMagnitude-height*height)/horizontal);
                Vector3 goal=new Vector3(lower.x*factor,height,lower.z*factor);
                Quaternion frame=transform.rotation;
                forearm.rotation=Quaternion.FromToRotation(frame*lower,frame*goal)*forearm.rotation;
            }
            hand.rotation=gripPose;
        }

        // The original roll rotates about the floor and reverses at the
        // quaternion seam. Turn through the hips in one continuous arc.
        private void Roll(float time,float weight)
        {
            float t=Mathf.Clamp01((time-.14f)/.72f);
            float u=t*t*(3f-2f*t);
            float rise=Mathf.Sin(t*Mathf.PI);
            Quaternion spin=Quaternion.Euler(360f*u,0f,12f*rise);
            float lift=.19f*Beat(time,.40f,.12f)+.013f*Beat(time,.10f,.085f);
            Vector3 center=new Vector3(hipOrigin.x,.90f+lift,.14f*rise);
            root.localRotation=Quaternion.Slerp(root.localRotation,spin,weight);
            root.localPosition=rootOrigin+(center-spin*hipOrigin-rootOrigin)*weight;
        }

        private void Ground(Leg leg)
        {
            Vector3 toe=transform.InverseTransformPoint(leg.Foot.position);
            float penetration=leg.Ankle-toe.y;
            if(penetration>.001f)
                Solve(leg,new Vector3(toe.x,leg.Ankle,toe.z),0f,Mathf.Clamp01(penetration/.025f));
        }

        private void Stride(float gait,float cycle,float blend,float press)
        {
            // Compress the pelvis on the supporting foot. Normalize its height
            // against each rig's measured leg length, independent of art scale.
            float length=left.Upper+left.Lower;
            float height=length+left.Ankle-.091f-.025f*Mathf.Cos(2f*gait);
            float delta=height-transform.InverseTransformPoint(left.Thigh.position).y;
            hips.localPosition=hipOrigin+new Vector3(-.028f*press,Mathf.Clamp(delta,-.2f,.09f)*blend,0);
            float phase=gait/Tau;
            Place(left,phase,cycle,blend);
            Place(right,phase+.5f,cycle,blend);
        }

        private void Place(Leg leg,float phase,float distance,float blend)
        {
            // Constant backwards speed during contact prevents skating. The
            // recovery path joins both ends at the same speed and height.
            float p=Mathf.Repeat(phase+.5f,1f)-.5f;
            float z=-p*distance,lift=0f,pitch=0f;
            if(Mathf.Abs(p)>Support)
            {
                float t=(Mathf.Repeat(p,1f)-Support)/(1f-2f*Support);
                float arch=Mathf.Sin(t*Mathf.PI),roll=Mathf.Cos(t*Mathf.PI);
                z=distance*(t*t*(3f-2f*t)-.5f-(t-.5f)*(1f-2f*Support));
                lift=arch*arch*(.29f+.12f*roll);
                pitch=arch*arch*(26f+68f*roll);
            }
            Solve(leg,new Vector3(leg.Lateral,leg.Ankle+lift,z),pitch,blend);
        }

        private void Solve(Leg leg,Vector3 target,float pitch,float blend)
        {
            Vector3 knee=transform.InverseTransformPoint(leg.Knee.position);
            Vector3 thigh=transform.InverseTransformPoint(leg.Thigh.position);
            Vector3 ray=target-thigh;
            float reach=Mathf.Clamp(ray.magnitude,Mathf.Abs(leg.Upper-leg.Lower)+.001f,
                leg.Upper+leg.Lower-.002f);
            ray.Normalize();
            // The forward pole keeps the knee bending in the anatomical direction.
            Vector3 pole=Vector3.ProjectOnPlane(Vector3.forward,ray).normalized;
            float along=(leg.Upper*leg.Upper-leg.Lower*leg.Lower+reach*reach)/(2f*reach);
            float arc=Mathf.Sqrt(Mathf.Max(0f,leg.Upper*leg.Upper-along*along));
            Vector3 joint=thigh+ray*along+pole*arc;
            Quaternion frame=transform.rotation;
            Quaternion hipTurn=Quaternion.FromToRotation(frame*(knee-thigh),frame*(joint-thigh));
            Quaternion pose=leg.Thigh.rotation;
            leg.Thigh.rotation=Quaternion.Slerp(pose,hipTurn*pose,blend);
            Quaternion kneeTurn=Quaternion.FromToRotation(leg.Foot.position-leg.Knee.position,
                transform.TransformPoint(target)-leg.Knee.position);
            pose=leg.Knee.rotation;
            leg.Knee.rotation=Quaternion.Slerp(pose,kneeTurn*pose,blend);
            leg.Foot.rotation=Quaternion.Slerp(leg.Foot.rotation,frame*Quaternion.Euler(pitch,0,0)*leg.Flat,blend);
        }
    }
}
