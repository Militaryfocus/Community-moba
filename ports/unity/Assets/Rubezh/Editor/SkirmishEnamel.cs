using UnityEditor;
using UnityEngine;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        private static Texture2D BuildEnamel()
        {
            const string assetName="/Enamel.asset";
            var path=Generated+assetName;
            var saved=AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            var tex=new Texture2D(1024,512,TextureFormat.RGBA32,false)
            {
                name="Jade Enamel", wrapMode=TextureWrapMode.Clamp, filterMode=FilterMode.Bilinear
            };
            tex.LoadRawTextureData(JadeEnamel.Bake());
            tex.Apply(false,false);
            if(saved==null)
            {
                AssetDatabase.CreateAsset(tex,path);
                return tex;
            }
            EditorUtility.CopySerialized(tex,saved);
            Object.DestroyImmediate(tex);
            EditorUtility.SetDirty(saved);
            return saved;
        }
    }
}
