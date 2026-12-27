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
    }
}
