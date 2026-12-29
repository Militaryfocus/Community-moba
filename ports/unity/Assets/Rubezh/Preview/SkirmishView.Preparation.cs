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
        private int historyFocus=-1;
        private System.Collections.Generic.List<MatchSummary> recentResults;
        private void DrawHistory(Rect safe,float s)
        {
            if(CloseHomeWindow(safe,1020*s,648*s,s,Label("PLAN_RECENT")))
            {historyOpen=false;lobbyModes=true;return;}
            Rect At(float x,float y,float w,float h=51)=>new Rect(safe.center.x+(x-510)*s,safe.center.y+(y-324)*s,w*s,h*s);
            if(recentResults.Count==0)
            {
                PickerText(At(40,293,940),Label("UNITY_HOME_NO_REPLAY"),22,s,LobbyCream,TextAnchor.MiddleCenter);
                return;
            }
            PickerText(At(42,86,936),Label("UNITY_LOBBY_MODE")+"   ·   "+Label("UX_HISTORY_COLUMNS"),18,s,LobbyQuiet,TextAnchor.MiddleCenter);
            for(int i=0;i<recentResults.Count;i++)
            {
                var row=recentResults[i];
                float y=147+59*i;
                int choice=Array.FindIndex(selectorSlots,slot=>heroKits[slot].id==row.Hero);
                string outcome=Label(row.Outcome==2?"RESULT_DRAW":row.Outcome==1?"RESULT_WIN":"RESULT_LOSE");
                BattleHud.Fill(At(36,y,948),i==historyFocus?new Color(.07f,.23f,.27f):new Color(.024f,.062f,.096f,.88f));
                void Cell(int x,int w,string text,Color tint)=>PickerText(At(x,y,w),text,18,s,tint,TextAnchor.MiddleCenter);
                Cell(39,101,outcome,row.Outcome==1?SeaGlass:row.Outcome==2?LobbyQuiet:new Color(1f,.60f,.53f));
                Cell(146,105,choice<0?row.Hero:selectorNames[choice],LobbyCream);
                Cell(255,131,PositionLabel(row.Position),SeaGlass);
                Cell(390,68,$"{row.Seconds/60:00}:{row.Seconds%60:00}",LobbyCream);
                Cell(462,117,$"{row.Kills}/{row.Deaths}/{row.Assists}",LobbyCream);
                Cell(583,77,row.Gold.ToString(),Sunlight);
                if(CanReplayHistory(i))
                {
                    if(HomeButton(At(666,y,149),Label("UNITY_LOBBY_REPLAY"),17,s))
                    {PlayHistoryReplay();return;}
                }
                else Cell(666,149,Label("UX_SUMMARY_ONLY"),LobbyQuiet);
                if(choice<0||!BattlePlan.Decode(row.Plan,out var plan)||!HomeButton(At(823,y,159),Label("PLAN_REUSE"),17,s))continue;
                // Open a preview over the list. Neither the home hero nor the
                // preferred hero changes until the player actually starts a match.
                historyFocus=i;
                OpenPreparation(choice,plan.With(0,(int)row.Position+1));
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
            PlayerPrefs.DeleteKey(HistoryReplayKey);
            PlayerPrefs.Save();
        }
        private void DrawPositions(Rect safe,float s)
        {
            if(CloseHomeWindow(safe,962*s,570*s,s,Label("PLAN_PREFS")))
            {positionsOpen=false;lobbyModes=true;return;}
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
            {
                DrawMenuSign(At(191+i*147,282,32,32),6+i);
                PickerText(At(223+i*147,272,108,54),positionWins[i]+" / "+positionGames[i],21,s,LobbyCream,TextAnchor.MiddleCenter);
            }
            var position=ArenaRoles.SeatFor(firstChoice,secondChoice,positionGames);
            PickerText(At(42,349,878,52),Label("PLAN_PREFERENCE"),19,s,LobbyCream,TextAnchor.MiddleCenter);
            if(!HomeButton(At(198,434,566,73),Label("PLAN_PLAY_AS")+"   ·   "+PositionLabel(position),22,s,HomeIcon.Swords,true))return;
            PlayerPrefs.SetInt("jade.primary",(int)firstChoice);
            PlayerPrefs.SetInt("jade.secondary",(int)secondChoice);
            PlayerPrefs.Save();
            positionsOpen=false;
            pickerFromModes=true;
            ShowLobbyPicker(false);
            offeredPosition=(int)position+1;
            PickLobbyHero(heroCatalog.Filter(true,offeredPosition,lobbyChoice));
        }
        private static ArenaRole EffectivePosition(BattlePlan plan,string heroClass) =>
            plan.Position==0?ArenaRoles.ForClass(heroClass):(ArenaRole)(plan.Position-1);

        private string PlannedHeroSummary(int slot,bool inCatalog=false)
        {
            if(!lobbyMapRoles||pickStory)return heroDetails[lobbyChoice];
            var plan=ReadPlan(slot);
            var role=EffectivePosition(plan,heroStats[slot].role);
            string prefix=inCatalog?Label("UX_THIS_MATCH"):heroClasses[lobbyChoice];
            return prefix+"  ·  "+PositionLabel(role)+"  ·  "+BattleSpellName(plan.SpellFor(role));
        }
        private int planPage,draftBan,draftSeed;
        private BattlePlan pendingPlan,initialPlan,priorBonuses;
        private int planPreviewChoice=-1,initialBan;
        private bool confirmDiscardPlan;
        private ArenaRoles.DraftTable initialDraft;
        private int[] lockedDraft;
        private ArenaRoles.DraftTable savedTable;
        private int lockedSeed,lockedBan;
        private ArenaRoles.DraftTable draftTable;
        private string[] draftClasses;
        private string itemSummary;
        private readonly System.Collections.Generic.List<int> planItemIcons = new System.Collections.Generic.List<int>(6);
        private int PlanHero=>planPreviewChoice>=0?planPreviewChoice:lobbyChoice;
        private int PlanSlot=>selectorSlots[PlanHero];
        private static string PlanKey(string id)=>"jade.plan.1."+id;
        private BattlePlan ReadPlan(int slot)
        {
            BattlePlan.Decode(PlayerPrefs.GetInt(PlanKey(heroKits[slot].id),0),out var plan);
            return offeredPosition>0?plan.With(0,offeredPosition):plan;
        }
        private void OpenPreparation(int previewChoice=-1,BattlePlan? historyPlan=null)
        {
            swapPlan=null;comparePlans=dualBan=false;forecastLevel=4;
            forecastSkills??=new SkillUpgradeState(JsonUtility.FromJson<SkillUpgradeState.Rules>(upgradeJson.text),1,0,true);
            planPreviewChoice=previewChoice;
            initialPlan=priorBonuses=pendingPlan=historyPlan??ReadPlan(PlanSlot);
            lobbyOrbit.Cancel();
            planOpen=true;confirmDiscardPlan=false;planPage=0;draftBan=-1;draftTable=null;
            draftSeed=UnityEngine.Random.Range(0,int.MaxValue);
            draftClasses=Array.ConvertAll(heroStats,h=>h.role);
            if(!historyPlan.HasValue&&lockedDraft!=null&&lockedDraft[PlayerRosterSlot]==PlanSlot)
            {
                draftTable=savedTable;
                draftSeed=lockedSeed;
                draftBan=lockedBan;
            }
            initialDraft=draftTable;
            initialBan=draftBan;
            attributeRules??=new MatchEconomy.Config(
                JsonUtility.FromJson<MatchEconomy.EconomyRules>(economyJson.text),
                JsonUtility.FromJson<MatchEconomy.ProgressionRules>(progressionJson.text),
                JsonUtility.FromJson<MatchEconomy.ItemRules>(itemsJson.text));
            DescribeTalents();
            PlanItems();
        }
        private void PlanItems()
        {
            var build=MatchEconomy.ClassBuild(attributeRules,heroStats[PlanSlot].role,pendingPlan.Shop);
            itemSummary="";
            planItemIcons.Clear();
            for(int n=0;n<build.OwnedCount(0);n++)
            {
                int id=MatchEconomy.BaseId(build.EquipmentAt(0,n));
                foreach(var item in build.Items)
                    if(item.id==id)
                    {
                        if(itemSummary.Length>0)itemSummary+="   ›   ";
                        planItemIcons.Add(ArenaPresentation.EquipmentIcon(id));
                        itemSummary+=Label("SHOP_ITEM_"+item.key.ToUpperInvariant());
                        break;
                    }
            }
        }
        private void ClosePreparation()
        {
            planOpen=false;
            planPreviewChoice=-1;
            confirmDiscardPlan=false;
        }
        private void BackFromPreparation()
        {
            if(swapPlan.HasValue||comparePlans||dualBan){swapPlan=null;comparePlans=dualBan=false;return;}
            if(confirmDiscardPlan){confirmDiscardPlan=false;return;}
            // A reopened draft is always complete and immutable. Cancelling it
            // or starting another creates a different table, never edits that one.
            if(pendingPlan.Code!=initialPlan.Code||draftBan!=initialBan||draftTable!=initialDraft)
            {confirmDiscardPlan=true;return;}
            ClosePreparation();
        }
        private bool LockPreparedTeam()
        {
            try
            {
                int[] next=draftTable?.Roster()??ArenaRoles.DraftMatch(draftClasses,selectorSlots,draftSeed,PlanSlot,PlayerRosterSlot,draftBan);
                if(!CompleteSides(next)){swapPlan=pendingPlan;return false;}
                lockedDraft=next;
            }
            catch(ArgumentException){swapPlan=pendingPlan;return false;}
            lockedSeed=draftSeed;
            lockedBan=draftBan;
            savedTable=draftTable;
            return true;
        }
        private void SavePreparation(Rect button)
        {
            if(!LockPreparedTeam())return;
            if(offeredPosition>0&&planPreviewChoice<0)offeredPosition=pendingPlan.Position;
            PlayerPrefs.SetInt(PlanKey(heroKits[PlanSlot].id),pendingPlan.Code);
            PlayerPrefs.Save();
            NotifyPreparationSaved(button,selectorNames[PlanHero]);
            ClosePreparation();
        }
        private void PlayPreparedMatch()
        {
            int slot=PlanSlot;
            if(!LockPreparedTeam())return;
            ClosePreparation();
            historyOpen=false;
            RememberHero(slot);
            storyMatch=false;
            EndLobbyPreview();
            BeginMatch(slot,rematchPlan:pendingPlan);
        }
        private ArenaRole PlanRole=>EffectivePosition(pendingPlan,heroStats[PlanSlot].role);
        private string BattleSpellName(int id)=>Label(id==0?"UNITY_RETRIBUTION":"PLAN_S"+id);
        private string PlanChoice(int field,int value)
        {
            if(value==0&&field<2)return Label("PLAN_AUTO");
            if(field==0)return PositionLabel((ArenaRole)(value-1));
            if(field==1)return BattleSpellName(value);
            return Label("PLAN_"+field+"_"+value);
        }

        private readonly string[,] talentDescriptions=new string[3,3];
        private static string BonusAmount(float value,bool percent) =>
            (value>0?"+":"")+(percent?100f*value:value).ToString("0.##")+(percent?"%":"");

        private void DescribeTalents()
        {
            for(int field=3;field<=5;field++)
            for(int value=0;value<3;value++)
            {
                var b=pendingPlan.With(field,value).Bonuses(attributeRules.Economy.loadout,field);
                string amount=b.Attack>0?BonusAmount(b.Attack,false):b.Speed>0?BonusAmount(b.Speed,false):
                    BonusAmount(b.Defense+b.Recovery+b.Rate,true);
                talentDescriptions[field-3,value]=PlanChoice(field,value)+"  "+amount;
            }
        }

        private void DrawPlanBonuses(Rect area,float s)
        {
            if(Event.current.type!=EventType.Repaint)return;
            var cfg=attributeRules.Economy.loadout;
            var from=priorBonuses.Bonuses(cfg);
            var to=pendingPlan.Bonuses(cfg);
            BattleHud.Fill(area,new Color(.017f,.061f,.09f));
            PickerText(new Rect(area.x,area.y,area.width,31*s),Label("UX_BONUS_TOTAL"),17,s,SeaGlass,TextAnchor.MiddleCenter);
            void Cell(int i,string key,float before,float after,bool percent)
            {
                float width=area.width/5f,x=area.x+i*width+4*s;
                bool changed=!Mathf.Approximately(before,after);
                string value=BonusAmount(after,percent);
                if(changed)value=BonusAmount(before,percent)+" → "+value;
                PickerText(new Rect(x,area.y+32*s,width-8*s,26*s),Label(key),16,s,LobbyQuiet,TextAnchor.MiddleCenter);
                PickerText(new Rect(x,area.y+58*s,width-8*s,32*s),value,20,s,changed?Sunlight:LobbyCream,TextAnchor.MiddleCenter);
            }
            Cell(0,"UNITY_ATTR_OFFENSE",from.Attack,to.Attack,false);
            Cell(1,"PLAN_3_0",from.Rate,to.Rate,true);
            Cell(2,"UNITY_LIVE_SPEED",from.Speed,to.Speed,false);
            Cell(3,"PLAN_5_2",from.Defense,to.Defense,true);
            Cell(4,"PLAN_5_1",from.Recovery,to.Recovery,true);
        }

        private void CancelTeamDraft()
        {
            draftTable=null;
            draftBan=-1;
        }
        private void ResetPlanTab()
        {
            switch(planPage)
            {
                case 0:
                    var reset=pendingPlan.With(0,0).With(1,0).With(6,0).With(10,0);
                    if(pendingPlan.Position==0)pendingPlan=reset;
                    else swapPlan=reset;
                    break;
                case 1:
                    priorBonuses=pendingPlan;
                    pendingPlan=pendingPlan.With(2,0).With(3,0).With(4,0).With(5,0).With(8,0);
                    break;
                case 2:
                    pendingPlan=pendingPlan.With(7,0).With(9,0);
                    PlanItems();
                    break;
                case 3: CancelTeamDraft();break;
            }
        }

        private BattlePlan? swapPlan;
        private SkillUpgradeState forecastSkills;
        private bool comparePlans,dualBan,banConflict;
        private int forecastLevel,banA,banB;
        private int[] banPool;
        private float banUntil;
        private bool CompleteSides(int[] roster)
        {
            if(roster.Length!=10||roster[PlayerRosterSlot]!=PlanSlot)return false;
            for(int side=0;side<2;side++)
            {
                int occupied=0;
                for(int seat=0;seat<5;seat++)
                    occupied|=1<<(int)ArenaRoles.ForClass(draftClasses[roster[side*5+seat]]);
                if(occupied!=31)return false;
            }
            return true;
        }

        private void DrawPlanPreview(Func<float,float,float,float,Rect> at,float s)
        {
            string T(string key)=>Label("FIELDPLAN_"+key);
            void Show(int column,int y,string text,Color color)=>PickerText(at(43+493*column,y,482,50),text,20,s,color,TextAnchor.MiddleCenter);
            if(HomeButton(at(30,20,164,58),Label("LEG_BACK"),20,s)){BackFromPreparation();return;}
            var hero=heroStats[PlanSlot];
            var plans=new[]{swapPlan.HasValue?pendingPlan:initialPlan,swapPlan??pendingPlan};
            bool valid=true;
            if(swapPlan.HasValue)
            {
                try
                {
                    int[] next=draftTable?.Complete==true?draftTable.Roster():
                        ArenaRoles.DraftMatch(draftClasses,selectorSlots,draftSeed,PlanSlot,PlayerRosterSlot,draftBan);
                    valid=CompleteSides(next);
                }
                catch(ArgumentException){valid=false;}
            }
            PickerText(at(211,20,805,58),selectorNames[PlanHero]+"   ·   "+T(swapPlan.HasValue?"SWAP":"FORECAST"),27,s,Sunlight);
            for(int column=0;column<2;column++)
            {
                BattleHud.Fill(at(43+493*column,105,482,406),new Color(.035f,.09f,.14f));
                var plan=plans[column];
                var position=EffectivePosition(plan,hero.role);
                Show(column,114,(column==0?"A":"B")+"   ·   "+PositionLabel(position),SeaGlass);
                Show(column,172,BattleSpellName(plan.SpellFor(position)),Sunlight);
                if(swapPlan.HasValue)
                {
                    Show(column,234,T("PATH"+(int)position),LobbyCream);
                    Show(column,308,T(position==ArenaRole.Roam?"ROAM":position==ArenaRole.Jungle?"JUNGLE":"LANER"),LobbyCream);
                    Show(column,394,T(position==ArenaRole.Roam?"ROAM2":position==ArenaRole.Jungle?"JUNGLE2":"LANER2"),LobbyCream);
                }
                else
                {
                    var q=OfflineSkirmish.Forecast(plan,attributeRules,forecastSkills,heroKits[PlanSlot].id,
                        hero.role,forecastLevel,hero.attack_cooldown,hero.hp_max);
                    Show(column,228,Label("BATTLE_FINAL_LEVEL").Replace("%d",forecastLevel.ToString()),LobbyCream);
                    Show(column,286,T("CYCLES")+"  "+q.Seconds.ToString("0.00")+" s",LobbyCream);
                    string left=q.Pool==SkillPool.None?"—":q.Left.ToString("0.#");
                    Show(column,347,T("RESERVE")+"  "+left+(q.Blocked>0?"   × S"+q.Blocked:""),LobbyCream);
                    Show(column,411,T("HIT")+"  "+q.Hit.ToString("0.#"),LobbyCream);
                }
            }
            if(swapPlan is {} proposal)
            {
                PickerText(at(50,530,960,56),T(valid?"BOTH":"VACANT"),19,s,valid?SeaGlass:Sunlight,TextAnchor.MiddleCenter);
                if(valid&&HomeButton(at(275,606,510,70),T("CONFIRM"),21,s,gold:true))
                {pendingPlan=proposal;swapPlan=null;}
                return;
            }
            PickerText(at(50,522,960,60),T("ASSUME"),18,s,LobbyQuiet,TextAnchor.MiddleCenter);
            for(int i=0;i<15;i++)if(PickerTab(at(33+i*66,604,62,68),(i+1).ToString(),s,forecastLevel==i+1))forecastLevel=i+1;
        }

        private void DrawBanSeries(Func<float,float,float,float,Rect> at,float s)
        {
            string T(string key)=>Label("FIELDPLAN_"+key);
            if(HomeButton(at(30,20,164,58),Label("LEG_BACK"),20,s)){dualBan=false;return;}
            int seconds=Mathf.Max(0,Mathf.CeilToInt(banUntil-Time.unscaledTime));
            bool choosing=seconds>0&&banPool==null;
            if(!choosing&&banPool==null)(banPool,banConflict)=BattlePlan.ResolveBans(draftClasses,selectorSlots,banA,banB);
            string Name(int slot)=>slot<0?"—":selectorNames[Array.IndexOf(selectorSlots,slot)];
            string title=choosing?T("BAN")+"  "+seconds+" s":(banConflict?T("VACANT"):T("PICK"))+"  ·  "+Name(banA)+" / "+Name(banB);
            PickerText(at(219,18,802,62),title,22,s,Sunlight);
            for(int n=0;n<selectorSlots.Length;n++)
            {
                int slot=selectorSlots[n];
                bool allowed=choosing?ArenaRoles.CanBan(draftClasses,selectorSlots,-1,slot):Array.IndexOf(banPool,slot)>=0;
                var cell=at(39+245*(n%4),128+(n/4)*112,236,96);
                if(!allowed){PickerText(cell,selectorNames[n],18,s,LobbyQuiet,TextAnchor.MiddleCenter);continue;}
                if(!PickerTab(cell,selectorNames[n],s,choosing&&slot==banA,portrait:slot))continue;
                if(choosing){banA=slot==banA?-1:slot;continue;}
                lockedDraft=ArenaRoles.DraftMatch(draftClasses,banPool,draftSeed,slot,PlayerRosterSlot);
                lockedSeed=draftSeed;
                ClosePreparation();historyOpen=false;RememberHero(slot);storyMatch=false;EndLobbyPreview();
                BeginMatch(slot,rematchPlan:ReadPlan(slot));return;
            }
            if(choosing&&HomeButton(at(285,512,490,72),Label("PLAN_DRAFT"),22,s))
                (banPool,banConflict)=BattlePlan.ResolveBans(draftClasses,selectorSlots,banA,banB);
        }

        private void DrawPreparation(Rect safe,float s)
        {
            float x=safe.center.x-530*s,y=safe.center.y-360*s;
            Rect At(float l,float t,float w,float h)=>new Rect(x+l*s,y+t*s,w*s,h*s);
            BattleHud.Fill(At(0,0,1060,720),new Color(.012f,.04f,.068f,.99f));
            BattleHud.Fill(At(0,0,1060,4),SeaGlass);
            if(comparePlans||swapPlan.HasValue){DrawPlanPreview(At,s);return;}
            if(dualBan){DrawBanSeries(At,s);return;}
            if(confirmDiscardPlan)
            {
                PickerText(At(80,185,900,80),Label("UX_DISCARD_PLAN"),32,s,Sunlight,TextAnchor.MiddleCenter);
                PickerText(At(80,269,900,65),Label("UX_DISCARD_NOTE"),21,s,LobbyCream,TextAnchor.MiddleCenter);
                if(HomeButton(At(106,386,405,78),Label("UX_EXIT_UNSAVED"),20,s))
                {ClosePreparation();return;}
                if(HomeButton(At(549,386,405,78),Label("UX_KEEP_EDITING"),21,s,gold:true))
                    confirmDiscardPlan=false;
                return;
            }
            if(HomeButton(At(22,18,142,54),Label("HERO_SELECT_BACK"),19,s))
            {BackFromPreparation();return;}
            PickerText(At(183,16,430,54),selectorNames[PlanHero]+"   /   "+PositionLabel(PlanRole),28,s,LobbyCream);
            PickerText(At(614,16,214,54),BattleSpellName(pendingPlan.SpellFor(PlanRole)),20,s,Sunlight,TextAnchor.MiddleRight);
            if(HomeButton(At(839,18,193,54),Label("FIELDPLAN_FORECAST"),19,s)){comparePlans=true;return;}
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
                    string caption=field>=3&&field<=5?talentDescriptions[field-3,v]:PlanChoice(field,v);
                    if(!PickerTab(At(221+width*(v%columns),top+(h+7)*(v/columns),width-6,h),
                        caption,s,pendingPlan.Value(field)==v,ArenaPresentation.PlanIcon(field,v))||pendingPlan.Value(field)==v)continue;
                    if(field==0){swapPlan=pendingPlan.With(field,v);return;}
                    if(field>=2&&field<=5)priorBonuses=pendingPlan;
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
                    Row(2,164,4,45);
                    Row(3,268,3,45);Row(4,320,3,45);Row(5,372,3,45);
                    if(PlanRole==ArenaRole.Roam)
                    {
                        Row(8,424,4,45);
                        PickerText(At(45,470,970,32),Label("PLAN_ROAM"+pendingPlan.Roaming),18,s,LobbyCream,TextAnchor.MiddleCenter);
                    }
                    else Note(438,Label("PLAN_ROAM"),LobbyCream);
                    DrawPlanBonuses(At(39,505,982,94),s);
                    break;
                case 2:
                    Row(7,187,3);
                    for (int i=0;i<planItemIcons.Count;i++)
                    {
                        int icon=planItemIcons[i];
                        DrawIconTile(At(530-24*planItemIcons.Count+48*i,248,44,44),IconPage(icon),icon);
                    }
                    Note(292,itemSummary,Sunlight);
                    Note(335,Label("PLAN_ITEMS"),LobbyCream);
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
                            else if(PickerTab(cell,selectorNames[n],s,draftBan==slot,portrait:slot))draftBan=draftBan==slot?-1:slot;
                        }
                        if(attributeRules.Economy.experiments is {mirror_bans:true,ban_seconds:>0} experiment&&
                            HomeButton(At(751,488,255,65),Label("FIELDPLAN_SERIES"),18,s))
                        {
                            dualBan=true;banPool=null;banA=-1;banConflict=false;
                            banUntil=Time.unscaledTime+experiment.ban_seconds;
                            int index=new System.Random(draftSeed).Next(selectorSlots.Length+1);
                            banB=index==selectorSlots.Length?-1:selectorSlots[index];
                            if(!ArenaRoles.CanBan(draftClasses,selectorSlots,-1,banB))banB=-1;
                            return;
                        }
                        if(HomeButton(At(317,488,426,65),Label("PLAN_DRAFT"),22,s))
                            draftTable=new ArenaRoles.DraftTable(draftClasses,selectorSlots,draftSeed,PlanSlot,PlayerRosterSlot,draftBan);
                    }
                    else
                    {
                        int turn=draftTable.Round;
                        var role=ArenaRoles.ForClass(heroStats[PlanSlot].role);
                        ArenaRole Assigned(int ally)
                        {
                            if(ally==PlanSlot)return PlanRole;
                            var normal=ArenaRoles.ForClass(draftClasses[ally]);
                            return normal==PlanRole?role:normal;
                        }
                        PickerText(At(58,162,454,44),Label("UX_ALLIES"),20,s,SeaGlass);
                        PickerText(At(538,162,460,44),Label("UX_OPPONENTS"),20,s,Sunlight,TextAnchor.MiddleRight);
                        for(int n=0;n<5;n++)
                        {
                            int ally=draftTable.Pick(n,false);
                            int opponent=draftTable.Pick(n,true);
                            float top=209+47*n;
                            if(n==turn)BattleHud.Fill(At(44,top,972,44),new Color(.07f,.23f,.27f));
                            PickerText(At(60,top,40,44),(n+1).ToString(),20,s,LobbyQuiet);
                            if(ally>=0)
                                PickerText(At(102,top,178,44),PositionLabel(Assigned(ally)),18,s,SeaGlass);
                            string allyName=Name(ally)+(ally==PlanSlot?"  ·  "+Label("UX_YOU"):"");
                            PickerText(At(285,top,225,44),allyName,21,s,LobbyCream);
                            PickerText(At(536,top,266,44),Name(opponent),21,s,Sunlight,TextAnchor.MiddleRight);
                            if(opponent>=0)
                                PickerText(At(809,top,189,44),PositionLabel(ArenaRoles.ForClass(draftClasses[opponent])),18,s,LobbyQuiet,TextAnchor.MiddleRight);
                        }
                        if(!draftTable.Complete)
                        {
                            int choice=draftTable.Pick(turn,false),column=0;
                            string action=Label(turn==0?"UX_DRAFT_SELF":"UX_DRAFT_ALLY");
                            Note(449,$"{turn+1}/5   ·   "+action+"   ·   "+PositionLabel(Assigned(choice)),SeaGlass);
                            if(turn==0)
                                PickerText(At(44,511,632,66),Name(choice),23,s,LobbyCream,TextAnchor.MiddleCenter);
                            else foreach(int slot in selectorSlots)
                            {
                                if(slot==draftBan||ArenaRoles.ForClass(draftClasses[slot])!=ArenaRoles.ForClass(draftClasses[choice]))continue;
                                if(PickerTab(At(44+column++*211,511,203,66),Name(slot),s,choice==slot))draftTable.Choose(slot);
                            }
                            var confirm=At(703,511,301,66);
                            if(HomeButton(confirm,Label("PLAN_LOCK"),19,s,gold:true))
                            {GuardPlanTap(confirm);draftTable.Confirm();return;}
                        }
                        else Note(486,Label("UX_DRAFT_DONE"),SeaGlass);
                    }
                    break;
            }
            bool drafting=planPage==3||draftTable!=null||draftBan>=0;
            PickerText(At(24,684,1012,33),Label(drafting?"UX_DRAFT_LIFETIME":"UX_PLAN_LIFETIME"),17,s,LobbyQuiet,TextAnchor.MiddleCenter);
            if(draftTable!=null&&!draftTable.Complete)
            {
                var cancel=At(24,616,300,64);
                if(HomeButton(cancel,Label("UX_CANCEL_DRAFT"),19,s))
                {GuardPlanTap(cancel);CancelTeamDraft();return;}
                string progress=Label("PLAN_TAB3")+"   "+(draftTable.Round+1)+"/5";
                if(planPage!=3)
                {
                    if(HomeButton(At(336,616,294,64),progress,20,s))planPage=3;
                }
                var fill=At(642,616,394,64);
                if(HomeButton(fill,Label("UX_AUTOFILL"),20,s))
                {
                    GuardPlanTap(fill);
                    while(!draftTable.Complete)draftTable.Confirm();
                    planPage=3;
                }
                return;
            }
            if(planPage!=3||draftTable!=null||draftBan>=0)
            {
                string resetKey=planPage==3?"UX_CANCEL_DRAFT":planPage==1?"UX_BASE_TALENTS":"UX_RESET_TAB";
                if(HomeButton(At(24,616,260,64),Label(resetKey),18,s))
                {ResetPlanTab();return;}
            }
            var save=At(296,616,356,64);
            if(HomeButton(save,Label("PLAN_SAVE"),20,s))
            {SavePreparation(save);return;}
            if(HomeButton(At(664,616,372,64),Label("UX_PLAY_ONCE"),23,s,HomeIcon.Swords,true))
                PlayPreparedMatch();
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
            if(Event.current.type!=EventType.Repaint)return;
            bool local=projectedQa==null && sim!=null;
            if (spell >= 0)
            {
                var rect = RetributionButton;
                BattleHud.Fill(rect,new Color(.02f,.06f,.10f,.77f));
                float remain=spellReady>tick?(spellReady-tick)/(float)MatchMotion.TickRate:0f;
                bool blocked=local&&remain==0f&&sim.SpellBlock(playerIndex)!=OfflineSkirmish.UtilityBlock.None;
                float cycle=local?sim.SpellCooldownSeconds(playerIndex):0f;
                var dial=new Rect(rect.center.x-22*Scale,rect.y,44*Scale,44*Scale);
                DrawSpellDial(dial,spell,remain,cycle,blocked);
                if(blocked)
                    BattleHud.Text(new Rect(dial.xMax,rect.y,29*Scale,dial.height),"×",Mathf.RoundToInt(21*Scale),BattleHud.Amber);
                string caption=BattleSpellName(spell);
                if(spell==0&&jungle.Required>0)
                {
                    string progress=jungle.Progress<jungle.Required?$"{jungle.Progress}/{jungle.Required}":PlanChoice(10,jungle.Path);
                    PickerText(new Rect(rect.x,rect.y+3*Scale,32*Scale,38*Scale),
                        progress,13,Scale,SeaGlass,TextAnchor.MiddleCenter);
                    if(local&&!blocked&&remain==0f&&sim.Neutrals!=null)
                    {
                        var tag=new Rect(dial.xMax,rect.y+3*Scale,32*Scale,38*Scale);
                        PickerText(tag,Mathf.FloorToInt(sim.Neutrals.RetributionDamage(tick)).ToString(),
                            12,Scale,BattleHud.Amber,TextAnchor.MiddleCenter);
                    }
                }
                PickerText(new Rect(rect.x,rect.y+45*Scale,rect.width,22*Scale),
                    caption,14,Scale,blocked?LobbyQuiet:Color.white,TextAnchor.MiddleCenter);
            }
            void Small(FightLayout.Box box,uint ready,string name,int icon,Color color,OfflineSkirmish.UtilityBlock reason)
            {
                if(ready==uint.MaxValue)return;
                Rect r=BattleHud.Bounds(box);
                BattleHud.Fill(r,new Color(.02f,.06f,.10f,.85f));
                bool blocked=reason!=OfflineSkirmish.UtilityBlock.None;
                var badge=new Rect(r.center.x-20*Scale,r.y,40*Scale,40*Scale);
                if (ready>tick || blocked)
                {
                    string text=ready>tick?Mathf.CeilToInt((ready-tick)/(float)MatchMotion.TickRate).ToString():
                        reason==OfflineSkirmish.UtilityBlock.FullHealth?"100%":"×";
                    PickerText(new Rect(r.x,r.y,r.width,42*Scale),text,24,Scale,blocked?LobbyQuiet:color,TextAnchor.MiddleCenter);
                }
                else DrawSigil(badge,icon,color);
                PickerText(new Rect(r.x,r.y+42*Scale,r.width,24*Scale),Label(name),13,Scale,LobbyCream,TextAnchor.MiddleCenter);
            }
            Small(Fight.Recovery,regenReady,"PLAN_REGEN",ArenaPresentation.RecoveryIcon,SeaGlass,local?sim.RegenBlock(playerIndex):default);
            Small(Fight.Cloak,veilReady,"PLAN_CLOAK",ArenaPresentation.VeilIcon,Sunlight,local?sim.VeilBlock(playerIndex):default);
            DrawUtilityFeedback();
        }
    }
}
