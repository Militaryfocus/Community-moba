#nullable enable
using System;
using System.Collections.Generic;
using Rubezh.Simulation;
using UnityEngine;

namespace Rubezh.Preview
{
    internal sealed partial class EconomyOverlay
    {
        private bool comparing;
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
            comparing=true;note="";pinned=null;anchorName="";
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
            header.width-=188*s;
            Caption(header,$"A · {leftTitle}  {costA}    →    B · {PlanName(label,live)}  {costB}",16,s,Cream);
            if(Button(new Rect(header.xMax+4*s,header.y,184*s,header.height),label(pinned==null?"EP_PIN":"EP_UNPIN"),pinned!=null))
            {
                if(pinned==null){pinned=projection;anchorName=PlanName(label,live);}
                else pinned=null;
                note="";return;
            }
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
                draft.Clear();draft.AddRange(copy);projection=test;note=label("SHOP_EFFECT_"+id);return;
            }
            var tip=Cell(0,1,476,44);
            int pages=(live.Items.Count+PageSize-1)/PageSize;
            if(pages>1)
            {
                tip.width-=114*s;
                if(Button(new Rect(tip.xMax+6*s,tip.y,108*s,tip.height),$"{page+1}/{pages} ›"))
                {page=(page+1)%pages;return;}
            }
            Caption(tip,note==""?label("EP_BUILDTIP"):note,16,s,Gold);
            if(Button(Cell(0,2,529,57),label("EP_RESTORE"))){inspected=0;OpenProjection(sim,player,live);return;}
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
