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

        private static GameObject RequireCreature(string folder,string name)
        {
            var model=RequireAnimatedModel(folder+name+".glb",name,new[]{"idle","run","attack","death"},4);
            var original=model.GetComponentInChildren<SkinnedMeshRenderer>(true).sharedMesh;
            var dyes=original.colors;
            var points=original.vertices;
            var normals=original.normals;
            if(original.subMeshCount!=1 || original.GetIndexCount(0)>3200*3 ||
                original.vertexCount==0 || dyes.Length!=points.Length || normals.Length!=points.Length)
                throw new BuildFailedException("Incomplete creature enamel source "+name);

            // The authored GLBs carry linear colours. Bake a cool underside,
            // a painted top edge and one accent per species in the same sRGB
            // + material format as the wave. No per-creature texture pass.
            var painted=new Color32[points.Length];
            var hide=new Vector2[points.Length];
            var plates=name=="turtle"?new Vector2[points.Length]:null;
            bool lord=name=="lord_red" || name=="lord_blue";
            float rise=name switch
            {
                "camp_purple"=>.13f, "camp_orange"=>.08f, "camp_small"=>.12f,
                "camp_special"=>.095f, "turtle"=>.04f, _=>.06f
            };
            // Match the broad markings to the corresponding den in the
            // ground painting. These are linear dyes, before conversion to
            // the sRGB vertex palette shared with the mobile vanguard.
            var accent=name switch
            {
                "camp_purple"=>new Color(.51f,.21f,.82f),
                "camp_orange"=>new Color(.95f,.24f,.043f),
                "camp_small"=>new Color(.46f,.66f,.087f),
                "camp_special"=>new Color(.032f,.67f,.54f),
                "turtle"=>new Color(.16f,.53f,.36f),
                "lord_blue"=>new Color(.044f,.53f,.91f),
                _=>new Color(.92f,.127f,.061f)
            };
            float heel=lord?1.64f:name=="turtle"?.81f:.57f;
            for(int i=0;i<points.Length;i++)
            {
                var point=points[i];
                float height=Mathf.Clamp01(point.y/(lord?2.16f:.88f));
                float crest=Mathf.Clamp01((point.y-heel)/(lord?.51f:.26f));
                // Keep horizontal footprint, feet, body pivots, skin and clips.
                // Emphasise the ears, horns and mineral tips above the spine.
                points[i].y+=rise*crest*crest;
                // Sculpt the existing envelope continuously in rest space.
                // Coincident edges (including split-face seams) must agree.
                bool shell=name=="turtle";
                float envelope=Mathf.SmoothStep(0f,1f,(point.y-(lord?1.08f:.28f))/(lord?.94f:.46f));
                float shoulder=Mathf.Abs(point.x);
                float arch=point.z-shoulder*(shell?.22f:.57f);
                float ridge=.5f+.5f*Mathf.Cos((arch+.11f)*(lord?27f:shell?32f:41f));
                float lift=lord?.045f:name=="camp_purple"?.085f:name=="camp_small"?.052f:
                    name=="camp_special"?.068f:name=="camp_orange"?.039f:.034f;
                points[i].y+=envelope*lift*ridge*ridge;
                if(!shell)points[i].z-=envelope*ridge*lift*.56f;
                else
                {
                    // In rest space each scute curls into its neighbour.
                    // Split normals share the same crown, keel and seams.
                    float keel=Mathf.Clamp01(1f-shoulder*4.4f);
                    float scute=Mathf.Clamp01(1f-Mathf.Abs(arch+.08f)*2.1f)*envelope;
                    float tip=keel*keel*scute;
                    points[i].y+=tip*.097f+ridge*scute*.042f;
                    plates[i]=new Vector2(envelope,tip);
                }
                hide[i]=new Vector2(point.x*(shell?5.8f:lord?5f:7f),arch*(shell?5.3f:lord?4.6f:6.5f));
                var c=dyes[i];
                float up=Mathf.Clamp01(.49f+.51f*normals[i].y);
                float tone=.58f+.27f*height+.35f*up;
                float gleam=up*up*height;
                bool signal=lord?(c.r>.68f || c.b>.68f):name=="camp_purple"?c.b>.63f:
                    name=="camp_orange"?c.r>.79f && c.g<.27f:
                    name=="camp_special"?c.g>.78f:c.r>.89f && c.g>.42f;
                bool polished=lord?c.r>.43f && c.b<.19f:name=="turtle"?c.g>.31f:
                    name=="camp_special" || name=="camp_purple";
                // Two swept chevrons meet on the spine. Split into
                // scale-like arcs on the turtle and a single sash on the
                // lords. Keep eyes, sockets and metal trim legible.
                float across=Mathf.Abs(point.x);
                float band=lord?height-.61f+across*.42f:
                    name=="turtle"?Mathf.Sqrt(across*across+point.z*point.z)-.23f:
                    Mathf.Abs(point.z-.57f*across+.05f)-.15f;
                float stripe=Mathf.Clamp01(1f-Mathf.Abs(band)*(lord?9f:13f));
                if(!signal && !(lord && polished))
                {
                    float density=Mathf.Clamp01(height*1.9f-.52f)*up;
                    c=Color.Lerp(c,accent,density*(.087f+.52f*stripe));
                }
                if(shell && !signal)
                {
                    float rim=Mathf.Clamp01(1f-Mathf.Abs(band-.16f)*18f);
                    c=Color.Lerp(c,new Color(.87f,.52f,.16f),rim*envelope*.63f);
                    c=Color.Lerp(c,new Color(.14f,.948f,.849f),plates[i].y*.91f);
                }
                float key=Mathf.Clamp01(.49f+.39f*normals[i].x-.37f*normals[i].z);
                tone*=.88f+.22f*key;
                var colour=new Color(c.r*tone+.062f*gleam,c.g*tone+.032f*gleam,
                    c.b*tone+.031f*(1-up)).gamma;
                colour.a=signal?.92f:polished?.53f:.085f;
                painted[i]=colour;
            }
            var mesh=Object.Instantiate(original);
            mesh.name="Jade-Beast-"+name;
            mesh.vertices=points;
            mesh.colors32=painted;
            mesh.uv=hide;
            if(plates!=null)mesh.uv2=plates;
            mesh.RecalculateBounds();
            return VanguardModel(model,SaveVanguardMesh(mesh),JadeMaterial("BeastSkin"),4);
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
