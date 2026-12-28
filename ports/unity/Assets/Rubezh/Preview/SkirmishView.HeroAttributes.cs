using System;
using System.Collections.Generic;
using Rubezh.Simulation;
using UnityEngine;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private bool lobbyAttributesOpen, attributeBuild, attributeAlly;
        private int attributeLevel, comparisonChoice;
        private MatchEconomy.Config attributeRules;
        private readonly Dictionary<string, MatchEconomy> attributePlans = new Dictionary<string, MatchEconomy>();
        private readonly AttributeRow[] attributeRows = new AttributeRow[12];

        private readonly struct AttributeRow
        {
            public readonly string Name, Left, Right;
            public readonly float LeftFill, RightFill;
            public AttributeRow(string name, float a, float b, string format)
            {
                Name = name;
                Left = a.ToString(format);
                Right = b.ToString(format);
                // Each pair shares one scale. Two zeros leave both tracks empty.
                float top = Math.Max(a,b);
                LeftFill = top > 0f ? a/top : 0f;
                RightFill = top > 0f ? b/top : 0f;
            }
        }

        private void OpenHeroAttributes()
        {
            attributeRules ??= new MatchEconomy.Config(
                JsonUtility.FromJson<MatchEconomy.EconomyRules>(economyJson.text),
                JsonUtility.FromJson<MatchEconomy.ProgressionRules>(progressionJson.text),
                JsonUtility.FromJson<MatchEconomy.ItemRules>(itemsJson.text));
            comparisonChoice = (lobbyChoice + 1) % selectorSlots.Length;
            attributeLevel = 1;
            attributeBuild = attributeAlly = false;
            lobbyOrbit.Cancel();
            RefreshAttributes();
            lobbyAttributesOpen = true;
        }

        private HeroAttributes AttributeValues(int choice)
        {
            int slot = selectorSlots[choice];
            var hero = heroStats[slot];
            MatchEconomy build = null;
            if (attributeBuild && !attributePlans.TryGetValue(hero.role, out build))
            {
                build = MatchEconomy.ClassBuild(attributeRules, hero.role);
                attributePlans.Add(hero.role, build);
            }
            float guard = attributeAlly ? heroKits[slot].map_group_guard_reduction : 0f;
            return new HeroAttributes(attributeRules.Progression, attributeLevel, hero.hp_max,
                hero.attack_damage, hero.attack_cooldown, hero.attack_range, hero.move_speed, guard, build, heroKits[slot].id);
        }

        // Calculate and format only after a change, never for every GUI event.
        private void RefreshAttributes()
        {
            var a = AttributeValues(lobbyChoice);
            var b = AttributeValues(comparisonChoice);
            void Set(int i, string key, float left, float right, string format = "0.##") =>
                attributeRows[i] = new AttributeRow(Label(key),left,right,format);
            Set(0,"UNITY_LIVE_ATTACK",a.Attack,b.Attack);
            Set(1,"UNITY_LIVE_RATE",a.Rate,b.Rate);
            Set(2,"UNITY_ATTR_DPS",a.Dps,b.Dps,"0.#");
            Set(3,"UNITY_LIVE_RANGE",a.Range,b.Range);
            Set(4,"UNITY_LIVE_SPEED",a.Speed,b.Speed);
            Set(5,"UNITY_ATTR_CDR",a.CooldownReduction,b.CooldownReduction,"0.#%");
            Set(6,"SHOP_EFFECT_5",a.Armor,b.Armor);
            Set(7,"SHOP_EFFECT_2",a.MagicResist,b.MagicResist);
            Set(8,"UNITY_ATTR_GUARD",a.Guard,b.Guard,"0.#%");
            Set(9,"UNITY_LIVE_HP",a.Health,b.Health,"0.#");
            Set(10,"UNITY_ATTR_PHYSICAL",a.PhysicalHealth,b.PhysicalHealth,"0.#");
            Set(11,"UNITY_ATTR_MAGIC",a.MagicHealth,b.MagicHealth,"0.#");
        }

        private void ChangeComparison(int direction)
        {
            int count = selectorSlots.Length;
            if (count < 2) return;
            do comparisonChoice = (comparisonChoice + direction + count) % count;
            while (comparisonChoice == lobbyChoice);
            RefreshAttributes();
        }

        private void DrawAttributeHero(Rect area, float s, int choice, Color color)
        {
            BattleHud.Fill(area,new Color(.048f,.118f,.155f));
            DrawHeroPortrait(new Rect(area.x,area.y,area.height*1.25f,area.height),selectorSlots[choice],color);
            float x = area.x + area.height*1.25f + 14*s;
            PickerText(new Rect(x,area.y+4*s,area.xMax-x-8*s,38*s),selectorNames[choice],26,s,color);
            PickerText(new Rect(x,area.y+42*s,area.xMax-x-8*s,27*s),heroDetails[choice],16,s,LobbyCream);
            BattleHud.Fill(new Rect(area.x,area.yMax-2*s,area.width,2*s),color);
        }

        private void DrawHeroAttributes(Rect safe, float s)
        {
            var box = new Rect(safe.center.x-510*s,safe.center.y-342*s,1020*s,684*s);
            Rect At(float x,float y,float w,float h) => new Rect(box.x+x*s,box.y+y*s,w*s,h*s);
            BattleHud.Fill(new Rect(0,0,Screen.width,Screen.height),new Color(.01f,.025f,.045f,.84f));
            BattleHud.Fill(box,new Color(.019f,.051f,.084f,.99f));
            BattleHud.Fill(At(0,0,1020,2),BattleHud.Amber);

            if (LobbyButton(At(18,12,108,46),Label("HERO_SELECT_BACK"),18,s))
            { lobbyAttributesOpen=false; return; }
            PickerText(At(146,12,433,46),Label("UNITY_ATTRIBUTES"),27,s,LobbyCream);
            if (LobbyButton(At(590,12,194,46),Label("UNITY_ATTR_BARE"),18,s,chosen:!attributeBuild))
            { attributeBuild=false; RefreshAttributes(); }
            if (LobbyButton(At(790,12,212,46),Label("UNITY_ATTR_BUILD"),18,s,chosen:attributeBuild))
            { attributeBuild=true; RefreshAttributes(); }

            if (LobbyButton(At(540,72,54,76),"‹",32,s)) ChangeComparison(-1);
            if (LobbyButton(At(948,72,54,76),"›",32,s)) ChangeComparison(1);
            DrawAttributeHero(At(18,72,372,76),s,lobbyChoice,BattleHud.Amber);
            DrawAttributeHero(At(600,72,342,76),s,comparisonChoice,BattleHud.Cyan);
            PickerText(At(396,72,138,76),Label("UNITY_ATTR_COMPARE"),17,s,LobbyQuiet,TextAnchor.MiddleCenter);

            int max = attributeRules.Progression.MaxLevel;
            int next = attributeLevel;
            PickerText(At(20,159,102,46),Label("UNITY_ATTR_LEVEL"),18,s,LobbyQuiet);
            if (LobbyButton(At(125,159,55,46),"1",19,s)) next=1;
            if (LobbyButton(At(185,159,55,46),"−",24,s)) next--;
            if (LobbyButton(At(303,159,55,46),"+",24,s)) next++;
            if (LobbyButton(At(363,159,55,46),max.ToString(),19,s)) next=max;
            next = Math.Clamp(next,1,max);
            if (attributeLevel != next) { attributeLevel=next; RefreshAttributes(); }
            PickerText(At(240,159,63,46),attributeLevel.ToString(),25,s,BattleHud.Amber,TextAnchor.MiddleCenter);
            PickerText(At(428,159,360,46),Label(attributeBuild?"UNITY_ATTR_PLAN":"UNITY_ATTR_SOURCE"),
                16,s,LobbyQuiet,TextAnchor.MiddleCenter);
            if (LobbyButton(At(798,159,204,46),(attributeAlly?"✓  ":"")+Label("UNITY_ATTR_ALLY"),17,s,chosen:attributeAlly))
            { attributeAlly=!attributeAlly; RefreshAttributes(); }

            if (Event.current.type != EventType.Repaint) return;
            float y=215;
            for (int i=0; i<attributeRows.Length; ++i)
            {
                if (i==0 || i==6 || i==9)
                {
                    var color = i==0 ? BattleHud.Amber : i==6 ? BattleHud.Cyan : new Color(.46f,.9f,.71f);
                    string name = i==0 ? "UNITY_ATTR_OFFENSE" : i==6 ? "UNITY_ATTR_DEFENSE" : "UNITY_ATTR_SURVIVAL";
                    BattleHud.Fill(At(18,y,984,25),new Color(.051f,.121f,.161f));
                    PickerText(At(270,y,480,25),Label(name),18,s,color,TextAnchor.MiddleCenter);
                    y+=26;
                }
                var row = attributeRows[i];
                PickerText(At(375,y,270,27),row.Name,17,s,LobbyCream,TextAnchor.MiddleCenter);
                PickerText(At(285,y,86,27),row.Left,18,s,BattleHud.Amber,TextAnchor.MiddleRight);
                PickerText(At(649,y,86,27),row.Right,18,s,BattleHud.Cyan);
                var track = new Color(.095f,.177f,.212f);
                BattleHud.Fill(At(25,y+10,255,7),track);
                BattleHud.Fill(At(740,y+10,255,7),track);
                float left=255*row.LeftFill;
                if (left>0f) BattleHud.Fill(At(280-left,y+10,left,7),BattleHud.Amber);
                if (row.RightFill>0f) BattleHud.Fill(At(740,y+10,255*row.RightFill,7),BattleHud.Cyan);
                y+=27;
            }
            BattleHud.Fill(At(18,624,984,1),new Color(.21f,.36f,.42f));
            PickerText(At(18,628,984,24),Label("UNITY_ATTR_HINT"),16,s,LobbyQuiet,TextAnchor.MiddleCenter);
            PickerText(At(18,652,984,24),Label("UNITY_ATTR_NOTE"),16,s,LobbyQuiet,TextAnchor.MiddleCenter);
        }
    }
}
