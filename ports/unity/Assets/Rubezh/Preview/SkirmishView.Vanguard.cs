using Rubezh.Simulation;
using UnityEngine;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        public Mesh[] vanguardArmor;

        // The animation component and bones stay on the pooled instance.
        // Re-select the shell after *every* checkout, including a return to infantry.
        private void DressVanguard(SkinnedMeshRenderer skin, int team, LaneCombat.CreepKind kind)
        {
            if (skin == null || vanguardArmor == null || vanguardArmor.Length != 6 ||
                kind == LaneCombat.CreepKind.Lord || (uint)team > 1u) return;
            int role = kind switch
            {
                LaneCombat.CreepKind.Ranged or LaneCombat.CreepKind.EnhancedRanged => 1,
                LaneCombat.CreepKind.Siege or LaneCombat.CreepKind.Enhanced => 2,
                _ => 0
            };
            var shell = vanguardArmor[team * 3 + role];
            if (shell != null && skin.sharedMesh != shell) skin.sharedMesh = shell;
        }

        // Always subordinate to hit confirmations and telegraphs. The visual
        // marks follow checked-out, visible wave actors and never survive pool
        // release or a change of kind.
        private void WaveLights(uint tick,float extra)
        {
            if(lanes==null || !RichLight || rayVertices.Count>=quadLimit*3)return;
            int extras=12;
            foreach(var unit in lanes.Creeps)
            {
                if(extras<=0 || !roomForLight)break;
                if(unit.Health<=0 || !visibleCreepIds.Contains(unit.Id) ||
                    !creepActors.TryGetValue(unit.Id,out var actor) || !actor.Root.activeInHierarchy)continue;
                var tr=actor.Root.transform;
                var basePoint=tr.position;
                if(!InShot(basePoint))continue;
                var tint=unit.Team==sim.LocalTeam?new Color(.44f,.83f,1f,.76f):new Color(1f,.39f,.21f,.83f);
                if(unit.AttackTick>0 && tick-unit.AttackTick<5)
                {
                    float age=(tick-unit.AttackTick+extra)/5f;
                    var mouth=basePoint+Vector3.up*.83f+tr.forward*.54f;
                    tint.a*=1f-Mathf.Clamp01(age);
                    if(actor.Lord)
                    {
                        var arm=basePoint+Vector3.up*1.46f+tr.forward*(1.17f+age*.48f);
                        Motif(arm,ArenaSkillLight.Cut.Claw,tint,1.13f,1.35f-2.31f*age);
                        if(ArtMotion)DebrisWake(arm,tint,age,1.36f);
                    }
                    else if(unit.Kind is LaneCombat.CreepKind.Siege or LaneCombat.CreepKind.Enhanced)
                    {
                        Motif(mouth+tr.forward*(.17f+age*.31f),ArenaSkillLight.Cut.Flame,tint,.53f,.52f);
                        Spark(mouth,tint,.42f);
                        Shard(mouth+tr.forward*.25f,tr.forward*.33f,.118f,tint);
                    }
                    else if(unit.Kind is LaneCombat.CreepKind.Ranged or LaneCombat.CreepKind.EnhancedRanged)
                    {
                        var release=mouth+Vector3.up*.25f;
                        Motif(release+tr.forward*(age*.34f),ArenaSkillLight.Cut.Plume,tint,.36f,-.41f);
                        Spark(release,tint,.26f);
                    }
                    else
                    {
                        Motif(mouth,ArenaSkillLight.Cut.Claw,tint,.43f,1.04f-1.25f*age);
                        Shard(mouth,tr.right*.24f+Vector3.up*.22f,.054f,tint);
                    }
                    extras--;
                }
                if(unit.Kind==LaneCombat.CreepKind.Escort || unit.IsSummon || unit.Super || unit.Empowered || unit.Banner)
                {
                    var mark=basePoint+Vector3.up*(unit.IsSummon?.92f:1.55f);
                    var gold=new Color(1f,.77f,.24f,.86f);
                    if(unit.Kind==LaneCombat.CreepKind.Escort)
                    {
                        Shard(mark,rayRight*.18f,.048f,gold);
                        Shard(mark,rayUp*.20f,.053f,gold);
                    }
                    else if(unit.IsSummon)Shard(mark,rayRight*.145f,.069f,new Color(.43f,1f,.68f,.84f));
                    else Shard(mark,rayUp*.22f,.102f,gold);
                    extras--;
                }
            }
        }
    }
}
