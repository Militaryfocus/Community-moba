#nullable enable
using System;
using System.Collections.Generic;
using Rubezh.Simulation;
using UnityEngine;

namespace Rubezh.Preview
{
    // Match-local HUD, deliberately separate from economy permissions and combat input.
    internal sealed class EconomyOverlay
    {
        private bool shopOpened;
        private uint feedbackUntil;
        private string feedback = "";
        private Vector2 scroll;
        private static Rect ShopButton(float scale)
        {
            Rect safe = BattleHud.SafeArea;
            return new Rect(safe.xMax - 164 * scale, safe.y + 12 * scale,
                148 * scale, 48 * scale);
        }
        private static Rect ShopPanel(float scale)
        {
            Rect safe = Screen.safeArea;
            float width = Mathf.Min(safe.width - 24 * scale, 550 * scale);
            float height = Mathf.Min(safe.height - 44 * scale, 430 * scale);
            return new Rect(safe.center.x - width * .5f, Screen.height - safe.center.y - height * .5f, width, height);
        }
        internal static Rect UpgradePanel(float scale)
        {
            Rect safe = Screen.safeArea;
            float width = Mathf.Min(safe.width - 24 * scale, 320 * scale);
            return new Rect(safe.xMax - width - 12 * scale, Screen.height - safe.yMax + 70 * scale, width, 108 * scale);
        }

        public bool BlocksPoint(Vector2 guiPoint, float scale, OfflineSkirmish sim, int player)
        {
            if (sim.Ended) return false;
            if (sim.Economy?.Enabled == true && (ShopButton(scale).Contains(guiPoint) || (shopOpened && ShopPanel(scale).Contains(guiPoint)))) return true;
            return sim.Upgrades?.Pending(player) != null && UpgradePanel(scale).Contains(guiPoint);
        }

        public void Draw(float scale, OfflineSkirmish sim, int player, Func<string, string> label, IReadOnlyList<string> skillNames)
        {
            if (sim.Ended) { shopOpened = false; return; }
            if (sim.Economy?.Enabled == true)
            {
                var money = label("BATTLE_SHOP_GOLD").Replace("%d", sim.Economy.Gold(player).ToString());
                var purse=ShopButton(scale);
                BattleHud.Purse(purse,label("BATTLE_SHOP"),money,shopOpened);
                if (GUI.Button(purse,GUIContent.none,GUIStyle.none))
                {
                    shopOpened = !shopOpened;
                    feedbackUntil = 0;
                    scroll = Vector2.zero;
                }
                if (shopOpened) DrawShop(scale, sim, player, label, sim.Economy);
            }
            if (sim.Upgrades?.Pending(player) is SkillUpgradeState.Offer offer)
                DrawUpgrade(scale, sim, player, offer, label, skillNames);
        }

        private GUIStyle? rowStyle, badgeStyle;
        private void DrawShop(float scale, OfflineSkirmish sim, int player, Func<string, string> label, MatchEconomy economy)
        {
            var panel=ShopPanel(scale);
            GUI.Box(panel,label("BATTLE_EQUIPMENT"));
            float inset=12*scale, inner=panel.width-2*inset;
            int columns=economy.SlotCount>3?3:economy.SlotCount;
            float cell=inner/Math.Max(1,columns);
            var badge=badgeStyle??=new GUIStyle(GUI.skin.box){alignment=TextAnchor.MiddleCenter,clipping=TextClipping.Clip};
            badge.fontSize=Math.Max(10,Mathf.RoundToInt(14*scale));
            for(int slot=0;slot<economy.SlotCount;slot++)
            {
                int id=economy.EquipmentAt(player,slot);
                string name="·";
                if(id>0)
                    foreach(var piece in economy.Items)
                        if(piece.id==MatchEconomy.BaseId(id))
                        {name=ItemName(label,piece)+(MatchEconomy.Upgraded(id)?" ★":"");break;}
                GUI.Box(new Rect(panel.x+inset+slot%columns*cell,panel.y+(29+slot/columns*27)*scale,cell,26*scale),name,badge);
            }
            float offset=(economy.SlotCount>3?90:64)*scale;
            var view=new Rect(panel.x+inset,panel.y+offset,inner,Math.Max(28*scale,panel.height-offset-70*scale));
            float row=(economy.NewGear?79:60)*scale;
            var content=new Rect(0,0,view.width-22*scale,Math.Max(view.height,row*economy.Items.Count));
            var style=rowStyle??=new GUIStyle(GUI.skin.button){wordWrap=true,alignment=TextAnchor.MiddleCenter};
            style.fontSize=Math.Max(10,Mathf.RoundToInt(14*scale));
            scroll=GUI.BeginScrollView(view,scroll,content,false,true);
            bool available=sim.CanShop(player),prev=GUI.enabled;
            int chosen=economy.ReforgedItem(player);
            for(int i=0;i<economy.Items.Count;i++)
            {
                var item=economy.Items[i];
                bool owned=economy.Owns(player,item.id);
                bool refine=economy.CanReforge&&chosen==0&&owned;
                int request=refine?MatchEconomy.ReforgeId(item.id):item.id;
                var reason=economy.Why(player,request);
                GUI.enabled=prev&&available&&reason==MatchEconomy.Refusal.None;
                string title=(refine?label("SHOP_REFORGE")+" · ":"")+ItemName(label,item)+(chosen==item.id?" ★":"");
                string price=label("BATTLE_SHOP_GOLD").Replace("%d",(refine?item.reforge_cost:item.price).ToString());
                string why=reason is MatchEconomy.Refusal.None or MatchEconomy.Refusal.Closed or MatchEconomy.Refusal.Unknown
                    ?"": " · "+label("SHOP_FAIL_"+reason.ToString().ToUpperInvariant());
                string details=Stats(label,item);
                if(!owned&&item.attack_damage>0f)
                    details+=$"  ({sim.BasicPreview(player):0.#} → {sim.BasicPreview(player,item.attack_damage):0.#})";
                if(economy.NewGear)
                    details+="\n"+label("SHOP_EFFECT_"+item.id)+" "+Effect(item,chosen==item.id?2:1)+
                        (refine?" → "+Effect(item,2):"");
                if(GUI.Button(new Rect(0,i*row,content.width,row-4*scale),title+" · "+price+why+"\n"+details,style))
                {
                    feedback=label(sim.TryBuyItem(player,request)?"BATTLE_SHOP_BOUGHT":"BATTLE_SHOP_REJECTED");
                    feedbackUntil=sim.TickIndex+MatchMotion.TickRate*2;
                }
            }
            GUI.enabled=prev;
            GUI.EndScrollView();
            string status=sim.TickIndex<feedbackUntil?feedback:!available?label("BATTLE_SHOP_AT_BASE"):
                chosen!=0?label("SHOP_FAIL_REFORGED"):economy.CanReforge?label("SHOP_REFINE_INFO"):"";
            GUI.Label(new Rect(panel.x+inset,panel.yMax-69*scale,inner,28*scale),status,badge);
            if(GUI.Button(new Rect(panel.x+inset,panel.yMax-40*scale,inner,32*scale),label("BATTLE_SHOP_CLOSE")))
                shopOpened=false;
        }

        private static string Effect(MatchEconomy.Item item,int rank)
        {
            var e=item.effect;
            string Percent(float amount)=>(amount*100*rank).ToString("0.#")+"%";
            return item.id switch
            {
                1=>Percent(e.life_steal),2=>(rank*e.magic_resist).ToString("0.#"),
                3=>Percent(e.shield_break)+" / "+(rank*e.flat_pierce).ToString("0.#"),
                4=>(rank*e.magic_power).ToString("0.#")+" / "+Percent(e.percent_pierce),
                5=>(rank*e.armor).ToString("0.#"),
                6=>Percent(e.anti_heal)+" · "+e.anti_heal_sec.ToString("0.#")+" s",
                7=>Percent(e.burst_resist),8=>Percent(e.attack_speed)+" / "+Percent(e.crit),
                9=>Percent(e.tenacity),_=>""
            };
        }

        private static void DrawUpgrade(float scale, OfflineSkirmish sim, int player, SkillUpgradeState.Offer offer,
            Func<string, string> label, IReadOnlyList<string> skillNames)
        {
            var skill = offer.Slot < skillNames.Count ? skillNames[offer.Slot] : label("BATTLE_UPGRADE_SKILL");
            DrawChoices(scale,label,skill,offer.Until,sim.TickIndex,
                sim.UpgradePreview(player,offer.Slot,SkillUpgradeState.Choice.Potency),
                sim.UpgradePreview(player,offer.Slot,SkillUpgradeState.Choice.Tempo),
                choice=>sim.ChooseUpgrade(player,offer.Level,choice));
        }

        internal static void DrawChoices(float scale,Func<string,string> label,string skill,uint until,uint tick,
            float power,float tempo,Action<SkillUpgradeState.Choice> choose)
        {
            if(until<=tick)return;
            var panel = UpgradePanel(scale);
            var seconds = (int)Math.Ceiling((until - tick) / (double)MatchMotion.TickRate);
            GUI.Box(panel, label("BATTLE_UPGRADE_OFFER").Replace("%s", skill).Replace("%d", seconds.ToString()));
            var width = (panel.width - 28 * scale) * .5f;
            string Delta(float n)=>((n-1f)*100f).ToString("+0.#;-0.#;0")+"%";
            if (GUI.Button(new Rect(panel.x + 10 * scale, panel.y + 45 * scale, width, 48 * scale), label("BATTLE_UPGRADE_POWER_SHORT")+"\n"+Delta(power)))
                choose(SkillUpgradeState.Choice.Potency);
            if (GUI.Button(new Rect(panel.xMax - width - 10 * scale, panel.y + 45 * scale, width, 48 * scale), label("BATTLE_UPGRADE_TEMPO_SHORT")+"\n"+Delta(tempo)))
                choose(SkillUpgradeState.Choice.Tempo);
        }

        private static string ItemName(Func<string, string> label, MatchEconomy.Item item) =>
            label("SHOP_ITEM_" + item.key.ToUpperInvariant());

        private static string Stats(Func<string, string> label, MatchEconomy.Item item)
        {
            var stats = new List<string>(4);
            if (item.hp != 0f) stats.Add(label("SHOP_STAT_HP").Replace("%.0f", item.hp.ToString("0")));
            if (item.attack_damage != 0f) stats.Add(label("SHOP_STAT_ATTACK_DAMAGE").Replace("%.0f", item.attack_damage.ToString("0")));
            if (item.move_speed != 0f) stats.Add(label("SHOP_STAT_MOVE_SPEED").Replace("%.2f", item.move_speed.ToString("0.00")));
            if (item.cooldown_reduction != 0f) stats.Add(label("SHOP_STAT_COOLDOWN_REDUCTION")
                .Replace("%.1f", (100 * item.cooldown_reduction).ToString("0.0")).Replace("%%", "%"));
            return string.Join("  ·  ", stats);
        }
    }
}
