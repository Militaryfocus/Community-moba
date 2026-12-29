using UnityEngine;
using Rubezh.Simulation;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private bool introducing,skipArmed,leavingIntro;
        private float introducedAt=-1;
        private int[] duelists;
        private string[] lineNames,spellNames,emblemNames;
        private int[] spellIcons,emblemIcons;

        private void StartIntroduction()
        {
            introducing=false;
            if(!showFilms || qaStressScene || practice!=null || ReadOnlyView || sim.PlayerCount!=10)return;
            int local=0,other=5;
            duelists=new int[10];
            lineNames=new string[10]; spellNames=new string[10]; emblemNames=new string[10];
            spellIcons=new int[10]; emblemIcons=new int[10];
            for(int i=0;i<10;i++)
            {
                bool ally=sim.PlayerAt(i).Hero.Spec.Team==sim.LocalTeam;
                int spot=ally?local++:other++;
                if(spot>=(ally?5:10))return;
                duelists[spot]=i;
                int spell=sim.BattleSpell(i),emblem=i==playerIndex?startedPlan.Emblem:0;
                lineNames[spot]=sim.PositionRole(i) is ArenaRole lane?PositionLabel(lane):"";
                spellNames[spot]=BattleSpellName(spell);
                emblemNames[spot]=PlanChoice(2,emblem);
                spellIcons[spot]=ArenaPresentation.SpellIcon(spell);
                emblemIcons[spot]=ArenaPresentation.PlanIcon(2,emblem);
            }
            introducing=true;skipArmed=leavingIntro=false;introducedAt=-1;
        }

        private bool UpdateIntroduction()
        {
            if(!introducing)return false;
            bool free=Input.touchCount==0 && !Input.GetMouseButton(0);
            if(introducedAt<0)introducedAt=Time.unscaledTime;
            float age=Time.unscaledTime-introducedAt;
            if(free && age>.16f)skipArmed=true;
            if((skipArmed&&!free) || Input.GetKeyDown(KeyCode.Escape) || age>3.6f || matchPaused)leavingIntro=true;
            if(leavingIntro && free)
            {
                introducing=false;ResetCombatTouch();timeBank=0;
                qaSkipReportFrame=true;ResetQaFrameWindow();mobileGovernor?.ResetWindow();
            }
            return true;
        }

        private void Backdrop(Rect bounds,int slot)
        {
            int k=(int)HeroCatalog.Court(heroKits[slot].id);
            if(courtSkies!=null && k<courtSkies.Length && k>=0 && courtSkies[k]!=null)
                GUI.DrawTexture(bounds,courtSkies[k],ScaleMode.ScaleAndCrop);
            BattleHud.Fill(bounds,new Color(.012f,.04f,.09f,.71f));
        }

        private bool DrawIntroduction()
        {
            if(!introducing)return false;
            if(Event.current.type!=EventType.Repaint)return true;
            var safe=BattleHud.SafeArea;
            float s=Mathf.Min(safe.width/1180f,safe.height/680f);
            Backdrop(new Rect(0,0,Screen.width,Screen.height),chronicleSlots[playerIndex]);
            float elapsed=introducedAt<0?0:Time.unscaledTime-introducedAt;
            Rect At(float x,float y,float w,float h)=>new Rect(safe.center.x+(x-590)*s,safe.center.y+(y-340)*s,w*s,h*s);
            int ready=0;
            for(int k=0;k<10;k++)
            {
                int seat=duelists[k],n=k%5;
                bool mine=seat==playerIndex,blue=sim.PlayerAt(seat).Hero.Spec.Team==0;
                if(proxies[seat]!=null)ready++;
                Color tint=mine?Sunlight:blue?SeaGlass:new Color(1,.52f,.42f);
                float slide=ArtMotion?1-Mathf.SmoothStep(0,1,(elapsed-.034f*n)*4.5f):0;
                float x=17+n*230,y=(k<5?23:376)+(k<5?-25:25)*slide;
                var card=At(x,y,222,279);
                BattleHud.Fill(card,new Color(.02f,.06f,.105f,.94f));
                BattleHud.Fill(At(x,y,222,mine?5:2),tint);
                BattleHud.Fill(At(x,y+276,222,3),tint);
                DrawHeroPortrait(At(x+38,y+10,146,118),chronicleSlots[seat],tint);
                if(mine)
                {
                    var id=heroKits[chronicleSlots[seat]].id;
                    if(EpochLevel(id)>=2)
                    {
                        float shine=EpochLevel(id)>=3 && ArtMotion?Mathf.PingPong(elapsed*1.6f,1):0;
                        var trim=Color.Lerp(Sunlight,Color.white,shine);
                        BattleHud.Fill(At(x+35,y+9,3,121),trim);
                        BattleHud.Fill(At(x+184,y+9,3,121),trim);
                    }
                    DrawEpochStamp(At(x+166,y+94,45,34),id,s);
                }
                PickerText(At(x+5,y+129,212,37),resultNames[seat],23,s,tint,TextAnchor.MiddleCenter);
                PickerText(At(x+6,y+164,210,32),lineNames[k],18,s,LobbyCream,TextAnchor.MiddleCenter);
                for(int line=0;line<2;line++)
                {
                    int icon=line==0?spellIcons[k]:emblemIcons[k];
                    int top=198+line*36;
                    if(icon>=0)DrawIconTile(At(x+13,y+top,33,33),IconPage(icon),icon);
                    PickerText(At(x+53,y+top,160,33),line==0?spellNames[k]:emblemNames[k],16,s,Color.white);
                }
            }
            PickerText(At(16,310,455,56),Label("LEG_READY")+"   "+ready+"/10",20,s,LobbyCream);
            PickerText(At(484,307,212,62),"VS",42,s,Sunlight,TextAnchor.MiddleCenter);
            PickerText(At(684,310,476,56),Label("LEG_TAP"),19,s,SeaGlass,TextAnchor.MiddleRight);
            return true;
        }
    }
}
