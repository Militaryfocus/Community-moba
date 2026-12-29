using UnityEngine;

namespace Rubezh.Preview
{
    // Additive pose pass on the displayed skeleton. Animation still controls
    // every clip, its transitions, the event clock and the actor's world pose.
    // Restore before animation sampling even on frames Unity culls a renderer.
    [DefaultExecutionOrder(-75)]
    public sealed partial class HeroChoreography : MonoBehaviour
    {
        private const float Tau=2f*Mathf.PI;
        private const float Support=.11f;
        private Transform root,hips,chest,head,armL,armR,cloth,tail,hair;
        private Transform forearm,hand,staff,accent,capeLeft,capeRight;
        private Transform elbowL,elbowR,wristL,crest,train,lapelL,lapelR,skirtL,skirtR;
        private Transform index,middle,ring,little;
        private float displayTime;
        private HeroDynamics dynamics;
        private bool flowing,finished,masterwork;
        internal bool Laureate;
        private float castA,castB,castC;
        internal void Confirm(bool alive,bool ally,bool stunned,bool impact) =>
            dynamics.Confirm(alive,ally,stunned,impact);

        internal void Finish(bool won,Animation animation)
        {
            if(finished)return;
            finished=true;
            dynamics.Finish(won);
            if(animation!=null && idle!=null)
            {
                idle.wrapMode=WrapMode.Loop;
                animation.CrossFade("idle",.24f);
            }
            recallPhase=-1f;
        }
        private string style;
        private float footArc,hipDrop,sway,stride;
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
            var l=new Leg {Thigh=Find("Thigh.L","thigh.L"),Knee=Find("Shin.L","shin.L")??Find("calf.L"),Foot=Find("Foot.L","foot.L")};
            var r=new Leg {Thigh=Find("Thigh.R","thigh.R"),Knee=Find("Shin.R","shin.R")??Find("calf.R"),Foot=Find("Foot.R","foot.R")};
            Transform origin=Find("Root","root"),pelvis=Find("Hips","hips"),trunk=Find("Chest","chest");
            if(origin==null || origin==actor.transform || pelvis==null || trunk==null ||
               l.Thigh==null || l.Knee==null || l.Foot==null || r.Thigh==null || r.Knee==null || r.Foot==null)return;
            l.Measure(actor.transform); r.Measure(actor.transform);
            if(l.Upper<.1f || l.Lower<.1f || r.Upper<.1f || r.Lower<.1f)return;
            var pass=actor.AddComponent<HeroChoreography>();
            pass.left=l;pass.right=r;
            pass.root=origin;pass.hips=pelvis;pass.chest=trunk;pass.head=Find("Head","head");
            pass.armL=Find("Upper.L","UpperArm.L")??Find("arm.L","upper_arm.L");
            pass.armR=Find("Upper.R","UpperArm.R")??Find("arm.R","upper_arm.R");
            pass.cloth=Find("CapeTop","Mantle")??Find("cloak","ApronTop")??Find("Cloak");
            pass.tail=Find("CapeHem","MantleHem")??Find("hem","ApronHem")??Find("Hem");
            pass.hair=Find("Braid","plume")??Find("Towel","braid_1");
            pass.style=id;
            pass.accent=id switch
            {
                "asteria"=>Find("braid_2"), "ratibor"=>Find("pennon"),
                "tikhon"=>Find("Lantern"), "iskra"=>Find("Astrolabe"),
                "omela"=>Find("Seed"), _=>null
            };
            pass.elbowL=Find("Fore.L","Forearm.L")??Find("fore.L","forearm.L");
            pass.wristL=Find("Hand.L","hand.L");
            if(id!="tikhon" && id!="omela")pass.wristR=Find("Hand.R","hand.R");
            // The staff solver owns the right elbow of Omela and Tikhon.
            if(id!="tikhon" && id!="omela")
                pass.elbowR=Find("Fore.R","Forearm.R")??Find("fore.R","forearm.R");
            if(id=="asteria")
            {
                pass.capeLeft=Find("cape_L_2");
                pass.capeRight=Find("cape_R_2");
                pass.lapelL=Find("cape_L_3");
                pass.lapelR=Find("cape_R_3");
                pass.skirtL=Find("coat_L_2");
                pass.skirtR=Find("coat_R_2");
                pass.crest=Find("crystal");
                pass.index=Find("finger1.L");
                pass.middle=Find("finger2.L");
                pass.ring=Find("finger3.L");
                pass.little=Find("finger4.L");
            }
            else if(id=="ratibor")
            {
                pass.lapelL=Find("pauldron.L");
                pass.lapelR=Find("pauldron.R");
                pass.crest=Find("trail");
                pass.train=Find("tabard");
            }
            else pass.train=Find("SkirtFront");
            // Arc height, pelvic compression, sway and travel per cycle.
            // Support still follows measured displacement in world space.
            (pass.footArc,pass.hipDrop,pass.sway,pass.stride)=id switch
            {
                "granit"=>(.81f,.101f,.037f,2.34f),
                "gorn"=>(.86f,.102f,.035f,2.28f),
                "ratibor"=>(.93f,.091f,.024f,2.27f),
                "tikhon"=>(.76f,.094f,.033f,2.02f),
                "lada"=>(1.06f,.129f,.036f,2.38f),
                "mgla"=>(.79f,.104f,.015f,2.27f),
                "strizh"=>(1.01f,.096f,.019f,2.19f),
                "iskra"=>(.91f,.079f,.022f,2.06f),
                "omela"=>(.86f,.093f,.029f,2.14f),
                "veya"=>(1.07f,.077f,.033f,2.03f),
                "klin"=>(.83f,.121f,.018f,2.35f),
                "asteria"=>(.75f,.081f,.017f,2.09f),
                _=>(1f,.091f,.028f,2.14f)
            };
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
            foreach(var skin in skins)
                if(skin.sharedMesh!=null && skin.sharedMesh.name=="Mastery-"+id)
                {pass.masterwork=true;break;}
            if(portrait)pass.FindFaces();
            pass.idle=player["idle"];pass.run=player["run"];pass.attack=player["attack"];
            pass.hit=player["hit"];pass.death=player["death"];
            pass.one=player[clips[0]];pass.two=player[clips[1]];pass.three=player[clips[2]];
            pass.scale=Mathf.Max(.01f,actor.transform.lossyScale.y);
            pass.joints=new[]{origin,trunk,pass.head,pass.armL,pass.armR,pass.cloth,pass.tail,pass.hair,
                l.Thigh,l.Knee,l.Foot,r.Thigh,r.Knee,r.Foot,pass.forearm,pass.hand,
                pass.accent,pass.capeLeft,pass.capeRight,
                pass.elbowL,pass.elbowR,pass.wristL,pass.wristR,pass.crest,pass.train,
                pass.lapelL,pass.lapelR,pass.skirtL,pass.skirtR,pass.index,pass.middle,pass.ring,pass.little};
            pass.originals=new Quaternion[pass.joints.Length];
            // Contact times follow each weapon's release in the source clip.
            // Keep the bow hand and string together. Heavy rigs lead from the chest.
            pass.heft=id switch {"granit"=>1f,"gorn"=>.93f,"ratibor"=>.74f,"tikhon"=>.53f,_=>.16f};
            pass.release=id switch {"ratibor"=>.50f,"granit" or "gorn"=>.45f,"lada" or "mgla"=>.35f,_=>.4f};
            pass.gesture=id switch {"iskra" or "omela" or "tikhon"=>.66f,"strizh"=>.35f,"ratibor"=>.54f,_=>1f};
            pass.grip=id switch
            {
                "strizh"=>0f,"ratibor"=>.35f,"veya"=>.22f,"klin"=>.48f,
                "asteria"=>.47f,"mgla"=>.38f,_=>1f
            };
            pass.periodOffset=id switch {"ratibor"=>.23f,"granit"=>.075f,_=>.124f};
            pass.roll=id=="strizh";pass.leap=id=="lada";
            // Individual release accents are local to the pose. They never
            // schedule or delay an ability, a projectile or a damage event.
            (pass.castA,pass.castB,pass.castC)=id switch
            {
                "asteria"=>(.41f,.47f,.59f), "ratibor"=>(.48f,.33f,.54f),
                "granit"=>(.34f,.45f,.62f),  "gorn"=>(.51f,.42f,.57f),
                "tikhon"=>(.45f,.36f,.59f),  "iskra"=>(.38f,.46f,.49f),
                "strizh"=>(.37f,.41f,.53f),  "omela"=>(.44f,.47f,.55f),
                "veya"=>(.49f,.31f,.52f),    "klin"=>(.35f,.48f,.44f),
                "mgla"=>(.32f,.38f,.52f),    "lada"=>(.65f,.38f,.51f),
                _=>(.43f,.39f,.55f)
            };
        }

        // AnimationState.speed freezes the source clips but not crossfade
        // weights, additive cloth and gaze. Pin the displayed bones after
        // sampling while leaving the actor pivot free for the studio orbit.
        private struct StudioBone
        {
            private Vector3 position,scale;
            private Quaternion rotation;
            internal void Read(Transform joint)
            {position=joint.localPosition;scale=joint.localScale;rotation=joint.localRotation;}
            internal void Write(Transform joint)
            {joint.localPosition=position;joint.localScale=scale;joint.localRotation=rotation;}
        }
        private StudioBone[] holdPose,basePose;
        private Transform[] heldJoints;
        private bool freezePose,holdApplied;
        private float hitHold,holdCooldown,targetYaw,gaze,recoil;
        internal void Look(float degrees)=>targetYaw=Mathf.Clamp(degrees,-33f,33f);

        // Only the rendered bones pause. Actor position, the attack clock
        // and every gameplay tick keep moving, even at low frame rates.
        internal void React(float side,float pause)
        {
            if(portrait || finished || !continuous || !SkirmishView.ArtMotion)return;
            recoil=Mathf.Clamp(side,-1f,1f);
            if(pause<=0f || holdCooldown>0f)return;
            hitHold=Mathf.Min(.039f,pause);
            holdCooldown=.24f;
            CaptureBones();
        }

        internal void SetStudioFreeze(bool freeze)
        {
            if(!portrait || freeze==freezePose || skins==null || skins.Length==0)return;
            freezePose=freeze;
            if(!freeze)return;
            CaptureBones();
        }

        private void CaptureBones()
        {
            if(heldJoints==null)
            {
                heldJoints=skins[0].bones;
                holdPose=new StudioBone[heldJoints.Length];
                basePose=new StudioBone[heldJoints.Length];
            }
            for(int i=0;i<heldJoints.Length;i++)
                if(heldJoints[i]!=null && heldJoints[i]!=transform)holdPose[i].Read(heldJoints[i]);
        }

        private void Update() => Restore();

        private void Restore()
        {
            if(holdApplied)
            {
                for(int i=0;i<heldJoints.Length;i++)
                    if(heldJoints[i]!=null && heldJoints[i]!=transform)basePose[i].Write(heldJoints[i]);
                holdApplied=false;
            }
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
            speed=delay=stagger=displayTime=0;
            hitHold=holdCooldown=targetYaw=gaze=recoil=0;
            dynamics.Discontinue();
            RestPerformance();
            continuous=false;
        }

        private void OnDisable()
        {
            Restore();
            dynamics.Hide();
            freezePose=false;
            finished=false;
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

        private void Drape(Transform part,float pitch,float yaw,float bank)
        {
            if(flowing)Offset(part,pitch,yaw,bank);
        }

        private void LateUpdate()
        {
            if(joints==null || !InFrame()){ResetMotion();return;}
            if(!portrait)holdCooldown=Mathf.Max(0,holdCooldown-Time.deltaTime);
            if(freezePose || (hitHold>0 && !finished && Weight(death)==0))
            {
                for(int i=0;i<heldJoints.Length;i++)
                {
                    var joint=heldJoints[i];
                    if(joint==null || joint==transform)continue;
                    basePose[i].Read(joint);
                    holdPose[i].Write(joint);
                }
                hitHold=Mathf.Max(0f,hitHold-Time.deltaTime);
                holdApplied=true;
                return;
            }
            float runWeight=Weight(run),still=Weight(idle),dying=Weight(death),wound=Weight(hit);
            float skillA=Weight(one),skillB=Weight(two),skillC=Weight(three),swing=Weight(attack);
            if(runWeight+still+dying+wound+swing+skillA+skillB+skillC<.001f){ResetMotion();return;}
            for(int i=0;i<joints.Length;i++)
                if(joints[i]!=null)originals[i]=joints[i].localRotation;
            hipOrigin=hips.localPosition;
            rootOrigin=root.localPosition;
            saved=true;

            float dt=Time.deltaTime;
            flowing=SkirmishView.ArtMotion;
            Vector3 p=transform.position;
            float heading=transform.eulerAngles.y;
            Vector3 step=p-previousPosition;
            bool connected=continuous && dt>0f && dt<.12f && step.sqrMagnitude<1f;
            if(connected)
            {
                float turn=Mathf.DeltaAngle(previousHeading,heading);
                float rate=Mathf.Min(7f,step.magnitude/(dt*scale));
                speed=Mathf.Lerp(speed,rate,1f-Mathf.Exp(-16f*dt));
                // Visual inertia is confined to the rig. The actor pivot, aim,
                // position, and hit validation are never redirected by it.
                delay=Mathf.Clamp((delay-turn)*Mathf.Exp(-(23f-5f*heft)*dt),-32f,32f);
                stagger=Mathf.Lerp(stagger,Mathf.Clamp(turn/(360f*dt),-1f,1f),1f-Mathf.Exp(-12f*dt));
            }
            else if(dt>0f)
            {
                delay=stagger=0f;
                speed=0f;
            }
            Travel(step,connected,dt);
            previousPosition=p;previousHeading=heading;continuous=true;
            float gait=0f,cycle=0f;
            if(runWeight>.001f)
            {
                float length=run.length*speed;
                // Reduce travel continuously as the actor comes to rest.
                // Full stride at a standstill used to slide both feet ahead
                // of their support point in the final frames of a crossfade.
                float tempo=Mathf.Clamp(length/stride,.69f,1.67f);
                run.speed=tempo;
                cycle=Mathf.Clamp(length/tempo,0f,2.52f);
                gait=(run.normalizedTime-periodOffset)*Tau;
            }
            float legs=SupportPhase(dt,runWeight,swing,ref gait,ref cycle);
            float race=Mathf.Sin(gait)*runWeight,press=Mathf.Cos(gait)*runWeight;
            float breath=still>0f?Mathf.Sin(idle.normalizedTime*Tau)*still:0f;
            float watch=still>0f?Mathf.Cos(idle.normalizedTime*Tau)*still:0f;
            float turning=stagger*(1f-dying)*(portrait?.32f:1f);
            float coil=0f,strike=0f;
            Action(attack,release,swing,ref coil,ref strike);
            Action(one,castA,skillA*(leap?.25f:1.12f),ref coil,ref strike);
            Action(two,castB,roll?0f:skillB*.88f,ref coil,ref strike);
            Action(three,castC,skillC*1.18f,ref coil,ref strike);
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
            CharacterPose(still,breath,race,press,drag,runWeight,skillA,skillB,skillC,flinch,fall);
            if(capeLeft!=null || capeRight!=null)
            {
                float sweep=runWeight*7f+breath*2f+channel*4f;
                Drape(capeLeft,sweep+3f*drag,0f,3f*press+7f*turning);
                Drape(capeRight,sweep-3f*drag,0f,3f*press+7f*turning);
            }
            if(portrait)
            {
                if(!champion)DisplayGesture(dt,still);
                Stage(dt,still,Mathf.Clamp01(skillA+skillB+skillC));
            }
            else Bearing(dt,Mathf.Clamp01(still+runWeight),runWeight,swing,dying,still);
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
            Drape(cloth,runWeight*10f+drag*5f+breath*2f+heave*5f,0f,turning*9f+drag*5f);
            Drape(tail,runWeight*6f-race*4f+watch*3f+flinch*8f,0f,drag*7f+turning*6f);
            Drape(hair,drag*5f+breath*2f-flinch*8f,0f,watch*3f-race*6f+turning*11f);
            // Settle into a low guard, brace for landing, or bring the
            // empty hand towards the chest during the return channel.
            if(recover+land+settle+channel>0f)
            {
                Offset(chest,-3f*recover+3.5f*land+5f*channel,4f*recover*gesture,1.8f*settle);
                Offset(head,7f*channel+2f*settle,-4f*channel,0f);
                Offset(armL,-23f*channel*grip+4f*settle,8f*channel*grip,15f*channel*grip);
                Offset(armR,5f*recover*grip,0f,-4f*settle);
                Drape(cloth,-8f*recover+10f*land-3f*settle-9f*channel,0f,4f*channel);
                Drape(tail,-9f*settle+8f*channel,0f,6f*recover);
                Drape(hair,5f*recover-7f*settle,0f,5f*land);
            }
            dynamics.Sample(dt,speed,turning-.42f*drag,torque,flinch+land,heft,connected,flowing);
            float push=dynamics.Push*(1f-dying)*Mathf.Clamp01(runWeight+still);
            float impact=dynamics.Hurt*(1f-wound)*(1f-dying);
            Offset(chest,8f*push-4f*impact,3f*impact,-3f*turning*push);
            Offset(head,-4f*push+3f*impact,0f,4f*impact);
            Offset(armL,-7f*push*grip,0f,3f*impact);
            Offset(armR,-7f*push*grip,0f,-3f*impact);
            if(flowing)FollowThrough(drag,press,breath,torque,flinch,land,dying);
            Signature(coil,strike,fall,channel,dying);
            if(flowing)
            {
                float ripple=(dynamics.Trail-dynamics.Lining)*(1f-dying);
                Drape(tail,8f*ripple,-4f*ripple,7f*ripple);
                Drape(train,5f*ripple,4f*ripple,-5f*ripple);
                Drape(hair,-6f*ripple,0f,-9f*ripple);
                Drape(lapelR,4f*ripple,2f*ripple,6f*ripple);
                Drape(lapelL,-4f*ripple,-2f*ripple,6f*ripple);
                // Keep both bow hands coupled and leave staff IK alone.
                if(style is "granit" or "gorn" or "mgla" or "klin" or "ratibor")
                {
                    float settleWrist=(dynamics.Gauntlet-.47f*dynamics.Loose)*(1f-dying);
                    Offset(wristL,6f*settleWrist,2f*settleWrist,0);
                    Offset(wristR,-4f*settleWrist,-3f*settleWrist,0);
                }
            }
            if(!portrait && flowing && !finished)
            {
                gaze=Mathf.Lerp(gaze,targetYaw,1f-Mathf.Exp(-14f*dt));
                float watchYaw=gaze*Mathf.Clamp01(still+runWeight+.32f*swing)*(1f-dying);
                if(Mathf.Abs(watchYaw)>.01f)Offset(head,0,watchYaw,-.065f*watchYaw);
                recoil*=Mathf.Exp(-13*dt);
                if(Mathf.Abs(recoil)>.01f)
                {
                    Offset(chest,0,8*recoil,-9*recoil);
                    Offset(head,0,-6*recoil,5*recoil);
                }
                if(channel>.001f && masterwork)ReturnGesture(channel,recallPhase);
            }
            if(!portrait && Laureate)AwardPose(dynamics.Win*(1f-dying));
            if(legs>.001f)Stride(gait,cycle,legs,Mathf.Cos(gait)*legs);
            else if(dying==0f && still<.999f && (!roll || skillB==0f))
            {
                Ground(left);
                Ground(right);
            }
            // A banking turn can put the tip below the floor even after the
            // run clip has faded out. Follow both contributors continuously.
            if(staff!=null && forearm!=null && hand!=null && armR!=null)
                CarryStaff(Mathf.Clamp01((portrait?1f:Condition.Effort)+legs+Mathf.Abs(turning)+channel+recover+Mathf.Abs(push)+dynamics.Daze+dynamics.Win+dynamics.Loss));
        }

        // The lobby actor has no animation controller of its own. Start a
        // short signature gesture on selection, hold the pose, then leave
        // a long quiet interval to inspect the model. A skill demonstration
        // takes precedence and restarts the entrance when idle returns.
        private void DisplayGesture(float dt,float idleWeight)
        {
            if(idleWeight<.001f){displayTime=0f;return;}
            displayTime=Mathf.Repeat(displayTime+dt,7.6f+heft);
            float t=displayTime/(1f+.32f*heft);
            if(t>4.1f)return;
            float look=Beat(t,.53f,.52f)*idleWeight;
            float open=Beat(t,1.15f,.89f)*idleWeight;
            float hold=Beat(t,1.74f,.85f)*idleWeight;
            float settle=Beat(t,2.38f,.76f)*idleWeight;
            float scan=Beat(t,3.38f,.69f)*idleWeight;
            float lift=open+.62f*hold;
            // Each pose leads with the gaze. Keep weapon attachments rigid
            // and rotate the archer's shoulders together through the chest.
            switch(style)
            {
                case "ratibor":
                    Offset(head,8f*look-4f*hold,-13f*look+9f*scan,-4f*hold);
                    Offset(chest,4f*look-5f*lift+2f*settle,10f*lift-3f*settle,3f*hold);
                    Offset(armL,-12f*lift,7f*lift,6f*open);
                    Offset(elbowL,-11f*hold,-6f*open,-3f*lift);
                    Offset(armR,-6f*lift,0f,5f*hold);
                    Drape(accent,8f*hold-6f*settle,0f,-9f*open);
                    Drape(crest,-11f*hold+6f*settle,0f,7f*open);
                    break;
                case "asteria":
                    Offset(head,8f*look-5f*hold,-16f*lift+6f*scan,6f*open);
                    Offset(chest,-3f*lift,-9f*open+4f*settle,4f*hold);
                    Offset(armL,-13f*lift,6f*hold,-9f*open);
                    Offset(elbowL,-15f*lift,-7f*hold,8f*open);
                    Offset(wristL,8f*hold,11f*lift,-14f*hold);
                    OpenHand(hold-.36f*settle);
                    Drape(crest,0f,23f*hold-8f*settle,3f*lift);
                    Drape(accent,-5f*settle,-6f*lift,9f*hold);
                    break;
                case "granit":
                    Offset(head,7f*hold,-11f*look+8f*scan,0f);
                    Offset(chest,5f*open-3f*settle,9f*lift,3f*open);
                    Offset(armL,-8f*lift,5f*open,-4f*hold);
                    Offset(elbowL,-11f*lift,-3f*hold,0f);
                    Offset(armR,5f*open,-3f*open,5f*hold);
                    break;
                case "gorn":
                    Offset(head,7f*look-5f*hold,13f*look-10f*scan,-6f*settle);
                    Offset(chest,-5f*lift+4f*settle,-9f*open,3f*lift);
                    Offset(armR,-8f*open,4f*lift,6f*hold);
                    Offset(elbowR,-9f*lift+4f*settle,4f*hold,0f);
                    Offset(armL,-7f*hold,3f*settle,-8f*open);
                    break;
                case "veya":
                    Offset(head,4f*look-4f*hold,-13f*lift+8f*scan,-5f*open);
                    Offset(chest,-3f*lift,9f*open-6f*settle,3f*look);
                    Offset(armL,-8f*open,0f,-6f*lift);
                    Offset(elbowL,-6f*lift,0f,4f*lift);
                    Drape(tail,3f*settle,-8f*hold,6f*open);
                    break;
                case "klin":
                    Offset(head,7f*look,-12f*open+11f*scan,-5f*hold);
                    Offset(chest,4f*look-5f*lift,12f*open-7f*hold,4f*settle);
                    Offset(armR,-11f*open,-9f*hold,8f*lift);
                    Offset(armL,-7f*hold,6f*open,-10f*hold);
                    Offset(elbowL,-9f*hold,0f,-6f*open);
                    Offset(elbowR,-11f*open,0f,8f*hold);
                    break;
                case "strizh":
                    Offset(head,-4f*hold,16f*look-14f*hold+6f*scan,5f*open);
                    Offset(chest,-3f*lift,8f*open-9f*hold,-5f*look);
                    Drape(cloth,-4f*open,6f*hold,-5f*open);
                    Drape(tail,-7f*hold,9f*settle,-8f*hold);
                    break;
                case "tikhon":
                    Offset(head,9f*open-4f*settle,-12f*look+7f*scan,4f*lift);
                    Offset(armL,-12f*lift,6f*open,-6f*open);
                    Offset(elbowL,-13f*lift,2f*hold,4f*lift);
                    Drape(accent,10f*open-9f*settle,6f*hold,9f*hold-5f*settle);
                    break;
                case "omela":
                    Offset(head,6f*hold,-14f*look-6f*hold,6f*open-4f*scan);
                    Offset(armL,-9f*lift,-5f*hold,-7f*open);
                    Offset(elbowL,-15f*lift,-9f*open,4f*open);
                    Offset(wristL,-7f*open,7f*lift,9f*hold);
                    Drape(accent,-4f*open,18f*lift,0f);
                    break;
                case "iskra":
                    Offset(head,5f*look-4f*lift,12f*look-9f*scan,-5f*open);
                    Offset(chest,-4f*lift,-8f*hold,3f*open);
                    Offset(elbowR,-15f*lift,8f*hold,9f*open);
                    Offset(armR,-8f*open,-6f*lift,7f*hold);
                    Drape(accent,12f*open,-7f*hold,37f*lift-15f*settle);
                    break;
                case "mgla":
                    Offset(head,5f*look,13f*open-11f*hold+6f*scan,6f*hold);
                    Offset(chest,-4f*open,-14f*open+9f*hold,-4f*settle);
                    Offset(armL,-7f*open,6f*hold,-11f*open);
                    Offset(armR,-10f*hold,-5f*open,12f*hold);
                    Offset(elbowR,-11f*hold,5f*hold,6f*open);
                    Drape(tail,-4f*open,9f*hold,-10f*settle);
                    break;
                case "lada":
                    Offset(head,7f*look-8f*open,15f*look-10f*scan,-6f*hold);
                    Offset(chest,7f*look-6f*lift+4f*settle,-6f*hold,3f*open);
                    Offset(armL,-14f*lift,7f*open,-9f*hold);
                    Offset(armR,-14f*lift,-7f*open,9f*hold);
                    Offset(elbowL,-8f*open,0f,-7f*lift);
                    Offset(elbowR,-8f*hold,0f,7f*lift);
                    break;
            }
        }

        private void OpenHand(float amount)
        {
            Offset(index,-5f*amount,-7f*amount,0f);
            Offset(middle,-8f*amount,-2f*amount,0f);
            Offset(ring,-11f*amount,4f*amount,0f);
            Offset(little,-13f*amount,9f*amount,0f);
        }

        // A spring at the clasp and a slower, less damped one at the
        // hem respond to the same impulse. The difference bends the fabric
        // without accumulating joint drift or displacing the actor pivot.
        private void FollowThrough(float drag,float press,float breath,float torque,
            float flinch,float land,float dying)
        {
            float swing=(dynamics.Loose-dynamics.Trail)*(1f-dying);
            float lag=dynamics.Trail*(1f-dying);
            Drape(cloth,-6f*lag,4f*swing,7f*lag);
            Drape(accent,6f*lag,-4f*swing,5f*lag);
            if(tail!=null)Drape(tail,4f*swing,7f*lag,9f*swing);
            if(hair!=null)Drape(hair,-6f*swing,6f*lag,7f*swing);
            if(train!=null)Drape(train,-5f*press+3f*breath,4f*lag,7f*swing);
            if(style=="asteria")
            {
                Drape(lapelL,3f*breath+6f*drag+8f*lag,4f*lag,11f*swing+4f*press);
                Drape(lapelR,3f*breath-6f*drag-8f*lag,4f*lag,11f*swing-4f*press);
                Drape(skirtL,-7f*drag+4f*torque,5f*lag,-4f*press);
                Drape(skirtR,7f*drag+4f*torque,5f*lag,4f*press);
                Drape(crest,3f*breath,13f*torque+5f*drag,3f*flinch);
                OpenHand(.18f*breath+.8f*torque-.6f*flinch);
            }
            else if(style=="ratibor")
            {
                Drape(crest,-8f*swing-5f*land,7f*lag,11f*swing+5f*press);
                Drape(accent,7f*swing,8f*lag,8f*lag-6f*swing);
                Drape(lapelL,3f*torque+2f*press,2f*swing,-3f*flinch-2f*breath);
                Drape(lapelR,-4f*torque-2f*press,-2f*swing,3f*flinch+2f*breath);
            }
        }

        // Add a second, anatomically distinct accent to each attack. Keep
        // the grip, projectile and weapon on the source skeleton. In
        // particular the bow travels with the torso, never a free wrist.
        private void Signature(float draw,float drive,float fall,float recall,float dying)
        {
            float live=1f-dying;
            float salute=dynamics.Win*live;
            float lower=dynamics.Loss*live;
            float bow=dynamics.Daze*live;
            float sway=dynamics.Sway*live;
            float rise=dynamics.Rise*live;
            float lift=salute+.48f*rise+.29f*recall;
            if(draw==0f && drive==0f && lift==0f && lower==0f && bow==0f && fall==0f)return;
            float arc=drive-draw;
            Offset(head,14f*bow+18f*lower-8f*lift+6f*rise,-5f*sway,5f*sway);
            Offset(chest,9f*bow+8f*lower-5f*lift+3f*rise,4f*sway,4f*sway-3f*lower);
            Offset(armL,6f*lower+3f*bow,0f,-4f*rise);
            Offset(armR,6f*lower+3f*bow,0f,4f*rise);
            switch(style)
            {
                case "ratibor":
                    // Brace the shield, then carry the thrust past its edge.
                    Offset(armL,-7f*draw-9f*lift,6f*draw,4f*drive-6f*fall);
                    Offset(elbowR,-9f*drive-12f*lift,-6f*draw,4f*lift);
                    Offset(chest,3f*drive,-7f*arc-5f*lift,-3f*draw);
                    break;
                case "asteria":
                    // Cast from the open palm while the staff stays planted.
                    Offset(armL,-14f*drive-29f*lift,9f*draw,-12f*lift);
                    Offset(elbowL,-8f*draw-16f*lift,6f*drive,8f*fall);
                    Offset(wristL,11f*arc,6f*arc,-12f*lift);
                    OpenHand(.93f*drive+.62f*lift-.44f*draw);
                    break;
                case "granit":
                    Offset(chest,-6f*draw+5f*drive,-7f*arc,3f*drive-6f*fall);
                    Offset(armL,-12f*draw-20f*lift,5f*draw,5f*drive);
                    Offset(elbowL,-8f*lift,0f,3f*arc);
                    break;
                case "gorn":
                    // Snap the hammer down. The trailing fist opens the
                    // silhouette and then returns to the centre of mass.
                    Offset(armR,-14f*draw-23f*lift,8f*drive,9f*draw+8f*lift);
                    Offset(elbowR,-9f*draw-7f*lift,3f*arc,5f*fall);
                    Offset(chest,6f*arc,7f*drive,5f*draw-4f*lift);
                    break;
                case "veya":
                    Offset(chest,-3f*lift,8f*draw-6f*drive,6f*fall);
                    Offset(armL,-15f*lift,4f*draw,-5f*lift);
                    Offset(elbowR,-7f*draw-12f*lift,7f*arc,3f*drive);
                    break;
                case "strizh":
                    Offset(chest,2f*draw-4f*drive,8f*draw-6f*drive+9f*lift,4f*fall);
                    Offset(head,-3f*draw,-7f*draw+4f*drive-9f*lift,-6f*lift);
                    break;
                case "iskra":
                    Offset(armL,-10f*drive-25f*lift,6f*draw,-6f*lift);
                    Offset(armR,-8f*draw,5f*drive,13f*drive+12f*lift);
                    Drape(accent,-4f*arc,11f*lift,24f*drive+9f*fall);
                    break;
                case "omela":
                    Offset(armL,-7f*arc-16f*lift,12f*draw,-13f*drive-12f*lift);
                    Offset(elbowL,-12f*draw-18f*lift,8f*drive,5f*fall);
                    Offset(wristL,-9f*drive,8f*draw,-7f*lift);
                    break;
                case "tikhon":
                    Offset(armL,-9f*drive-19f*lift,7f*draw,-6f*lift);
                    Offset(elbowL,-7f*draw-8f*lift,-5f*drive,6f*fall);
                    Drape(accent,8f*draw,7f*arc,-6f*drive);
                    break;
                case "klin":
                    Offset(chest,4f*draw,-9f*arc-8f*lift,5f*drive);
                    Offset(elbowR,-7f*drive-12f*lift,7f*arc,12f*drive+7f*lift);
                    Offset(elbowL,5f*draw-10f*lift,-10f*arc,-5f*drive-7f*lift);
                    break;
                case "lada":
                    Offset(armL,-10f*arc-24f*lift,6f*draw,-8f*draw-9f*lift);
                    Offset(armR,-9f*arc-20f*lift,-6f*draw,8f*draw+8f*lift);
                    Offset(head,-7f*draw-8f*lift,5f*drive,8f*fall);
                    break;
                case "mgla":
                    Offset(chest,4f*draw-3f*drive,11f*arc,6f*drive-6f*lift);
                    Offset(armR,-8f*drive-13f*lift,10f*draw,8f*lift);
                    Offset(armL,-7f*draw,8f*drive,-6f*lift-8f*fall);
                    break;
            }
        }

        // All corrections are relative to the sampled pose and fade with that
        // clip's weight. In particular, a cancelled cast cannot leave an arm
        // raised or move an actor's aim on the following simulation tick.
        private void CharacterPose(float rest,float breath,float race,float press,float drag,
            float moving,float skillA,float skillB,float skillC,float flinch,float fall)
        {
            float a=skillA>0f?skillA*Beat(one.normalizedTime,.42f,.31f):0f;
            float b=skillB>0f?skillB*Beat(two.normalizedTime,.48f,.33f):0f;
            float c=skillC>0f?skillC*Beat(three.normalizedTime,.54f,.43f):0f;
            switch(style)
            {
                case "veya":
                    // Her first shot used to be the basic attack at another
                    // tempo. Set the bow shoulder, then open the string hand.
                    float draw=skillA>0?skillA*Beat(one.normalizedTime,.24f,.24f):0f;
                    float loose=skillA>0?skillA*Beat(one.normalizedTime,.50f,.17f):0f;
                    Offset(chest,-1.7f*moving,11f*rest+7f*draw-9f*loose,-4f*race+11f*b-9f*fall);
                    Offset(head,2f*rest,-8f*rest-5f*draw,3f*race-7f*b);
                    Offset(armL,-5f*moving-12f*draw-4f*loose,4f*draw,5f*breath+6f*b);
                    Offset(armR,-6f*loose,10f*draw-18f*loose,5f*rest+14f*loose+5f*c);
                    Drape(tail,8f*b+6f*loose,0f,-8f*race+8f*flinch);
                    break;
                case "klin":
                    // Lead with one blade, reverse the second diagonal. The
                    // shortened recovery stops before the next ready pose.
                    Offset(chest,5f*rest+8f*moving+7f*a-5f*c,-10f*rest-15f*a+14f*b,
                        5f*rest+4f*press+8f*a-10f*b+9f*fall);
                    Offset(head,-3f*rest-5f*moving,6f*rest+9f*a-8f*b,-3f*press);
                    Offset(armL,10f*moving-12f*b,-11f*a+16f*b,-5f*rest-8f*c);
                    Offset(armR,8f*moving-17f*a,13f*a-10f*b,6f*rest+6f*flinch+8f*c);
                    Drape(cloth,10f*moving+9f*a,5f*drag,-10f*b);
                    break;
                case "granit":
                    // Small arcs at the shoulder keep the hook in his fist.
                    Offset(chest,3f*moving-5f*b,3f*breath+5f*a,3f*press);
                    Offset(armR,-6f*a-4f*moving,2f*press,3f*breath);
                    Offset(armL,-4f*b,-2f*breath,3f*press);
                    break;
                case "ratibor":
                    Offset(chest,3f*b-2f*c,-4f*rest+5f*b,-2f*race);
                    Offset(armL,-4f*rest-7f*b,4f*b,1.8f*breath);
                    Drape(accent,7f*drag+8f*a,0f,5f*race);
                    Offset(head,-2f*breath-3f*a,4f*rest-6f*b,3f*flinch);
                    Offset(elbowL,-6f*b-4f*c+3f*drag,4f*b,-3f*press);
                    Offset(elbowR,-4f*a+3f*drag,4f*press,-4f*c);
                    Drape(tail,5f*a-6f*b,3f*drag,6f*c);
                    Drape(crest,6f*drag-7f*b,4f*race,5f*c);
                    break;
                case "lada":
                    float land=skillA>0f?skillA*Beat(one.normalizedTime,.77f,.18f):0f;
                    Offset(chest,4f*rest+9f*moving+10f*land-6f*c,6f*race,4f*press);
                    Offset(head,-4f*moving-5f*c,-3f*race,0);
                    Offset(armL,6f*moving-10f*land,0f,-8f*rest);
                    Offset(armR,6f*moving-10f*land,0f,8f*rest);
                    break;
                case "mgla":
                    Offset(chest,3f*moving,-5f*race-9f*b,3f*rest-2f*press+6f*c);
                    Offset(head,3f*rest,4f*race,-2f*rest);
                    Offset(armR,13f*moving-9f*b,5f*rest,4f*drag);
                    Offset(armL,12f*moving-5f*a,-6f*rest,-4f*drag);
                    break;
                case "iskra":
                    Offset(armL,-3f*breath-4f*c,4f*rest,-3f*race);
                    Drape(accent,5f*breath,8f*drag,9f*breath+27f*a-18f*b+24f*c);
                    Offset(head,-2f*breath,3f*rest,3f*c);
                    break;
                case "omela":
                    Offset(chest,2f*moving+4f*b,-7f*rest-4f*race,-3f*breath+3f*c);
                    Offset(armL,6f*drag-7f*b,4f*breath,5f*rest);
                    Drape(accent,3f*drag,2f*breath,-4f*press);
                    break;
                case "strizh":
                    // Keep the bow, arrow and draw hand aligned during shots.
                    Offset(chest,3f*moving,7f*rest-3f*race,2f*drag);
                    Offset(head,-2f*moving,-5f*rest,2f*breath);
                    Drape(tail,6f*moving,3f*race,8f*b);
                    break;
                case "tikhon":
                    Offset(chest,2f*moving-3f*a,2f*breath,2f*press);
                    Drape(accent,-7f*drag+2f*breath+4f*b,0f,4f*race);
                    break;
                case "gorn":
                    Offset(chest,3f*rest+2f*moving-6f*c,-6f*rest+6f*race,4f*drag);
                    Offset(armR,4f*drag-6f*a,0f,5f*rest);
                    Offset(armL,-4f*race,2f*breath,-4f*c);
                    break;
                case "asteria":
                    Offset(chest,-3f*moving-4f*c,6f*rest,2f*breath);
                    Offset(head,-2f*c,-5f*rest,-2f*breath);
                    Offset(armL,-5f*b-7f*c,4f*rest,-4f*breath);
                    Drape(accent,5f*drag+4f*c,2f*race,5f*press+2f*breath);
                    Offset(elbowL,-5f*a-9f*b-6f*c+2f*drag,4f*press,5f*c);
                    Offset(wristL,6f*b-7f*c,9f*a-6f*b,6f*breath+7f*c);
                    Drape(lapelL,9f*a+4f*c,0f,-7f*c);
                    Drape(lapelR,9f*b+4f*c,0f,7f*c);
                    break;
            }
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
            float height=length+left.Ankle-hipDrop-.025f*Mathf.Cos(2f*gait);
            float delta=height-transform.InverseTransformPoint(left.Thigh.position).y;
            hips.localPosition=hipOrigin+new Vector3(-sway*press,Mathf.Clamp(delta,-.2f,.09f)*blend,0);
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
                float travel=Mathf.Clamp01(distance/stride);
                lift=footArc*arch*arch*(.29f+.12f*roll)*travel;
                pitch=arch*arch*(26f+68f*roll)*travel;
            }
            // Limit the inward step so a lateral dodge never crosses the
            // planted ankle. Reverse the heel roll on a backward stride.
            float width=Mathf.Abs(leg.Lateral);
            float slide=Mathf.Clamp(across*z,-.82f*width,.82f*width);
            Solve(leg,new Vector3(leg.Lateral+slide,leg.Ankle+lift,z*ahead),
                pitch*ahead,blend,across*15f);
        }

        private void Solve(Leg leg,Vector3 target,float pitch,float blend,float yaw=0f)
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
            leg.Foot.rotation=Quaternion.Slerp(leg.Foot.rotation,frame*Quaternion.Euler(pitch,yaw,0)*leg.Flat,blend);
        }
    }
}
