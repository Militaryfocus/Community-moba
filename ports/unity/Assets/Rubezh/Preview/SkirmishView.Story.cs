using UnityEngine;
using Rubezh.Simulation;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private bool pickStory, storyMatch;

        private void DrawStoryOpening()
        {
            if (Event.current.type != EventType.Repaint ||
                !MatchStory.ShowOpening(storyMatch, sim.TickIndex, MatchMotion.TickRate, sim.Ended)) return;
            var safe = BattleHud.SafeArea;
            float s = Scale;
            float clearance = Mathf.Max(Fight.MapTool(0).Right-safe.x, 280*s)+12*s;
            float w = Mathf.Min(safe.width-2*clearance, 660*s);
            var area = new Rect(safe.center.x-w*.5f, safe.y+114*s, w, 90*s);
            BattleHud.Fill(area,new Color(.01f,.044f,.078f,.88f));
            BattleHud.Fill(new Rect(area.x,area.y,area.width,2*s),Sunlight);
            PickerText(new Rect(area.x+8*s,area.y+6*s,w-16*s,30*s),
                Label("STORY_MATCH_CHAPTER"),20,s,Sunlight,TextAnchor.MiddleCenter);
            LobbyText(new Rect(area.x+10*s,area.y+37*s,w-20*s,48*s),Label("STORY_MATCH_INTRO"),16,s,LobbyCream);
        }
    }
}
