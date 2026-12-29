using System;
using UnityEngine;
using Rubezh.Simulation;
using N2=System.Numerics.Vector2;
using ActionKind=Rubezh.Preview.SquadReview.Event;
using Witness=Rubezh.Simulation.OfflineSkirmish.ReviewAction;
using Cue=Rubezh.Simulation.OfflineSkirmish.SkillVisualKind;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private bool waveLost,encounterOpen;
        private int encounterIndex,selectedMoment;
        private N2 reviewBase,reviewPin;
        private int reviewPinTick=-1;

        private void ObserveEncounters()
        {
            reviewBase=sim.PlayerAt(playerIndex).Hero.Position;
            sim.ReviewContact+=ObserveContact;
            sim.ReviewLostCreep+=ObserveLost;
        }

        private void ObserveContact(int actor,int victim,N2 point,Witness action,float amount,bool urgent)
        {
            var kind=action==Witness.Kill?ActionKind.Kill:action==Witness.Shield?ActionKind.Shield:
                action==Witness.Break?ActionKind.Break:action==Witness.Control?ActionKind.Control:ActionKind.Hit;
            review.Battles.Record((int)sim.TickIndex,actor,victim,point,kind,amount,
                urgent && sim.PlayerAt(victim).Hero.Spec.Team==sim.LocalTeam);
        }

        private void ObserveLost(uint wave,int size)
        {
            if(review.LostWave(wave,size))waveLost=true;
        }

        private void ObserveAssistance()
        {
            int tick=(int)sim.TickIndex;
            // Seeking can run across several frames. If the requested ally was
            // dead earlier, camera fallback may already have changed the seat.
            if(directorSeek!=null && (directorSeek.Watch>=0 || directorSeek.Loop>=0))
            {
                int seat=directorSeek.Seat;
                if((uint)seat<(uint)sim.PlayerCount && sim.PlayerAt(seat).Alive &&
                   sim.PlayerAt(seat).Hero.Spec.Team==sim.LocalTeam)observerIndex=seat;
            }
            var cues=sim.SkillVisuals;
            for(int i=0;i<cues.Count;i++)
            {
                var cue=cues[i];
                if(!cue.HasOrigin || cue.Owner<0 || cue.Target<0 || cue.Owner==cue.Target)continue;
                if(cue.Kind==Cue.Heal && cue.Amount>0)
                {
                    var p=sim.PlayerAt(cue.Target);
                    bool urgent=p.Hero.Spec.Team==sim.LocalTeam && p.Health-cue.Amount<=sim.MaxHealth(cue.Target)*.35f;
                    review.Battles.Record(tick,cue.Owner,cue.Target,cue.Point,ActionKind.Heal,cue.Amount,urgent);
                }
            }
            for(int seat=0;seat<sim.PlayerCount;seat++)
            {
                if(!review.Battles.Following(seat))continue;
                var ally=sim.PlayerAt(seat);
                review.Battles.Follow(tick,seat,ally.Alive && ally.Hero.Spec.Team==sim.LocalTeam,ally.Hero.Position,reviewBase);
            }
        }

        private int CountNearbyFoes(N2 center)
        {
            int count=0;
            for(int seat=0;seat<sim.PlayerCount;seat++)
            {
                var other=sim.PlayerAt(seat);
                if(other.Hero.Spec.Team==sim.LocalTeam || !other.Alive ||
                   N2.DistanceSquared(center,other.Hero.Position)>100 ||
                   !sim.CanSeeHero(sim.LocalTeam,seat))continue;
                count++;
            }
            return count;
        }

        private void OpenEncounter(int index)
        {
            var fights=review.Battles.Fights;
            encounterIndex=(index+fights.Count)%fights.Count;
            encounterOpen=true;
            var battle=fights[encounterIndex];
            selectedMoment=battle.IndexAt(battle.First);
        }

        private int EncounterSeat(SquadReview.Encounter fight,int focus)
        {
            // A witnessed enemy-to-enemy heal need not involve an ally.
            // Follow an allied participant from the closest contact in time.
            int best=playerIndex,delta=int.MaxValue;
            var selected=fight.Timeline[focus];
            bool Ally(int seat)=>sim.PlayerAt(seat).Hero.Spec.Team==sim.LocalTeam;
            if(Ally(selected.Actor))return selected.Actor;
            if(Ally(selected.Target))return selected.Target;
            foreach(var m in fight.Timeline)
            {
                int distance=Math.Abs(m.Tick-selected.Tick);
                if(distance>=delta)continue;
                if(Ally(m.Actor))best=m.Actor;
                else if(Ally(m.Target))best=m.Target;
                else continue;
                delta=distance;
            }
            return best;
        }

        private void WatchEncounter(int from,int end,bool loop,int? focusSeat=null)
        {
            if(flowLeaving || !ReviewCompatible || !CompatibleReplay(reviewTape))return;
            int first=Math.Max(0,from-2*ClockRate);
            directorPending=new DirectorRequest{ Tape=reviewTape,Speed=1,Aims=true,
                Seat=focusSeat??playerIndex,Loop=loop?first:-1,Until=Math.Min(reviewTape.FrameCount,end+2*ClockRate),
                Watch=loop?-1:first };
            OpenLastReplay();
        }

        private void DrawEncounter()
        {
            var panel=ResultPanel(1000,658);
            float s=Scale;
            Rect A(float x,float y,float w,float h=51)=>new Rect(panel.x+x*s,panel.y+y*s,w*s,h*s);
            void Text(Rect rect,string text,Color color,int size=18)=>
                PickerText(rect,text,size,s,color,TextAnchor.MiddleCenter);
            var fights=review.Battles.Fights;
            var fight=fights[encounterIndex];
            if(HomeButton(A(30,21,151),Label("LEG_BACK"),20,s)){encounterOpen=false;return;}
            if(HomeButton(A(194,21,80),"‹",27,s)){OpenEncounter(encounterIndex-1);return;}
            if(HomeButton(A(888,21,80),"›",27,s)){OpenEncounter(encounterIndex+1);return;}
            Text(A(283,21,595),Label("RV_FIGHTS")+"    "+(encounterIndex+1)+" / "+fights.Count+
                "      "+DirectorTime(fight.First)+" – "+DirectorTime(fight.Last),Sunlight,23);
            Color Team(int seat)=>seat<0?LobbyQuiet:
                sim.PlayerAt(seat).Hero.Spec.Team==sim.LocalTeam?SeaGlass:new Color(1f,.57f,.44f);
            void Role(int row,string key,int seat,string value="")
            {
                int y=93+row*54;
                BattleHud.Fill(A(30,y,374,51),PickerInk);
                Text(A(34,y,169),Label(key),LobbyQuiet,16);
                Text(A(203,y,197),seat<0?"—":resultNames[seat]+value,Team(seat));
            }
            Role(0,"RV_OPEN",fight.Opening);
            Role(1,"RV_GUARD",fight.Defended);
            Role(2,"RV_BREAK",fight.Interrupted);
            Role(3,"RV_CC",fight.Controlled,fight.Controlled<0?"":" · "+fight.ControlSeconds[fight.Controlled].ToString("0.0")+" s");
            Role(4,"RV_DAMAGE",fight.Leader,fight.Leader<0?"":" · "+fight.Damage[fight.Leader].ToString("0"));
            Role(5,"RV_FINISH",fight.Finisher);
            Role(6,"RV_RETREAT",fight.Escorted);
            var moments=fight.Timeline;
            int total=moments.Count;
            int offset=Mathf.Clamp(selectedMoment-3,0,Math.Max(0,total-7));
            for(int row=0;row<7 && row+offset<total;row++)
            {
                var item=moments[offset+row];
                int y=93+row*54;
                var area=A(416,y,552,51);
                if(HomeHit(area))selectedMoment=offset+row;
                bool selected=selectedMoment==offset+row;
                BattleHud.Fill(area,selected?new Color(.14f,.29f,.30f):PickerInk);
                Text(A(419,y,77),DirectorTime(item.Tick),selected?Sunlight:LobbyQuiet,16);
                Text(A(498,y,133),resultNames[item.Actor],Team(item.Actor),16);
                Text(A(633,y,127),Label("RV_ACT"+(int)item.Action),LobbyCream,16);
                Text(A(762,y,130),resultNames[item.Target],Team(item.Target),16);
                if(item.Value>0)Text(A(894,y,70),item.Value.ToString("0"),Sunlight,17);
            }
            var moment=moments[selectedMoment];
            var track=A(121,481,753,58);
            BattleHud.Fill(track,PickerInk);
            int start=moments[0].Tick,span=Math.Max(1,fight.Last-start);
            BattleHud.Fill(A(121,481,753f*(moment.Tick-start)/span,5),SeaGlass);
            Text(track,$"{selectedMoment+1} / {total}      {DirectorTime(moment.Tick)}   ·   #{moment.Tick}     "+
                Label("RV_SIGHT"),LobbyCream,17);
            float x=Event.current.mousePosition.x;
            if(HomeHit(track))selectedMoment=fight.IndexAt(start+Mathf.RoundToInt((x-track.x)/track.width*span));
            if(HomeButton(A(30,481,79,58),"<",23,s))selectedMoment=(selectedMoment+total-1)%total;
            if(HomeButton(A(889,481,79,58),">",23,s))selectedMoment=(selectedMoment+1)%total;
            if(HomeButton(A(30,558,304,68),Label("RV_SHOW_MAP"),20,s))
            {
                encounterOpen=false;
                reviewCursor=moment.Tick;
                reviewLayer=ReviewLayer.Battles;
                reviewPin=moment.Point;
                reviewPinTick=moment.Tick;
                reviewIndex=-1;
                RebuildTrail();
                return;
            }
            if(!ReviewCompatible){Text(A(344,558,624,68),Label("DIR_INCOMPATIBLE"),LobbyQuiet);return;}
            if(HomeButton(A(345,558,301,68),Label("RV_LOOP"),19,s))
                WatchEncounter(start,fight.Last,true,EncounterSeat(fight,0));
            if(HomeButton(A(657,558,311,68),Label("RV_PLAY"),19,s,gold:true))
                WatchEncounter(moment.Tick,moment.Tick,false,EncounterSeat(fight,selectedMoment));
        }
    }
}
