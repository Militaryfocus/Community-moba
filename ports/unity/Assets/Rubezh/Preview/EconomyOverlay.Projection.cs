#nullable enable
using System;
using System.Collections.Generic;
using Rubezh.Simulation;
using UnityEngine;

namespace Rubezh.Preview
{
    internal sealed partial class EconomyOverlay
    {
        private bool comparing,explainBuild;
        private int explanation;
        private static bool ExceedsCap(MatchEconomy shop,int seat)
        {
            var effects=shop.Traits(seat);
            return shop.Bonus(seat).CooldownReduction>1f-shop.CooldownFactor(seat)+.0001f ||
                effects.tenacity>.35f||effects.crit>1||effects.shield_break>.5f||
                effects.life_steal>.5f||effects.burst_resist>.5f||effects.anti_heal>.6f||
                effects.percent_pierce>1||effects.attack_speed>1;
        }

        private int planSlot;
        private readonly List<int> draft=new(6),ownedItems=new(6);
        private MatchEconomy? projection,pinned;
        private string anchorName="";

        // A/B comparisons use the same frozen shop, class, level and jungle stacks.
        // Price is what the private wallet actually spent, including its reforge.
        private static int Spent(MatchEconomy wallet,int seat)=>wallet.TotalGold(seat)-wallet.Gold(seat);

        private string PlanName(Func<string,string> label,MatchEconomy shop)
        {
            if(draft.Count==1)
                foreach(var piece in shop.Items)
                    if(piece.id==MatchEconomy.BaseId(draft[0]))return ItemName(label,piece);
            return label("EP_SET")+" ×"+draft.Count;
        }
        private string planKey="",note="";
        private void OpenProjection(OfflineSkirmish sim,int player,MatchEconomy economy)
        {
            comparing=true;explainBuild=false;explanation=0;note="";pinned=null;anchorName="";
            planKey="Arena.buyorder.v1."+sim.BuildHero(player)+".";
            ownedItems.Clear();
            for(int i=0;i<economy.OwnedCount(player);i++)ownedItems.Add(economy.EquipmentAt(player,i));
            draft.Clear();draft.AddRange(ownedItems);
            if(inspected>0)
            {
                var quote=economy.Offer(player,inspected);
                int where=draft.FindIndex(id=>MatchEconomy.BaseId(id)==inspected);
                if(where<0 && draft.Count<economy.SlotCount)draft.Add(inspected);
                else if(where>=0 && MatchEconomy.Upgraded(quote.Request))draft[where]=quote.Request;
            }
            projection=economy.ProjectBuild(player,draft);
        }

        private void DrawProjection(Rect panel,float s,OfflineSkirmish sim,int player,Func<string,string> label,MatchEconomy live)
        {
            Rect Cell(int column,int cols,int y,int h)
            {
                float width=(panel.width-24*s)/cols;
                return new Rect(panel.x+14*s+column*width,panel.y+y*s,width-4*s,h*s);
            }
            bool Button(Rect box,string text,bool lit=false)=>ActionButton(box,text,s,active:lit,art:Art);
            bool CanCompare()=>live.OwnedCount(player)>=3&&live.OwnedCount(player)<live.SlotCount&&
                live.CanReforge&&live.ReforgedItem(player)==0;
            void Compare(int forge,int extra,bool cycleForge=false,bool cycleExtra=false)
            {
                int first=0,second=0;
                foreach(var piece in live.Items)
                {
                    if(live.Owns(player,piece.id))
                    {
                        if(first==0)first=piece.id;
                        if(cycleForge&&forge<piece.id){forge=piece.id;cycleForge=false;}
                    }
                    else
                    {
                        if(second==0)second=piece.id;
                        if(cycleExtra&&extra<piece.id){extra=piece.id;cycleExtra=false;}
                    }
                }
                if(forge==0||cycleForge)forge=first;
                if(extra==0||cycleExtra)extra=second;
                branches=live.Compare(player,forge,extra);
            }
            if(branches is {} options)
            {
                if(Button(Cell(0,3,12,52),label("LEG_BACK"))){branches=null;return;}
                if(!options.Current)
                {
                    if(Button(Cell(0,1,100,66),label("FIELDPLAN_STALE"))){branches=null;OpenProjection(sim,player,live);}
                    return;
                }
                Caption(Cell(1,3,12,52),label("FIELDPLAN_CHOICE"),17,s,Gold);
                Caption(Cell(2,3,12,52),label("EP_NOW")+"  "+live.Gold(player),17,s,Cream);
                for(int i=0;i<2;i++)
                {
                    bool forge=i==0;
                    int id=forge?options.ForgeId:options.AddId;
                    var projected=forge?options.Forge:options.Add;
                    int cost=forge?options.ForgeCost:options.AddCost;
                    int rest=live.Gold(player)-cost;
                    foreach(var piece in live.Items)
                    {
                        if(piece.id!=id)continue;
                        if(ActionButton(Cell(i,2,76,68),ItemName(label,piece)+(forge?" ★":"")+"  ›",s,
                            label(forge?"UNITY_SHOP_REFORGE":"SHOP_BUY"),true,art:Art,itemId:id,shop:this))
                        {Compare(options.ForgeId,options.AddId,forge,!forge);return;}
                        void Line(int n,string value,Color tint)=>Caption(Cell(i,2,148+n*43,40),value,16,s,tint);
                        Line(0,label("EX_BILL")+" "+cost,Gold);
                        Line(1,rest<0?label("SHOP_SHORT").Replace("%d",(-rest).ToString()):label("FIELDPLAN_LEFT")+" "+rest,rest<0?Gold:Cream);
                        Line(2,label("FIELDPLAN_SLOTS")+" "+(live.SlotCount-projected.OwnedCount(0)),Cream);
                        Line(3,label(forge?"SHOP_FAIL_REFORGED":"FIELDPLAN_OPEN"),Quiet);
                        var stats=sim.PreviewLoadout(player,projected);
                        var currentStats=sim.CombatAttributes(player);
                        Line(4,label("UNITY_LIVE_HP")+"  "+sim.MaxHealth(player).ToString("0.#")+" → "+stats.Hp.ToString("0.#"),Cream);
                        Line(5,label("UNITY_LIVE_ATTACK")+"  "+currentStats.Attack.ToString("0.#")+" → "+stats.Attack.ToString("0.#"),Cream);
                        Line(6,label("UNITY_LIVE_RATE")+"  "+currentStats.Rate.ToString("0.##")+" → "+stats.Rate.ToString("0.##"),Cream);
                        Line(7,label("EP_COOLDOWN")+"  "+(sim.UpgradeSkill(player,0)?.cooldown*sim.SkillCooldownFactor(player,0)??0).ToString("0.00")+" → "+stats.Cooldown.ToString("0.00"),Cream);
                        Line(8,label("SHOP_EFFECT_"+id),Gold);
                        Line(9,(forge?Effect(piece,1):"0")+" → "+Effect(piece,forge?2:1),BattleHud.Cyan);
                    }
                }
                return;
            }
            if(explainBuild && projection!=null)
            {
                if(Button(Cell(0,3,12,52),label("LEG_BACK"))){explainBuild=false;return;}
                if(Button(Cell(1,3,12,52),label("EX_TRAITS"),explanation==0))explanation=0;
                if(Button(Cell(2,3,12,52),label("EX_DUEL"),explanation==1))explanation=1;
                var source=pinned??live;
                int seat=pinned==null?player:0;
                var a=source.CombatTraits(seat);
                var b=projection.CombatTraits(0);
                void Pair(int i,string title,float left,float right,string f="0.#",bool lower=false)
                {
                    int y=125+i*38;
                    var row=Cell(0,1,y,35);
                    BattleHud.Fill(row,Ink);
                    var col=row;col.width=row.width*.48f;
                    Caption(col,label(title),16,s,Quiet);
                    col.x+=col.width;col.width=row.width*.26f;
                    Caption(col,left.ToString(f),16,s,Cream);
                    col.x+=col.width;
                    Caption(col,right.ToString(f),16,s,Math.Abs(left-right)<.0001f?Cream:
                        (right>left)!=lower?BattleHud.Cyan:new Color(1f,.68f,.47f));
                }
                var head=Cell(0,1,71,46);head.xMin+=head.width*.48f;
                head.width*=.5f;
                Caption(head,"A · "+(pinned==null?label("EP_NOW"):anchorName),16,s,Gold);
                head.x+=head.width;
                Caption(head,"B · "+PlanName(label,live),16,s,Gold);
                if(explanation==0)
                {
                    Pair(0,"EX_POWER",a.magic_power,b.magic_power);
                    Pair(1,"EX_FLAT",a.flat_pierce,b.flat_pierce);
                    Pair(2,"EX_PERCENT",Math.Min(1,a.percent_pierce),Math.Min(1,b.percent_pierce),"0.#%");
                    Pair(3,"SHOP_EFFECT_6",Math.Min(.6f,a.anti_heal),Math.Min(.6f,b.anti_heal),"0.#%");
                    Pair(4,"EX_WOUND",a.anti_heal_sec,b.anti_heal_sec);
                    Pair(5,"EX_SHIELD",Math.Min(.5f,a.shield_break),Math.Min(.5f,b.shield_break),"0.#%");
                    Pair(6,"SHOP_EFFECT_9",Math.Min(.35f,a.tenacity),Math.Min(.35f,b.tenacity),"0.#%");
                    Pair(7,"SHOP_EFFECT_7",Math.Min(.5f,a.burst_resist),Math.Min(.5f,b.burst_resist),"0.#%");
                    Pair(8,"EX_SPEED",source.Bonus(seat).MoveSpeed,projection.Bonus(0).MoveSpeed);
                    Pair(9,"EX_CDR",1-source.CooldownFactor(seat),1-projection.CooldownFactor(0),"0.#%");
                }
                else
                {
                    // Same raw hit for both builds. Defense, penetration and the strong-hit
                    // threshold go through the simulation on each side of the comparison.
                    float maxA=sim.MaxHealth(player);
                    if(pinned!=null)maxA=sim.PreviewLoadout(player,pinned).Hp;
                    float maxB=sim.PreviewLoadout(player,projection).Hp;
                    float raw=Math.Max(1f,sim.MaxHealth(player)*.12f);
                    var dummy=new MatchEconomy.Effects{armor=80,magic_resist=80};
                    Pair(0,"EX_RAW",raw,raw);
                    Pair(1,"EX_IN_P",a.Taken(raw,maxA,false,default),b.Taken(raw,maxB,false,default),"0.0",true);
                    Pair(2,"EX_IN_M",a.Taken(raw,maxA,true,default),b.Taken(raw,maxB,true,default),"0.0",true);
                    Pair(3,"EX_COUNTER",maxA*.1f,maxB*.1f);
                    Pair(4,"EX_OUT",dummy.Taken(raw,raw*10,false,a),dummy.Taken(raw,raw*10,false,b),"0.0");
                    for(int i=0;i<3;i++)
                    {
                        float full=sim.UpgradeSkill(player,i)?.cooldown??0f;
                        float prior=full*sim.SkillCooldownFactor(player,i);
                        float gearless=full*(sim.Upgrades?.Cooldown(player,i)??1f)*
                            (sim.Neutrals?.PurpleCooldownFactor(player,sim.TickIndex)??1f);
                        Pair(i+5,"EX_SKILL"+i,pinned==null?prior:gearless*source.CooldownFactor(seat),
                            gearless*projection.CooldownFactor(0),"0.00",true);
                    }
                    Pair(8,"EX_BILL",Spent(source,seat),Spent(projection,0),"0",true);
                    Pair(9,"EX_SLOTS",source.OwnedCount(seat),projection.OwnedCount(0));
                }
                Caption(Cell(0,1,510,36),label(explanation==0?"EX_RULE":"EX_DUMMY"),16,s,BattleHud.Cyan);
                Caption(Cell(0,1,550,36),label(ExceedsCap(projection,0)?"EX_CAP":"SHOP_REFINE_INFO"),16,s,Gold);
                return;
            }
            if(Button(Cell(0,4,12,52),label("LEG_BACK"))){comparing=false;return;}
            if(Button(Cell(1,4,12,52),label("EP_SET")+" "+(planSlot+1))){planSlot^=1;note="";return;}
            if(Button(Cell(2,4,12,52),label("EP_LOAD")))
            {
                var ids=new List<int>(6);
                var raw=PlayerPrefs.GetString(planKey+planSlot,"");
                if(raw.Length>48){note=label("EP_EMPTY");return;}
                foreach(var field in raw.Split(','))
                {
                    if(!int.TryParse(field,out int item)||item<=0){note=label("EP_EMPTY");return;}
                    ids.Add(item);
                }
                var loaded=live.ProjectBuild(player,ids);
                if(ids.Count==0 || loaded==null){note=label("EP_EMPTY");return;}
                draft.Clear();draft.AddRange(ids);projection=loaded;note="";return;
            }
            if(Button(Cell(3,4,12,52),label("EP_KEEP"),true))
            {
                if(draft.Count==0 || projection==null){note=label("EP_EMPTY");return;}
                PlayerPrefs.SetString(planKey+planSlot,string.Join(",",draft));PlayerPrefs.Save();
                note=label("UX_PLAN_SAVED");return;
            }
            for(int i=0;i<live.SlotCount;i++)
            {
                var box=Cell(i,live.SlotCount,71,57);
                if(i>=draft.Count){BattleHud.Fill(box,Ink);Caption(box,"+",22,s,Quiet);continue;}
                int id=MatchEconomy.BaseId(draft[i]);
                if(!ActionButton(box,MatchEconomy.Upgraded(draft[i])?"★ ×":"×",s,active:true,art:Art,itemId:id,shop:this))continue;
                draft.RemoveAt(i);
                if(draft.Count<3)for(int j=0;j<draft.Count;j++)draft[j]=MatchEconomy.BaseId(draft[j]);
                projection=live.ProjectBuild(player,draft);note="";return;
            }
            if(projection==null){Caption(Cell(0,1,160,50),label("SHOP_FAIL_RECIPE"),18,s,Quiet);return;}
            var now=sim.CombatAttributes(player);
            var after=sim.PreviewLoadout(player,projection);
            var before=pinned?.CombatTraits(0)??live.CombatTraits(player);
            var next=projection.CombatTraits(0);
            float cd=(sim.UpgradeSkill(player,0)?.cooldown??0)*sim.SkillCooldownFactor(player,0);
            float hp=sim.MaxHealth(player),attack=now.Attack,rate=now.Rate;
            if(pinned!=null)(hp,attack,rate,cd)=sim.PreviewLoadout(player,pinned);
            int costA=pinned!=null?Spent(pinned,0):Spent(live,player);
            int costB=Spent(projection,0);
            string leftTitle=pinned!=null?anchorName:label("EP_NOW");
            var header=Cell(0,1,132,34);
            header.width-=336*s;
            Caption(header,$"A · {leftTitle}  {costA}    →    B · {PlanName(label,live)}  {costB}",16,s,Cream);
            if(Button(new Rect(header.xMax+4*s,header.y,184*s,header.height),label(pinned==null?"EP_PIN":"EP_UNPIN"),pinned!=null))
            {
                if(pinned==null){pinned=projection;anchorName=PlanName(label,live);}
                else pinned=null;
                note="";return;
            }
            if(Button(new Rect(header.xMax+190*s,header.y,142*s,header.height),label("EX_MORE")))
            {explainBuild=true;return;}
            void Stat(int column,int row,string key,float a,float b,string fmt="0.#")
            {
                var cell=Cell(column,2,170+32*row,30);
                BattleHud.Fill(cell,Ink);
                var value=cell;value.xMin+=cell.width*.46f;
                cell.width*=.46f;
                Caption(cell,label(key),15,s,Quiet);
                Caption(value,a.ToString(fmt)+" → "+b.ToString(fmt),17,s,Math.Abs(a-b)<.0001f?Cream:Gold);
            }
            Stat(0,0,"UNITY_LIVE_HP",hp,after.Hp);
            Stat(1,0,"UNITY_LIVE_ATTACK",attack,after.Attack);
            Stat(0,1,"UNITY_LIVE_RATE",rate,after.Rate,"0.00");
            Stat(1,1,"EP_COOLDOWN",cd,after.Cooldown,"0.00");
            Stat(0,2,"SHOP_EFFECT_5",before.armor,next.armor);Stat(1,2,"SHOP_EFFECT_2",before.magic_resist,next.magic_resist);
            Stat(0,3,"UNITY_LIVE_CRIT",before.crit,next.crit,"0%");Stat(1,3,"UNITY_LIVE_STEAL",before.life_steal,next.life_steal,"0%");
            for(int i=page*PageSize;i<Math.Min(live.Items.Count,(page+1)*PageSize);i++)
            {
                var item=live.Items[i];int id=item.id;
                int at=draft.FindIndex(req=>MatchEconomy.BaseId(req)==id);
                var box=Cell(i%3,3,300+i%PageSize/3*58,54);
                if(!ActionButton(box,ItemName(label,item),s,Effect(item,at>=0 && MatchEconomy.Upgraded(draft[at])?2:1),at>=0,art:Art,itemId:id,shop:this))continue;
                var copy=new List<int>(draft);
                if(at<0)copy.Add(id);
                else copy[at]=MatchEconomy.Upgraded(copy[at])?id:MatchEconomy.ReforgeId(id);
                var test=live.ProjectBuild(player,copy);
                if(test==null)
                {
                    note=label(copy.Count>live.SlotCount?"SHOP_FAIL_FULL":
                        projection.ReforgedItem(0)!=0?"SHOP_FAIL_REFORGED":"SHOP_REFINE_INFO");
                    return;
                }
                draft.Clear();draft.AddRange(copy);projection=test;
                note=ExceedsCap(test,0)?label("EX_CAP"):label("SHOP_EFFECT_"+id)+" · "+Effect(item,test.ReforgedItem(0)==id?2:1);return;
            }
            var tip=Cell(0,1,476,44);
            int pages=(live.Items.Count+PageSize-1)/PageSize;
            if(pages>1)
            {
                tip.width-=114*s;
                if(Button(new Rect(tip.xMax+6*s,tip.y,108*s,tip.height),$"{page+1}/{pages} ›"))
                {page=(page+1)%pages;return;}
            }
            Caption(tip,note==""?label(ExceedsCap(projection,0)?"EX_CAP":"EP_BUILDTIP"):note,16,s,Gold);
            if(Button(Cell(0,4,529,57),label("EP_RESTORE"))){inspected=0;OpenProjection(sim,player,live);return;}
            if(Button(Cell(1,4,529,57),label(order==null?"FIELDPLAN_PIN":"FIELDPLAN_UNPIN"),order!=null))
            {
                if(order==null&&draft.Count==0){note=label("EP_EMPTY");return;}
                order=order==null?new MatchEconomy.Order(live,player,draft):null;
                note=order==null?"":label("FIELDPLAN_QUEUE");quickRequest=0;quickRefresh=0;CancelQuick();return;
            }
            if(CanCompare()&&Button(Cell(1,2,529,57),label("FIELDPLAN_CHOICE"),true))
            {
                Compare(live.Owns(player,inspected)?inspected:0,live.Owns(player,inspected)?0:inspected);return;
            }
            if(CanCompare())return;
            if(sim.Training!=null && sim.Training.Lesson==null && live.OwnedCount(player)==0 && draft.Count>0)
            {
                if(Button(Cell(1,2,529,57),label("EP_TARGET"),true))
                {
                    // Refuse before buying the first slot if the whole valid plan cannot be paid for.
                    if(!sim.CanShop(player)||live.Gold(player)<costB){note=label("BATTLE_SHOP_REJECTED");return;}
                    int forge=0;
                    foreach(int req in draft)
                    {
                        if(!sim.TryBuyItem(player,MatchEconomy.BaseId(req))){note=label("BATTLE_SHOP_REJECTED");return;}
                        if(MatchEconomy.Upgraded(req))forge=req;
                    }
                    if(forge!=0&&!sim.TryBuyItem(player,forge)){note=label("BATTLE_SHOP_REJECTED");return;}
                    CloseIfOpen();return;
                }
            }
            else Caption(Cell(1,2,529,57),label("EP_PRACTICE"),15,s,Quiet);
        }
    }
}
