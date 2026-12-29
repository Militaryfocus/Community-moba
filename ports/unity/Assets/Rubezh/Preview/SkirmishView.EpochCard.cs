using System;
using UnityEngine;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private bool epochCard,cardPortrait;
        private int podiumSeat;
        private void DrawEpochCardButton(Rect bounds)
        {
            if(savingChampion || !HomeButton(bounds,Label("EP_CARD"),20,Scale))return;
            epochCard=true;cardPortrait=false;saveNote=null;
            podiumSeat=championSeat;
            if(!ReadOnlyView && playerIndex!=championSeat)
            {
                DropChampion();championSeat=playerIndex;BuildWinner();
            }
        }

        private void ExitEpochCard()
        {
            epochCard=false;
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
            float k=Mathf.Min((safe.width-32*s)/width,(safe.height-146*s)/height);
            Rect image=new Rect(safe.center.x-width*.5f*k,safe.y+10*s,width*k,height*k);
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
                if(seat==playerIndex)DrawEpochStamp(Box(cardPortrait?65:70,cardPortrait?324:460,cardPortrait?275:320,38),heroKits[slot].id,k);
                float x=cardPortrait?15:452,top=cardPortrait?366:70;
                void Line(int dy,int h,string t,int font,Color color)=>
                    PickerText(Box(x,top+dy,width-x-15,h),t,font,k,color,TextAnchor.MiddleCenter);
                PickerText(Box(14,7,width-28,42),Label("UNITY_LOBBY_NAME"),24,k,SeaGlass,TextAnchor.MiddleCenter);
                Line(0,52,resultNames[seat],38,LobbyCream);
                Line(55,40,(seat==podiumSeat?"MVP   ·   ":"")+Label(r.Team==0?"UNITY_END_BLUE":"UNITY_END_RED"),23,Sunlight);
                Line(99,47,$"K / D / A    {r.Kills} / {r.Deaths} / {r.Assists}",29,SeaGlass);
                var a=sim.CombatAuditAt(seat);
                Line(152,41,Label("UNITY_END_DAMAGE")+"   "+r.Damage,21,LobbyCream);
                Line(195,41,Label("LEG_AID")+"   "+(a.Heal+a.ShieldAbsorbed+a.GuardPrevented).ToString("0"),21,LobbyCream);
                Line(238,41,Label("LEG_GOALS")+"   "+(a.NeutralDamage+a.BuildingDamage).ToString("0"),21,LobbyCream);
                Line(281,43,Label("RESULT_GOLD")+"   "+r.Gold,24,Sunlight);
            }
            if(saveNote!=null)PickerText(new Rect(safe.x,safe.yMax-131*s,safe.width,50*s),saveNote,17,s,LobbyCream,TextAnchor.MiddleCenter);
            if(savingChampion)return;
            bool Click(int i,string t)=>HomeButton(new Rect(safe.center.x+(i*244-484)*s,safe.yMax-76*s,236*s,65*s),t,20,s,gold:i==2);
            if(Click(0,Label("LEG_BACK"))){ExitEpochCard();return;}
            if(Click(1,cardPortrait?"9 × 16":"16 × 9"))cardPortrait=!cardPortrait;
            if(Click(2,Label("LEG_SAVE")))StartCoroutine(CaptureEpoch(image,false));
#if UNITY_ANDROID && !UNITY_EDITOR
            if(Click(3,Label("EP_SHARE")))StartCoroutine(CaptureEpoch(image,true));
#endif
        }

        private System.Collections.IEnumerator CaptureEpoch(Rect image,bool share)
        {
            savingChampion=true;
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
