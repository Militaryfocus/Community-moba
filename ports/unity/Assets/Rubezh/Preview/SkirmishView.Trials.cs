using UnityEngine;
using N2=System.Numerics.Vector2;
using Rubezh.Simulation;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private string FieldText(string suffix)=>Label("FIELDKIT_"+suffix);
        private string RetreatText(string key)=>Label("FIELDEXIT_"+key);
        private void StartRetreat(int pass,int successes)
        {
            // Each repetition gets a new match, resource pool, fog and inputs.
            ReloadPractice(new PracticeOptions{Slot=practice.Slot,Level=8,Personal=false,
                Mode=OfflineSkirmish.Exercise.Dummy,Approach=practice.Approach,ReviewTick=practice.ReviewTick,
                RetreatPass=pass,RetreatWins=successes});
        }
        private void DrawRetreatInvite()
        {
            float s=Scale;
            var panel=ResultPanel(890,450);
            Rect R(float x,float y,float w,float h)=>new Rect(panel.x+x*s,panel.y+y*s,w*s,h*s);
            ResultLine(panel,30,51,RetreatText("TITLE")+"   ·   "+DirectorTime(practice.ReviewTick),26,Sunlight);
            ResultLine(panel,106,38,RetreatText("OFFER"),20,LobbyCream);
            ResultLine(panel,154,38,RetreatText("GUIDE"),19,SeaGlass);
            ResultLine(panel,207,38,RetreatText("LOCAL"),18,LobbyQuiet);
            if(HomeButton(R(38,280,385,65),RetreatText("LESSON"),20,s))
            {
                ReloadPractice(new PracticeOptions{Slot=practice.Slot,Level=8,Personal=false,Trial=1,
                    Mode=OfflineSkirmish.TrialMode(localKit.id,1)});
                return;
            }
            if(HomeButton(R(444,280,408,65),RetreatText("START"),20,s,gold:true))
            {StartRetreat(0,0);return;}
            if(HomeButton(R(316,362,260,55),Label("UNITY_VIEW_MENU"),18,s))ClosePractice();
        }
        private void DrawRetreatPractice(OfflineSkirmish.RetreatSession run)
        {
            float s=Scale;
            string title=RetreatText("TITLE")+"  "+(run.Pass+1)+"/3  ·  "+RetreatText("ANGLE"+run.Pass);
            string skill=run.Slot>0?Label(localKit.skills[run.Slot-1].short_key):"";
            if(!practicePanel&&!sim.Ended)
            {
                if(HomeButton(PracticeButton,FieldText("CHECK"),16,s,HomeIcon.Practice)){OpenPracticePanel(true);return;}
                if(Event.current.type!=EventType.Repaint)return;
                var safe=BattleHud.SafeArea;
                float width=Mathf.Min(610*s,safe.width*.57f);
                var strip=new Rect(safe.center.x-width*.5f,safe.yMax-204*s,width,90*s);
                BattleHud.Fill(strip,new Color(.014f,.04f,.068f,.91f));
                void Row(int index,string text,Color color)=>PickerText(new Rect(strip.x+8*s,strip.y+30*s*index,width-16*s,30*s),
                    text,16,s,color,TextAnchor.MiddleCenter);
                Row(0,title+"   ·   "+TrialTime((int)OfflineSkirmish.RetreatSession.Limit-(int)sim.TickIndex),Sunlight);
                Row(1,run.ReadyTicks>=6?skill+"   ·   "+RetreatText("NOW"):FieldText("WAIT"),SeaGlass);
                Row(2,RetreatText("GUIDE"),LobbyCream);
                return;
            }
            var panel=ResultPanel(878,476);
            Rect R(float x,float y,float w,float h)=>new Rect(panel.x+x*s,panel.y+y*s,w*s,h*s);
            int wins=practice.RetreatWins+(run.Passed?1:0);
            bool finished=run.End!=0;
            ResultLine(panel,29,53,title+"   ·   "+DirectorTime(practice.ReviewTick),25,Sunlight);
            ResultLine(panel,99,44,finished?RetreatText(run.Result.ToString().ToUpperInvariant()):Label("UNITY_VIEW_PAUSE"),20,LobbyCream);
            string cast=run.Cast>0?Label(localKit.skills[run.Cast-1].short_key)+"   "+run.Distance.ToString("0.00")+" m   ·   ":"";
            ResultLine(panel,160,40,cast+TrialTime((int)(finished?run.End:sim.TickIndex))+"   ·   "+
                MasterText("SUCCESS")+"   "+wins+"/"+(finished?run.Pass+1:3),20,SeaGlass);
            ResultLine(panel,223,40,RetreatText("GUIDE"),18,LobbyCream);
            ResultLine(panel,274,40,RetreatText("LOCAL"),17,LobbyQuiet);
            if(HomeButton(R(32,359,235,65),Label("UNITY_VIEW_MENU"),19,s)){ClosePractice();return;}
            if(HomeButton(R(283,359,235,65),Label("DRILL_RETRY"),19,s)){StartRetreat(run.Pass,practice.RetreatWins);return;}
            string next=!finished?Label("DRILL_RESUME"):run.Pass<2?RetreatText("NEXT"):RetreatText("AGAIN");
            if(HomeButton(R(534,359,312,65),next,19,s,gold:true))
            {
                if(!finished)OpenPracticePanel(false);
                else if(run.Pass<2)StartRetreat(run.Pass+1,wins);
                else StartRetreat(0,0);
            }
        }
        private void StartFieldCheck(bool variant,bool experiment=false)
        {
            ReloadPractice(new PracticeOptions{Slot=practice.Slot,Mode=OfflineSkirmish.Exercise.Dummy,
                Started=true,Personal=false,Combat=true,Variant=variant,Experiment=experiment});
        }
        private string FaultText(OfflineSkirmish.Feedback clue)
        {
            if(clue.Reason==OfflineSkirmish.Fault.None)return "";
            string when=TrialTime((int)clue.At);
            string reason=FieldText("WHY_"+clue.Reason.ToString().ToUpperInvariant());
            if(clue.Reason==OfflineSkirmish.Fault.Lost)return when+"   ·   "+reason;
            string expected=clue.Expected==4?FieldText("WAIT"):clue.Expected==0?FieldText("ATTACK"):clue.Expected.ToString();
            return when+"   ·   "+FieldText("EXPECTED")+" "+expected+
                (clue.Actual>0?" → "+clue.Actual:"")+"   ·   "+reason;
        }
        private void DrawCombatCheck(OfflineSkirmish.CombatCheck c)
        {
            float s=Scale;
            var safe=BattleHud.SafeArea;
            int bit=System.Array.IndexOf(MasteryJournal.Roster,c.Hero);
            string title=FieldText(c.Hero.ToUpperInvariant())+"  "+c.AttemptId(attemptSerial)+
                (bit>=0&&(Journal.FieldWins&(1<<bit))!=0?"  ★":"");
            string step=c.Stage+"/"+c.Steps.Length;
            string time=TrialTime((int)(c.End>0?c.End:sim.TickIndex));
            string guide=FieldText((c.Experiment==OfflineSkirmish.KitExperiment.None?"HOW_":"LAB_")+c.Hero.ToUpperInvariant());
            string number(float v)=>v.ToString("0.#");
            string supply=sim.ResourceKind(playerIndex)==SkillPool.None?Label("DRILL_CASTS")+" "+sim.Training.Casts:
                number(c.Initial)+" → "+number(sim.ResourceAmount(playerIndex))+"   ·   "+
                FieldText("SPENT")+" "+number(c.Spent)+"   ·   "+FieldText("REGEN")+" +"+number(c.Regen)+
                "   ·   "+FieldText("REFUND")+" +"+number(c.Recovered);
            if(!practicePanel&&!sim.Ended)
            {
                if(HomeButton(PracticeButton,FieldText("CHECK"),16,s,HomeIcon.Practice)){OpenPracticePanel(true);return;}
                if(Event.current.type!=EventType.Repaint)return;
                float width=Mathf.Min(610*s,safe.width*.57f);
                var strip=new Rect(safe.center.x-width*.5f,safe.yMax-208*s,width,93*s);
                BattleHud.Fill(strip,new Color(.014f,.04f,.068f,.91f));
                void Row(int index,string text,Color color)=>PickerText(new Rect(strip.x+8*s,strip.y+30*s*index,width-16*s,30*s),
                    text,16,s,color,TextAnchor.MiddleCenter);
                string next=c.Expected==4?FieldText("WAIT"):c.Expected==0?FieldText("ATTACK"):Label(localKit.skills[c.Expected-1].short_key);
                if(c.Expected>=1&&c.Expected<=3&&!sim.CanFundSkill(playerIndex,c.Expected))
                    next=FieldText("WHY_SHORTAGE");
                Row(0,c.Experiment!=OfflineSkirmish.KitExperiment.None?c.Experiment.ToString():title+"   ·   "+step+"   ·   "+next+"   ·   "+time,Sunlight);
                Row(1,guide,LobbyCream);
                Row(2,supply,SeaGlass);
                return;
            }
            var panel=ResultPanel(946,581);
            Rect R(float x,float y,float w,float h)=>new Rect(panel.x+x*s,panel.y+y*s,w*s,h*s);
            string status=c.Passed?MasterText("SUCCESS"):c.End==0?Label("UNITY_VIEW_PAUSE"):MasterText("AGAIN");
            ResultLine(panel,24,57,title+"   ·   "+status,27,Sunlight);
            ResultLine(panel,89,43,guide,19,LobbyCream);
            string Yes(bool flag)=>flag?"✓":"–";
            string detail=c.Hero switch
            {
                "granit"=>Label("TRAIT_GUARD")+" "+Yes(c.Guard)+"   ·   "+Label("DRILL_CONTROL")+" "+Yes(c.Extended),
                "asteria" or "veya"=>Label("DRILL_HITS")+" "+c.Pulses[0]+" / "+c.Pulses[1]+"   ·   "+
                    (c.Hero=="veya"?FieldText("STREAK")+" "+Yes(c.ActiveSeries):FieldText("STOP")+" "+TrialTime((int)c.Interrupted)),
                "iskra"=>FieldText("CHARGE")+" "+Yes(c.Charged)+"   ·   "+Label("DRILL_HITS")+" "+
                    OfflineSkirmish.Merits.Count(sim.Training.Lesson.Victims[1])+"   ·   "+Label("DRILL_CONTROL")+" "+Yes(c.Aligned),
                "ratibor"=>number(c.FirstDistance)+" → "+number(c.SecondDistance)+" m   ·   "+Label("DRILL_CONTROL")+" "+Yes(c.Extended),
                "strizh"=>number(c.Sideways)+" m   ·   "+FieldText("INTERCEPT")+" "+c.Intercepts,
                "omela"=>FieldText("INTERCEPT")+" "+c.Intercepts+"   ·   "+Label("DRILL_TRAIT")+" "+Yes(c.Extra),
                "gorn"=>FieldText("CHARGE")+" "+Yes(c.Charged)+"   ·   "+Label("TRAIT_BARRIER")+" "+Yes(c.Extra)+
                    (c.HammerLanded?"   ×"+c.HammerPower.ToString("0.####"):""),
                "lada"=>FieldText("CHARGE")+" "+Yes(c.Charged)+"   ·   "+Label("DRILL_HEAL")+" "+OfflineSkirmish.Merits.Count(c.HealedMask)+
                    "/2   ·   "+number(c.FirstDistance)+" / "+number(c.SecondDistance)+" m",
                "tikhon"=>Label("TRAIT_RESCUE")+" "+sim.CombatAuditAt(playerIndex).TimelyShields+"   ·   "+
                    FieldText("STOP")+" "+sim.CombatAuditAt(playerIndex).InterruptedCasts+"   ·   "+Label("DRILL_HEAL")+" "+number((float)sim.Training.HealedAlly),
                _=>FieldText("BASE")+" "+number(c.Initial)+"−"+number(c.SequenceCost)+"+"+number(c.Recovered)+
                    " = "+number(c.BaseBalance)+"   ·   "+FieldText("EXIT")+" "+Yes(c.Crossed)
            };
            ResultLine(panel,146,40,step+"   ·   "+time+"   ·   "+detail,20,SeaGlass);
            ResultLine(panel,200,40,supply,20,LobbyCream);
            ResultLine(panel,255,41,FaultText(c.First),18,Sunlight);
            ResultLine(panel,310,39,FieldText("LOCAL")+"   ·   "+(c.Experiment==OfflineSkirmish.KitExperiment.None?
                FieldText("B_"+c.Hero.ToUpperInvariant()):c.Experiment.ToString()),18,LobbyCream);
            if(HomeButton(R(29,375,262,68),Label("UNITY_VIEW_MENU"),21,s)){ClosePractice();return;}
            if(HomeButton(R(304,375,312,68),FieldText("SWITCH")+" "+(c.Variant?"A":"B"),20,s))
            {StartFieldCheck(!c.Variant);return;}
            if(HomeButton(R(628,375,287,68),Label("DRILL_RETRY"),21,s,gold:true)){ReloadPractice(practice);return;}
            if(c.End==0&&HomeButton(R(29,464,262,62),Label("DRILL_RESUME"),19,s))
            {OpenPracticePanel(false);return;}
            if(HomeButton(R(304,464,611,62),FieldText(c.Experiment==OfflineSkirmish.KitExperiment.None?"EXPERIMENT":"CHECK"),18,s))
                StartFieldCheck(c.Variant,c.Experiment==OfflineSkirmish.KitExperiment.None);
        }

        // Ground markers are built in LateUpdate alongside the existing aim
        // circle, using only identified bodies and the player's own timers.
        private void FieldAim(N2 here,N2 aim,N2 end,float radius)
        {
            var skill=localKit.skills[aimingSkill-1];
            if(skill.map_chain_radius>0f&&sim.AimRecipient(aimingSkill,aim,gestureTarget).Mode==AttackMode.Hero)
                GroundGuide(end,skill.map_chain_radius,new Color(.38f,.76f,1f,.62f));
            if(skill.movement_mode!="phase")return;
            if(aim.LengthSquared()>.000001f)
            {
                var wanted=here+N2.Normalize(aim)*skill.range*Mathf.Min(1f,aim.Length());
                if(N2.DistanceSquared(wanted,end)>.0025f)GroundGuide(wanted,.36f,BattleHud.Amber);
            }
            for(int i=0;i<sim.PlayerCount;i++)
            {
                if(!sim.CanSeeHero(sim.LocalTeam,i))continue;
                var foe=sim.PlayerAt(i);
                if(foe.Alive&&foe.Hero.Spec.Team!=sim.LocalTeam&&N2.Distance(foe.Hero.Position,end)<=radius+foe.Hero.Spec.BodyRadius)
                    GroundGuide(foe.Hero.Position,foe.Hero.Spec.BodyRadius,BattleHud.Amber);
            }
        }
        private void CombatGuide()
        {
            if(sim.Training?.Retreat is {End:0,ReadyTicks:>=6} run&&
                sim.CanSeeHero(sim.LocalTeam,sim.Training.Enemy))
                GroundGuide(run.Guide,.68f,new Color(.38f,1f,.76f,.86f));
            if(sim.Training?.Battle is not {} c)return;
            if(c.Experiment==OfflineSkirmish.KitExperiment.KLI_BACK&&c.ReturnUntil>0&&sim.TickIndex<=c.ReturnUntil)
                GroundGuide(c.Opening,.84f,BattleHud.Amber);
            if(c.Experiment==OfflineSkirmish.KitExperiment.VEY_DRIFT&&
                sim.DriftLane(sim.LocalTeam,out var start,out var last,out float radius))
            {
                GroundGuide(start,radius,BattleHud.Amber);
                GroundGuide(last,radius,BattleHud.Amber);
            }
            if(c.Point!=N2.Zero)GroundGuide(c.Point,.84f,new Color(.38f,1f,.76f,.86f));
            if(c.Wall!=N2.Zero)GroundGuide(c.Wall,.66f,BattleHud.Amber);
        }

        private void DrawFieldForecast()
        {
            if(ReadOnlyView||projectedQa!=null||sim.Ended||localKit==null||!sim.PlayerAt(playerIndex).Alive)return;
            float s=Scale;
            void Tag(Vector2 center,string text,Color color,float width=112)
            {
                var rect=new Rect(center.x-width*s*.5f,center.y-12*s,width*s,24*s);
                BattleHud.Fill(rect,new Color(.02f,.06f,.10f,.92f));
                PickerText(rect,text,15,s,color,TextAnchor.MiddleCenter);
            }
            // The lane traced by moving volleys is fixed at cast time. The
            // observer must already be entitled to see the winding-up field.
            if(sim.Training?.Battle?.Experiment==OfflineSkirmish.KitExperiment.VEY_DRIFT&&
                sim.DriftLane(sim.LocalTeam,out var start,out var finish,out float width))
            {
                var forward=N2.Normalize(finish-start);
                var wing=new N2(-forward.Y,forward.X)*width;
                var tint=GUI.color;
                GUI.color=BattleHud.Amber;
                DrawAimLine(AimScreen(start+wing),AimScreen(finish+wing));
                DrawAimLine(AimScreen(start-wing),AimScreen(finish-wing));
                GUI.color=new Color(.97f,.73f,.35f,.29f);
                for(int i=-5;i<=5;i++)
                {
                    var offset=wing*(i/6f);
                    DrawAimLine(AimScreen(start+offset),AimScreen(finish+offset));
                }
                GUI.color=tint;
            }
            uint slam=sim.EarliestSlam();
            if(slam>0)Tag(new Vector2(ChainButton.center.x,ChainButton.yMin-14*s),"t "+slam,Sunlight,84);
            if(aimingFinger<0||OverAimCancel())return;
            var aim=AimVector();
            var point=aimMarker??sim.PlayerAt(playerIndex).Hero.Position;
            var anchor=AimScreen(point)+Vector2.down*40*s;
            int slot=aimingSkill;
            string Flag(bool v)=>v?"✓":"–";
            switch(localKit.id)
            {
                case "veya" when slot==1:
                case "asteria" when slot==1:
                    if(!aimMarker.HasValue)break;
                    if(aim.LengthSquared()<.000001f&&!sim.TryTapAim(slot,out aim,gestureTarget))break;
                    var stop=sim.ShotStop(slot,aim,out var contact);
                    Tag(AimScreen(contact)+Vector2.down*38*s,FieldText("AT_"+stop.ToString().ToUpperInvariant()),Sunlight);
                    break;
                case "ratibor" when slot==2:
                    var spear=sim.SpearWindow(point);
                    if(spear.Ticks>0)Tag(anchor,TrialTime((int)spear.Ticks)+" "+Flag(spear.Intersects),Sunlight);
                    break;
                case "strizh" when slot==2:
                    var shot=sim.NextShotFrom(point);
                    Tag(anchor,shot.Distance.ToString("0.00")+" m   "+Flag(shot.Ready),Sunlight);
                    break;
                case "omela" when slot==3:
                    var trap=sim.TrapWindow(point);
                    if(trap.Found)Tag(anchor,Flag(trap.Overlap)+"   "+trap.Spare+" t",trap.Spare<=0?BattleHud.Amber:SeaGlass);
                    break;
                case "gorn" when slot==2:
                    var ward=sim.WardEstimate();
                    Tag(anchor,Label("DRILL_SHIELD")+" "+ward.Amount.ToString("0.#")+
                        (ward.Bonus>0?"   +"+ward.Bonus.ToString("0.#")+"  (−3)":"")+"   "+Flag(!ward.Blocked),Sunlight,240);
                    break;
                case "lada" when slot==1:
                    int count=sim.AlliesAtLanding(point);
                    if(count>=0)Tag(anchor,Label("DRILL_HEAL")+" "+count,SeaGlass,155);
                    break;
                case "tikhon" when slot==1:
                    for(int i=0;i<sim.PlayerCount;i++)
                    {
                        float gain=sim.PrayerEstimate(i,aim);
                        if(gain>=0f)Tag(AimScreen(sim.PlayerAt(i).Hero.Position)+Vector2.down*40*s,"+"+gain.ToString("0.#"),SeaGlass,76);
                    }
                    break;
                case "klin" when slot==3:
                    var hit=sim.ExecutionForecast(aim,gestureTarget);
                    if(hit.Hero)Tag(anchor,"≤ 30% "+Flag(hit.Execute)+"   ·   "+Label("DRILL_SHIELD")+" "+Flag(hit.Shield),Sunlight,212);
                    break;
            }
        }

        private bool trialResolved;
        private int trialGain,trialBadges;
        private bool EndTrial(OfflineSkirmish.Trial lesson)
        {
            if(trialResolved)return true;
            if(!lesson.Failed&&lesson.Finished==0&&sim.TickIndex<lesson.Limit&&!sim.Ended)return false;
            trialResolved=true;
            OpenPracticePanel(true);
            if(lesson.Stars>0)
            {
                int before=Journal.Badges;
                // Keep the accepted date across midnight and local zone changes.
                int day=practice.Day;
                string id=heroKits[practice.Slot].id;
                trialGain=lesson.Goal!=OfflineSkirmish.Mission.None?
                    Journal.CompleteDaily(id,practice.Trial,day):
                    Journal.Trial(id,practice.Trial,practice.Tier,lesson.Stars,(int)lesson.Finished);
                trialBadges=Journal.Badges-before;
                SaveJournal();
            }
            return true;
        }

        private void DrawTrial(OfflineSkirmish.Trial lesson)
        {
            float s=Scale;
            int slot=practice.Slot;
            string id=heroKits[slot].id;
            var d=sim.Training;
            bool done=lesson.Finished!=0;
            bool daily=lesson.Goal!=OfflineSkirmish.Mission.None;
            string title=lesson.Demo?MasterText("DEMO"):MasterText(daily?"TAB1":"TAB0");
            string progress=lesson.Progress+" / "+lesson.Steps.Length;
            string timer=(Mathf.Max(0,(float)lesson.Limit-sim.TickIndex)/MatchMotion.TickRate).ToString("0.0")+" s";
            if(!practicePanel&&!sim.Ended)
            {
                if(HomeButton(PracticeButton,title,17,s,HomeIcon.Practice))
                {OpenPracticePanel(true);return;}
                if(done||lesson.Failed||Event.current.type!=EventType.Repaint)return;
                int button=lesson.Slot;
                var safe=BattleHud.SafeArea;
                var strip=new Rect(safe.center.x-207*s,safe.yMax-192*s,414*s,68*s);
                BattleHud.Fill(strip,new Color(.014f,.04f,.068f,.92f));
                if(lesson.Objective)
                {
                    string status=lesson.Goal==OfflineSkirmish.Mission.Pursuit?lesson.Strikes+" / 3":
                        lesson.Goal==OfflineSkirmish.Mission.Rescue?
                            Mathf.Max(0,4f-(sim.TickIndex-lesson.ComboAt)/(float)MatchMotion.TickRate).ToString("0.0")+" s":progress;
                    PickerText(new Rect(strip.x,strip.y,strip.width,32*s),status+"   ·   "+timer,19,s,Sunlight,TextAnchor.MiddleCenter);
                    PickerText(new Rect(strip.x,strip.y+32*s,strip.width,33*s),MissionLabel(lesson.Goal),17,s,LobbyCream,TextAnchor.MiddleCenter);
                    return;
                }
                DrawSigil(new Rect(strip.x+8*s,strip.y+7*s,54*s,54*s),ArenaPresentation.SkillIcon(id,button),
                    Sunlight,false,fallback:heroKits[slot].skills[button-1].kind);
                if(priorRun!=null)
                {
                    var split=new Rect(strip.x,strip.y-32*s,strip.width,32*s);
                    BattleHud.Fill(split,new Color(.014f,.04f,.068f,.92f));
                    PickerText(split,SplitLabel(lesson.Progress),17,s,SeaGlass,TextAnchor.MiddleCenter);
                }
                string now=button+"  "+Label(heroKits[slot].skills[button-1].short_key);
                PickerText(new Rect(strip.x+73*s,strip.y,strip.width-85*s,34*s),
                    now+"     ·     "+progress+"     ·     "+timer,19,s,Sunlight);
                string note=TrialHint(slot,lesson.Current);
                if(d.Events.Count>0)
                {
                    var last=d.Events[d.Events.Count-1];
                    if(sim.TickIndex-last.Tick<27&&last.Kind is OfflineSkirmish.DrillEvent.Miss or OfflineSkirmish.DrillEvent.Reject)
                        note=PracticeEntry(last);
                }
                PickerText(new Rect(strip.x+73*s,strip.y+32*s,strip.width-84*s,30*s),note,18,s,LobbyCream);
                return;
            }
            var panel=ResultPanel(915,582);
            Rect R(float x,float y,float w,float h)=>new Rect(panel.x+x*s,panel.y+y*s,w*s,h*s);
            DrawHeroPortrait(R(36,31,104,97),slot,Sunlight);
            PickerText(R(166,33,708,58),title+"    ·    "+Label(heroStats[slot].name_key)+"  #"+attemptSerial,27,s,Sunlight);
            PickerText(R(166,87,708,41),TrialCaption(slot,practice.Trial),19,s,LobbyCream);
            string outcome=!trialResolved?Label("UNITY_VIEW_PAUSE"):done?MasterText("SUCCESS"):
                MasterText(lesson.Failed?"LOST":"AGAIN");
            ResultLine(panel,146,60,outcome+"    ·    "+progress+"    ·    "+(done?TrialTime((int)lesson.Finished):timer),26,Sunlight);
            if(done&&!lesson.Demo&&trialResolved)
            {
                if(daily)ResultLine(panel,211,45,MissionLabel(lesson.Goal),22,Sunlight);
                else DrawMasterStars(R(358,209,196,51),lesson.Stars);
                var card=Journal.For(id);
                string record=daily?MasterText("DAYS")+"  "+Journal.Days:MasterText("BEST")+"  "+
                    TrialTime(card.BestTicks[practice.Trial*3+practice.Tier]);
                ResultLine(panel,271,45,"+"+trialGain+" XP    ·    "+Label("EP_RANK_"+card.Rank)+"   ·    "+
                    MasterText("TAB3")+"  +"+trialBadges+"    ·    "+record,20,SeaGlass);
            }
            else
            {
                ResultLine(panel,211,45,done?MasterText("YOUR_TURN"):lesson.Objective||lesson.Failed?MissionLabel(lesson.Goal):TrialHint(slot,lesson.Current),24,SeaGlass);
                if(!done&&!lesson.Objective&&!lesson.Failed)ResultLine(panel,269,43,lesson.Slot+"    "+Label(heroKits[slot].skills[lesson.Slot-1].name_key),21,LobbyCream);
            }
            string feedback=MasterText("ORDER")+"  "+lesson.Wrong+"    ·    "+Label("DRILL_MISSES")+"  "+d.Misses+
                (daily?"":"    ·    "+MasterText("SPEED")+"  "+TrialTime((int)lesson.Limit*3/4));
            ResultLine(panel,326,44,lesson.First.Reason==OfflineSkirmish.Fault.None?feedback:FaultText(lesson.First),18,LobbyCream);
            ResultLine(panel,373,40,!daily&&!lesson.Demo&&done?SplitLabel(lesson.Progress):
                MasterText(daily?"SEPARATE":"RULES"),18,SeaGlass);
            if(HomeButton(R(29,438,261,64),Label("UNITY_VIEW_MENU"),21,s))
            {ClosePractice();return;}
            if(HomeButton(R(302,438,264,64),lesson.Demo?Label("DRILL_RETRY"):MasterText("DEMO"),21,s))
            {practice.Demo=true;ReloadPractice(practice);return;}
            if(HomeButton(R(578,438,306,64),lesson.Demo?Label("UX_NAV_START"):Label("DRILL_RETRY"),21,s,gold:true))
            {practice.Demo=false;ReloadPractice(practice);return;}
            if(trialResolved&&!lesson.Demo&&done&&!daily&&
               HomeButton(R(578,514,306,51),FieldText("MATCH"),18,s))
            {StartFieldCheck(false);return;}
            if(!trialResolved&&HomeButton(R(302,514,264,51),Label("DRILL_RESUME"),19,s))
                OpenPracticePanel(false);
            if(trialResolved&&!lesson.Demo&&done&&practice.Day==0&&practice.Trial<2&&
                HomeButton(R(302,514,264,51),MasterText("NEXT"),19,s))
            {
                practice.Trial++;
                practice.Mode=OfflineSkirmish.TrialMode(id,practice.Trial);
                ReloadPractice(practice);
            }
        }
    }
}
