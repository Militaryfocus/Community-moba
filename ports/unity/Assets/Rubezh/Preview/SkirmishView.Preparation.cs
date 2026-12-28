using System;
using Rubezh.Simulation;
using UnityEngine;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private bool planOpen,regenPressed,cloakPressed;
        private bool positionsOpen,positionRecorded,historyOpen;
        private const string HistoryKey="jade.results.1";
        private BattlePlan startedPlan;
        private System.Collections.Generic.List<MatchSummary> recentResults;
        private void DrawHistory(Rect safe,float s)
        {
            if(CloseHomeWindow(safe,1020*s,648*s,s,Label("PLAN_RECENT")))
            {historyOpen=false;return;}
            Rect At(float x,float y,float w,float h=51)=>new Rect(safe.center.x+(x-510)*s,safe.center.y+(y-324)*s,w*s,h*s);
            if(recentResults.Count==0)
            {
                PickerText(At(40,293,940),Label("UNITY_HOME_NO_REPLAY"),22,s,LobbyCream,TextAnchor.MiddleCenter);
                return;
            }
            PickerText(At(42,88,936),Label("PLAN_REUSE_NOTE"),18,s,LobbyQuiet,TextAnchor.MiddleCenter);
            for(int i=0;i<recentResults.Count;i++)
            {
                var row=recentResults[i];
                float y=147+59*i;
                int choice=Array.FindIndex(selectorSlots,slot=>heroKits[slot].id==row.Hero);
                string outcome=Label(row.Outcome==2?"RESULT_DRAW":row.Outcome==1?"RESULT_WIN":"RESULT_LOSE");
                BattleHud.Fill(At(36,y,948),new Color(.024f,.062f,.096f,.88f));
                void Cell(int x,int w,string text,Color tint)=>PickerText(At(x,y,w),text,18,s,tint,TextAnchor.MiddleCenter);
                Cell(39,135,outcome,row.Outcome==1?SeaGlass:row.Outcome==2?LobbyQuiet:new Color(1f,.60f,.53f));
                Cell(177,134,choice<0?row.Hero:selectorNames[choice],LobbyCream);
                Cell(311,156,PositionLabel(row.Position),SeaGlass);
                Cell(469,91,$"{row.Seconds/60:00}:{row.Seconds%60:00}",LobbyCream);
                Cell(563,133,$"{row.Kills}/{row.Deaths}/{row.Assists}",LobbyCream);
                Cell(698,105,row.Gold.ToString(),Sunlight);
                if(choice<0||!BattlePlan.Decode(row.Plan,out var plan)||!HomeButton(At(814,y,170),Label("PLAN_REUSE"),17,s))continue;
                historyOpen=false;
                offeredPosition=0;
                PickLobbyHero(choice);
                OpenPreparation();
                pendingPlan=plan.With(0,(int)row.Position+1);
                PlanItems();
                return;
            }
        }
        private int offeredPosition;
        private ArenaRole firstChoice,secondChoice;
        private readonly int[] positionGames=new int[5],positionWins=new int[5];
        private static string PositionKey(int role,bool wins)=>"jade.positions."+(wins?"won.":"played.")+role;
        private void OpenPositions()
        {
            for(int i=0;i<5;i++)
            {
                positionGames[i]=Mathf.Max(0,PlayerPrefs.GetInt(PositionKey(i,false)));
                positionWins[i]=Mathf.Clamp(PlayerPrefs.GetInt(PositionKey(i,true)),0,positionGames[i]);
            }
            firstChoice=(ArenaRole)Mathf.Clamp(PlayerPrefs.GetInt("jade.primary",(int)ArenaRoles.ForClass(heroStats[PlanSlot].role)),0,4);
            secondChoice=(ArenaRole)Mathf.Clamp(PlayerPrefs.GetInt("jade.secondary",(int)firstChoice),0,4);
            positionsOpen=true;
            lobbyOrbit.Cancel();
        }
        private void RecordPosition()
        {
            if(positionRecorded||ReadOnlyView||practice!=null||qaStressScene||storyMatch||
                sim?.FinalResult==null||sim.PositionRole(playerIndex) is not ArenaRole role)return;
            positionRecorded=true;
            void Credit(bool win)
            {
                string key=PositionKey((int)role,win);
                int prior=PlayerPrefs.GetInt(key);
                if(prior<int.MaxValue)PlayerPrefs.SetInt(key,Mathf.Max(0,prior)+1);
            }
            Credit(false);
            int? winner=sim.FinalResult.Winner;
            if(winner==sim.LocalTeam)Credit(true);
            var row=sim.FinalResult.Players[playerIndex];
            var summary=new MatchSummary(localKit.id,role,winner==null?2:winner==sim.LocalTeam?1:0,
                (int)sim.TickIndex/MatchMotion.TickRate,row.Kills,row.Deaths,row.Assists,row.Gold,startedPlan.Code);
            PlayerPrefs.SetString(HistoryKey,summary.Prepend(PlayerPrefs.GetString(HistoryKey,"")));
            PlayerPrefs.Save();
        }
        private void DrawPositions(Rect safe,float s)
        {
            if(CloseHomeWindow(safe,962*s,570*s,s,Label("PLAN_PREFS")))
            {positionsOpen=false;return;}
            Rect At(float x,float y,float w,float h)=>new Rect(safe.center.x+(x-481)*s,safe.center.y+(y-285)*s,w*s,h*s);
            void Preferences(bool first,float y)
            {
                PickerText(At(39,y,146,60),Label(first?"PLAN_FIRST":"PLAN_SECOND"),19,s,SeaGlass);
                for(int i=0;i<5;i++)
                {
                    if(!PickerTab(At(191+i*147,y,140,60),PositionLabel((ArenaRole)i),s,(int)(first?firstChoice:secondChoice)==i))continue;
                    if(first)firstChoice=(ArenaRole)i;else secondChoice=(ArenaRole)i;
                }
            }
            Preferences(true,121);Preferences(false,196);
            PickerText(At(39,272,146,54),Label("PLAN_HISTORY"),17,s,LobbyQuiet);
            for(int i=0;i<5;i++)
                PickerText(At(191+i*147,272,140,54),positionWins[i]+" / "+positionGames[i],21,s,LobbyCream,TextAnchor.MiddleCenter);
            var position=ArenaRoles.SeatFor(firstChoice,secondChoice,positionGames);
            PickerText(At(42,349,878,52),Label("PLAN_PREFERENCE"),19,s,LobbyCream,TextAnchor.MiddleCenter);
            if(!HomeButton(At(198,434,566,73),Label("PLAN_PLAY_AS")+"   ·   "+PositionLabel(position),22,s,HomeIcon.Swords,true))return;
            PlayerPrefs.SetInt("jade.primary",(int)firstChoice);
            PlayerPrefs.SetInt("jade.secondary",(int)secondChoice);
            PlayerPrefs.Save();
            positionsOpen=false;
            ShowLobbyPicker(false);
            offeredPosition=(int)position+1;
            PickLobbyHero(heroCatalog.Filter(true,offeredPosition,lobbyChoice));
        }
        private string PlannedHeroSummary(int slot)
        {
            if(!lobbyMapRoles||pickStory)return heroDetails[lobbyChoice];
            var plan=ReadPlan(slot);
            var role=plan.Position==0?ArenaRoles.ForClass(heroStats[slot].role):(ArenaRole)(plan.Position-1);
            return heroClasses[lobbyChoice]+"   ·   "+PositionLabel(role)+"   ·   "+BattleSpellName(plan.SpellFor(role));
        }
        private int planPage,draftBan,draftSeed;
        private BattlePlan pendingPlan;
        private int[] lockedDraft;
        private ArenaRoles.DraftTable savedTable;
        private int lockedSeed,lockedBan;
        private ArenaRoles.DraftTable draftTable;
        private string[] draftClasses;
        private string itemSummary;
        private int PlanSlot=>selectorSlots[lobbyChoice];
        private static string PlanKey(string id)=>"jade.plan.1."+id;
        private BattlePlan ReadPlan(int slot)
        {
            BattlePlan.Decode(PlayerPrefs.GetInt(PlanKey(heroKits[slot].id),0),out var plan);
            return offeredPosition>0?plan.With(0,offeredPosition):plan;
        }
        private void OpenPreparation()
        {
            pendingPlan=ReadPlan(PlanSlot);
            lobbyOrbit.Cancel();
            planOpen=true;planPage=0;draftBan=-1;draftTable=null;
            draftSeed=UnityEngine.Random.Range(0,int.MaxValue);
            draftClasses=Array.ConvertAll(heroStats,h=>h.role);
            if(lockedDraft!=null&&lockedDraft[PlayerRosterSlot]==PlanSlot)
            {
                draftTable=savedTable;
                draftSeed=lockedSeed;
                draftBan=lockedBan;
            }
            attributeRules??=new MatchEconomy.Config(
                JsonUtility.FromJson<MatchEconomy.EconomyRules>(economyJson.text),
                JsonUtility.FromJson<MatchEconomy.ProgressionRules>(progressionJson.text),
                JsonUtility.FromJson<MatchEconomy.ItemRules>(itemsJson.text));
            PlanItems();
        }
        private void PlanItems()
        {
            var build=MatchEconomy.ClassBuild(attributeRules,heroStats[PlanSlot].role,pendingPlan.Shop);
            itemSummary="";
            for(int n=0;n<build.OwnedCount(0);n++)
            {
                int id=MatchEconomy.BaseId(build.EquipmentAt(0,n));
                foreach(var item in build.Items)
                    if(item.id==id)
                    {
                        if(itemSummary.Length>0)itemSummary+="   ›   ";
                        itemSummary+=Label("SHOP_ITEM_"+item.key.ToUpperInvariant());
                        break;
                    }
            }
        }
        private void CommitPreparation(bool play)
        {
            if(offeredPosition>0)offeredPosition=pendingPlan.Position;
            PlayerPrefs.SetInt(PlanKey(heroKits[PlanSlot].id),pendingPlan.Code);
            PlayerPrefs.Save();
            planOpen=false;
            lockedDraft=draftTable?.Roster()??ArenaRoles.DraftMatch(draftClasses,selectorSlots,draftSeed,PlanSlot,PlayerRosterSlot,draftBan);
            lockedSeed=draftSeed;
            lockedBan=draftBan;
            savedTable=draftTable;
            if(!play)return;
            StartSelectedMatch(false);
        }
        private ArenaRole PlanRole=>pendingPlan.Position==0?ArenaRoles.ForClass(heroStats[PlanSlot].role):(ArenaRole)(pendingPlan.Position-1);
        private string BattleSpellName(int id)=>Label(id==0?"UNITY_RETRIBUTION":"PLAN_S"+id);
        private string PlanChoice(int field,int value)
        {
            if(value==0&&field<2)return Label("PLAN_AUTO");
            if(field==0)return PositionLabel((ArenaRole)(value-1));
            if(field==1)return BattleSpellName(value);
            return Label("PLAN_"+field+"_"+value);
        }
        private void DrawPreparation(Rect safe,float s)
        {
            float x=safe.center.x-530*s,y=safe.center.y-360*s;
            Rect At(float l,float t,float w,float h)=>new Rect(x+l*s,y+t*s,w*s,h*s);
            BattleHud.Fill(At(0,0,1060,720),new Color(.012f,.04f,.068f,.99f));
            BattleHud.Fill(At(0,0,1060,4),SeaGlass);
            if(HomeButton(At(22,18,142,54),Label("HERO_SELECT_BACK"),19,s))
            {planOpen=false;return;}
            PickerText(At(183,16,430,54),selectorNames[lobbyChoice]+"   /   "+PositionLabel(PlanRole),28,s,LobbyCream);
            PickerText(At(614,16,414,54),BattleSpellName(pendingPlan.SpellFor(PlanRole)),25,s,Sunlight,TextAnchor.MiddleRight);
            for(int i=0;i<4;i++)
                if(PickerTab(At(24+254*i,86,248,58),Label("PLAN_TAB"+i),s,planPage==i))planPage=i;
            BattleHud.Fill(At(24,158,1012,449),new Color(.038f,.098f,.14f,.95f));
            void Row(int field,float top,int columns,float h=58)
            {
                int count=BattlePlan.Choices(field);
                PickerText(At(44,top,168,h),Label("PLAN_F"+field),18,s,SeaGlass);
                float width=795f/columns;
                for(int v=0;v<count;v++)
                {
                    if(!PickerTab(At(221+width*(v%columns),top+(h+7)*(v/columns),width-6,h),
                        PlanChoice(field,v),s,pendingPlan.Value(field)==v))continue;
                    pendingPlan=pendingPlan.With(field,v);
                    if(field==7)PlanItems();
                }
            }
            void Note(float top,string text,Color color)=>PickerText(At(45,top,970,46),text,19,s,color,TextAnchor.MiddleCenter);
            switch(planPage)
            {
                case 0:
                    Row(0,175,6);
                    if(PlanRole!=ArenaRole.Jungle)Row(1,251,4,53);
                    else
                    {
                        Note(252,Label("PLAN_JUNGLE"),Sunlight);
                        Row(10,314,3);
                        Note(380,Label("PLAN_HUNT"+pendingPlan.Value(10)),SeaGlass);
                    }
                    int spell=pendingPlan.SpellFor(PlanRole);
                    string seconds=spell==0?"":Mathf.RoundToInt(attributeRules.Economy.loadout.cooldown[spell])+" s   ·   ";
                    Note(435,seconds+Label("PLAN_HINT"+spell),LobbyCream);
                    Row(6,508,3);
                    break;
                case 1:
                    Row(2,175,4,47);
                    Row(3,293,3,49);Row(4,354,3,49);Row(5,415,3,49);
                    if(PlanRole==ArenaRole.Roam)
                    {
                        Row(8,479,4,49);
                        Note(537,Label("PLAN_ROAM"+pendingPlan.Roaming),LobbyCream);
                    }
                    else Note(519,Label("PLAN_ROAM"),LobbyCream);
                    break;
                case 2:
                    Row(7,187,3);
                    Note(260,itemSummary,Sunlight);
                    Note(313,Label("PLAN_ITEMS"),LobbyCream);
                    Row(9,390,5);
                    Note(476,Label("PLAN_MAP"+pendingPlan.Field),SeaGlass);
                    break;
                case 3:
                    string Name(int slot)=>slot<0?"…":selectorNames[Array.IndexOf(selectorSlots,slot)];
                    if(draftTable==null)
                    {
                        Note(174,Label("PLAN_BAN"),SeaGlass);
                        for(int n=0;n<selectorSlots.Length;n++)
                        {
                            int slot=selectorSlots[n];
                            var cell=At(44+n%4*245,244+n/4*70,237,60);
                            if(!ArenaRoles.CanBan(draftClasses,selectorSlots,PlanSlot,slot))
                                PickerText(cell,selectorNames[n],19,s,LobbyQuiet,TextAnchor.MiddleCenter);
                            else if(PickerTab(cell,selectorNames[n],s,draftBan==slot))draftBan=draftBan==slot?-1:slot;
                        }
                        if(HomeButton(At(317,488,426,65),Label("PLAN_DRAFT"),22,s))
                            draftTable=new ArenaRoles.DraftTable(draftClasses,selectorSlots,draftSeed,PlanSlot,PlayerRosterSlot,draftBan);
                    }
                    else
                    {
                        int turn=draftTable.Round;
                        var role=ArenaRoles.ForClass(heroStats[PlanSlot].role);
                        for(int n=0;n<5;n++)
                        {
                            int ally=draftTable.Pick(n,false);
                            float top=176+61*n;
                            if(n==turn)BattleHud.Fill(At(44,top,972,55),new Color(.07f,.23f,.27f));
                            PickerText(At(60,top,52,55),(n+1).ToString(),21,s,LobbyQuiet);
                            if(ally>=0)
                            {
                                var assigned=ArenaRoles.ForClass(draftClasses[ally]);
                                if(ally==PlanSlot)assigned=PlanRole;
                                else if(assigned==PlanRole)assigned=role;
                                PickerText(At(118,top,173,55),PositionLabel(assigned),18,s,SeaGlass);
                            }
                            PickerText(At(294,top,300,55),Name(ally),22,s,LobbyCream);
                            PickerText(At(615,top,365,55),Name(draftTable.Pick(n,true)),21,s,Sunlight,TextAnchor.MiddleRight);
                        }
                        if(turn>0&&turn<5)
                        {
                            int choice=draftTable.Pick(turn,false),column=0;
                            foreach(int slot in selectorSlots)
                            {
                                if(slot==draftBan||ArenaRoles.ForClass(draftClasses[slot])!=ArenaRoles.ForClass(draftClasses[choice]))continue;
                                if(PickerTab(At(44+column++*193,500,186,60),Name(slot),s,choice==slot))draftTable.Choose(slot);
                            }
                        }
                        if(!draftTable.Complete&&HomeButton(At(708,500,295,60),Label("PLAN_LOCK"),19,s))
                            draftTable.Confirm();
                    }
                    break;
            }
            if(HomeButton(At(24,630,213,64),Label("PLAN_RESET"),19,s))
            {pendingPlan=default;draftTable=null;draftBan=-1;PlanItems();return;}
            if((draftTable==null||draftTable.Complete)&&HomeButton(At(250,630,360,64),Label("PLAN_SAVE"),20,s))
            {CommitPreparation(false);return;}
            if(draftTable!=null&&!draftTable.Complete)
            {
                if(HomeButton(At(624,630,412,64),Label("PLAN_TAB3")+"   "+draftTable.Round+"/5",20,s))planPage=3;
            }
            else if(HomeButton(At(624,630,412,64),Label("HERO_SELECT_START"),23,s,HomeIcon.Swords,true))
                CommitPreparation(true);
        }

        private bool PlanUtility(Vector2 at)
        {
            if(sim.RegenReady(playerIndex)!=uint.MaxValue&&Fight.Recovery.Contains(at.x,at.y))regenPressed=true;
            else if(sim.VeilReady(playerIndex)!=uint.MaxValue&&Fight.Cloak.Contains(at.x,at.y))cloakPressed=true;
            else if(HasBattleAction&&RetributionButton.Contains(at))battleSpellPressed=true;
            else if(sim.RecallEnabled&&RecallButton.Contains(at))recallPressed=true;
            else return false;
            return true;
        }
        // The local game and the projected QA client share one layout.
        // Projected timers come only from the last accepted seat snapshot.
        private void DrawPlanUtilities(int spell, uint tick, uint spellReady, uint regenReady, uint veilReady,
            (int Progress,int Required,int Path) jungle=default)
        {
            if (spell >= 0)
            {
                var rect = RetributionButton;
                BattleHud.Fill(rect,new Color(.02f,.06f,.10f,.77f));
                int remain = spellReady > tick ? Mathf.CeilToInt((spellReady-tick)/(float)MatchMotion.TickRate) : 0;
                DrawSigil(new Rect(rect.center.x-22*Scale,rect.y,44*Scale,44*Scale),
                    ArenaPresentation.Retribution,BattleHud.Amber,false,remain,remain);
                string caption=BattleSpellName(spell);
                if(spell==0&&jungle.Required>0)
                {
                    caption=jungle.Progress<jungle.Required?$"{jungle.Progress}/{jungle.Required}":PlanChoice(10,jungle.Path);
                    if(remain==0&&sim.Neutrals!=null)
                    {
                        var tag=new Rect(rect.center.x-20f*Scale,rect.y+29f*Scale,40f*Scale,15f*Scale);
                        BattleHud.Fill(tag,new Color(.03f,.06f,.09f,.84f));
                        PickerText(tag,Mathf.FloorToInt(sim.Neutrals.RetributionDamage(tick)).ToString(),
                            12,Scale,BattleHud.Amber,TextAnchor.MiddleCenter);
                    }
                }
                PickerText(new Rect(rect.x,rect.y+45*Scale,rect.width,18*Scale),
                    caption,12,Scale,Color.white,TextAnchor.MiddleCenter);
            }
            void Small(FightLayout.Box box,uint ready,string name,string mark,Color color)
            {
                if(ready==uint.MaxValue)return;
                Rect r=BattleHud.Bounds(box);
                BattleHud.Fill(r,new Color(.02f,.06f,.10f,.85f));
                string text=ready>tick?Mathf.CeilToInt((ready-tick)/(float)MatchMotion.TickRate).ToString():mark;
                PickerText(new Rect(r.x,r.y,r.width,42*Scale),text,24,Scale,color,TextAnchor.MiddleCenter);
                PickerText(new Rect(r.x,r.y+42*Scale,r.width,24*Scale),Label(name),13,Scale,LobbyCream,TextAnchor.MiddleCenter);
            }
            Small(Fight.Recovery,regenReady,"PLAN_REGEN","+",SeaGlass);
            Small(Fight.Cloak,veilReady,"PLAN_CLOAK","V",Sunlight);
        }
    }
}
