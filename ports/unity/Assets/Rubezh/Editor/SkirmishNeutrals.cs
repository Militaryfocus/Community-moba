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
            neutral.spiritMaterial = Marker("RiverSpiritCrystal", new Color(.34f, .89f, .87f));
            neutral.spiritMaterial.EnableKeyword("_EMISSION");
            neutral.spiritMaterial.SetColor("_EmissionColor", new Color(.06f, .32f, .36f));
            EditorUtility.SetDirty(neutral.spiritMaterial);
            neutral.spiritRingMaterial = Marker("RiverSpiritHalo", new Color(.15f, .31f, .51f));
        }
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
