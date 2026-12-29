using System;
using UnityEngine;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private bool epochCard,cardPortrait;
        private int podiumSeat,cardBadge;
        private bool directCard,preparedCard;
        private SquadReview.HighlightCard matchCard;
        private void PreparePersonalCard()
        {
            if(preparedCard || !HasReview || !sim.Ended)return;
            preparedCard=true;
            matchCard=review.Battles.PersonalCard(playerIndex);
        }

        // Select the story once when results open. Allocate the animated
        // portrait and render target only when the player opens the card.
        private void OpenPersonalCard()
        {
            if(championPanel || sim.FinalResult==null || ReadOnlyView || !HasReview)return;
            PreparePersonalCard();
            directCard=championPanel=epochCard=true;
            saveNote=null;cardBadge=0;cardPortrait=false;
            podiumSeat=ChooseChampion();
            championSeat=playerIndex;
            BuildWinner();
        }
        private void DrawEpochCardButton(Rect bounds)
        {
            if(savingChampion || !HomeButton(bounds,Label("EP_CARD"),20,Scale))return;
            directCard=false;
            PreparePersonalCard();
            epochCard=true;cardPortrait=false;saveNote=null;cardBadge=0;
            podiumSeat=championSeat;
            if(!ReadOnlyView && playerIndex!=championSeat)
            {
                DropChampion();championSeat=playerIndex;BuildWinner();
            }
        }

        private void ExitEpochCard()
        {
            epochCard=false;
            if(directCard){directCard=false;CloseChampion();return;}
            if(championSeat==podiumSeat)return;
            DropChampion();championSeat=podiumSeat;BuildWinner();
        }

        private void DrawEpochCard()
        {
            var safe=BattleHud.SafeArea;
            float s=Scale;
            int seat=championSeat,slot=chronicleSlots[seat];
            var r=sim.FinalResult.Players[seat];
            float width=cardPortrait?405:960,height=cardPortrait?720:540;
            // Integer 16:9 / 9:16 tiles prevent a one-pixel sliver outside the crop.
            float tile=Mathf.Max(1f,Mathf.Floor(Mathf.Min((safe.width-32*s)/(cardPortrait?9:16),
                (safe.height-146*s)/(cardPortrait?16:9))));
            float k=tile/(cardPortrait?45f:60f);
            bool mine=!ReadOnlyView && seat==playerIndex && sim==creditedMatch;
            int badges=mine?matchBadges:0;
            bool featured=preparedCard && seat==playerIndex && matchCard.Fight>=0;
            Rect image=new Rect(Mathf.Round(safe.center.x-width*.5f*k),Mathf.Round(safe.y+10*s),
                (cardPortrait?9:16)*tile,(cardPortrait?16:9)*tile);
            Rect Box(float x,float y,float w,float h)=>new Rect(image.x+x*k,image.y+y*k,w*k,h*k);
            BattleHud.Fill(new Rect(0,0,Screen.width,Screen.height),new Color(.01f,.025f,.05f));
            if(Event.current.type==EventType.Repaint)
            {
                Backdrop(image,slot);
                BattleHud.Fill(Box(0,0,width,4),Sunlight);BattleHud.Fill(Box(0,height-4,width,4),Sunlight);
                float size=cardPortrait?306:444;
                var art=Box(cardPortrait?49:12,cardPortrait?48:48,size,size);
                if(winnerImage!=null)GUI.DrawTexture(art,winnerImage);
                else DrawHeroPortrait(art,slot,Sunlight);
                if(mine)DrawEpochStamp(Box(cardPortrait?65:70,cardPortrait?324:460,cardPortrait?275:320,38),heroKits[slot].id,k);
                float x=cardPortrait?15:452,top=cardPortrait?369:69;
                float colWidth=width-x-15;
                if(!cardPortrait)BattleHud.Fill(Box(x-3,top,2,389),new Color(.72f,.60f,.38f,.46f));
                void Line(int dy,int h,string t,int font,Color color)=>
                    PickerText(Box(x,top+dy,width-x-15,h),t,font,k,color,TextAnchor.MiddleCenter);
                PickerText(Box(14,7,width-28,42),Label("UNITY_LOBBY_NAME"),24,k,SeaGlass,TextAnchor.MiddleCenter);
                Line(0,46,resultNames[seat],36,LobbyCream);
                Line(46,32,(seat==podiumSeat?"MVP   ·   ":"")+Label("RV_TITLE_"+heroKits[slot].id)+"   ·   "+
                    Label(r.Team==0?"UNITY_END_BLUE":"UNITY_END_RED"),19,Sunlight);
                Line(80,43,$"K / D / A    {r.Kills} / {r.Deaths} / {r.Assists}",28,SeaGlass);
                var a=sim.CombatAuditAt(seat);
                var shares=sim.ResultShares(seat);
                void Metric(int i,string key,string value)
                {
                    float row=cardPortrait?34:42;
                    float y=top+126+row*i;
                    BattleHud.Fill(Box(x+9,y,colWidth-18,row-2),new Color(.025f,.095f,.135f,(i&1)==0?.74f:.42f));
                    PickerText(Box(x+21,y,colWidth*.68f-22,row-2),Label(key),18,k,LobbyCream);
                    PickerText(Box(x+colWidth*.68f,y,colWidth*.32f-21,row-2),value,21,k,SeaGlass,TextAnchor.MiddleRight);
                }
                Metric(0,"MT_PARTICIPATE",shares.Participation is double share?share.ToString("0.#")+"%":"—");
                Metric(1,"UNITY_END_DAMAGE",r.Damage.ToString());
                Metric(2,"LEG_AID",(a.Heal+a.ShieldAbsorbed+a.GuardPrevented).ToString("0"));
                Metric(3,"LEG_GOALS",(a.NeutralDamage+a.BuildingDamage).ToString("0"));
                if(featured)
                {
                    string key=matchCard.Controlled>=2?"RV_MULTI":
                        matchCard.Protected>matchCard.Damage?"RV_SAVE":"RV_BURST";
                    float value=matchCard.Controlled>=2?matchCard.Controlled:
                        Math.Max(matchCard.Protected,matchCard.Damage);
                    if(value>0)Metric(4,key,value.ToString("0"));
                    else Metric(4,"RESULT_GOLD",r.Gold.ToString());
                    var stamp=Box(cardPortrait?55:76,cardPortrait?280:409,cardPortrait?295:316,39);
                    BattleHud.Fill(stamp,new Color(.02f,.075f,.11f,.88f));
                    PickerText(stamp,Label("RV_BEST")+"   "+DirectorTime(matchCard.Tick),18,k,SeaGlass,TextAnchor.MiddleCenter);
                }
                else Metric(4,"RESULT_GOLD",r.Gold.ToString());
                if(badges>0)
                {
                    string name=Label("EP_MEDAL"+unlockedMatchBadges[cardBadge]);
                    string count=badges>1?"   +"+(badges-1):"";
                    Line(cardPortrait?301:352,39,"★   "+name+count,22,Sunlight);
                }
            }
            if(!savingChampion && featured && ReviewCompatible &&
                HomeHit(Box(cardPortrait?55:76,cardPortrait?280:409,cardPortrait?295:316,39)))
            {
                var fight=review.Battles.Fights[matchCard.Fight];
                CloseChampion();
                WatchEncounter(fight.First,fight.Last,false);
                return;
            }
            if(!savingChampion && badges>1)
            {
                Rect ribbon=Box(cardPortrait?15:452,cardPortrait?670:421,cardPortrait?375:493,39);
                if(GUI.Button(ribbon,GUIContent.none,GUIStyle.none)){cardBadge=(cardBadge+1)%badges;saveNote=null;return;}
            }
            if(saveNote!=null)PickerText(new Rect(safe.x,safe.yMax-131*s,safe.width,50*s),saveNote,17,s,LobbyCream,TextAnchor.MiddleCenter);
            if(savingChampion)return;
            bool Click(int i,string t)=>HomeButton(new Rect(safe.center.x+(i*244-484)*s,safe.yMax-76*s,236*s,65*s),t,20,s,gold:i==2);
            if(Click(0,Label("LEG_BACK"))){ExitEpochCard();return;}
            if(Click(1,cardPortrait?"9 × 16":"16 × 9")){cardPortrait=!cardPortrait;saveNote=null;return;}
            if(Click(2,Label("LEG_SAVE")))StartCoroutine(CaptureEpoch(image,false));
#if UNITY_ANDROID && !UNITY_EDITOR
            if(Click(3,Label("EP_SHARE")))StartCoroutine(CaptureEpoch(image,true));
#endif
        }

        private System.Collections.IEnumerator CaptureEpoch(Rect image,bool share)
        {
            savingChampion=true;
            yield return null;
            yield return new WaitForEndOfFrame();
            Texture2D texture=null;
            try
            {
                if(!epochCard || !championPanel || !qaApplicationFocused || qaApplicationPaused)yield break;
                texture=new Texture2D(Mathf.FloorToInt(image.width),Mathf.FloorToInt(image.height),TextureFormat.RGB24,false);
                texture.ReadPixels(new Rect(Mathf.Round(image.x),Screen.height-Mathf.Round(image.yMax),texture.width,texture.height),0,0,false);
                saveNote=StoreEpochPng(texture,"Arena-Card",share);
            }
            catch(Exception){saveNote=Label("LEG_FAILURE");}
            finally{if(texture!=null)Destroy(texture);savingChampion=false;}
        }

        private string StoreEpochPng(Texture2D frame,string prefix,bool share)
        {
            var png=ImageConversion.EncodeToPNG(frame);
            string file=prefix+"-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff")+".png";
            if(SaveGallery(file,png,share,out bool opened))return Label(share&&!opened?"EP_NO_SHARE":"LEG_GALLERY");
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(Application.persistentDataPath,file),png);
            return (share?Label("EP_NO_SHARE")+" · ":"")+Label("LEG_FILE")+"   "+file;
        }
    }
}
