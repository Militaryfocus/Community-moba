#nullable enable
using System;
using System.Collections.Generic;
using Rubezh.Simulation;
using UnityEngine;

namespace Rubezh.Preview
{
    // Match-local HUD, deliberately separate from economy permissions and combat input.
    internal sealed partial class EconomyOverlay
    {
        internal Texture2D? Art { get; set; }
        internal Texture2D? ItemsC, ItemsD;
        private bool shopOpened, attributesOpened;
        private float feedbackUntil;
        private string feedback = "";
        private int inspected, page;
        private const int PageSize = 9;
        private MatchEconomy? activeWallet;
        private MatchEconomy.Order? order;
        private MatchEconomy.Continuations? branches;
        private float xpUntil;
        private int xpRoute=-1;
        private Rect xpHit;
        internal void PlaceXpBar(Rect area)=>xpHit=area;
        private static Rect ExperienceCard(float s)
        {
            var safe=BattleHud.SafeArea;
            return new Rect(safe.center.x-242*s,safe.y+108*s,484*s,158*s);
        }
        private void Experience(float s,OfflineSkirmish sim,int player,Func<string,string> label,MatchEconomy shop)
        {
            if(!sim.PlayerAt(player).Alive||double.IsInfinity(shop.RemainingXp(player))){xpUntil=0;return;}
            if(xpHit.width>0&&GUI.Button(xpHit,GUIContent.none,GUIStyle.none))
            {
                xpUntil=Time.unscaledTime+6f;
                xpRoute=ArenaRoles.Route(sim.PositionRole(player)??ArenaRole.Mid);
            }
            if(Time.unscaledTime>=xpUntil)return;
            var panel=ExperienceCard(s);
            BattleHud.Fill(panel,Ink);
            Rect Row(int y)=>new Rect(panel.x+4*s,panel.y+y*s,panel.width-8*s,34*s);
            string Name(int i)=>label(i==0?"UNITY_POSITION_EXP":i==2?"UNITY_POSITION_GOLD":"UNITY_POSITION_MID");
            for(int i=0;i<3;i++)
                if(ActionButton(new Rect(panel.x+(4+i*159)*s,panel.y+4*s,155*s,42*s),Name(i),s,active:xpRoute==i,art:Art))
                {xpRoute=i;xpUntil=Time.unscaledTime+6f;}
            var wave=sim.VisibleLaneXp(player,xpRoute);
            double missing=shop.RemainingXp(player);
            string Part(string key,double gain)=>label(key)+" +"+gain.ToString("0.#")+" → "+Math.Max(0,missing-gain).ToString("0.#");
            Caption(Row(48),label("FIELDPLAN_NEED")+" "+missing.ToString("0.#")+" XP   ·   "+label("FIELDPLAN_WAIT")+
                " "+shop.PassiveSeconds(player,sim.TickIndex).ToString("0.#")+" s",17,s,Gold);
            Caption(Row(82),Part("FIELDPLAN_SOLO",wave.Solo)+"    /    "+Part("FIELDPLAN_TEAM",wave.Shared),16,s,Cream);
            Caption(Row(116),label("FIELDPLAN_STAY")+" "+shop.XpShareRadius+" m   × "+wave.Count,15,s,Quiet);
        }
        internal bool IsOpen => shopOpened;
        internal bool BackIfOpen()
        {
            if(branches!=null){branches=null;return true;}
            if(comparing){comparing=false;return true;}
            if (!attributesOpened) return CloseIfOpen();
            attributesOpened=false;
            return true;
        }

        internal bool CloseIfOpen()
        {
            if (!shopOpened) return false;
            branches=null;
            shopOpened = attributesOpened = comparing = false;
            feedbackUntil = 0;
            inspected = page = 0;
            return true;
        }

        internal bool QuickEnabled { get; set; }
        private int quickRequest;
        private string quickTitle="",quickCost="",quickReceipt="";
        private float quickArmedUntil,quickRefresh,quickReceiptUntil,hitUntil,previousHp;
        private static Rect QuickButton()=>BattleHud.Bounds(BattleHud.Layout().QuickAction);

        // Keep a recommendation stable between the two taps. A different offer,
        // incoming damage or another panel always disarms the previous purchase.
        internal bool CancelQuick()
        {
            bool armed=Time.unscaledTime<quickArmedUntil;
            quickArmedUntil=0;
            return armed;
        }

        private void DrawQuick(float s,OfflineSkirmish sim,int player,Func<string,string> label,MatchEconomy economy)
        {
            float now=Time.unscaledTime;
            var me=sim.PlayerAt(player);
            if(me.Health<previousHp){hitUntil=now+1.5f;CancelQuick();}
            previousHp=me.Health;
            if(!me.Alive || !sim.CanShop(player)){quickRequest=0;CancelQuick();return;}
            var rect=QuickButton();
            if(now<hitUntil || now<quickReceiptUntil)
            {
                BattleHud.Fill(rect,now<hitUntil?new Color(.44f,.09f,.05f):Ink);
                Caption(rect,now<hitUntil?label("UX_DAMAGE"):quickReceipt,16,s,Cream);
                return;
            }
            if(now>=quickRefresh && now>=quickArmedUntil)
            {
                quickRefresh=now+.25f;
                int request=order?.Next()??sim.ShopDecision(player,out _);
                if(request==0 || economy.Why(player,request)!=MatchEconomy.Refusal.None)quickRequest=0;
                else if(request!=quickRequest)
                {
                    quickRequest=0;
                    foreach(var item in economy.Items)
                    {
                        if(item.id!=MatchEconomy.BaseId(request))continue;
                        quickRequest=request;
                        bool refine=MatchEconomy.Upgraded(request);
                        quickTitle=ItemName(label,item)+(refine?" ★":"");
                        quickCost=label(refine?"UNITY_SHOP_REFORGE":"SHOP_BUY")+" · "+(refine?item.reforge_cost:item.price);
                        break;
                    }
                }
            }
            if(quickRequest==0)return;
            bool confirm=now<quickArmedUntil;
            if(!ActionButton(rect,quickTitle,s,confirm?label("UX_CONFIRM_BUY"):quickCost,buy:confirm,art:Art,shop:this,itemId:MatchEconomy.BaseId(quickRequest)))return;
            if(!confirm){quickArmedUntil=now+2.5f;return;}
            bool bought=sim.TryBuyItem(player,quickRequest);
            quickReceipt=label(bought?"BATTLE_SHOP_BOUGHT":"BATTLE_SHOP_REJECTED");
            quickReceiptUntil=now+1.4f;
            quickRequest=0;
            CancelQuick();
        }

        private static Rect ShopButton()=>BattleHud.Bounds(BattleHud.Layout().Shop);

        private static Rect ShopPanel(float scale)
        {
            Rect safe = BattleHud.SafeArea;
            // Keep the offer area free even when there is no pending rank.
            float width = Mathf.Min(safe.width-384*scale,790*scale);
            float x = Mathf.Min(safe.center.x-width*.5f,UpgradePanel(scale).x-12*scale-width);
            return new Rect(x,safe.center.y-301*scale,width,602*scale);
        }

        internal static Rect UpgradePanel(float scale)=>BattleHud.Bounds(BattleHud.Layout().Upgrade);

        public bool BlocksPoint(Vector2 guiPoint, float scale, OfflineSkirmish sim, int player)
        {
            if (sim.Ended) return false;
            if(sim.Training?.Lesson==null&&sim.PlayerAt(player).Alive&&
                (xpHit.Contains(guiPoint)||Time.unscaledTime<xpUntil&&ExperienceCard(scale).Contains(guiPoint)))return true;
            if (sim.Training?.Lesson==null && (shopOpened || (sim.Economy?.Enabled==true && ShopButton().Contains(guiPoint)))) return true;
            if (QuickEnabled && QuickButton().Contains(guiPoint) && sim.PlayerAt(player).Alive && sim.CanShop(player) &&
                (quickRequest!=0 || Time.unscaledTime<hitUntil || Time.unscaledTime<quickReceiptUntil))return true;
            return sim.Upgrades?.Pending(player) != null && UpgradePanel(scale).Contains(guiPoint);
        }

        public void Draw(float scale, OfflineSkirmish sim, int player, Func<string, string> label, IReadOnlyList<string> skillNames)
        {
            if (sim.Ended) { CloseIfOpen(); return; }
            if (sim.Training?.Lesson==null && sim.Economy?.Enabled == true)
            {
                if(activeWallet!=sim.Economy)
                {
                    activeWallet=sim.Economy;order=null;branches=null;quickRequest=0;
                    quickRefresh=quickReceiptUntil=hitUntil=xpUntil=previousHp=0;CancelQuick();
                }
                if (!shopOpened) Experience(scale,sim,player,label,sim.Economy);
                if (shopOpened) BattleHud.Fill(new Rect(0,0,Screen.width,Screen.height),new Color(.01f,.025f,.045f,.74f));
                var money = label("BATTLE_SHOP_GOLD").Replace("%d", sim.Economy.Gold(player).ToString());
                var purse=ShopButton();
                BattleHud.Fill(purse,Ink);
                var art=new Rect(purse.x,purse.center.y-24*scale,purse.width,48*scale);
                BattleHud.Purse(art,label("BATTLE_SHOP"),money,shopOpened);
                if (GUI.Button(purse,GUIContent.none,GUIStyle.none))
                {
                    if (!CloseIfOpen()){CancelQuick();shopOpened=true;}
                    return;
                }
                if (shopOpened) DrawShop(scale,sim,player,label,sim.Economy);
                else if(QuickEnabled)DrawQuick(scale,sim,player,label,sim.Economy);
            }
            if (sim.Upgrades==null)return;
            if (watchingSlot>=0 && sim.Upgrades.Chosen(player,watchingSlot)!=SkillUpgradeState.Choice.None)
            {
                var chosen=sim.Upgrades.Chosen(player,watchingSlot);
                var key=chosen==SkillUpgradeState.Choice.Tempo?"BATTLE_UPGRADE_TEMPO_SHORT":
                    PowerLabel(sim.UpgradeSkill(player,watchingSlot));
                string name=watchingSlot<skillNames.Count?skillNames[watchingSlot]:label("BATTLE_UPGRADE_SKILL");
                applied=name+" · "+label(key)+" "+Delta(sim.UpgradePreview(player,watchingSlot,chosen));
                appliedUntil=Time.unscaledTime+2.25f;
                watchingSlot=-1;
            }
            if (sim.Upgrades.Pending(player) is SkillUpgradeState.Offer offer)
            {
                watchingSlot=offer.Slot;
                DrawUpgrade(scale,sim,player,offer,label,skillNames);
            }
            else if(Time.unscaledTime<appliedUntil)
            {
                var note=UpgradePanel(scale);
                note.height=44*scale;
                BattleHud.Fill(note,Ink);
                Caption(note,applied,17,scale,Gold);
            }
        }

        private int watchingSlot=-1;
        private float appliedUntil;
        private string applied="";
        internal static string PowerLabel(OfflineSkirmish.KitSkill? skill)=>skill?.kind switch
        {
            "heal"=>"HUD_UP_HEAL",
            "shield"=>"HUD_UP_SHIELD",
            "warcry" or "haste"=>"HUD_UP_DURATION",
            "dash" when skill is { damage: <=0 }=>"HUD_UP_RANGE",
            "dash" or "target" or "aoe" or "projectile"=>"HUD_UP_DAMAGE",
            _=>"BATTLE_UPGRADE_POWER_SHORT"
        };

        private static readonly Color Ink = new Color(.027f,.073f,.106f);
        private static readonly Color Slate = new Color(.065f,.158f,.2f);
        private static readonly Color Teal = new Color(.09f,.285f,.326f);
        private static readonly Color Cream = new Color(.98f,.95f,.84f);
        private static readonly Color Quiet = new Color(.7f,.82f,.855f);
        private static readonly Color Gold = new Color(1f,.799f,.46f);

        private static void Caption(Rect area,string value,float font,float s,Color color)
        {
            area.x+=5*s; area.width-=10*s;
            SkirmishView.PickerText(area,value,font,s,color,TextAnchor.MiddleCenter);
        }

        private static bool ActionButton(Rect area,string title,float s,string detail="",bool active=false,bool buy=false,Texture2D? art=null,int itemId=0,EconomyOverlay? shop=null)
        {
            bool hit=GUI.Button(area,GUIContent.none,GUIStyle.none);
            if (Event.current.type!=EventType.Repaint) return hit;
            if (art!=null)
            {
                GUI.DrawTextureWithTexCoords(area,art,new Rect(0,buy?.75f:.5f,.5f,.25f));
                if (active) BattleHud.Fill(new Rect(area.x+8*s,area.yMax-4*s,area.width-16*s,2*s),Gold);
            }
            else
            {
                BattleHud.Fill(area,buy?Gold:active?Teal:Slate);
                BattleHud.Fill(new Rect(area.x,area.y,area.width,2*s),buy?Cream:active?Gold:BattleHud.Cyan);
            }
            int icon=ArenaPresentation.EquipmentIcon(itemId);
            var page=icon<48?shop?.ItemsC:shop?.ItemsD;
            if (icon>=0 && page!=null)
            {
                float side=Mathf.Min(area.height-8*s,Mathf.Min(43*s,area.width*.20f));
                SkirmishView.DrawIconTile(new Rect(area.x+6*s,area.center.y-side*.5f,side,side),page,icon);
                area.xMin+=side+8*s;
            }
            if(detail.Length==0)Caption(area,title,17,s,buy?Ink:Cream);
            else
            {
                area.height*=.5f;
                Caption(area,title,17,s,buy?Ink:Cream);
                area.y+=area.height;
                Caption(area,detail,16,s,buy?Ink:active?Gold:Quiet);
            }
            return hit;
        }

        private void DrawShop(float s, OfflineSkirmish sim, int player, Func<string,string> label, MatchEconomy economy)
        {
            var panel=ShopPanel(s);
            var pause=new Rect(panel.x,panel.y-50*s,panel.width,40*s);
            BattleHud.Fill(pause,Ink);
            Caption(pause,label("UX_SHOP_PAUSED"),20,s,Gold);
            float left=panel.x+15*s, inner=panel.width-30*s;
            Rect Row(float y,float height)=>new Rect(left,panel.y+y*s,inner,height*s);
            Rect Column(int i,float y,float h)=>new Rect(left+i*(inner+6*s)/3,panel.y+y*s,(inner-12*s)/3,h*s);
            string Cost(int value)=>label("BATTLE_SHOP_GOLD").Replace("%d",value.ToString());
            if (Art!=null)
            {
                if (Event.current.type==EventType.Repaint)
                    GUI.DrawTextureWithTexCoords(new Rect(panel.x-8*s,panel.y-8*s,panel.width+16*s,panel.height+16*s),
                        Art,new Rect(.5f,0,.5f,.5f));
            }
            else BattleHud.Fill(panel,Ink);
            if(comparing){DrawProjection(panel,s,sim,player,label,economy);return;}
            var heading=Row(13,49);
            heading.width=inner-356*s;
            int owned=economy.OwnedCount(player);
            if(economy.Items.Count>PageSize && !attributesOpened)
            {
                int pages=(economy.Items.Count+PageSize-1)/PageSize;
                if(ActionButton(heading,$"{page+1} / {pages}  ›",s,art:Art))
                { page=(page+1)%pages; inspected=0; return; }
            }
            else Caption(heading,label("BATTLE_EQUIPMENT")+$"  {owned}/{economy.SlotCount}   ·   "+Cost(economy.Gold(player)),21,s,Gold);
            if(ActionButton(new Rect(heading.xMax+6*s,heading.y,178*s,heading.height),
                label(attributesOpened?"BATTLE_EQUIPMENT":"UNITY_ATTRIBUTES"),s,art:Art))
            { if(attributesOpened)BackIfOpen(); else attributesOpened=true; return; }
            if(ActionButton(new Rect(panel.xMax-181*s,heading.y,166*s,heading.height),label("BATTLE_SHOP_CLOSE"),s,art:Art))
            { CloseIfOpen(); return; }
            if(attributesOpened)
            {
                if(Event.current.type==EventType.Repaint)
                    DrawAttributes(new Rect(panel.x,panel.y+87*s,panel.width,461*s),s,sim,player,label,economy);
                return;
            }

            // Inspecting a recommendation, equipped piece or catalogue card is always read-only.
            // Keep the selected base id stable as vision, gold and recommendations change.
            void Inspect(int id)
            {
                inspected=MatchEconomy.BaseId(id);
                feedbackUntil=0;
            }
            for(int slot=0;slot<economy.SlotCount;slot++)
            {
                int id=economy.EquipmentAt(player,slot);
                Rect area=Column(slot%3,73+slot/3*42,39);
                BattleHud.Fill(area,new Color(.016f,.047f,.073f));
                if(id==0){Caption(area,"—",15,s,Quiet);continue;}
                foreach(var piece in economy.Items)
                    if(piece.id==MatchEconomy.BaseId(id))
                    {
                        if(ActionButton(area,ItemName(label,piece)+(MatchEconomy.Upgraded(id)?" ★":""),s,
                            active:inspected==piece.id,art:Art,shop:this,itemId:piece.id)){Inspect(id);return;}
                        break;
                    }
            }

            var reason=MatchEconomy.PurchaseReason.Manual;
            int suggested=order?.Next()??sim.ShopDecision(player,out reason);
            var tip=Row(164,46);
            if(order?.Conflict==true)
            {
                if(ActionButton(tip,label("FIELDPLAN_SKIP"),s,art:Art))order.SkipForge();
            }
            else if(suggested==0)Caption(tip,label(order==null?"UNITY_SHOP_NONE":"FIELDPLAN_DONE"),16,s,Quiet);
            else foreach(var item in economy.Items)
            {
                if(item.id!=MatchEconomy.BaseId(suggested))continue;
                string key=reason switch
                {
                    MatchEconomy.PurchaseReason.VisibleHealing=>"SHOP_HEALING",
                    MatchEconomy.PurchaseReason.VisibleMagic=>"SHOP_MAGIC",
                    MatchEconomy.PurchaseReason.VisibleAttack=>"SHOP_ATTACK",
                    MatchEconomy.PurchaseReason.Upgrade=>"SHOP_REFORGE",
                    _=>"SHOP_PLAN"
                };
                int price=MatchEconomy.Upgraded(suggested)?item.reforge_cost:item.price;
                string hint=label("UNITY_SHOP_SUGGEST")+"   ·   "+label(key)+"   ·   "+ItemName(label,item)+"   ·   "+Cost(price)+"   ›";
                if(order!=null)
                {
                    var quote=economy.Offer(player,item.id);
                    hint=label("FIELDPLAN_QUEUE")+" · "+ItemName(label,item)+(MatchEconomy.Upgraded(suggested)?" ★":"")+" · "+Cost(price);
                    if(quote.Reason==MatchEconomy.Refusal.Full)hint+=" · "+label("SHOP_FAIL_FULL");
                    else if(quote.Missing>0)hint+=" · "+label("SHOP_SHORT").Replace("%d",quote.Missing.ToString());
                }
                if(ActionButton(tip,hint,s,active:true,art:Art,shop:this,itemId:item.id)){Inspect(item.id);return;}
                break;
            }

            int chosen=economy.ReforgedItem(player);
            for(int i=page*PageSize;i<Math.Min((page+1)*PageSize,economy.Items.Count);i++)
            {
                var item=economy.Items[i];
                var offer=economy.Offer(player,item.id);
                bool refine=MatchEconomy.Upgraded(offer.Request);
                var cell=Column(i%3,219+(i%PageSize)/3*60,55);
                string detail=refine ? label("UNITY_SHOP_REFORGE")+"  ·  "+Cost(offer.Cost) :
                    economy.Owns(player,item.id)?label("UNITY_SHOP_EQUIPPED")+(chosen==item.id?" ★":""):Cost(offer.Cost);
                if(ActionButton(cell,ItemName(label,item),s,detail,inspected==item.id,art:Art,shop:this,itemId:item.id))
                { Inspect(item.id); return; }
            }

            bool available=sim.CanShop(player);
            var preview=Row(404,99);
            BattleHud.Fill(preview,new Color(.014f,.043f,.068f));
            if(inspected==0)Caption(preview,label("UNITY_SHOP_PICK"),19,s,Quiet);
            else foreach(var item in economy.Items)
            {
                if(item.id!=inspected)continue;
                var offer=economy.Offer(player,item.id);
                bool refine=MatchEconomy.Upgraded(offer.Request);
                bool equipped=economy.Owns(player,item.id);
                string title=ItemName(label,item)+(chosen==item.id?" ★":"");
                string stats=Stats(label,item);
                if(!equipped&&item.attack_damage>0)
                    stats+=$"   ({sim.BasicPreview(player):0.#} → {sim.BasicPreview(player,item.attack_damage):0.#})";
                var line=new Rect(preview.x,preview.y+3*s,preview.width-192*s,31*s);
                Caption(line,title,20,s,Gold);
                line.y+=31*s;
                Caption(line,stats,16,s,Cream);
                if(economy.NewGear)
                {
                    line.y+=31*s;
                    Caption(line,label("SHOP_EFFECT_"+item.id)+"  "+Effect(item,chosen==item.id?2:1)+
                        (refine?" → "+Effect(item,2):""),16,s,BattleHud.Cyan);
                }

                var confirm=new Rect(preview.xMax-186*s,preview.y+12*s,176*s,75*s);
                if(sim.CanMoveForge(player,item.id))
                {
                    if(ActionButton(confirm,label("FIELDPLAN_MOVE"),s,art:Art))
                    {if(sim.StartForgeMove(player,item.id))CloseIfOpen();return;}
                }
                else if(available && offer.Reason==MatchEconomy.Refusal.None)
                {
                    if(ActionButton(confirm,label(refine?"UNITY_SHOP_REFORGE":"SHOP_BUY"),s,Cost(offer.Cost),buy:true,art:Art))
                    {
                        bool bought=sim.TryBuyItem(player,offer.Request);
                        feedback=label(!bought?"BATTLE_SHOP_REJECTED":refine?"UNITY_SHOP_REFINED":"BATTLE_SHOP_BOUGHT")+"   ·   "+title;
                        feedbackUntil=Time.unscaledTime+2f;
                        if(bought)inspected=0;
                        return;
                    }
                }
                else
                {
                    string why=chosen==item.id ? label("UNITY_SHOP_REFINED") :
                        equipped&&!refine ? label("UNITY_SHOP_OWNED") :
                        offer.Reason==MatchEconomy.Refusal.Gold ? label("SHOP_SHORT").Replace("%d",offer.Missing.ToString()) :
                        offer.Reason==MatchEconomy.Refusal.Full ? label("SHOP_FAIL_FULL") :
                        label(refine?"UNITY_SHOP_REFORGE":"SHOP_BUY");
                    BattleHud.Fill(confirm,Slate);
                    confirm.height*=.5f;
                    Caption(confirm,why,16,s,Quiet);
                    confirm.y+=confirm.height;
                    Caption(confirm,equipped&&!refine?"—":Cost(offer.Cost),16,s,Quiet);
                }
                break;
            }
            string status=Time.unscaledTime<feedbackUntil ? feedback : !available ?
                label(sim.PlayerAt(player).Health<=0?"UNITY_SHOP_DOWN":"BATTLE_SHOP_AT_BASE") :
                chosen!=0 ? label("SHOP_FAIL_REFORGED") : economy.CanReforge ? label("SHOP_REFINE_INFO") : "";
            var statusBox=Row(508,34);statusBox.width-=182*s;
            if(sim.MovingUntil(player)>sim.TickIndex)
            {
                if(ActionButton(statusBox,label("FIELDPLAN_STOP")+" · "+(sim.MovingUntil(player)-sim.TickIndex),s,art:Art))
                    sim.CancelForgeMove(player);
            }
            else if(sim.GiftPractice)
            {
                int phase=sim.WaveDealPhase;
                string message=phase==0&&Time.unscaledTime<feedbackUntil?feedback:
                    label(phase==0?"FIELDPLAN_OFFER":phase==1?"FIELDPLAN_ACCEPT":"FIELDPLAN_CANCEL");
                if(phase!=0)message+=" · "+label("HERO_"+sim.BuildHero(sim.WavePartner).ToUpperInvariant()+"_NAME");
                if(ActionButton(statusBox,message,s,art:Art))
                {
                    bool ok=phase==0?sim.ProposePracticeWave():phase==1?sim.AcceptWave(sim.WavePartner):true;
                    if(phase==2||!ok)sim.CancelWaveDeal(player);
                    feedback=ok?"":label("FIELDPLAN_GIFT_RULE");feedbackUntil=ok?0:Time.unscaledTime+2.5f;
                }
            }
            else Caption(statusBox,status,15,s,Gold);
            if(ActionButton(new Rect(statusBox.xMax+6*s,statusBox.y,176*s,34*s),label("EP_COMPARE"),s,art:Art))
            {OpenProjection(sim,player,economy);return;}
            if(sim.Upgrades is { Enabled:true } upgrades)
                for(int slot=0;slot<3;slot++)
                {
                    var path=upgrades.Chosen(player,slot);
                    string progress = sim.SkillUnlocked(player,slot+1) ? RankLabel(upgrades.Rank(player,slot)) :
                        label("BATTLE_FINAL_LEVEL").Replace("%d",upgrades.UnlockLevel(slot).ToString());
                    string name=$"S{slot+1}  {progress}";
                    if(path!=SkillUpgradeState.Choice.None)
                    {
                        string kind=path==SkillUpgradeState.Choice.Potency?PowerLabel(sim.UpgradeSkill(player,slot)):"BATTLE_UPGRADE_TEMPO_SHORT";
                        name+="   ·   "+label(kind)+" "+Delta(sim.UpgradePreview(player,slot,path));
                    }
                    var slotBox=Column(slot,545,40);
                    BattleHud.Fill(slotBox,Slate);
                    Caption(slotBox,name,16,s,BattleHud.Cyan);
                }
        }

        private GUIStyle? attributeLabel, attributeValue;
        private void DrawAttributes(Rect panel, float s, OfflineSkirmish sim, int player,
            Func<string,string> label, MatchEconomy economy)
        {
            var frame = sim.PlayerAt(player);
            var stats = sim.CombatAttributes(player);
            var gear = economy.CombatTraits(player);
            float maximum = sim.MaxHealth(player);
            float left = panel.x+12*s, width = panel.width-24*s, half = (width-8*s)*.5f;
            Rect Row(float y,float height) => new Rect(left,panel.y+y*s,width,height*s);
            string Percent(float value) => (value*100f).ToString("0.#")+"%";
            var title = label("UNITY_ATTRIBUTES")+"  ·  "+label("BATTLE_FINAL_LEVEL").Replace("%d",economy.Level(player).ToString());
            BattleHud.Text(Row(5,34),title,Mathf.RoundToInt(21*s),BattleHud.Amber);

            var caption = attributeLabel ??= new GUIStyle(GUI.skin.label)
            {
                alignment=TextAnchor.MiddleLeft, wordWrap=true, padding=new RectOffset(), clipping=TextClipping.Clip
            };
            var number = attributeValue ??= new GUIStyle(GUI.skin.label)
            {
                alignment=TextAnchor.MiddleRight, fontStyle=FontStyle.Bold, padding=new RectOffset(), clipping=TextClipping.Clip
            };
            caption.fontSize=Math.Max(10,Mathf.RoundToInt(16*s));
            caption.normal.textColor=new Color(.8f,.88f,.91f);
            number.fontSize=Math.Max(11,Mathf.RoundToInt(19*s));
            void Cell(Rect box,string key,string text,float valueWidth,Color tint)
            {
                BattleHud.Fill(box,new Color(.047f,.114f,.15f));
                number.normal.textColor=tint;
                GUI.Label(new Rect(box.x+11*s,box.y,box.width-(valueWidth+25)*s,box.height),label(key),caption);
                GUI.Label(new Rect(box.xMax-(valueWidth+11)*s,box.y,valueWidth*s,box.height),text,number);
            }

            var health = Row(44,50);
            health.width=width*.63f;
            var shield = new Rect(health.xMax+8*s,health.y,width-health.width-8*s,health.height);
            var green = new Color(.41f,.91f,.66f);
            Cell(health,"UNITY_LIVE_HP",$"{frame.Health:0.#} / {maximum:0.#}",174,green);
            Cell(shield,"UNITY_LIVE_SHIELD",frame.Shield.ToString("0.#"),84,BattleHud.Cyan);
            BattleHud.Fill(new Rect(health.x,health.yMax-3*s,health.width*Mathf.Clamp01(frame.Health/maximum),3*s),green);
            void Pair(int row,string a,string av,string b,string bv)
            {
                float y=panel.y+(105+60*row)*s;
                var tint=row<3?BattleHud.Amber:BattleHud.Cyan;
                Cell(new Rect(left,y,half,53*s),a,av,79,tint);
                Cell(new Rect(left+half+8*s,y,half,53*s),b,bv,79,tint);
            }
            Pair(0,"UNITY_LIVE_ATTACK",stats.Attack.ToString("0.##"),"UNITY_LIVE_RATE",stats.Rate.ToString("0.##"));
            Pair(1,"UNITY_LIVE_RANGE",stats.Range.ToString("0.##"),"UNITY_LIVE_SPEED",stats.Speed.ToString("0.##"));
            Pair(2,"UNITY_LIVE_CRIT",Percent(gear.crit),"UNITY_LIVE_STEAL",Percent(gear.life_steal));
            Pair(3,"SHOP_EFFECT_5",gear.armor.ToString("0.##"),"SHOP_EFFECT_2",gear.magic_resist.ToString("0.##"));
            Pair(4,"UNITY_LIVE_PHYSICAL",Percent(stats.PhysicalReduction),"UNITY_LIVE_MAGIC",Percent(stats.MagicReduction));
            int noteSize=Math.Max(9,Mathf.RoundToInt(14*s));
            BattleHud.Text(Row(405,25),label("UNITY_LIVE_HIT_NOTE"),noteSize,caption.normal.textColor);
            BattleHud.Text(Row(430,25),label("UNITY_LIVE_GUARD_NOTE"),noteSize,caption.normal.textColor);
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
                offer.Slot,level,rank,sim.Upgrades.MaxRank(offer.Slot),sim.Upgrades.FinalLevel(offer.Slot),
                sim.Upgrades.RemainingGrowth(offer.Slot,rank),
                sim.UpgradePreview(player,offer.Slot,SkillUpgradeState.Choice.Potency),
                sim.UpgradePreview(player,offer.Slot,SkillUpgradeState.Choice.Tempo),
                choice=>sim.ChooseUpgrade(player,offer.Level,choice),sim.AutomaticUpgrade(player),
                PowerLabel(sim.UpgradeSkill(player,offer.Slot)));
        }

        private static string RankLabel(int rank)=>rank switch { 1=>"I", 2=>"II", 3=>"III", 4=>"IV", 5=>"V", 6=>"VI", _=>"—" };
        private static string Delta(float n)=>((n-1f)*100f).ToString("+0.#;-0.#;0")+"%";

        internal static void DrawChoices(float scale,Func<string,string> label,string skill,uint until,uint tick,
            int slot,int level,int rank,int finalRank,int finalLevel,float growth,float power,float tempo,
            Action<SkillUpgradeState.Choice> choose,SkillUpgradeState.Choice automatic=SkillUpgradeState.Choice.None,
            string powerKey="BATTLE_UPGRADE_POWER_SHORT")
        {
            if(until<=tick)return;
            var panel=UpgradePanel(scale);
            var seconds=(int)Math.Ceiling((until-tick)/(double)MatchMotion.TickRate);
            BattleHud.Fill(panel,new Color(.025f,.055f,.08f,.98f));
            BattleHud.Fill(new Rect(panel.x,panel.y,panel.width,2*scale),BattleHud.Amber);
            Rect Row(float y,float h)=>new Rect(panel.x+8*scale,panel.y+y*scale,panel.width-16*scale,h*scale);
            string Step(int r,int lv)=>RankLabel(r)+" ("+label("BATTLE_FINAL_LEVEL").Replace("%d",lv.ToString())+")";
            string path=$"S{slot+1} · {skill}   "+Step(rank,level);
            if(growth>0f)path+=" → "+Step(finalRank,finalLevel);
            Caption(Row(3,24),path,17,scale,Gold);
            string time=label("UNITY_SKILL_TIME").Replace("%d",seconds.ToString());
            string autoText=automatic==SkillUpgradeState.Choice.None?time:
                label("HUD_UP_AUTO").Replace("{0}",time).Replace("{1}",
                    label(automatic==SkillUpgradeState.Choice.Tempo?"BATTLE_UPGRADE_TEMPO_SHORT":powerKey));
            Caption(Row(27,23),autoText,16,scale,BattleHud.Cyan);
            var width=(panel.width-24*scale)*.5f;
            void Option(float x,string key,float start,float change,SkillUpgradeState.Choice kind)
            {
                string text=Delta(start);
                if(change!=0f)text+=" → "+Delta(start+change);
                if(ActionButton(new Rect(x,panel.y+53*scale,width,51*scale),label(key),scale,text,
                    kind==automatic))choose(kind);
            }
            Option(panel.x+8*scale,powerKey,power,growth,SkillUpgradeState.Choice.Potency);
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
