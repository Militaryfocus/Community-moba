using UnityEditor;
using UnityEngine;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        private static Texture2D BuildEnamel() =>
            SaveAtlas("Enamel", "Jade Enamel", JadeEnamel.Bake());

        private static Texture2D SaveAtlas(string asset, string title, byte[] rgba)
        {
            var path=Generated+"/"+asset+".asset";
            var saved=AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            var tex=new Texture2D(1024,512,TextureFormat.RGBA32,false)
            {
                name=title, wrapMode=TextureWrapMode.Clamp, filterMode=FilterMode.Bilinear
            };
            tex.LoadRawTextureData(rgba);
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
