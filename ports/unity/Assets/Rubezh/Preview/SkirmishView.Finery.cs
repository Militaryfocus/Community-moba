using Rubezh.Simulation;
using UnityEngine;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        public Mesh[] portraitFinery;
        public Material fineryMaterial;
        private HeroChoreography[] performanceRigs;

        // The extra pieces share the imported rest pose and all animation
        // tracks. Parent to the renderer, not to the moving pelvis or head.
        public static SkinnedMeshRenderer FinerySource(GameObject actor)
        {
            SkinnedMeshRenderer first=null;
            foreach(var skin in actor.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if(skin.sharedMesh==null)continue;
                if(skin.sharedMesh.name=="Granit-Jade-LOD0")return skin;
                if(first==null)first=skin;
            }
            return first;
        }

        public static SkinnedMeshRenderer PinFinery(SkinnedMeshRenderer source,Mesh layer,Material dye)
        {
            var obj=new GameObject(layer.name);
            obj.layer=source.gameObject.layer;
            obj.transform.SetParent(source.transform,false);
            var piece=obj.AddComponent<SkinnedMeshRenderer>();
            piece.sharedMesh=layer;
            piece.bones=source.bones;
            piece.rootBone=source.rootBone;
            var bounds=source.localBounds;
            bounds.Expand(.55f);
            piece.localBounds=bounds;
            piece.sharedMaterial=dye;
            piece.shadowCastingMode=source.shadowCastingMode;
            piece.receiveShadows=source.receiveShadows;
            return piece;
        }

        private void DressPortrait(GameObject actor,int slot)
        {
            if(portraitFinery==null || slot<0 || slot>=portraitFinery.Length ||
                portraitFinery[slot]==null || fineryMaterial==null)return;
            var source=FinerySource(actor);
            if(source!=null)PinFinery(source,portraitFinery[slot],fineryMaterial);
        }

        private void PresentCombatPose(int i,bool alive,int team,bool hit)
        {
            var rig=performanceRigs[i];
            if(rig==null)return;
            bool stunned=alive && (sim.VisualStatus(i)&OfflineSkirmish.KitVisualStatus.Stun)!=0;
            rig.Confirm(alive,team==sim.LocalTeam,stunned,hit);
        }

        private void FinishHeroPose(int i)
        {
            if(!sim.Ended || sim.FinalResult?.Winner is not int winner)return;
            var rig=performanceRigs[i];
            if(rig!=null && sim.PlayerAt(i).Alive)
            {
                if(legacy[i]!=null && legacy[i]["idle"]!=null)
                    legacy[i].CrossFade("idle",.24f);
                rig.Finish(sim.PlayerAt(i).Hero.Spec.Team==winner);
            }
        }
    }
}
