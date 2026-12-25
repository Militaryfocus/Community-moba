using Rubezh.Preview;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        private static void SetupNeutralArt(SkirmishView view)
        {
            var root = new GameObject("Neutral objectives");
            root.transform.SetParent(view.transform, false);
            var neutral = root.AddComponent<NeutralObjectiveView>();
            view.neutralView = neutral;
            neutral.neutralLayout = Require<TextAsset>(Imported + "ports/unity/Art/Map/arena_three_neutrals.json");
            const string map = Imported + "prototypes/ratibor_sandbox/assets/rubezh_v2/";
            neutral.healingCamp = NeutralModel(map + "neutral_green.glb");
            neutral.hasteCamp = NeutralModel(map + "neutral_cyan.glb");
            const string creatures=Imported+"ports/unity/Art/Map/Creatures/";
            neutral.purpleCamp=RequireCreature(creatures,"camp_purple");
            neutral.orangeCamp=RequireCreature(creatures,"camp_orange");
            neutral.smallCamp=RequireCreature(creatures,"camp_small");
            neutral.specialCamp=RequireCreature(creatures,"camp_special");
            neutral.turtleModel=RequireCreature(creatures,"turtle");
            neutral.spiritMaterial = Marker("RiverSpiritCrystal", new Color(.34f, .89f, .87f));
            neutral.spiritMaterial.EnableKeyword("_EMISSION");
            neutral.spiritMaterial.SetColor("_EmissionColor", new Color(.06f, .32f, .36f));
            EditorUtility.SetDirty(neutral.spiritMaterial);
            neutral.spiritRingMaterial = Marker("RiverSpiritHalo", new Color(.15f, .31f, .51f));
        }
        private static GameObject RequireCreature(string folder,string name)=>
            RequireAnimatedModel(folder+name+".glb",name,new[]{"idle","run","attack","death"},4);

        private static GameObject NeutralModel(string path)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            var prefab = Require<GameObject>(path);
            if (prefab.GetComponentInChildren<Renderer>(true) == null)
                throw new BuildFailedException($"Missing original camp model renderer: {path}");
            return prefab;
        }

    }
}
