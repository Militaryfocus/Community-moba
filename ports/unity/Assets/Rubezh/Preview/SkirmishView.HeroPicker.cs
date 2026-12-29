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
        private string[] heroClasses, heroDetails, heroReach, heroAdvice;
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
            heroReach = new string[selectorSlots.Length];
            heroAdvice = new string[selectorSlots.Length];
            for (int i = 0; i < selectorSlots.Length; i++)
            {
                int slot = selectorSlots[i];
                string role = heroStats[slot].role;
                heroReach[i] = Label(HeroCatalog.RangeKey(heroStats[slot].attack_range));
                heroClasses[i] = Label("ROLE_" + role.ToUpperInvariant());
                homeRoles[i] = Label("UNITY_LOBBY_" + role.ToUpperInvariant());
                string tipKey = "UNITY_PICK_TIP_" + heroKits[slot].id.ToUpperInvariant();
                heroAdvice[i] = shortText.TryGetValue(tipKey, out var tip) ? tip : homeRoles[i];
                heroDetails[i] = heroClasses[i];
                if (lobbyMapRoles)
                    heroDetails[i] += " · " + Label("UX_USUAL_POSITION") + " " + PositionLabel(ArenaRoles.ForClass(role));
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
        internal static void PickerText(Rect area, string value, float font, float s, Color tint,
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

        // A selected filter uses both color and a marker, leaving gold buttons
        // for the action that actually commits a choice.
        private bool PickerTab(Rect area, string title, float s, bool active, int icon=-1, int portrait=-1)
        {
            bool hit = HomeHit(area);
            BattleHud.Fill(area,active ? new Color(.07f,.22f,.28f,.98f) : PickerInk);
            if (active) BattleHud.Fill(new Rect(area.x,area.yMax-3*s,area.width,3*s),Sunlight);
            if (icon >= 0 || portrait >= 0)
            {
                float size = Mathf.Min(39*s,area.height-10*s);
                var tile = new Rect(area.x+6*s,area.center.y-size*.5f,size,size);
                if (portrait >= 0) DrawHeroPortrait(tile,portrait,Sunlight);
                else DrawIconTile(tile,IconPage(icon),icon);
                area.xMin += size+7*s;
            }
            PickerText(new Rect(area.x+6*s,area.y,area.width-12*s,area.height),title,19,s,
                active ? Sunlight : LobbyQuiet,TextAnchor.MiddleCenter);
            return hit;
        }

        private void DrawCategories(Rect area, float s)
        {
            int mode = heroCatalog.ByPosition ? 1 : 0;
            float gap = 4*s;
            float height = (area.height + gap) / heroCatalog.GroupCount - gap;
            for (int i = 0; i < heroCatalog.GroupCount; i++)
            {
                var tab = new Rect(area.x,area.y+i*(height+gap),area.width,height);
                bool available = heroCatalog.Count(i) != 0;
                if (available && HomeHit(tab)) FilterHeroes(heroCatalog.ByPosition,i);
                bool active = i == heroCatalog.Group;
                if (active)
                {
                    HomePlate(tab,false);
                    BattleHud.Fill(new Rect(tab.x,tab.y+5*s,3*s,tab.height-10*s),Sunlight);
                }
                else BattleHud.Fill(tab,PickerInk);
                PickerText(new Rect(tab.x+11*s,tab.y,tab.width-44*s,tab.height),
                    categoryLabels[mode][i],18,s,active ? Sunlight : available ? LobbyCream : LobbyQuiet);
                bool badge=i>0 && menuSigns!=null && tab.height>=43*s;
                if(badge) DrawMenuSign(new Rect(tab.xMax-30*s,tab.center.y-21*s,23*s,23*s),
                    (heroCatalog.ByPosition?6:0)+i-1);
                PickerText(new Rect(tab.xMax-33*s,badge?tab.center.y:tab.y,29*s,badge?tab.height*.5f:tab.height),
                    categoryCounts[mode][i],16,s,active ? Sunlight : LobbyQuiet,TextAnchor.MiddleCenter);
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
            if(epochPortraits!=null && slot<epochPortraits.Length && epochPortraits[slot]!=null &&
                (sim==null?EpochWears(heroKits[slot].id):activeHeroSlot==slot && epochBattleArt==heroKits[slot].id))
            {
                GUI.DrawTextureWithTexCoords(new Rect(area.center.x-w*.5f,area.y,w,area.height),
                    epochPortraits[slot],new Rect(.5f-source*2,0,source*4,1));
                return;
            }
            // Half a texel keeps bilinear filtering inside this tile even on large displays.
            float dx=1f/heroPortraits.width, dy=1f/heroPortraits.height;
            var uv = new Rect((icon%4+.5f)*.25f-source*.5f+.5f*dx, (2-icon/4)/3f+.5f*dy,
                source-dx, 1f/3f-dy);
            GUI.DrawTextureWithTexCoords(new Rect(area.center.x-w*.5f,area.y,w,area.height),heroPortraits,uv);
        }

        private void DrawHeroCard(Rect card, int cell, float s, bool detailed)
        {
            int index=heroCatalog.Choice(cell);
            if (HomeHit(card)) heroCatalog.SelectCell(cell);
            if (Event.current.type != EventType.Repaint) return;
            int slot=selectorSlots[index];
            bool selected=index==heroCatalog.Selected;
            var accent=selected ? Sunlight : SeaGlass;
            float rim=Mathf.Max(1f,(selected?3:1)*s);
            BattleHud.Fill(card,selected ? Sunlight : new Color(.16f,.31f,.36f));
            var face=new Rect(card.x+rim,card.y+rim,card.width-2*rim,card.height-2*rim);
            BattleHud.Fill(face,selected ? new Color(.16f,.12f,.09f) : PickerInk);
            if (detailed)
            {
                float w=Mathf.Min(face.width*.4f,face.height*1.25f);
                DrawHeroPortrait(new Rect(face.x,face.y,w,face.height),slot,accent);
                float left=face.x+w+14*s, width=face.xMax-left-12*s;
                PickerText(new Rect(left,face.y+10*s,width,38*s),selectorNames[index],25,s,
                    selected ? Sunlight : LobbyCream);
                PickerText(new Rect(left,face.y+48*s,width,30*s),heroDetails[index],18,s,SeaGlass);
                PickerText(new Rect(left,face.y+78*s,width,28*s),heroReach[index],17,s,LobbyQuiet);
            }
            else
            {
                var caption=new Rect(face.x,face.yMax-42*s,face.width,42*s);
                // Let the shoulders run underneath the nameplate. The face
                // gains space while both text lines keep their old bounds.
                DrawHeroPortrait(new Rect(face.x,face.y,face.width,caption.y-face.y+14*s),slot,accent);
                BattleHud.Fill(caption,selected?new Color(.14f,.092f,.045f,.92f):new Color(.02f,.06f,.09f,.92f));
                BattleHud.Fill(new Rect(caption.x,caption.y,caption.width,Mathf.Max(1,s)),
                    selected?Sunlight:new Color(.15f,.34f,.39f));
                PickerText(new Rect(caption.x+2*s,caption.y,caption.width-4*s,22*s),selectorNames[index],
                    18,s,selected ? Sunlight : LobbyCream,TextAnchor.MiddleCenter);
                PickerText(new Rect(caption.x+2*s,caption.y+22*s,caption.width-4*s,20*s),heroClasses[index],
                    15,s,selected ? Sunlight : LobbyQuiet,TextAnchor.MiddleCenter);
            }
            if (selected)
            {
                BattleHud.Fill(new Rect(face.xMax-18*s,face.y,18*s,3*s),Sunlight);
                BattleHud.Fill(new Rect(face.xMax-3*s,face.y,3*s,18*s),Sunlight);
                var mark=new Rect(face.x+3*s,face.y+3*s,22*s,22*s);
                BattleHud.Fill(mark,PickerInk);
                if (homeArt!=null) Emblem(mark,HomeIcon.Diamond);
                else PickerText(mark,"✓",16,s,Sunlight,TextAnchor.MiddleCenter);
            }
        }

        private bool DrawHeroCatalog(Rect safe, float left, float width, float s, bool training = false)
        {
            float top=safe.y+14*s;
            if (HomeButton(new Rect(left,top,106*s,54*s),Label("HERO_SELECT_BACK"),19,s))
                return false;
            float handWidth=Mathf.Min(214*s,width*.36f);
            var hand=new Rect(left+width-handWidth,top,handWidth,54*s);
            if (PickerTab(hand,Label(academyLeft?"UNITY_LEARN_LEFT":"UNITY_LEARN_RIGHT"),s,academyLeft)) SetLeftHanded(!academyLeft);
            PickerText(new Rect(left+118*s,top,width-handWidth-128*s,54*s),
                Label(!training && lobbyGallery?"UNITY_LOBBY_HEROES":"HERO_SELECT_TITLE"),29,s,LobbyCream);

            float modeW=0;
            if (lobbyMapRoles)
            {
                modeW=Mathf.Min(330*s,width*.57f);
                float half=(modeW-4*s)*.5f;
                if (PickerTab(new Rect(left,top+62*s,half,46*s),Label("UNITY_LOBBY_CLASSES"),s,
                    !heroCatalog.ByPosition) && heroCatalog.ByPosition) FilterHeroes(false,0);
                if (PickerTab(new Rect(left+half+4*s,top+62*s,half,46*s),Label("UNITY_LOBBY_POSITIONS"),s,
                    heroCatalog.ByPosition) && !heroCatalog.ByPosition) FilterHeroes(true,0);
            }
            if (heroCatalog.PageCount>1)
            {
                float x=left+width-174*s;
                if (HomeButton(new Rect(x,top+62*s,54*s,46*s),"‹",26,s) && heroCatalog.Page>0)
                    heroCatalog.TurnPage(-1);
                if (HomeButton(new Rect(x+120*s,top+62*s,54*s,46*s),"›",26,s) && heroCatalog.Page+1<heroCatalog.PageCount)
                    heroCatalog.TurnPage(1);
                PickerText(new Rect(x+54*s,top+62*s,66*s,46*s),
                    (heroCatalog.Page+1)+" / "+heroCatalog.PageCount,16,s,LobbyCream,TextAnchor.MiddleCenter);
            }
            else
                PickerText(new Rect(left+modeW+10*s,top+62*s,width-modeW-10*s,46*s),
                    Label(training?"DRILL_TITLE":pickStory?"STORY_MATCH_CHAPTER":"UNITY_LOBBY_MODE"),17,s,LobbyQuiet,TextAnchor.MiddleRight);

            var rail=new Rect(left,top+118*s,Mathf.Min(width*.265f,174*s),378*s);
            DrawCategories(rail,s);
            float gridX=rail.xMax+10*s,gridWidth=left+width-gridX;
            bool detailed=heroCatalog.VisibleCount<=3;
            int columns=detailed ? 1 : 4;
            float gap=6*s;
            float cell=(gridWidth+gap)/columns-gap;
            float row=(rail.height+gap)/3-gap;
            for (int i=0;i<heroCatalog.VisibleCount;i++)
            {
                var card=new Rect(gridX+(i%columns)*(cell+gap),rail.y+(i/columns)*(row+gap),cell,row);
                DrawHeroCard(card,i,s,detailed);
            }
            return true;
        }
    }
}
