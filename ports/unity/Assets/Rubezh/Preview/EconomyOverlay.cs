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
        private const int PageSize = 3;
        private int page;
        private static Rect ShopButton(float scale)
        {
            Rect safe = BattleHud.SafeArea;
            return new Rect(safe.xMax - 164 * scale, safe.y + 12 * scale,
                148 * scale, 48 * scale);
        }
        private static Rect ShopPanel(float scale)
        {
            Rect safe = Screen.safeArea;
            float width = Mathf.Min(safe.width - 24 * scale, 600 * scale);
            float height = 526 * scale;
            // Keep the offer separate from the catalogue. Reserve the space
            // even before a level-up so item buttons never jump under a finger.
            var choices = UpgradePanel(scale);
            float x = Mathf.Min(safe.center.x - width * .5f, choices.x - 8 * scale - width);
            if (x < safe.x + 12 * scale)
                return new Rect(safe.center.x - width * .5f, choices.yMax + 6 * scale, width, height);
            return new Rect(x, Screen.height - safe.center.y - height * .5f, width, height);
        }
        internal static Rect UpgradePanel(float scale)
        {
            Rect safe = Screen.safeArea;
            float width = Mathf.Min(safe.width - 24 * scale, 348 * scale);
            return new Rect(safe.xMax - width - 12 * scale, Screen.height - safe.yMax + 70 * scale, width, 112 * scale);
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
                    page = -1;
                }
                if (shopOpened) DrawShop(scale, sim, player, label, sim.Economy);
            }
            if (sim.Upgrades?.Pending(player) is SkillUpgradeState.Offer offer)
                DrawUpgrade(scale, sim, player, offer, label, skillNames);
        }

        private GUIStyle? rowStyle, badgeStyle, actionStyle;
        private void DrawShop(float scale, OfflineSkirmish sim, int player, Func<string, string> label, MatchEconomy economy)
        {
            var panel=ShopPanel(scale);
            float inset=12*scale, inner=panel.width-2*inset;
            var badge=badgeStyle??=new GUIStyle(GUI.skin.box){alignment=TextAnchor.MiddleCenter,clipping=TextClipping.Clip};
            var style=rowStyle??=new GUIStyle(GUI.skin.label){wordWrap=true,alignment=TextAnchor.MiddleLeft};
            var button=actionStyle??=new GUIStyle(GUI.skin.button){wordWrap=true,alignment=TextAnchor.MiddleCenter};
            style.fontSize=badge.fontSize=button.fontSize=Math.Max(10,Mathf.RoundToInt(15*scale));
            string Gold(int value)=>label("BATTLE_SHOP_GOLD").Replace("%d",value.ToString());
            Rect Strip(float y,float height)=>new Rect(panel.x+inset,panel.y+(y+24)*scale,inner,height*scale);
            BattleHud.Fill(panel,new Color(.025f,.055f,.08f,.98f));
            BattleHud.Fill(new Rect(panel.x,panel.y,panel.width,2*scale),BattleHud.Amber);
            BattleHud.Text(new Rect(panel.x+inset,panel.y+4*scale,inner,28*scale),label("BATTLE_EQUIPMENT")+$"  {economy.OwnedCount(player)}/{economy.SlotCount}  ·  "+
                Gold(economy.Gold(player)),Mathf.RoundToInt(18*scale),BattleHud.Amber);

            if(sim.Upgrades is { Enabled:true } upgrades)
                for(int slot=0;slot<3;slot++)
                {
                    var path=upgrades.Chosen(player,slot);
                    string name=$"S{slot+1}  {RankLabel(upgrades.Rank(player,slot))}";
                    if(path!=SkillUpgradeState.Choice.None)
                    {
                        string kind=path==SkillUpgradeState.Choice.Potency?"BATTLE_UPGRADE_POWER_SHORT":"BATTLE_UPGRADE_TEMPO_SHORT";
                        name+="  "+label(kind)+" "+Delta(sim.UpgradePreview(player,slot,path));
                    }
                    BattleHud.Text(new Rect(panel.x+inset+inner*slot/3,panel.y+31*scale,inner/3,25*scale),
                        name,style.fontSize,BattleHud.Cyan);
                }

            int columns=Math.Min(3,economy.SlotCount);
            float cell=inner/Math.Max(1,columns);
            for(int slot=0;slot<economy.SlotCount;slot++)
            {
                int id=economy.EquipmentAt(player,slot);
                string name="·";
                if(id>0)
                    foreach(var piece in economy.Items)
                        if(piece.id==MatchEconomy.BaseId(id))
                        {name=ItemName(label,piece)+(MatchEconomy.Upgraded(id)?" ★":"");break;}
                GUI.Box(new Rect(panel.x+inset+slot%columns*cell,panel.y+(60+slot/columns*29)*scale,cell,28*scale),name,badge);
            }

            // Keep the catalogue in a fixed order even when vision changes
            // during a tap. The recommendation only opens the matching page.
            int recommended=sim.ShopDecision(player,out var reason);
            int pages=Math.Max(1,(economy.Items.Count+PageSize-1)/PageSize);
            int recommendedPage=0;
            string hint="";
            for(int i=0;i<economy.Items.Count&&recommended>0;i++)
            {
                var item=economy.Items[i];
                if(item.id!=MatchEconomy.BaseId(recommended))continue;
                string key=reason switch
                {
                    MatchEconomy.PurchaseReason.VisibleHealing=>"SHOP_HEALING",
                    MatchEconomy.PurchaseReason.VisibleMagic=>"SHOP_MAGIC",
                    MatchEconomy.PurchaseReason.VisibleAttack=>"SHOP_ATTACK",
                    MatchEconomy.PurchaseReason.Upgrade=>"SHOP_REFORGE",
                    _=>"SHOP_PLAN"
                };
                recommendedPage=i/PageSize;
                hint=label(key)+"  ·  "+ItemName(label,item)+"  ·  "+
                    Gold(MatchEconomy.Upgraded(recommended)?item.reforge_cost:item.price)+"  ›";
                break;
            }
            if(page<0||page>=pages)page=recommendedPage;
            if(hint.Length>0)
            {
                if(GUI.Button(Strip(98,43),hint,button))page=recommendedPage;
            }
            else GUI.Box(Strip(98,43),label("SHOP_FAIL_FULL"),badge);

            bool available=sim.CanShop(player),prev=GUI.enabled;
            int chosen=economy.ReforgedItem(player);
            for(int i=page*PageSize;i<Math.Min((page+1)*PageSize,economy.Items.Count);i++)
            {
                var item=economy.Items[i];
                var offer=economy.Offer(player,item.id);
                bool refine=MatchEconomy.Upgraded(offer.Request);
                bool owned=economy.Owns(player,item.id);
                var row=Strip(146+i%PageSize*87,82);
                bool suggested=offer.Request==recommended;
                BattleHud.Fill(row,suggested?new Color(.09f,.23f,.27f):new Color(.055f,.12f,.15f));
                if(suggested)BattleHud.Fill(new Rect(row.x,row.y,3*scale,row.height),BattleHud.Cyan);
                string details=ItemName(label,item)+(chosen==item.id?" ★":"")+"  ·  "+Gold(offer.Cost);
                details+="\n"+Stats(label,item);
                if(!owned&&item.attack_damage>0f)
                    details+=$"  ({sim.BasicPreview(player):0.#} → {sim.BasicPreview(player,item.attack_damage):0.#})";
                if(economy.NewGear)
                    details+="\n"+label("SHOP_EFFECT_"+item.id)+" "+Effect(item,chosen==item.id?2:1)+
                        (refine?" → "+Effect(item,2):"");
                float actionWidth=148*scale;
                GUI.Label(new Rect(row.x+9*scale,row.y,row.width-actionWidth-14*scale,row.height),details,style);
                string action=label(refine?"SHOP_REFORGE":"SHOP_BUY");
                if(offer.Reason==MatchEconomy.Refusal.Gold)
                    action+="\n"+label("SHOP_SHORT").Replace("%d",offer.Missing.ToString());
                else if(offer.Reason!=MatchEconomy.Refusal.None)
                    action=label("SHOP_FAIL_"+offer.Reason.ToString().ToUpperInvariant());
                GUI.enabled=prev&&available&&offer.Reason==MatchEconomy.Refusal.None;
                if(GUI.Button(new Rect(row.xMax-actionWidth,row.y+6*scale,actionWidth-6*scale,row.height-12*scale),action,button))
                {
                    feedback=label(sim.TryBuyItem(player,offer.Request)?"BATTLE_SHOP_BOUGHT":"BATTLE_SHOP_REJECTED");
                    feedbackUntil=sim.TickIndex+MatchMotion.TickRate*2;
                }
                GUI.enabled=prev;
            }
            string status=sim.TickIndex<feedbackUntil?feedback:!available?label("BATTLE_SHOP_AT_BASE"):
                chosen!=0?label("SHOP_FAIL_REFORGED"):economy.CanReforge?label("SHOP_REFINE_INFO"):"";
            BattleHud.Text(Strip(406,32),status,style.fontSize,BattleHud.Amber);
            var footer=Strip(442,48);
            float step=footer.width*.52f/pages;
            for(int i=0;i<pages;i++)
            {
                var tab=new Rect(footer.x+i*step,footer.y,step-5*scale,footer.height);
                if(GUI.Button(tab,(i+1).ToString(),button))page=i;
                if(i==page)BattleHud.Fill(new Rect(tab.x,tab.yMax-3*scale,tab.width,3*scale),BattleHud.Amber);
            }
            if(GUI.Button(new Rect(footer.x+step*pages,footer.y,footer.width-step*pages,footer.height),
                label("BATTLE_SHOP_CLOSE"),button))shopOpened=false;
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
            int level=sim.Economy!.Level(player);
            int rank=sim.Upgrades!.OfferedRank(offer.Slot,level);
            DrawChoices(scale,label,skill,offer.Until,sim.TickIndex,
                offer.Slot,level,offer.Level,rank,sim.Upgrades.RemainingGrowth(rank),
                sim.UpgradePreview(player,offer.Slot,SkillUpgradeState.Choice.Potency),
                sim.UpgradePreview(player,offer.Slot,SkillUpgradeState.Choice.Tempo),
                choice=>sim.ChooseUpgrade(player,offer.Level,choice));
        }

        private static string RankLabel(int rank)=>rank switch { 2=>"II", 3=>"III", 4=>"IV", _=>"I" };
        private static string Delta(float n)=>((n-1f)*100f).ToString("+0.#;-0.#;0")+"%";
        private static GUIStyle? choiceButton;

        internal static void DrawChoices(float scale,Func<string,string> label,string skill,uint until,uint tick,
            int slot,int level,int milestone,int rank,float growth,float power,float tempo,Action<SkillUpgradeState.Choice> choose)
        {
            if(until<=tick)return;
            var panel=UpgradePanel(scale);
            var seconds=(int)Math.Ceiling((until-tick)/(double)MatchMotion.TickRate);
            BattleHud.Fill(panel,new Color(.025f,.055f,.08f,.98f));
            BattleHud.Fill(new Rect(panel.x,panel.y,panel.width,2*scale),BattleHud.Amber);
            Rect Row(float y,float h)=>new Rect(panel.x+8*scale,panel.y+y*scale,panel.width-16*scale,h*scale);
            BattleHud.Text(Row(4,24),$"S{slot+1} · {skill}   {label("UNITY_SKILL_TIME").Replace("%d",seconds.ToString())}",
                Mathf.RoundToInt(17*scale),BattleHud.Amber);
            string Step(int r,int lv)=>RankLabel(r)+" ("+label("BATTLE_FINAL_LEVEL").Replace("%d",lv.ToString())+")";
            string path=label("UNITY_SKILL_RANK")+" "+Step(rank,level);
            if(growth>0f)path+=" → "+Step(SkillUpgradeState.FinalRank,milestone+SkillUpgradeState.FinalRank-2);
            BattleHud.Text(Row(28,21),path,Mathf.RoundToInt(15*scale),BattleHud.Cyan);

            var button=choiceButton??=new GUIStyle(GUI.skin.button){wordWrap=true,alignment=TextAnchor.MiddleCenter};
            button.fontSize=Math.Max(10,Mathf.RoundToInt(16*scale));
            var width=(panel.width-24*scale)*.5f;
            void Option(float x,string key,float start,float change,SkillUpgradeState.Choice kind)
            {
                string text=label(key)+"\n"+Delta(start);
                if(change!=0f)text+=" → "+Delta(start+change);
                if(GUI.Button(new Rect(x,panel.y+53*scale,width,51*scale),text,button))choose(kind);
            }
            Option(panel.x+8*scale,"BATTLE_UPGRADE_POWER_SHORT",power,growth,SkillUpgradeState.Choice.Potency);
            Option(panel.xMax-width-8*scale,"BATTLE_UPGRADE_TEMPO_SHORT",tempo,-growth,SkillUpgradeState.Choice.Tempo);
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
