using UnityEngine;

namespace Rubezh.Preview
{
    public sealed partial class HeroChoreography
    {
        private Transform wristR;
        private float across,ahead=1f,walkPhase,walkBlend;
        private float pant;
        internal HeroCondition Condition;
        private bool champion;
        private float entrance,faceClock,response,focus;
        private Face[] faces;

        // Only a close-up needs facial skinning. Resolve the names once,
        // including a separate lip piece, never search the combat LODs.
        private struct Face
        {
            public SkinnedMeshRenderer Skin;
            public int Lid,Left,Right,Lift;
            private float blink,glance,smile;

            public void Set(float closed,float side,float raise)
            {
                if(Skin==null)return;
                if(Lid>=0 && closed!=blink)Skin.SetBlendShapeWeight(Lid,closed*100f);
                if(Lift>=0 && raise!=smile)Skin.SetBlendShapeWeight(Lift,raise*100f);
                if(side!=glance)
                {
                    if(Left>=0 && (side<0 || glance<0))Skin.SetBlendShapeWeight(Left,Mathf.Max(-side,0)*100f);
                    if(Right>=0 && (side>0 || glance>0))Skin.SetBlendShapeWeight(Right,Mathf.Max(side,0)*100f);
                }
                blink=closed;glance=side;smile=raise;
            }
        }

        private void FindFaces()
        {
            faces=new Face[skins.Length];
            for(int i=0;i<skins.Length;i++)
            {
                Mesh mesh=skins[i].sharedMesh;
                if(mesh==null || mesh.blendShapeCount==0)continue;
                faces[i]=new Face
                {
                    Skin=skins[i],Lid=mesh.GetBlendShapeIndex("CourtLids"),
                    Left=mesh.GetBlendShapeIndex("CourtLeft"),Right=mesh.GetBlendShapeIndex("CourtRight"),
                    Lift=mesh.GetBlendShapeIndex("CourtLift")
                };
            }
        }

        public static void Touch(GameObject actor,int slot)
        {
            if(actor==null)return;
            var rig=actor.GetComponent<HeroChoreography>();
            if(rig==null || !rig.portrait)return;
            rig.response=1f;
            rig.focus=slot==0?-.92f:slot==2?.92f:0f;
        }

        private void AwardPose(float weight)
        {
            if(weight<.001f)return;
            Offset(head,-4f*weight,4f*weight,-1.5f*weight);
            Offset(chest,-3f*weight,5f*weight,0f);
            if(style!="veya" && style!="strizh")
                Offset(elbowL,-11f*weight,0f,-5f*weight);
            if(!masterwork)return;
            if(style=="mgla")
            {
                Offset(armR,-13f*weight,-11f*weight,4f*weight);
                Offset(armL,-12f*weight,9f*weight,-4f*weight);
            }
            else if(style=="granit")
            {
                Offset(armL,-17f*weight,2f*weight,0);
                Offset(chest,2f*weight,-16f*weight,4f*weight);
            }
            else if(style=="asteria")
            {
                Offset(wristL,-21f*weight,0,14f*weight);
                Offset(crest,0,62f*weight,12f*weight);
                OpenHand(.43f*weight);
            }
            else switch(style)
            {
                case "iskra":
                    Offset(armL,-18*weight,-12*weight,-19*weight);
                    Offset(armR,-18*weight,12*weight,19*weight);
                    Drape(cloth,11*weight,0,0);
                    Offset(accent,0,0,25*weight);break;
                case "ratibor":
                    Offset(armL,-13*weight,11*weight,-7*weight);
                    Offset(armR,-22*weight,0,10*weight);
                    Offset(head,-4*weight,-11*weight,0);break;
                case "strizh":
                    Offset(chest,2*weight,16*weight,2*weight);
                    Offset(head,-1*weight,-20*weight,0);
                    Offset(armL,-11*weight,8*weight,-6*weight);break;
                case "omela":
                    Offset(armL,-25*weight,-8*weight,-17*weight);
                    Offset(wristL,11*weight,16*weight,19*weight);
                    Drape(accent,-12*weight,18*weight,0);break;
                case "gorn":
                    Offset(armR,-26*weight,11*weight,10*weight);
                    Offset(elbowR,-15*weight,0,0);
                    Offset(chest,-5*weight,-9*weight,5*weight);break;
                case "lada":
                    Offset(head,-16*weight,8*weight,6*weight);
                    Offset(armL,1*weight,5*weight,-21*weight);
                    Offset(armR,1*weight,-5*weight,21*weight);break;
                case "tikhon":
                    Offset(head,8*weight,-3*weight,0);
                    Offset(armL,-15*weight,19*weight,6*weight);
                    Offset(wristL,-12*weight,7*weight,13*weight);break;
                case "veya":
                    Offset(armL,-18*weight,-6*weight,-17*weight);
                    Offset(head,-6*weight,10*weight,-6*weight);
                    Offset(chest,-2*weight,-12*weight,0);break;
                case "klin":
                    Offset(chest,7*weight,-15*weight,-6*weight);
                    Offset(armL,-16*weight,16*weight,10*weight);
                    Offset(armR,-9*weight,-11*weight,-10*weight);break;
            }
        }

        // Two beats, a gathering gesture and a final release. The finger,
        // wrist and mantle tracks sit above the rig's original idle motion.
        private void ReturnGesture(float weight,float phase)
        {
            float gather=weight*Beat(phase,.42f,.42f);
            float send=weight*Mathf.SmoothStep(0f,1f,(phase-.48f)*2f);
            float arc=weight*Mathf.Sin(phase*Tau);
            switch(style)
            {
                case "granit":
                    Offset(chest,9*gather-8*send,-11*arc,0);
                    Offset(armR,-17*send,-13*gather,6*arc);break;
                case "asteria":
                    Offset(crest,12*arc,136*phase*weight,-18*arc);
                    Offset(armL,-26*send,8*arc,-15*gather);
                    OpenHand(.68f*send);break;
                case "mgla":
                    Offset(armL,-12*gather,17*arc,-19*send);
                    Offset(armR,-11*gather,-17*arc,19*send);
                    Drape(tail,12*send,0,14*arc);break;
                case "iskra":
                    Offset(accent,15*arc,0,120*weight*phase);
                    Drape(cloth,17*send,0,6*arc);
                    Offset(armR,-27*send,0,18*gather);break;
                case "ratibor":
                    Offset(armL,-11*gather,15*arc,-9*send);
                    Offset(armR,-23*send,-11*arc,0);
                    Offset(head,10*gather-4*send,0,0);break;
                case "strizh":
                    Offset(chest,6*gather,13*arc,4*send);
                    Offset(armL,-14*send,-10*gather,0);break;
                case "omela":
                    Offset(wristL,-18*arc,15*send,-11*gather);
                    Offset(accent,16*arc,22*send,12*arc);break;
                case "gorn":
                    Offset(armR,-29*gather+6*send,-10*arc,17*send);
                    Offset(chest,-3*gather+11*send,7*arc,0);break;
                case "lada":
                    Offset(head,8*gather-19*send,-9*arc,5*gather);
                    Offset(armR,-11*gather,5*send,16*send);break;
                case "tikhon":
                    Offset(armL,-19*send,11*gather,-7*arc);
                    Offset(head,11*gather,3*arc,0);
                    Offset(accent,9*arc,0,10*send);break;
                case "veya":
                    Offset(armL,-19*send,8*arc,-8*gather);
                    Offset(chest,-5*send,-15*arc,2*gather);break;
                case "klin":
                    Offset(elbowL,-14*gather,8*send,12*arc);
                    Offset(elbowR,-18*send,7*gather,-12*arc);
                    Offset(chest,7*gather,-15*send,4*arc);break;
            }
        }

        public static void Champion(GameObject actor,bool enabled=true)
        {
            if(actor==null)return;
            var rig=actor.GetComponent<HeroChoreography>();
            if(rig!=null && rig.portrait)rig.champion=enabled;
        }

        private void RestPerformance()
        {
            across=walkPhase=walkBlend=pant=0;
            ahead=1f;
            Condition=default;
            entrance=faceClock=response=0;
            if(faces!=null)
                for(int i=0;i<faces.Length;i++)faces[i].Set(0,0,0);
        }

        private void Travel(Vector3 step,bool connected,float dt)
        {
            if(!connected)
            {
                if(dt>0f){across=0f;ahead=1f;walkBlend=0f;}
                return;
            }
            if(step.sqrMagnitude<.0000001f)return;
            var local=Quaternion.Inverse(transform.rotation)*step;
            local.y=0f;
            local.Normalize();
            // The camera may see the torso track a target while the actor
            // retreats. Feet follow actual travel rather than attack facing.
            float ease=1f-Mathf.Exp(-23f*dt);
            across=Mathf.Lerp(across,local.x,ease);
            ahead=Mathf.Lerp(ahead,local.z,ease);
        }

        private float SupportPhase(float dt,float runWeight,float swing,ref float gait,ref float cycle)
        {
            // Continue stepping through a moving auto attack. At the handoff
            // join the nearest run phase, without retiming the attack clip.
            float moving=swing*Mathf.Clamp01(speed*.75f);
            float blend=Mathf.Clamp01(runWeight+moving);
            if(blend<.001f){walkBlend=0;return 0;}
            float pace=Mathf.Clamp(speed/stride,.6f,2.1f);
            if(walkBlend==0f || moving<.001f && runWeight>.99f)walkPhase=gait;
            else
            {
                walkPhase=Mathf.Repeat(walkPhase+pace*dt*Tau,Tau);
                float diff=Mathf.Repeat(gait-walkPhase+Mathf.PI,Tau)-Mathf.PI;
                walkPhase+=diff*runWeight*(1f-Mathf.Exp(-26f*dt));
            }
            gait=walkPhase;
            walkBlend=blend;
            cycle=Mathf.Lerp(cycle,Mathf.Min(2.52f,speed/pace),Mathf.Clamp01(1f-runWeight));
            return blend;
        }

        private void Bearing(float dt,float rest,float runWeight,float swing,float dying,float still)
        {
            Condition.Sample(dt);
            float live=finished?0f:1f-dying;
            pant=Mathf.Repeat(pant+dt*(3.3f+Condition.Effort*3.6f-heft),Tau);
            float wind=Condition.Effort*(.7f+.3f*Mathf.Sin(pant))*live*rest;
            float block=Condition.Brace*live,rooted=Condition.Restrained*live;
            float drag=Condition.Hindrance*runWeight*live;
            float rush=Condition.Fury*live,kick=Beat(Condition.ShieldBreak,.68f,.32f)*live;
            float side=across*runWeight,reverse=Mathf.Max(-ahead,0f)*runWeight;
            if(wind+block+rooted+rush+kick+drag+Mathf.Abs(side)+reverse>.001f)
            {
                Offset(chest,8f*wind+6f*block-6f*rooted+6f*rush-8f*kick-9f*reverse+4f*drag,
                    8f*block-9f*side-7f*kick,4f*wind-5f*side+5f*kick);
                Offset(head,7f*wind*still-3f*block+4f*rooted-5f*rush+5f*kick,
                    -7f*block+8f*side,-4f*wind+6f*side);
                Offset(armL,grip*(6f*wind-12f*block-6f*rooted+8f*kick),0f,-9f*rooted*grip);
                Offset(armR,grip*(5f*wind+6f*block-8f*rush+8f*kick),0f,9f*rooted*grip);
                Drape(tail,8f*drag-9f*kick,0f,13f*side);
            }
            if(swing>0f)AttackAccent(swing*live);
            if(dying>0f)
            {
                float t=death.normalizedTime;
                float lose=Beat(t,.27f,.26f)*dying;
                float sink=Mathf.SmoothStep(0f,1f,Mathf.Clamp01((t-.36f)*2f))*dying;
                float jolt=Beat(t,.73f,.12f)*dying;
                int fallSide=Condition.FallSide;
                float weight=fallSide*(lose+sink*.24f);
                Offset(chest,-7f*lose+3f*jolt,12f*weight,8f*weight);
                Offset(head,8f*lose-4f*jolt,-11f*weight-8f*fallSide*sink,6f*weight);
                Offset(armL,-13f*lose+3f*jolt,5f*weight,-12f*weight-6f*sink);
                Offset(armR,-10f*lose+5f*jolt,-6f*weight,-12f*weight+6f*sink);
                Drape(train,12f*lose-6f*jolt,0f,12f*weight);
            }
        }

        private void AttackAccent(float amount)
        {
            float t=attack.normalizedTime;
            float draw=Beat(t,release*.52f,release*.51f)*amount;
            float snap=Beat(t,release+.02f,.16f)*amount;
            float trail=Beat(t,release+.22f,.19f)*amount;
            // Underhand sweep, high chop, straight lunge. Each shares the
            // authored release frame and the original weapon attachment.
            int attackForm=Condition.AttackForm;
            float arc=attackForm==0?1f:attackForm==1?-1f:0f;
            float thrust=attackForm==2?snap-.58f*draw:0f;
            float twist=arc*(snap-draw+.53f*trail)*gesture;
            float sweep=arc*(draw-.76f*snap-.39f*trail);
            Offset(chest,7f*thrust+5f*sweep,8f*twist-3f*thrust,6f*sweep);
            Offset(head,-4f*thrust-3f*sweep,-6f*twist, -4f*sweep);
            if(style=="strizh")return; // preserve both bow sockets
            float cast=style=="asteria" || style=="omela" || style=="tikhon"?1f:0f;
            float twin=style=="lada" || style=="klin" || style=="mgla"?1f:0f;
            if(cast>0f || twin>0f)
            {
                Offset(armL,-8f*thrust-7f*sweep,-8f*twist,6f*draw*arc);
                Offset(elbowL,6f*draw*arc,6f*twist,4f*trail);
                Offset(wristL,9f*sweep-5f*trail,7f*twist,6f*thrust);
                if(cast>0f){OpenHand(snap+.45f*trail);return;}
            }
            Offset(armR,-9f*thrust+9f*sweep,7f*twist,-6f*draw*arc);
            Offset(elbowR,-7f*draw*arc,4f*twist,-4f*trail);
            Offset(wristR,-7f*sweep+4f*trail,-6f*twist,-5f*thrust);
        }

        private void Stage(float dt,float rest,float cast)
        {
            // The entrance runs once per actor. Replaying a skill may restart
            // the quiet inspection gesture but cannot replay the entrance.
            float duration=.92f+.41f*heft;
            entrance=Mathf.Clamp01(entrance+dt/duration);
            faceClock=Mathf.Repeat(faceClock+dt,7.27f+.89f*heft);
            response=Mathf.Max(0f,response-dt*1.35f);
            float lead=1f-Mathf.SmoothStep(0f,1f,entrance);
            float land=Beat(entrance,.52f,.38f);
            float ring=Beat(entrance,.75f,.25f);
            float cue=Beat(response,.64f,.36f);
            float answer=Beat(response,.26f,.26f);
            float gaze=.77f*Beat(faceClock,.35f,.34f)-.86f*Beat(faceClock,2.1f,.53f)
                +.61f*Beat(faceClock,4.14f,.38f)-.49f*Beat(faceClock,6.21f,.31f);
            float blink=Beat(faceClock,.84f+.23f*heft,.106f)+Beat(faceClock,3.55f,.101f)
                +Beat(faceClock,5.47f+.58f*heft,.124f);
            float closed=Mathf.Clamp01(blink+Beat(response,.85f,.14f)*.8f);
            float side=Mathf.Lerp(gaze,focus,Mathf.Clamp01(cue+answer*.52f))*(1f-closed);
            float smile=Mathf.Clamp01(.74f*ring+answer+.58f*cast+(champion?.76f:.55f*Beat(faceClock,2.4f,1.3f)));
            for(int i=0;i<faces.Length;i++)faces[i].Set(closed,side,smile);
            // Breathing travels through the shoulders into clothing a little
            // later. The leading hand acknowledges a preview before contact.
            float inhale=Mathf.Sin(faceClock*Tau*2f/(7.27f+.89f*heft))*rest;
            Offset(chest,-1.6f*inhale-3f*cue+2f*answer,4f*focus*cue,0f);
            Offset(head,2f*inhale+5f*cue-4f*answer,6f*focus*cue+3f*side,-4f*focus*answer);
            Drape(hair,4f*cue-6f*answer,0f,7f*focus*answer);
            Drape(cloth,4f*inhale+7f*answer,0f,3f*focus*cue);
            if(style!="strizh")
            {
                Offset(armL,-2f*inhale-5f*cue*grip,0f,-2f*inhale);
                Offset(armR,-2f*inhale,0f,2f*inhale);
                Offset(wristL,6f*cue,-7f*focus*cue,8f*answer);
            }

            // In the MVP shot, sustain the pose after the weapon settles.
            float victory=champion?Mathf.SmoothStep(0f,1f,Mathf.Clamp01((entrance-.28f)*1.6f)):0;
            if(rest<.001f || lead+land+victory<=0f)return;
            float arrive=lead*rest,plant=land*rest,win=rest*(victory+.25f*ring);
            if(Laureate)AwardPose(victory*rest);
            else if(masterwork)AwardPose(ring*rest*.65f);
            float flick=ring*rest;
            float turn=0f;
            switch(style)
            {
                case "ratibor": // salute behind the raised shield
                    turn=-32f*arrive+8f*win;
                    Offset(armL,-26f*win-11f*plant,10f*win,9f*arrive);
                    Offset(elbowR,-24f*win,7f*arrive,8f*win);
                    Drape(crest,-17f*plant+13f*flick,0f,12f*arrive);
                    break;
                case "asteria": // unveil the palm and orbit the prism
                    turn=36f*arrive-12f*win;
                    Offset(armL,19f*arrive-33f*win,16f*win,-17f*plant);
                    Offset(elbowL,-25f*plant-17f*win,-9f*win,0f);
                    Offset(wristL,21f*win,11f*plant,-18f*win);
                    OpenHand(win+plant);
                    Drape(crest,0f,64f*plant-16f*flick,8f*win);
                    break;
                case "granit": // shoulders lock into a bastion
                    turn=19f*arrive-8f*win;
                    Offset(armL,-18f*plant-14f*win,10f*win,-17f*win);
                    Offset(armR,-18f*plant-14f*win,-10f*win,17f*win);
                    Offset(chest,14f*plant-8f*win,0f,0f);
                    Offset(head,-9f*flick+8f*plant,4f*win,0f);
                    break;
                case "gorn": // lift the hammer over one shoulder
                    turn=-23f*arrive+12f*win;
                    Offset(armR,-25f*arrive-22f*win,7f*plant,12f*win);
                    Offset(elbowR,-22f*win,4f*arrive,9f*win);
                    Offset(armL,-11f*plant,8f*win,-14f*win);
                    Offset(chest,11f*plant,7f*flick,-5f*win);
                    break;
                case "strizh": // scan the flank, keeping the bow intact
                    turn=45f*arrive-19f*win;
                    Offset(chest,9f*arrive-8f*win,-13f*plant,7f*win);
                    Offset(head,-6f*win,-20f*arrive+15f*win,4f*plant);
                    Drape(tail,12f*flick,-15f*plant,23f*arrive);
                    break;
                case "veya": // open a fan-shaped arc
                    turn=-39f*arrive+13f*win;
                    Offset(armL,-23f*win,12f*arrive,-16f*win);
                    Offset(elbowL,-18f*plant,12f*win,-7f*arrive);
                    Offset(wristL,8f*win,-16f*arrive,-12f*win);
                    Drape(tail,-9f*plant,23f*arrive,12f*flick);
                    break;
                case "klin": // one blade high, one low
                    turn=34f*arrive-12f*win;
                    Offset(chest,11f*arrive,12f*plant,-6f*win);
                    Offset(armR,-24f*win,-7f*plant,14f*win);
                    Offset(elbowR,-17f*plant,-13f*win,7f*win);
                    Offset(armL,9f*win,-14f*arrive,-9f*plant);
                    break;
                case "tikhon": // raise the lantern
                    turn=-17f*arrive+7f*win;
                    Offset(armL,-21f*win,-12f*plant,-9f*win);
                    Offset(elbowL,-17f*plant-14f*win,9f*win,4f*plant);
                    Drape(accent,-14f*plant+8f*flick,6f*win,16f*arrive);
                    Offset(head,9f*arrive,-12f*win,4f*win);
                    break;
                case "omela": // seed cupped in the open hand
                    turn=27f*arrive-8f*win;
                    Offset(armL,-17f*win-7f*plant,-11f*win,-16f*arrive);
                    Offset(elbowL,-22f*win,13f*plant,8f*win);
                    Offset(wristL,-12f*win,11f*plant,19f*win);
                    Drape(accent,8f*win,-38f*plant+11f*flick,7f*arrive);
                    break;
                case "iskra": // index the astrolabe
                    turn=-35f*arrive+14f*win;
                    Offset(armR,-18f*plant-15f*win,-6f*win,12f*win);
                    Offset(elbowR,-16f*win,9f*win,11f*plant);
                    Offset(wristR,9f*win,12f*plant,-12f*arrive);
                    Drape(accent,14f*flick,7f*win,54f*plant-15f*flick);
                    break;
                case "mgla": // slip out of the mantle
                    turn=47f*arrive-15f*win;
                    Offset(chest,12f*arrive-3f*win,-11f*plant,-7f*win);
                    Offset(armL,-12f*win,11f*arrive,-21f*win);
                    Offset(armR,-18f*plant,-13f*arrive,16f*win);
                    Drape(tail,11f*flick,-24f*arrive,23f*plant);
                    break;
                case "lada": // low pounce and spread claws
                    turn=-29f*arrive+6f*win;
                    Offset(chest,18f*arrive+9f*plant-7f*win,0f,5f*win);
                    Offset(armL,-21f*plant-15f*win,11f*win,-20f*win);
                    Offset(armR,-21f*plant-15f*win,-11f*win,20f*win);
                    Offset(elbowL,-17f*arrive,6f*win,-7f*flick);
                    Offset(elbowR,-17f*arrive,-6f*win,7f*flick);
                    break;
            }
            Offset(root,0f,turn,0f);
            Offset(head,5f*plant-5f*win,-.44f*turn,0f);
            Drape(cloth,16f*arrive-7f*flick,0f,.39f*turn);
            Drape(hair,-11f*plant+5f*flick,0f,-.5f*turn);
        }
    }
}
