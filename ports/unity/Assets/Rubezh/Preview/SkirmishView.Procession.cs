using Rubezh.Simulation;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        public Mesh[] waveProps;
        public Material waveDye;
        private void WaveProp(ref Transform prop,Transform parent,int team,int index,bool active)
        {
            if(prop==null)
            {
                if(!active || waveProps==null || waveProps.Length!=4 || waveDye==null || (uint)team>1)return;
                var child=new GameObject(index==0?"Axle":"Standard");
                prop=child.transform;prop.SetParent(parent,false);
                child.AddComponent<MeshFilter>().sharedMesh=waveProps[team*2+index];
                var renderer=child.AddComponent<MeshRenderer>();
                renderer.sharedMaterial=waveDye;
                renderer.shadowCastingMode=ShadowCastingMode.Off;
                renderer.lightProbeUsage=LightProbeUsage.Off;
                renderer.reflectionProbeUsage=ReflectionProbeUsage.Off;
            }
            if(prop.gameObject.activeSelf!=active)prop.gameObject.SetActive(active);
        }

        private static readonly int ConvoyFinishId=Shader.PropertyToID("_ConvoyFinish");
        private static readonly int MarchId=Shader.PropertyToID("_BeastMarch");
        private static readonly int MarchVitalId=Shader.PropertyToID("_BeastVital");
        private MaterialPropertyBlock convoyFinish;

        // A single scratch block is copied by SetPropertyBlock. Inactive
        // pool entries get their full new finish before being shown again.
        private void DressConvoy(CreepActor actor,int id,bool promoted,bool late,float pulse,float kick,float hit)
        {
            if(!actor.Armor)return;
            convoyFinish??=new MaterialPropertyBlock();
            convoyFinish.Clear();
            if(actor.Lord)
            {
                convoyFinish.SetVector(MarchId,new Vector4(late?1:0,0,0,0));
                convoyFinish.SetVector(MarchVitalId,new Vector4(hit,kick,late?1:0,pulse));
            }
            else
            {
                float dye=((id*19)&7)/3.5f-1f;
                convoyFinish.SetVector(ConvoyFinishId,new Vector4(dye,promoted?.79f+.21f*pulse:0,kick,hit));
            }
            actor.Armor.SetPropertyBlock(convoyFinish);
        }

        private void PresentConvoy(CreepActor actor,int team,LaneCombat.CreepKind kind,bool promoted,float stride,
            float health,uint tick,uint shot,int id,Vector3 scale,bool continuous)
        {
            var tr=actor.Root.transform;
            bool wheels=kind is LaneCombat.CreepKind.Siege or LaneCombat.CreepKind.Enhanced;
            bool flag=promoted || kind==LaneCombat.CreepKind.Escort;
            WaveProp(ref actor.Wheels,tr,team,0,wheels);
            WaveProp(ref actor.Standard,tr,team,1,flag);
            if(!continuous){actor.Turn=0;actor.Impact=0;}
            if(continuous && health<actor.LastHp)actor.Impact=1f;
            actor.LastHp=health;
            float kick=shot==0 || shot>tick?0:Mathf.Clamp01(1f-(tick-shot)/7f);
            float hit=actor.Impact;
            actor.Impact=Mathf.Max(0,hit-.24f);
            bool ranged=kind is LaneCombat.CreepKind.Ranged or LaneCombat.CreepKind.EnhancedRanged;
            bool late=actor.Lord && scale.y>actor.BaseScale.y*1.1f;
            float cycle=tick*(wheels?.29f:ranged?.46f:actor.Lord?.35f:.54f)+(id%113)*2.7f;
            float sway=ArtMotion && stride>.001f?Mathf.Sin(cycle):0f;
            float pulse=ArtMotion?.5f+.5f*Mathf.Sin(cycle*.47f):0f;
            DressConvoy(actor,id,promoted,late,pulse,kick,hit);
            if(shot>actor.PlayedAttack && actor.Animation["attack"] is {} strike)
                strike.speed=ArtMotion?1f+.033f*((id+(int)shot)&3):1f;
            if(wheels && actor.Wheels!=null)
            {
                float radius=Mathf.Max(.08f,.222f*scale.y);
                actor.Turn=Mathf.Repeat(actor.Turn+Mathf.Min(.4f,stride)*Mathf.Rad2Deg/radius,360f);
                actor.Wheels.localPosition=new Vector3(0,.23f,-.03f);
                actor.Wheels.localScale=new Vector3(1,1,scale.y/Mathf.Max(.001f,scale.z));
                actor.Wheels.localRotation=Quaternion.AngleAxis(actor.Turn,Vector3.right);
            }
            if(flag && actor.Standard!=null)
            {
                float angle=ArtMotion?Mathf.Sin(cycle*.47f)*11f:0;
                actor.Standard.localScale=Vector3.one*(late?1.26f:promoted?1.08f:.94f);
                actor.Standard.localRotation=Quaternion.Euler(-3f+3f*sway-9f*kick,angle,3.8f*sway);
            }
            // Inputs are the presented pose and the visible unit's state only.
            // Angular offsets are reset by SetPositionAndRotation on every tick.
            if(!ArtMotion)return;
            float side=((id+(int)shot)&1)==0?-1f:1f;
            float sweep=Mathf.Sin(kick*Mathf.PI);
            float pitch=wheels?-7f*kick*kick:ranged?-4.2f*kick+1.9f*sweep:
                actor.Lord?8f*sweep-5f*kick:6f*sweep-3f*kick;
            float yaw=wheels?0f:side*sweep*(ranged?4.7f:actor.Lord?11f:8f);
            float tilt=sway*(wheels?.6f:ranged?3.3f:2.5f)+side*hit*2.9f;
            tr.rotation*=Quaternion.Euler(pitch-hit*6f,yaw,tilt);
        }

        private static void RetireConvoy(CreepActor actor,int id)
        {
            if(actor.Wheels!=null)actor.Wheels.gameObject.SetActive(false);
            if(actor.Standard!=null)actor.Standard.gameObject.SetActive(false);
            // Tilt the last visible pose only. Re-entry always sets an
            // absolute world pose and restores the authored model scale.
            if(ArtMotion)
            {
                float side=(id&1)==0?-1f:1f;
                float roll=actor.Lord?6f:((id&2)==0?9f:17f);
                actor.Root.transform.rotation*=Quaternion.Euler((id&4)==0?-6f:3f,side*12f,side*roll);
            }
            var fall=actor.Animation["death"];
            if(fall!=null)fall.speed=1f+(id%4)*.06f;
        }
    }
}
