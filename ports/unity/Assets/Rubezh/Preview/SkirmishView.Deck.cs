using System;
using UnityEngine;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private const string ControlsKey="Arena.Thumbs.v1.";
        private FightLayout.Deck draftDeck;
        private int deckNumber,dragPart=-1,editPart;
        private Vector2 deckGrab;
        private bool expandedDraft,tryDeck,compactDeck;
        private float testedUntil;
        private int testedPart;
        private string ProfileKey=>ControlsKey+(academyLeft?"L":"R");
        private FightLayout.Deck ReadDeck(int number)
        {
            string json=PlayerPrefs.GetString(ProfileKey+number,"");
            if(!string.IsNullOrEmpty(json))
            {
                try
                {
                    var config=JsonUtility.FromJson<FightLayout.Deck>(json);
                    if(config!=null&&config.Sane())return config;
                }
                catch(ArgumentException){}
            }
            return new FightLayout.Deck();
        }
        private void LoadEpochControls()
        {
            deckNumber=Mathf.Clamp(PlayerPrefs.GetInt(ProfileKey,0),0,1);
            BattleHud.ControlsLeft=academyLeft;
            BattleHud.Controls=ReadDeck(deckNumber);
        }

        private void StartDeckEditor()
        {
            epochPage=EpochPage.Layout;editPart=dragPart=-1;compactDeck=tryDeck=expandedDraft=false;
            deckNumber=Mathf.Clamp(PlayerPrefs.GetInt(ProfileKey,0),0,1);
            draftDeck=ReadDeck(deckNumber);
        }

        private void EditDeck(Rect safe,float s)
        {
            var a=new FightLayout(safe.x,safe.y,safe.width,safe.height,academyLeft,expandedDraft,draftDeck);
            var e=Event.current;
            bool valid=FightLayout.Allowed(draftDeck,safe.width,safe.height,academyLeft);
            Backdrop(new Rect(0,0,Screen.width,Screen.height),EpochSlot);
            if(e.type==EventType.Repaint)
            {
                void Ghost(FightLayout.Box box)=>BattleHud.Fill(BattleHud.Bounds(box),new Color(.14f,.31f,.4f,.55f));
                Ghost(a.Score);Ghost(a.Shop);Ghost(a.Pause);Ghost(a.Upgrade);Ghost(a.QuickAction);
                Ghost(a.Retribution);Ghost(a.Recovery);Ghost(a.Cloak);Ghost(a.Recall(true));
                for(int k=0;k<5;k++)Ghost(a.MapTool(k));
                if(expandedDraft)Ghost(a.Guide);
                Ghost(a.Objective);
                for(int k=0;k<3;k++)Ghost(a.Route(k,3));
                for(int k=0;k<9;k++)
                {
                    Rect box=BattleHud.Bounds(a.Control(k));
                    bool selected=k==editPart;
                    Color tint=tryDeck&&testedPart==k&&Time.unscaledTime<testedUntil?Color.white:
                        selected?(valid?Sunlight:new Color(1,.32f,.22f)):SeaGlass;
                    tint.a=selected?1f:draftDeck.opacity;
                    BattleHud.Fill(box,new Color(.04f,.13f,.19f,.89f),k!=8);
                    if(k!=8)BattleHud.Bezel(box,tint,selected);
                    var center=box.center;
                    if(k==8)BattleHud.Fill(new Rect(box.x,box.y,box.width,4*s),tint);
                    if(k==7)BattleHud.Fill(BattleHud.Centered(center,box.width*.34f),tint,true);
                    int icon=k==0?ArenaPresentation.Attack:k>=3&&k<6?ArenaPresentation.SkillIcon(EpochHero,k-2):-1;
                    if(icon>=0 && IconPage(icon)!=null)
                    {
                        var old=GUI.color;GUI.color=tint;
                        DrawIconTile(BattleHud.Centered(center,box.width*.68f),IconPage(icon),icon);
                        GUI.color=old;
                    }
                    else PickerText(box,Label("EP_KEY"+k),k==7?25:17,s,k==7?Color.white:tint,TextAnchor.MiddleCenter);
                }
            }

            // Keep the command bar off both thumb zones, including in mirrored layouts.
            Rect Bar(int x,int y,int width,int h=55)=>new Rect(safe.center.x+(x-245)*s,
                safe.center.y+(y-185)*s,width*s,h*s);
            if(compactDeck)
            {
                if(HomeButton(new Rect(safe.center.x-105*s,safe.y+10*s,210*s,60*s),Label("EP_PANEL"),18,s))
                {compactDeck=false;dragPart=-1;return;}
            }
            else if(tryDeck)
            {
                if(HomeButton(Bar(157,124,176),Label("LEG_BACK"),20,s)){tryDeck=false;return;}
                if(testedUntil>Time.unscaledTime)
                    PickerText(Bar(140,184,210),Label("EP_KEY"+testedPart),19,s,Sunlight,TextAnchor.MiddleCenter);
            }
            else
            {
                var panel=Bar(0,0,490,332);
                BattleHud.Fill(panel,new Color(.012f,.04f,.072f,.96f));
                if(HomeButton(Bar(9,8,121),Label("LEG_BACK"),18,s)){ExitEpoch();return;}
                if(HomeButton(Bar(134,8,146),Label("EP_SET")+" "+(deckNumber+1),17,s))
                {deckNumber^=1;draftDeck=ReadDeck(deckNumber);dragPart=editPart=-1;return;}
                if(HomeButton(Bar(284,8,197),Label("EP_RESET"),18,s))
                {draftDeck=new FightLayout.Deck();dragPart=editPart=-1;return;}
                string name=editPart<0?Label("EP_DRAG"):Label("EP_KEY"+editPart)+"   "+Mathf.RoundToInt(100*draftDeck.zoom[editPart])+"%";
                PickerText(Bar(12,68,466,37),valid?name:Label("EP_CONFLICT"),18,s,valid?Sunlight:new Color(1,.5f,.41f),TextAnchor.MiddleCenter);
                if(HomeButton(Bar(9,107,91),"‹",26,s)){editPart=editPart<=0?8:editPart-1;return;}
                if(HomeButton(Bar(390,107,91),"›",26,s)){editPart=(editPart+1)%9;return;}
                if(editPart>=0)
                    draftDeck.zoom[editPart]=GUI.HorizontalSlider(Bar(115,125,260,32),draftDeck.zoom[editPart],.84f,editPart==8?1.18f:1.45f);
                PickerText(Bar(10,166,185,48),Label("EP_ALPHA")+" "+Mathf.RoundToInt(draftDeck.opacity*100)+"%",16,s,LobbyCream);
                draftDeck.opacity=GUI.HorizontalSlider(Bar(205,184,262,32),draftDeck.opacity,.4f,1);
                if(HomeButton(Bar(9,227,140),expandedDraft?"−  "+Label("EP_KEY8"):"+  "+Label("EP_KEY8"),17,s))
                {expandedDraft=!expandedDraft;return;}
                if(HomeButton(Bar(154,227,142),Label("EP_TEST"),17,s)&&valid){tryDeck=true;testedUntil=0;return;}
                if(HomeButton(Bar(301,227,180),Label("EP_APPLY"),18,s,gold:valid)&&valid)
                {
                    PlayerPrefs.SetString(ProfileKey+deckNumber,JsonUtility.ToJson(draftDeck));
                    PlayerPrefs.SetInt(ProfileKey,deckNumber);PlayerPrefs.Save();LoadEpochControls();ExitEpoch();return;
                }
                if(HomeButton(Bar(10,286,180,42),Label("EP_MOVE"),16,s)){compactDeck=true;return;}
                PickerText(Bar(196,290,281,34),Label("EP_HINT"),15,s,LobbyQuiet,TextAnchor.MiddleCenter);
            }
            if(e.type==EventType.MouseDown && GUIUtility.hotControl==0)
            {
                for(int k=0;k<9;k++)
                {
                    var box=BattleHud.Bounds(a.Control(k));
                    if(k==8?!box.Contains(e.mousePosition):!BattleHud.Hits(box,e.mousePosition))continue;
                    if(tryDeck){testedPart=k;testedUntil=Time.unscaledTime+.8f;}
                    else
                    {
                        dragPart=editPart=k;
                        deckGrab=e.mousePosition-new Vector2(draftDeck.x[k],draftDeck.y[k])*s;
                    }
                    e.Use();return;
                }
            }
            if(dragPart>=0 && e.type==EventType.MouseDrag)
            {
                var offset=(e.mousePosition-deckGrab)/s;
                draftDeck.x[dragPart]=Mathf.Round(offset.x);draftDeck.y[dragPart]=Mathf.Round(offset.y);
                e.Use();
            }
            if(e.rawType==EventType.MouseUp)dragPart=-1;
        }
    }
}
