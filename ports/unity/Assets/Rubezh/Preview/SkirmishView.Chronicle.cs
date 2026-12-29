using System;
using UnityEngine;
using Rubezh.Simulation;
using Blow=Rubezh.Simulation.OfflineSkirmish.LocalBlow;
using Status=Rubezh.Simulation.OfflineSkirmish.KitVisualStatus;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private int[] chronicleSlots;
        private int lastControlStep=-1;
        private string controlClock="";
        private bool dossierOpen,wasFallen;
        private OfflineSkirmish.FallenView fallenView=new OfflineSkirmish.FallenView();
        private System.Numerics.Vector2 returnPoint;
        private int ledgerHead,ledgerCount;
        private readonly Blow[] impacts=new Blow[96];
        private readonly uint[] disabledTicks=new uint[LegendRules.RecentSeconds*MatchMotion.TickRate];
        private int controlHead,controlCount;
        private string lastStrike,injuryLine,defenceLine;
        private readonly string[] historyLines=new string[4];
        private readonly int[] historyFaces=new int[4];
        private readonly Color[] schoolInk={new Color(1f,.68f,.42f),new Color(.72f,.62f,1f),
            new Color(.97f,.99f,1f),new Color(.66f,.76f,.81f)};
        private readonly float[] schools=new float[4];

        private void BeginChronicle(int[] sourceSlots)
        {
            fallenView=new OfflineSkirmish.FallenView();
            returnPoint=sim.PlayerAt(playerIndex).Hero.Position;
            int n=sim.PlayerCount;
            chronicleSlots=new int[n];
            var pictures=new int[n];
            for(int i=0;i<n;i++)
            {
                int slot=sourceSlots[Array.IndexOf(Ids,sim.PlayerAt(i).Hero.Spec.Id)];
                chronicleSlots[i]=slot;
                pictures[i]=HeroCatalog.Portrait(heroKits[slot].id);
            }
            minimap?.SetPortraits(heroPortraits,pictures,lanes?.Objectives.BuildingCount??0);
            if(!ReadOnlyView && !qaStressScene && practice==null)sim.LocalImpact+=NoteImpact;
            ResetLedger();
            BeginSceneTracking();
            BeginDirector();
            StartIntroduction();
            BeginAcoustics();
        }

        private void ResetLedger()
        {
            controlCount=controlHead=ledgerCount=ledgerHead=0;
            dossierOpen=wasFallen=false;
        }

        private void NoteImpact(Blow hit)
        {
            impacts[ledgerHead]=hit;
            ledgerHead=(ledgerHead+1)%impacts.Length;
            ledgerCount=Math.Min(ledgerCount+1,impacts.Length);
        }

        private void ReadChronicle()
        {
            if(!ReadOnlyView && !secondChanceActive && review!=null)ReadReviewFrame();
            if(sim==null || ReadOnlyView || qaStressScene || practice!=null)return;
            TrackScene();
            bool fallen=!sim.PlayerAt(playerIndex).Alive;
            if(fallen && !wasFallen)
            {
                FreezeDossier();
                wasFallen=true;
            }
            if(fallen)return;
            if(wasFallen)ResetLedger();
            if((sim.VisualStatus(playerIndex)&(Status.Stun|Status.Root|Status.Taunt))!=0)
            {
                disabledTicks[controlHead]=sim.TickIndex;
                controlHead=(controlHead+1)%disabledTicks.Length;
                controlCount=Math.Min(controlCount+1,disabledTicks.Length);
            }
        }

        private void FreezeDossier()
        {
            Array.Clear(historyLines,0,historyLines.Length);
            Array.Clear(schools,0,schools.Length);
            uint now=sim.TickIndex;
            int blocked=0,rows=0;
            for(int j=0;j<controlCount;j++)
                if(LegendRules.Near(disabledTicks[j],now,MatchMotion.TickRate))blocked++;
            float absorbed=0;
            lastStrike=Label("LEG_UNKNOWN");
            for(int i=0;i<ledgerCount;i++)
            {
                var hit=impacts[(ledgerHead+impacts.Length-i-1)%impacts.Length];
                if(!LegendRules.Near(hit.Tick,now,MatchMotion.TickRate))break;
                schools[(int)hit.Kind]+=hit.Health;
                absorbed+=hit.Shield;
                if(rows==historyLines.Length)continue;
                int source=hit.Owner;
                string owner=source<0?Label("LEG_UNKNOWN"):resultNames[source];
                if(hit.Lethal)lastStrike=owner;
                string what=hit.Slot==0?Label("LEG_BASIC"):hit.Slot==-2?Label("LEG_RETURN"):
                    source>=0 && hit.Slot is >=1 and <=3?
                    Label(actorArtKits[source].skills[hit.Slot-1].name_key):"";
                float delta=(now-hit.Tick)/(float)MatchMotion.TickRate;
                historyLines[rows]=$"−{delta:0.0}    {owner}  {what}    −{hit.Health:0}"+
                    (hit.Shield>.01f?"  ◇ "+hit.Shield.ToString("0"):"")+
                    (source<0?"":$"\n{Label("FIELD_ACCOUNT")}  {hit.Raw:0} / {hit.Mitigation:0} / {hit.Guard:0} / {hit.Excess:0}"+
                        (hit.BreakBonus>.01f?$"   ◇ +{hit.BreakBonus:0}":""));
                historyFaces[rows++]=source;
            }
            injuryLine=$"{Label("LEG_PHYS")} {schools[0]:0}     {Label("LEG_MAGIC")} {schools[1]:0}     "+
                $"{Label("LEG_PURE")} {schools[2]:0}     {Label("LEG_OTHER")} {schools[3]:0}";
            defenceLine=$"{Label("LEG_CONTROL")}  {blocked/(float)MatchMotion.TickRate:0.0}    "+
                $"{Label("LEG_SHIELD")}  {absorbed:0}";
            string suggestion=CounterItem(blocked);
            if(suggestion!=null)defenceLine+="     ·     "+Label("LEG_CONSIDER")+"  "+suggestion;
        }

        private string CounterItem(int blocked)
        {
            if(sim.Economy is not { Enabled:true } purse)return null;
            bool cc=blocked>=MatchMotion.TickRate*2;
            if(!cc && schools[0]+schools[1]<=0)return null;
            MatchEconomy.Item best=null;
            float peak=0;
            foreach(var item in purse.Items)
            {
                if(item.id<=0 || item.price<=0)continue;
                bool owned=false;
                for(int j=0;j<purse.SlotCount;j++)
                    if(MatchEconomy.BaseId(purse.EquipmentAt(playerIndex,j))==item.id){owned=true;break;}
                if(owned)continue;
                float mitigation=cc?item.effect.tenacity:
                    schools[1]>schools[0]?item.effect.magic_resist:item.effect.armor;
                float value=mitigation/item.price;
                if(value<=peak)continue;
                peak=value;best=item;
            }
            return best==null?null:Label("SHOP_ITEM_"+best.key.ToUpperInvariant());
        }

        private float FallenScale=>Mathf.Min(Scale,Mathf.Min(BattleHud.SafeArea.width/1050f,BattleHud.SafeArea.height/660f));
        private bool ShowFallenControls=>!ReadOnlyView&&fallenView.Active&&!sim.PlayerAt(playerIndex).Alive&&
            !minimap.Expanded&&!sim.Guardian.Reward(sim.LocalTeam).Selecting&&sim.Upgrades?.Pending(playerIndex)==null;
        private bool FallenControlsContain(Vector2 point)
        {
            if(!ShowFallenControls)return false;
            var safe=BattleHud.SafeArea;
            float s=FallenScale;
            return new Rect(safe.center.x-410*s,safe.yMax-(dossierOpen?545:228)*s,820*s,(dossierOpen?440:123)*s).Contains(point);
        }
        private void DrawFallenControls(float cx,float y,float s)
        {
            Rect Cell(int column)=>new Rect(cx+(column*116-403)*s,y-61*s,110*s,53*s);
            for(int lane=0;lane<3;lane++)
            {
                string text=Label("CTL_WAVE")+" "+PositionLabel(LaneCombat.LaneRole(lane));
                if(!fallenView.Available(sim,lane))
                    PickerText(Cell(lane),text,15,s,LobbyQuiet,TextAnchor.MiddleCenter);
                else if(HomeButton(Cell(lane),text,15,s,gold:fallenView.Lane==lane)&&fallenView.WatchLane(sim,lane))
                {deathSpectateIndex=-1;minimap.FollowHero();}
            }
            int column=3;
            for(int i=0;i<sim.PlayerCount&&column<7;i++)
            {
                var player=sim.PlayerAt(i);
                if(i==playerIndex||player.Hero.Spec.Team!=sim.LocalTeam)continue;
                var button=Cell(column++);
                if(!player.Alive)PickerText(button,"—",18,s,LobbyQuiet,TextAnchor.MiddleCenter);
                else if(HomeButton(button,resultNames[i],16,s,gold:fallenView.Ally==i)&&fallenView.Observe(sim,i))
                {deathSpectateIndex=i;minimap.FollowHero();}
            }
            if(fallenView.Lost)
                PickerText(new Rect(cx-403*s,y,217*s,52*s),Label("CTL_LAST_POINT"),16,s,SeaGlass,TextAnchor.MiddleCenter);
            if(OfflineSkirmish.FallenView.ShowReturn(sim.PlayerAt(playerIndex).RespawnAt,sim.TickIndex)&&
                HomeButton(new Rect(cx+186*s,y,217*s,52*s),Label("CTL_RETURN"),18,s,gold:true))
            {
                fallenView.Focus(returnPoint);
                deathSpectateIndex=-1;
                minimap.FollowHero();
            }
        }
        private void DrawDossier()
        {
            if(!ShowFallenControls)return;
            var safe=BattleHud.SafeArea;
            float s=FallenScale;
            float cx=safe.center.x,y=safe.yMax-164*s;
            DrawFallenControls(cx,y,s);
            if(!wasFallen)return;
            var toggle=new Rect(cx-178*s,y,356*s,52*s);
            if(HomeButton(toggle,Label(dossierOpen?"LEG_HIDE":"LEG_RECAP"),18,s))
                dossierOpen=!dossierOpen;
            if(!dossierOpen)return;
            float w=634*s;
            var frame=new Rect(cx-w*.5f,y-372*s,w,302*s);
            BattleHud.Fill(frame,new Color(.016f,.038f,.069f,.975f));
            void Row(float at,string value,float font,Color ink)
            {
                PickerText(new Rect(frame.x+18*s,frame.y+at*s,w-36*s,31*s),value,font,s,ink,TextAnchor.MiddleCenter);
            }
            Row(6,Label("LEG_FINAL")+"   "+lastStrike,21,Sunlight);
            Row(41,injuryLine,16,LobbyCream);
            var line=new Rect(frame.x+24*s,frame.y+78*s,w-48*s,6*s);
            float sum=schools[0]+schools[1]+schools[2]+schools[3];
            if(sum>0)for(int k=0;k<4;k++)
            {
                line.width=(w-48*s)*schools[k]/sum;
                if(line.width>0)BattleHud.Fill(line,schoolInk[k]);
                line.x+=line.width;
            }
            for(int i=0;i<historyLines.Length;i++)
            {
                if(historyLines[i]==null)continue;
                float top=frame.y+(95+i*40)*s;
                int owner=historyFaces[i];
                if(owner>=0)DrawHeroPortrait(new Rect(frame.x+23*s,top,41*s,34*s),chronicleSlots[owner],SeaGlass);
                PickerText(new Rect(frame.x+76*s,top,w-96*s,40*s),historyLines[i],15,s,
                    i==0?new Color(1,.7f,.53f):Color.white);
            }
            Row(261,defenceLine,16,SeaGlass);
        }

        private string ControlClock()
        {
            int tick=sim.LocalControlTicks();
            int step=(tick*10+MatchMotion.TickRate-1)/MatchMotion.TickRate;
            if(step!=lastControlStep){controlClock=(step/10f).ToString("0.0");lastControlStep=step;}
            return controlClock;
        }

        private string ClassGlyph(int index)=>heroStats[chronicleSlots[index]].role switch
        {
            "tank"=>"shield","support"=>"heal","mage"=>"sorcery",
            "assassin"=>"dash","marksman"=>"projectile",_=>"attack"
        };
    }
}
