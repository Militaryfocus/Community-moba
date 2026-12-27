using Rubezh.Simulation;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private static readonly int SpireActionId=Shader.PropertyToID("_JadeAction");
        private static readonly int SpireCrestId=Shader.PropertyToID("_JadeCrest");
        private static readonly int SpireWardId=Shader.PropertyToID("_JadeWard");
        private SpireState[] spires;

        // Only presentation data that has already passed team visibility.
        // No target coordinates, combat references or independent shot clock.
        private sealed class SpireState
        {
            public MeshRenderer Renderer;
            public Mesh Mesh;
            public Material Material;
            public MaterialPropertyBlock Paint;
            public uint Tick, Shot;
            public float Health, Shield, Wear, Fire, Impact, Collapse;
            public bool Known, Alive, Dirty, Focus;
            public float Ward, Break;
        }

        private bool CanInspectStructure(int index,LaneObjectives.Building b) =>
            b.Team==sim.LocalTeam || !sim.UsesTeamVision ||
            sim.CanSeePoint(sim.LocalTeam,b.Position,lanes.KitBuildingRadius(index));

        private void PresentJadeSpire(int index)
        {
            var b=lanes.Objectives.BuildingAt(index);
            bool details=CanInspectStructure(index,b);
            uint tick=sim.TickIndex;
            uint shot=details && lanes.TryDefenseImpact(index,out uint fired,out _) ? fired : 0;
            bool focused=details && !ReadOnlyView && !b.IsCore && b.Team!=sim.LocalTeam &&
                lanes.TryLocalTowerThreat(index,sim,playerIndex,out _,out bool locked) && locked;
            bool guarded=details && (lanes.Objectives.IsProtected(index) || lanes.Objectives.GuardFraction(index,tick)>0f);
            PresentJadeSpire(index,tick,b.Team,b.IsCore?3:b.Tier,b.Health>0,
                details?b.Health:-1,b.MaxHealth,details?lanes.Objectives.ShieldAt(index,tick):0,shot,guarded,focused);
        }

        // A projected spectator consumes only the public building record.
        // In particular, health -1 is redaction, never a lethal hit.
        private void PresentJadeSpire(MapEntityView b,uint tick)
        {
            PresentJadeSpire(b.Id,tick,b.Team,b.Variant,(b.Flags&1)!=0,
                b.Health,b.MaxHealth,b.Shield,b.AttackAt,(b.Flags&2)!=0,false);
        }

        private void PresentJadeSpire(int index,uint tick,int team,int tier,bool alive,
            float health,float maxHealth,float shield,uint attackAt,bool guarded,bool focused)
        {
            if(spires==null)spires=new SpireState[structureMarkers.Length];
            var s=spires[index];
            if(s==null)
            {
                var obj=structureMarkers[index];
                var renderer=obj.GetComponent<MeshRenderer>();
                var filter=obj.GetComponent<MeshFilter>();
                s=spires[index]=new SpireState();
                if(!renderer||!filter||!renderer.sharedMaterial||
                    !renderer.sharedMaterial.HasProperty(SpireActionId))return;
                s.Renderer=renderer;s.Mesh=filter.sharedMesh;s.Material=renderer.sharedMaterial;
                s.Paint=new MaterialPropertyBlock();
                s.Paint.SetVector(SpireCrestId,team==0?
                    new Vector4(.075f,.81f,1f,tier):new Vector4(1f,.285f,.097f,tier));
                s.Dirty=true;
            }
            if(s.Paint==null)return;

            bool known=health>=0f && maxHealth>0f;
            bool continuous=known && s.Known && tick>=s.Tick && tick-s.Tick<=MatchMotion.TickRate;
            float wear=known?Mathf.Clamp01(1f-health/maxHealth):0;
            float ward=known && alive ? (shield>0f ? 1f : guarded ? .5f : 0f) : 0f;
            if(JadeResponse.Broken(continuous,alive && s.Alive,s.Ward>0f,ward>0f))
                s.Break=1f;
            if(!continuous || !alive || ward>0f)s.Break=0f;
            s.Dirty|=s.Ward!=ward || s.Focus!=focused;
            s.Ward=ward;s.Focus=focused;
            if(!continuous)
            {
                s.Fire=s.Impact=s.Collapse=0;
                s.Shot=0;
            }
            else if(s.Alive && !alive)
            {
                // The actual marker has already been disabled this tick.
                s.Collapse=.001f;
                s.Fire=0;
            }
            else if(alive && s.Alive && (health<s.Health || shield<s.Shield))
                s.Impact=1f;
            if(alive)s.Collapse=0;
            if(!known || !alive || attackAt==0 || attackAt>tick || tick-attackAt>9)
                s.Fire=0;
            else if(s.Shot!=attackAt)
            {
                s.Shot=attackAt;
                s.Fire=1f-(tick-attackAt)/10f;
            }
            s.Dirty|=s.Known!=known || s.Alive!=alive || s.Wear!=wear || !continuous && known;
            s.Health=known?health:0;
            s.Shield=known?shield:0;
            s.Wear=wear;s.Tick=tick;s.Alive=alive;s.Known=known;
        }

        private void AnimateJadeSpires()
        {
            if(spires==null)return;
            float dt=playbackPaused?0:Time.unscaledDeltaTime;
            foreach(var s in spires)
            {
                if(s==null || s.Paint==null || !s.Renderer)continue;
                if(!s.Dirty && s.Fire<=0 && s.Impact<=0 && s.Collapse<=0 && s.Break<=0)continue;
                s.Paint.SetVector(SpireActionId,new Vector4(s.Wear,s.Fire,s.Impact,s.Collapse));
                s.Paint.SetVector(SpireWardId,new Vector4(s.Ward,s.Focus?1:0,s.Break,0));
                if(s.Alive)s.Renderer.SetPropertyBlock(s.Paint);
                else if(s.Collapse>0f && battleCamera!=null)
                {
                    // Submit just the debris for this camera. The gameplay
                    // marker, collider state and navigation stay untouched.
                    Graphics.DrawMesh(s.Mesh,s.Renderer.localToWorldMatrix,s.Material,
                        s.Renderer.gameObject.layer,battleCamera,0,s.Paint,ShadowCastingMode.Off,
                        false,null,LightProbeUsage.Off);
                }
                s.Dirty=s.Fire>0 || s.Impact>0 || s.Break>0;
                s.Break=Mathf.Max(0,s.Break-dt/.48f);
                s.Fire=Mathf.Max(0,s.Fire-dt/.30f);
                s.Impact=Mathf.Max(0,s.Impact-dt/.21f);
                if(s.Collapse>0f)
                {
                    s.Collapse+=dt/.82f;
                    if(s.Collapse>=1f)s.Collapse=0f;
                }
            }
        }

        private void ResetJadeSpires()
        {
            if(spires==null)return;
            foreach(var s in spires)
                if(s!=null && s.Renderer)s.Renderer.SetPropertyBlock(null);
            spires=null;
        }
    }
}
