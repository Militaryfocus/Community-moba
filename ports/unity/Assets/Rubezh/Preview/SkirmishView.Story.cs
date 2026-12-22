using UnityEngine;
using Rubezh.Simulation;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private bool pickStory, storyMatch;

        private void DrawStoryOpening()
        {
            if (!MatchStory.ShowOpening(storyMatch, sim.TickIndex, MatchMotion.TickRate, sim.Ended)) return;
            var safe = BattleHud.SafeArea;
            var w = Mathf.Min(safe.width * .7f, 630 * Scale);
            var panel = new Rect(safe.center.x - w / 2f, safe.y + 105 * Scale, w, 83 * Scale);
            GUI.Box(panel, GUIContent.none);
            GUI.Label(new Rect(panel.x, panel.y + 2 * Scale, w, 28 * Scale), Label("STORY_MATCH_CHAPTER"), StoryCopy(18, true));
            GUI.Label(new Rect(panel.x, panel.y + 28 * Scale, w, 49 * Scale), Label("STORY_MATCH_INTRO"), StoryCopy(16));
        }

        private GUIStyle StoryCopy(float size, bool accent = false)
        {
            var style = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter, fontSize = Mathf.Max(11, Mathf.RoundToInt(size * Scale)),
                wordWrap = true, padding = new RectOffset(8, 8, 0, 0), clipping = TextClipping.Clip
            };
            style.normal.textColor = accent ? BattleHud.Amber : Color.white;
            return style;
        }
    }
}
