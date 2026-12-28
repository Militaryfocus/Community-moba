using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Rubezh.Preview
{
    public sealed class ArenaStartup : MonoBehaviour
    {
        public string sceneName;
        public Texture2D homeArt, sky, medals;
        public TextAsset lobbyTexts;

        private AsyncOperation loading;
        private Texture2D glow;
        private string title, caption, retry;

        private void Start()
        {
            LoadArena();
            int column = SkirmishView.LocaleColumn();
            string csv = lobbyTexts.text;
            title = ReadLabel(csv, "UNITY_LOBBY_NAME", column);
            caption = ReadLabel(csv, "UNITY_HOME_LOADING", column);
            retry = ReadLabel(csv, "UNITY_HOME_RETRY", column);
            glow = BuildGlow();
        }

        // Read just the three startup strings. A quoted comma stays in the same column.
        private static string ReadLabel(string csv, string key, int column)
        {
            int row = csv.IndexOf("\n" + key + ",", StringComparison.Ordinal);
            if (row < 0) return key;
            int end = csv.IndexOf('\n',row+1);
            if(end<0)end=csv.Length;
            var fields=SkirmishView.ReadTextLine(csv.Substring(row+1,end-row-1));
            return fields.Count==6 ? fields[column] : key;
        }

        private void LoadArena()
        {
            try
            {
                loading = SceneManager.LoadSceneAsync(sceneName, LoadSceneMode.Single);
            }
            catch (Exception error)
            {
                loading = null;
                Debug.LogWarning("Could not start arena loading: " + error.GetType().Name);
            }
        }

        private static Texture2D BuildGlow()
        {
            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
                { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = 2f * x / (size - 1) - 1f, v = 2f * y / (size - 1) - 1f;
                float fade = Mathf.Max(0, 1f - u * u - v * v);
                pixels[y * size + x] = new Color32(3, 11, 25, (byte)(245 * fade * fade));
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        private void OnDestroy()
        {
            if (glow != null) Destroy(glow);
        }

        private void OnGUI()
        {
            var safe = BattleHud.SafeArea;
            float s = Mathf.Min(safe.height / 720f, safe.width / 900f);
            float x = safe.center.x, y = safe.center.y;
            if (sky != null && Event.current.type==EventType.Repaint)
            {
                var old=GUI.color;
                GUI.color=new Color(.90f,.93f,.96f,1f);
                GUI.DrawTexture(new Rect(0,0,Screen.width,Screen.height),sky,ScaleMode.ScaleAndCrop);
                GUI.color=old;
            }
            var emblem = new Vector2(x, y - 94 * s);
            GUI.DrawTexture(new Rect(x-520*s,y-375*s,1040*s,850*s),glow);
            if(medals!=null)
                GUI.DrawTextureWithTexCoords(BattleHud.Centered(emblem,154*s),medals,new Rect(.5f,0f,.5f,.5f));
            var shadow=new Rect(safe.x,y-6*s,safe.width,78*s);
            BattleHud.Text(shadow,title,Mathf.RoundToInt(54*s),new Color32(2,9,17,255));
            BattleHud.Text(new Rect(safe.x, y - 9 * s, safe.width, 78 * s), title,
                Mathf.RoundToInt(54 * s), new Color32(255, 239, 194, 255));

            if (loading == null || (loading.isDone && !SceneManager.GetSceneByName(sceneName).isLoaded))
            {
                var button = new Rect(x - 135 * s, y + 97 * s, 270 * s, 70 * s);
                GUI.DrawTextureWithTexCoords(button, homeArt, new Rect(0, .75f, .5f, .25f));
                BattleHud.Text(button, retry, Mathf.RoundToInt(24 * s), new Color32(48, 29, 13, 255));
                if (GUI.Button(button, GUIContent.none, GUIStyle.none)) LoadArena();
                return;
            }

            var track = new Rect(x - 216 * s, y + 109 * s, 432 * s, Mathf.Max(3, 7 * s));
            BattleHud.Fill(new Rect(track.x-2*s,track.y-2*s,track.width+4*s,track.height+4*s),new Color32(186,134,64,255));
            BattleHud.Fill(track, new Color32(41, 72, 88, 255));
            track.width *= Mathf.Clamp01(loading.progress);
            BattleHud.Fill(track, new Color32(247, 200, 114, 255));
            if(track.width>1)
            {
                BattleHud.Fill(new Rect(track.x,track.y,track.width,2*s),new Color32(255,244,198,255));
                BattleHud.Fill(BattleHud.Centered(new Vector2(track.xMax,track.center.y),13*s),Color.white,true);
            }
            BattleHud.Text(new Rect(safe.x, y + 130 * s, safe.width, 41 * s), caption,
                Mathf.RoundToInt(21 * s), new Color32(223, 242, 255, 255));
        }
    }
}
