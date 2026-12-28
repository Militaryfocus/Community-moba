using System;
using System.Collections.Generic;
using Rubezh.Simulation;
using UnityEngine;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private enum ComparisonGear { None, Class, Personal }
        private ComparisonGear attributeGear;
        private bool lobbyAttributesOpen, attributeAlly, attributeDetails;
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
            attributeDetails = attributeAlly = false;
            attributeGear=ComparisonGear.None;
            lobbyOrbit.Cancel();
            RefreshAttributes();
            lobbyAttributesOpen = true;
        }

        private int AttributeStyle(int slot) => attributeGear==ComparisonGear.Personal ? ReadPlan(slot).Shop : 0;
        private string AttributeCondition => Label(attributeGear==ComparisonGear.None?"UNITY_ATTR_SOURCE":
            attributeGear==ComparisonGear.Personal?"UX_ATTR_PERSONAL_NOTE":"UNITY_ATTR_PLAN");

        private HeroAttributes AttributeValues(int choice)
        {
            int slot = selectorSlots[choice];
            var hero = heroStats[slot];
            MatchEconomy build = null;
            int style=AttributeStyle(slot);
            string key=hero.role+"."+style;
            if (attributeGear!=ComparisonGear.None && !attributePlans.TryGetValue(key, out build))
            {
                build = MatchEconomy.ClassBuild(attributeRules, hero.role,style);
                attributePlans.Add(key, build);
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
            var face=new Rect(area.x,area.y,Mathf.Min(area.height*1.25f,96*s),area.height);
            DrawHeroPortrait(face,selectorSlots[choice],color);
            float x=face.xMax+12*s, w=area.xMax-x-8*s;
            PickerText(new Rect(x,area.y+4*s,w,38*s),selectorNames[choice],26,s,color);
            string detail=attributeGear==ComparisonGear.None?heroDetails[choice]:
                heroClasses[choice]+"   ·   "+PlanChoice(7,AttributeStyle(selectorSlots[choice]));
            PickerText(new Rect(x,area.y+42*s,w,27*s),detail,17,s,LobbyCream);
            if (!attributeDetails)
                PickerText(new Rect(x,area.y+71*s,w,28*s),heroReach[choice],17,s,SeaGlass);
            BattleHud.Fill(new Rect(area.x,area.yMax-2*s,area.width,2*s),color);
        }

        private void DrawAttributeControls(Rect box,float s)
        {
            Rect At(float x,float w) => new Rect(box.x+x*s,box.y+159*s,w*s,46*s);
            int max=attributeRules.Progression.MaxLevel;
            int next=attributeLevel;
            PickerText(At(25,92),Label("UNITY_ATTR_LEVEL"),18,s,LobbyQuiet);
            if (HomeButton(At(122,51),"1",19,s)) next=1;
            if (HomeButton(At(177,51),"−",24,s)) next--;
            if (HomeButton(At(283,51),"+",24,s)) next++;
            if (HomeButton(At(338,51),max.ToString(),19,s)) next=max;
            var gear=attributeGear;
            bool ally=attributeAlly;
            if (PickerTab(At(400,140),Label("UNITY_ATTR_BARE"),s,gear==ComparisonGear.None)) gear=ComparisonGear.None;
            if (PickerTab(At(546,135),Label("PLAN_7_0"),s,gear==ComparisonGear.Class)) gear=ComparisonGear.Class;
            if (PickerTab(At(687,138),Label("UX_ATTR_PERSONAL"),s,gear==ComparisonGear.Personal)) gear=ComparisonGear.Personal;
            if (PickerTab(At(837,157),Label("UNITY_ATTR_ALLY"),s,ally)) ally=!ally;
            next=Math.Clamp(next,1,max);
            if (attributeLevel!=next || gear!=attributeGear || ally!=attributeAlly)
            {
                attributeLevel=next;
                attributeGear=gear;
                attributeAlly=ally;
                RefreshAttributes();
            }
            PickerText(At(228,55),attributeLevel.ToString(),25,s,Sunlight,TextAnchor.MiddleCenter);
        }

        private void DrawAttributeRow(Rect box,float s,float y,int index)
        {
            var row=attributeRows[index];
            float height=attributeDetails ? 27 : 65;
            float line=attributeDetails ? 7 : 12;
            Rect At(float x,float w) => new Rect(box.x+x*s,box.y+y*s,w*s,height*s);
            Rect Track(float x,float w) => new Rect(box.x+x*s,box.y+(y+(height-line)*.5f)*s,w*s,line*s);
            PickerText(At(375,270),row.Name,attributeDetails?17:22,s,LobbyCream,TextAnchor.MiddleCenter);
            PickerText(At(282,89),row.Left,attributeDetails?18:24,s,Sunlight,TextAnchor.MiddleRight);
            PickerText(At(649,89),row.Right,attributeDetails?18:24,s,SeaGlass);
            var track=new Color(.095f,.177f,.212f);
            BattleHud.Fill(Track(32,245),track);
            BattleHud.Fill(Track(743,245),track);
            float left=245*row.LeftFill;
            if (left>0f) BattleHud.Fill(Track(277-left,left),Sunlight);
            if (row.RightFill>0f) BattleHud.Fill(Track(743,245*row.RightFill),SeaGlass);
        }

        private void DrawHeroAttributes(Rect safe, float s)
        {
            var box=new Rect(safe.center.x-510*s,safe.center.y-342*s,1020*s,684*s);
            Rect At(float x,float y,float w,float h) => new Rect(box.x+x*s,box.y+y*s,w*s,h*s);
            if (!DrawHeroWindow(box,s,Label("UNITY_ATTRIBUTES"),ref attributeDetails))
            { lobbyAttributesOpen=false; return; }

            float portraitH=attributeDetails ? 72 : 106;
            if (HomeButton(At(530,78,58,portraitH),"‹",32,s)) ChangeComparison(-1);
            if (HomeButton(At(936,78,58,portraitH),"›",32,s)) ChangeComparison(1);
            DrawAttributeHero(At(26,78,354,portraitH),s,lobbyChoice,Sunlight);
            DrawAttributeHero(At(594,78,336,portraitH),s,comparisonChoice,SeaGlass);
            PickerText(At(387,78,136,portraitH),Label("UNITY_ATTR_COMPARE"),17,s,LobbyQuiet,TextAnchor.MiddleCenter);

            if (attributeDetails) DrawAttributeControls(box,s);
            if (Event.current.type!=EventType.Repaint) return;
            if (!attributeDetails)
            {
                // Keep the selected conditions visible when returning from Details.
                BattleHud.Fill(At(26,202,968,47),PickerInk);
                PickerText(At(42,202,222,47),Label("UNITY_ATTR_LEVEL")+" "+attributeLevel,19,s,Sunlight);
                PickerText(At(278,202,464,47),AttributeCondition,
                    19,s,LobbyCream,TextAnchor.MiddleCenter);
                if (attributeAlly)
                    PickerText(At(751,202,226,47),Label("UNITY_ATTR_ALLY"),19,s,SeaGlass,TextAnchor.MiddleRight);
                DrawAttributeRow(box,s,264,9);  // Health
                DrawAttributeRow(box,s,329,0);  // Basic attack
                DrawAttributeRow(box,s,394,2);  // DPS
                DrawAttributeRow(box,s,459,3);  // Reach
                DrawAttributeRow(box,s,524,4);  // Movement
                PickerText(At(28,608,964,44),Label("UNITY_ATTR_HINT"),18,s,LobbyQuiet,TextAnchor.MiddleCenter);
                return;
            }

            float y=211;
            for (int i=0;i<attributeRows.Length;i++)
            {
                if (i==0 || i==6 || i==9)
                {
                    var color=i==0 ? Sunlight : i==6 ? SeaGlass : new Color(.46f,.9f,.71f);
                    string name=i==0 ? "UNITY_ATTR_OFFENSE" : i==6 ? "UNITY_ATTR_DEFENSE" : "UNITY_ATTR_SURVIVAL";
                    BattleHud.Fill(At(26,y,968,24),new Color(.051f,.121f,.161f));
                    PickerText(At(270,y,480,24),Label(name),18,s,color,TextAnchor.MiddleCenter);
                    y+=25;
                }
                DrawAttributeRow(box,s,y,i);
                y+=27;
            }
            PickerText(At(28,612,964,24),AttributeCondition,
                16,s,SeaGlass,TextAnchor.MiddleCenter);
            PickerText(At(28,636,964,26),Label("UNITY_ATTR_NOTE"),16,s,LobbyQuiet,TextAnchor.MiddleCenter);
        }
    }
}
