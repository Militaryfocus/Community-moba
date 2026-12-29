using Rubezh.Simulation;
using UnityEngine;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        public Mesh[] portraitFinery,epochFinery;
        private string epochBattleArt;
        private int epochBattleLevel;
        public Material fineryMaterial;
        public Material[] epochFabrics;
        public Texture2D[] epochPortraits;
        public static int CostumeCell(string id)=>HeroCatalog.Portrait(id);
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

        private void DressEpoch(GameObject actor,int slot,bool portrait=false)
        {
            if(!portrait)
            {
                epochBattleArt=null;
                weatherOffset=(recording?.Seed??(replayPlayback!=null?lastReplay?.Seed:0)??0)%6;
                epochBattleLevel=ReadOnlyView?0:EpochLevel(heroKits[slot].id);
                if(ReadOnlyView)return;
            }
            if(EpochWears(heroKits[slot].id) && AttachAttire(actor,slot) && !portrait)
                epochBattleArt=heroKits[slot].id;
        }

        private void DressUnlocked(GameObject actor,int slot)
        {
            if(EpochLevel(heroKits[slot].id)>=7)AttachAttire(actor,slot);
        }

        private bool AttachAttire(GameObject actor,int slot)
        {
            if(epochFinery==null || slot<0 || slot>=epochFinery.Length || epochFinery[slot]==null ||
                epochFabrics==null || slot>=epochFabrics.Length || epochFabrics[slot]==null)return false;
            var source=FinerySource(actor);
            if(source==null)return false;
            var layer=PinFinery(source,epochFinery[slot],epochFabrics[slot]);
            // The crescent spines extend a little above and behind the bind pose.
            var bounds=layer.localBounds;
            bounds.Encapsulate(epochFinery[slot].bounds);
            layer.localBounds=bounds;
            return true;
        }

        private void DressPortrait(GameObject actor,int slot,bool personal=true)
        {
            if(portraitFinery==null || slot<0 || slot>=portraitFinery.Length ||
                portraitFinery[slot]==null || fineryMaterial==null)return;
            var source=FinerySource(actor);
            if(source!=null)PinFinery(source,portraitFinery[slot],fineryMaterial);
            if(personal)DressEpoch(actor,slot,true);
        }

        private void PresentCombatPose(int i,bool alive,int team,bool hit)
        {
            var rig=performanceRigs[i];
            if(rig==null)return;
            if(i==playerIndex)rig.Laureate=epochBattleLevel>=6;
            var frame=sim.PlayerAt(i);
            if(i==playerIndex)
            {
                float look=0f;
                if(alive && !ReadOnlyView && selectedTarget.Active && ArtMotion &&
                    sim.AttackPreview(i,selectedTarget,out var point,out _) && sim.CanSeePoint(sim.LocalTeam,point))
                {
                    var offset=point-frame.Hero.Position;
                    var local=Quaternion.Inverse(rig.transform.rotation)*new Vector3(offset.X,0,offset.Y);
                    if(local.sqrMagnitude>.0001f)look=Mathf.Atan2(local.x,local.z)*Mathf.Rad2Deg;
                }
                rig.Look(look);
            }
            var status=sim.VisualStatus(i);
            bool stunned=alive && (status&OfflineSkirmish.KitVisualStatus.Stun)!=0;
            rig.Condition.Confirm(frame.Health/Mathf.Max(1f,sim.MaxHealth(i)),frame.LastShot,sim.TickIndex,
                frame.Shield>0f,(status&OfflineSkirmish.KitVisualStatus.Root)!=0,
                (status&OfflineSkirmish.KitVisualStatus.Taunt)!=0,
                (status&OfflineSkirmish.KitVisualStatus.Slow)!=0,
                (status&OfflineSkirmish.KitVisualStatus.Guard)!=0,hit);
            rig.Confirm(alive,team==sim.LocalTeam,stunned,hit);
        }

        private void FinishHeroPose(int i)
        {
            if(!sim.Ended || sim.FinalResult?.Winner is not int winner)return;
            var rig=performanceRigs[i];
            if(rig!=null && sim.PlayerAt(i).Alive)
                rig.Finish(sim.PlayerAt(i).Hero.Spec.Team==winner,legacy[i]);
        }
    }
}
