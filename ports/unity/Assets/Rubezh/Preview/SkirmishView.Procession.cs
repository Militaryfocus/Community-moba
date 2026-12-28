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
            float cycle=tick*(wheels?.29f:kind==LaneCombat.CreepKind.Ranged?.46f:.54f)+id*2.7f;
            float sway=ArtMotion && stride>.001f?Mathf.Sin(cycle):0f;
            if(wheels && actor.Wheels!=null)
            {
                float radius=Mathf.Max(.08f,.222f*scale.y);
                actor.Turn=Mathf.Repeat(actor.Turn+Mathf.Min(.4f,stride)*Mathf.Rad2Deg/radius,360f);
                actor.Wheels.localPosition=new Vector3(0,.23f,-.03f);
                actor.Wheels.localScale=new Vector3(1,1,scale.y/Mathf.Max(.001f,scale.z));
                actor.Wheels.localRotation=Quaternion.AngleAxis(actor.Turn,Vector3.right);
            }
            if(flag && actor.Standard!=null)
                actor.Standard.localRotation=Quaternion.Euler(-3f+3f*sway,Mathf.Sin(cycle*.47f)*11f,3.8f*sway);
            // Inputs are the presented pose and the visible unit's state only.
            // Angular offsets are reset by SetPositionAndRotation on every tick.
            if(!actor.Lord && ArtMotion)
                tr.rotation*=Quaternion.Euler(-hit*6f-kick*kick*(wheels?7f:3f),0f,sway*(wheels?.6f:2.5f));
        }

        private static void RetireConvoy(CreepActor actor,int id)
        {
            if(actor.Wheels!=null)actor.Wheels.gameObject.SetActive(false);
            if(actor.Standard!=null)actor.Standard.gameObject.SetActive(false);
            var fall=actor.Animation["death"];
            if(fall!=null)fall.speed=1f+(id%4)*.06f;
        }
    }
}
