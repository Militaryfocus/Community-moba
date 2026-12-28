using System;
using UnityEngine;
using Rubezh.Simulation;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        public Texture2D heroPortraits;
        private HeroCatalog heroCatalog;
        private bool lobbyGallery;
        private string[] heroClasses, heroDetails;
        private string[][] categoryLabels, categoryCounts;
        private static GUIStyle pickerStyle;
        private static readonly GUIContent PickerContent = new GUIContent();
        private static readonly Color PickerInk = new Color(.018f,.05f,.085f,.92f);

        private void InitHeroCatalog()
        {
            heroCatalog = new HeroCatalog(Array.ConvertAll(selectorSlots, slot => heroStats[slot].role));
            heroClasses = new string[selectorSlots.Length];
            heroDetails = new string[selectorSlots.Length];
            homeRoles = new string[selectorSlots.Length];
            for (int i = 0; i < selectorSlots.Length; i++)
            {
                string role = heroStats[selectorSlots[i]].role;
                heroClasses[i] = Label("ROLE_" + role.ToUpperInvariant());
                homeRoles[i] = Label("UNITY_LOBBY_" + role.ToUpperInvariant());
                heroDetails[i] = heroClasses[i];
                if (lobbyMapRoles) heroDetails[i] += " · " + PositionLabel(ArenaRoles.ForClass(role));
            }

            categoryLabels = new string[2][];
            categoryCounts = new string[2][];
            for (int mode = 1; mode >= 0; mode--)
            {
                heroCatalog.Filter(mode == 1, 0, 0);
                categoryLabels[mode] = new string[heroCatalog.GroupCount];
                categoryCounts[mode] = new string[heroCatalog.GroupCount];
                for (int group = 0; group < heroCatalog.GroupCount; group++)
                {
                    categoryLabels[mode][group] = Label(HeroCatalog.LabelKey(mode == 1, group));
                    categoryCounts[mode][group] = heroCatalog.Count(group).ToString();
                }
            }
        }

        // Fit the actual translation, including the longer Filipino labels, in one line.
        private static void PickerText(Rect area, string value, float font, float s, Color tint,
            TextAnchor align = TextAnchor.MiddleLeft)
        {
            if (Event.current.type != EventType.Repaint) return;
            var style = pickerStyle ??= new GUIStyle(GUI.skin.label)
            {
                padding = new RectOffset(), fontStyle = FontStyle.Bold,
                wordWrap = false, clipping = TextClipping.Clip
            };
            style.alignment = align;
            style.normal.textColor = tint;
            style.fontSize = Mathf.Max(9, Mathf.RoundToInt(font * s));
            PickerContent.text = value;
            float width = style.CalcSize(PickerContent).x;
            if (width > area.width)
                style.fontSize = Mathf.Max(8, Mathf.FloorToInt(style.fontSize * area.width / width));
            while (style.fontSize > 8 && style.CalcSize(PickerContent).x > area.width)
                style.fontSize--;
            GUI.Label(area, PickerContent, style);
        }

        private void FilterHeroes(bool positions, int group)
        {
            heroCatalog.Filter(positions, group, heroCatalog.Selected);
        }

        private void DrawCategories(Rect area, float s)
        {
            int mode = heroCatalog.ByPosition ? 1 : 0;
            float gap = 5*s;
            float height = (area.height + gap) / heroCatalog.GroupCount - gap;
            for (int i = 0; i < heroCatalog.GroupCount; i++)
            {
                var tab = new Rect(area.x, area.y + i * (height + gap), area.width, height);
                bool active = i == heroCatalog.Group;
                bool available = heroCatalog.Count(i) != 0;
                if (available)
                {
                    if (LobbyButton(tab, "", 16, s, chosen:active) && !active)
                        FilterHeroes(heroCatalog.ByPosition, i);
                }
                else BattleHud.Fill(tab, PickerInk);
                if (active) BattleHud.Fill(new Rect(tab.x,tab.y,4*s,tab.height),BattleHud.Amber);
                var color = active ? BattleHud.Amber : available ? LobbyCream : LobbyQuiet;
                PickerText(new Rect(tab.x+12*s,tab.y,tab.width-47*s,tab.height),
                    categoryLabels[mode][i],18,s,color);
                PickerText(new Rect(tab.xMax-34*s,tab.y,30*s,tab.height),
                    categoryCounts[mode][i],16,s,active ? BattleHud.Amber : LobbyQuiet,TextAnchor.MiddleCenter);
            }
        }

        private void DrawHeroPortrait(Rect area, int slot, Color accent)
        {
            if (Event.current.type != EventType.Repaint) return;
            int icon = HeroCatalog.Portrait(heroKits[slot].id);
            if (heroPortraits == null || icon < 0)
            {
                DrawSigil(BattleHud.Centered(area.center, Mathf.Min(area.height,area.width)*.8f),
                    ArenaPresentation.SkillIcon(heroKits[slot].id,1),accent);
                return;
            }
            // Keep the entire head and crop only the shoulders on narrow displays.
            float w = Mathf.Min(area.width,area.height*1.25f);
            float source = w / (area.height*1.25f) * .25f;
            // Half a texel keeps bilinear filtering inside this tile even on large displays.
            var uv = new Rect((icon%4+.5f)*.25f-source*.5f+.5f/640, (2-icon/4)/3f+.5f/384,
                source-1f/640, 1f/3f-1f/384);
            GUI.DrawTextureWithTexCoords(new Rect(area.center.x-w*.5f,area.y,w,area.height),heroPortraits,uv);
        }

        private void DrawHeroCard(Rect card, int cell, float s, bool detailed)
        {
            int index = heroCatalog.Choice(cell);
            bool selected = index == heroCatalog.Selected;
            if (LobbyButton(card, "", 18, s, chosen:selected) && !selected) heroCatalog.SelectCell(cell);
            int slot = selectorSlots[index];
            var accent = selected ? BattleHud.Amber : BattleHud.Cyan;
            if (detailed)
            {
                float w = Mathf.Min(card.width*.4f, (card.height-6*s)*1.25f);
                DrawHeroPortrait(new Rect(card.x+3*s,card.y+3*s,w,card.height-6*s),slot,accent);
                float left=card.x+w+14*s, width=card.xMax-left-12*s;
                PickerText(new Rect(left,card.y+7*s,width,34*s),selectorNames[index],23,s,LobbyCream);
                PickerText(new Rect(left,card.y+42*s,width,25*s),heroDetails[index],16,s,accent);
                var kit = heroKits[slot];
                for (int j=0; j<3 && j<kit.skills.Length; j++)
                    DrawSigil(new Rect(left+j*45*s,card.yMax-46*s,39*s,39*s),
                        ArenaPresentation.SkillIcon(kit.id,j+1),j==2?BattleHud.Amber:BattleHud.Cyan,
                        fallback:kit.skills[j].kind);
            }
            else
            {
                var caption = new Rect(card.x+2*s,card.yMax-44*s,card.width-4*s,42*s);
                DrawHeroPortrait(new Rect(caption.x,card.y+3*s,caption.width,card.height-47*s),slot,accent);
                BattleHud.Fill(caption,PickerInk);
                PickerText(new Rect(caption.x,caption.y,caption.width,22*s),selectorNames[index],17,s,
                    selected ? BattleHud.Amber : LobbyCream,TextAnchor.MiddleCenter);
                PickerText(new Rect(caption.x,caption.y+21*s,caption.width,20*s),heroClasses[index],14,s,
                    selected ? BattleHud.Amber : LobbyQuiet,TextAnchor.MiddleCenter);
            }
            if (selected) BattleHud.Fill(new Rect(card.x,card.yMax-3*s,card.width,3*s),BattleHud.Amber);
        }

        private bool DrawHeroCatalog(Rect safe, float left, float width, float s, bool training = false)
        {
            float top = safe.y + 16*s;
            if (LobbyButton(new Rect(left,top,96*s,48*s),Label("HERO_SELECT_BACK"),18,s))
                return false;
            float handWidth = Mathf.Min(212*s,width*.36f);
            var hand = new Rect(left+width-handWidth,top,handWidth,48*s);
            if (LobbyButton(hand,(academyLeft?"✓  ":"")+Label("MENU_LEFT_HANDED"),16,s,chosen:academyLeft))
                SetLeftHanded(!academyLeft);
            PickerText(new Rect(left+108*s,top,width-handWidth-118*s,48*s),
                Label(!training && lobbyGallery?"UNITY_LOBBY_HEROES":"HERO_SELECT_TITLE"),29,s,LobbyCream);

            float modeW = 0;
            if (lobbyMapRoles)
            {
                modeW = Mathf.Min(244*s,width*.42f);
                float half = (modeW-6*s)*.5f;
                if (LobbyButton(new Rect(left,top+57*s,half,44*s),Label("UNITY_LOBBY_CLASSES"),16,s,
                    chosen:!heroCatalog.ByPosition) && heroCatalog.ByPosition) FilterHeroes(false,0);
                if (LobbyButton(new Rect(left+half+6*s,top+57*s,half,44*s),Label("UNITY_LOBBY_POSITIONS"),16,s,
                    chosen:heroCatalog.ByPosition) && !heroCatalog.ByPosition) FilterHeroes(true,0);
            }
            if (heroCatalog.PageCount > 1)
            {
                float x = left+width-160*s;
                if (LobbyButton(new Rect(x,top+57*s,48*s,44*s),"‹",26,s) && heroCatalog.Page>0)
                    heroCatalog.TurnPage(-1);
                if (LobbyButton(new Rect(x+112*s,top+57*s,48*s,44*s),"›",26,s) && heroCatalog.Page+1<heroCatalog.PageCount)
                    heroCatalog.TurnPage(1);
                PickerText(new Rect(x+48*s,top+57*s,64*s,44*s),
                    (heroCatalog.Page+1)+" / "+heroCatalog.PageCount,16,s,LobbyCream,TextAnchor.MiddleCenter);
            }
            else
                PickerText(new Rect(left+modeW+12*s,top+57*s,width-modeW-12*s,44*s),
                    Label(training?"DRILL_TITLE":pickStory?"STORY_MATCH_CHAPTER":"UNITY_LOBBY_MODE"),17,s,LobbyQuiet,TextAnchor.MiddleRight);

            var rail = new Rect(left,top+112*s,Mathf.Min(width*.29f,178*s),384*s);
            DrawCategories(rail,s);
            float gridX = rail.xMax+12*s, gridWidth = left+width-gridX;
            bool detailed = heroCatalog.VisibleCount <= 3;
            int columns = detailed ? 1 : 4;
            float gap = 7*s;
            float cell = (gridWidth+gap)/columns-gap;
            float row = (rail.height+gap)/3-gap;
            for (int i=0; i<heroCatalog.VisibleCount; i++)
            {
                var card = new Rect(gridX+(i%columns)*(cell+gap),rail.y+(i/columns)*(row+gap),cell,row);
                DrawHeroCard(card,i,s,detailed);
            }
            return true;
        }
    }
}
