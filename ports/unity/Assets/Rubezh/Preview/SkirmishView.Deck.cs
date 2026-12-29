using System;
using UnityEngine;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private const string ControlsKey="Arena.Thumbs.v1.";
        private FightLayout.Deck draftDeck,priorDeck,dragStart,sliderStart;
        private int trialPress=-1,trialAim,trialCancel,trialMiss,trialLost,trialPath,trialSuggest;
        private bool trialEngaged;
        private static readonly Vector2[] TrialLoop={new Vector2(0,0),new Vector2(.6f,-.65f),new Vector2(1,0),
            new Vector2(.6f,.65f),new Vector2(0,0),new Vector2(-.6f,-.65f),new Vector2(-1,0),new Vector2(-.6f,.65f),new Vector2(0,0)};
        private Vector2 pressPoint,testPoint;
        private bool reverted,oneAlpha;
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
            oneAlpha=false;epochPage=EpochPage.Layout;editPart=dragPart=-1;compactDeck=tryDeck=expandedDraft=false;
            deckNumber=Mathf.Clamp(PlayerPrefs.GetInt(ProfileKey,0),0,1);
            draftDeck=ReadDeck(deckNumber);
            priorDeck=dragStart=sliderStart=null;trialPress=-1;reverted=false;testedUntil=0;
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
                    tint.a=draftDeck.Alpha(k);
                    BattleHud.Fill(box,new Color(.04f,.13f,.19f,.89f*tint.a),k!=8);
                    if(k!=8)BattleHud.Bezel(box,tint,selected);
                    var center=box.center;
                    if(k==8)BattleHud.Fill(new Rect(box.x,box.y,box.width,4*s),tint);
                    if(k==7)
                    {
                        if(tryDeck&&trialPress==7)
                        {
                            var anchor=a.StickAnchor(new System.Numerics.Vector2(pressPoint.x,pressPoint.y),true);
                            var delta=testPoint-pressPoint;
                            var dir=ArenaPresentation.Thumb(new System.Numerics.Vector2(delta.x,delta.y),a.StickScale,draftDeck.RestFraction,ref trialEngaged);
                            float unit=ArenaPresentation.StickRadius*a.StickScale;
                            for(int z=0;z<TrialLoop.Length;z++)
                                BattleHud.Fill(BattleHud.Centered(pressPoint+TrialLoop[z]*unit,(z==trialPath?12:6)*s),z==trialPath?Sunlight:SeaGlass,true);
                            if(trialPath<TrialLoop.Length&&Vector2.Distance(delta/unit,TrialLoop[trialPath])<.36f)trialPath++;
                            center=new Vector2(anchor.X,anchor.Y)+new Vector2(dir.X,dir.Y)*(ArenaPresentation.StickRadius*a.StickScale);
                        }
                        BattleHud.Fill(BattleHud.Centered(center,box.width*.34f),tint,true);
                    }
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
                string progress=$"∞ {trialPath}/{TrialLoop.Length}    {Label("EP_AIMTEST")} {trialAim}/3    × {trialCancel}/2";
                PickerText(Bar(0,11,490,40),progress,18,s,Sunlight,TextAnchor.MiddleCenter);
                string errors=Label("FIELD_MISS")+$" {trialMiss} / {trialLost}";
                if(trialMiss>0)errors+="  ·  "+Label("FIELD_MOVE")+" "+Label("EP_KEY"+trialSuggest);
                PickerText(Bar(0,55,490,42),errors,16,s,LobbyCream,TextAnchor.MiddleCenter);
                if(trialPress<0 && HomeButton(Bar(157,124,176),Label("LEG_BACK"),20,s)){tryDeck=false;return;}
                if(trialPress>=3&&trialPress<=5)
                {
                    bool cancel=a.CancelAt(testPoint.x,testPoint.y);
                    if(e.type==EventType.Repaint)
                    {
                        Color old=GUI.color;
                        GUI.color=cancel?Red:Sunlight;
                        DrawAimLine(pressPoint,testPoint);
                        GUI.color=old;
                        BattleHud.Fill(BattleHud.Centered(testPoint,18*s),cancel?Red:Sunlight,true);
                    }
                    PickerText(Bar(95,184,300),Label(cancel?"UNITY_FIGHT_CANCEL":"EP_AIMTEST"),20,s,
                        cancel?Red:Sunlight,TextAnchor.MiddleCenter);
                }
                else if(testedUntil>Time.unscaledTime)
                    PickerText(Bar(140,184,210),Label("EP_KEY"+testedPart),19,s,Sunlight,TextAnchor.MiddleCenter);
            }
            else
            {
                var panel=Bar(0,0,490,332);
                BattleHud.Fill(panel,new Color(.012f,.04f,.072f,.96f));
                if(HomeButton(Bar(9,8,121),Label("LEG_BACK"),18,s)){ExitEpoch();return;}
                if(HomeButton(Bar(134,8,146),Label("EP_SET")+" "+(deckNumber+1),17,s))
                {deckNumber^=1;draftDeck=ReadDeck(deckNumber);dragPart=editPart=-1;priorDeck=null;return;}
                if(HomeButton(Bar(284,8,197),Label("EP_RESET"),18,s))
                {priorDeck=draftDeck;draftDeck=new FightLayout.Deck();dragPart=editPart=-1;return;}
                string name=editPart<0?Label("EP_DRAG"):Label("EP_KEY"+editPart)+"   "+Mathf.RoundToInt(100*draftDeck.zoom[editPart])+"%";
                bool blocked=!valid||reverted&&Time.unscaledTime<testedUntil;
                PickerText(Bar(12,68,466,37),blocked?Label("EP_CONFLICT"):name,18,s,blocked?new Color(1,.5f,.41f):Sunlight,TextAnchor.MiddleCenter);
                if(HomeButton(Bar(9,107,91),"‹",26,s)){editPart=editPart<=0?8:editPart-1;return;}
                if(HomeButton(Bar(390,107,91),"›",26,s)){editPart=(editPart+1)%9;return;}
                if(editPart>=0)
                {
                    float old=draftDeck.zoom[editPart];
                    float updated=GUI.HorizontalSlider(Bar(115,125,260,32),old,.84f,editPart==8?1.18f:1.45f);
                    if(updated!=old)
                    {
                        if(dragPart<0&&sliderStart==null)sliderStart=draftDeck.Copy();
                        draftDeck.zoom[editPart]=updated;
                    }
                }
                bool single=oneAlpha && editPart>=0;
                float alpha=single?draftDeck.Alpha(editPart):draftDeck.opacity;
                if(HomeButton(Bar(10,166,182,50),Label(single?"EX_SINGLE":"EX_GLOBAL")+" "+Mathf.RoundToInt(alpha*100)+"%",16,s))
                {
                    if(editPart<0)editPart=0;
                    oneAlpha=!single;return;
                }
                float value=GUI.HorizontalSlider(Bar(205,184,262,32),alpha,.4f,1);
                if(value!=alpha)
                {
                    sliderStart??=draftDeck.Copy();
                    if(single)draftDeck.SetAlpha(editPart,value);
                    else{draftDeck.opacity=value;draftDeck.individual=null;}
                }
                if(sliderStart!=null && (e.rawType==EventType.MouseUp || e.rawType==EventType.Ignore))
                {
                    if(e.rawType==EventType.Ignore)draftDeck=sliderStart;
                    else priorDeck=sliderStart;
                    sliderStart=null;
                }
                if(HomeButton(Bar(9,227,140),expandedDraft?"−  "+Label("EP_KEY8"):"+  "+Label("EP_KEY8"),17,s))
                {expandedDraft=!expandedDraft;return;}
                if(HomeButton(Bar(154,227,142),Label("EP_TEST"),17,s)&&valid){trialAim=trialCancel=trialMiss=trialLost=trialPath=0;trialEngaged=false;tryDeck=true;testedUntil=0;reverted=false;trialPress=-1;return;}
                if(HomeButton(Bar(301,227,180),Label("EP_APPLY"),18,s,gold:valid)&&valid)
                {
                    PlayerPrefs.SetString(ProfileKey+deckNumber,JsonUtility.ToJson(draftDeck));
                    PlayerPrefs.SetInt(ProfileKey,deckNumber);PlayerPrefs.Save();LoadEpochControls();ExitEpoch();return;
                }
                if(HomeButton(Bar(10,286,180,42),Label("EP_MOVE"),16,s)){compactDeck=true;return;}
                if(editPart==0)
                {
                    if(HomeButton(Bar(196,286,281,42),Label("FIELD_SECTORS")+(draftDeck.noSectors?"  −":"  +"),16,s))
                    {priorDeck=draftDeck.Copy();draftDeck.noSectors=!draftDeck.noSectors;return;}
                }
                else if(editPart==7)
                {
                    if(HomeButton(Bar(196,286,281,42),Label("FIELD_REST")+" "+Mathf.RoundToInt(draftDeck.RestFraction*100)+"%",16,s))
                    {
                        priorDeck=draftDeck.Copy();
                        draftDeck.deadZone=draftDeck.RestFraction>=.249f?.05f:Mathf.Min(.25f,draftDeck.RestFraction+.05f);return;
                    }
                }
                else if(priorDeck!=null)
                {
                    if(HomeButton(Bar(196,286,281,42),Label("EP_UNDO"),16,s))
                    {draftDeck=priorDeck;priorDeck=null;dragPart=-1;reverted=false;return;}
                }
                else PickerText(Bar(196,290,281,34),Label("EP_HINT"),15,s,LobbyQuiet,TextAnchor.MiddleCenter);
                if(e.type==EventType.MouseDown && panel.Contains(e.mousePosition))return;
            }
            if(tryDeck)
            {
                if(e.type==EventType.MouseDown && GUIUtility.hotControl==0)
                {
                    trialPress=a.HitControl(e.mousePosition.x,e.mousePosition.y);
                    if(trialPress<0&&!Bar(157,124,176).Contains(e.mousePosition))
                    {
                        trialMiss++;float near=float.MaxValue;
                        for(int k=0;k<9;k++)
                        {
                            float dist=(BattleHud.Bounds(a.Control(k)).center-e.mousePosition).sqrMagnitude;
                            if(dist<near){trialSuggest=k;near=dist;}
                        }
                    }
                    if(trialPress==7&&trialPath<TrialLoop.Length)trialPath=0;
                    if(trialPress>=0)
                    {
                        pressPoint=testPoint=e.mousePosition;
                        testedPart=trialPress;testedUntil=Time.unscaledTime+.8f;
                        e.Use();
                    }
                }
                else if(e.rawType==EventType.Ignore){if(trialPress>=0)trialLost++;trialPress=-1;testedUntil=0;}
                else if(trialPress>=0 && e.type==EventType.MouseDrag){testPoint=e.mousePosition;e.Use();}
                else if(trialPress>=0 && e.rawType==EventType.MouseUp)
                {
                    if(trialPress>=3&&trialPress<=5)
                    {
                        if(a.CancelAt(e.mousePosition.x,e.mousePosition.y)){testedPart=6;trialCancel++;}
                        else if(Vector2.Distance(pressPoint,e.mousePosition)>10*s)trialAim++;
                    }
                    testedUntil=Time.unscaledTime+.8f;trialPress=-1;
                }
                return;
            }
            if(e.type==EventType.MouseDown && GUIUtility.hotControl==0)
            {
                for(int k=0;k<9;k++)
                {
                    var box=BattleHud.Bounds(a.Control(k));
                    if(k==8?!box.Contains(e.mousePosition):!BattleHud.Hits(box,e.mousePosition))continue;
                    dragStart=draftDeck.Copy();reverted=false;
                    dragPart=editPart=k;
                    deckGrab=e.mousePosition-new Vector2(draftDeck.x[k],draftDeck.y[k])*s;
                    e.Use();return;
                }
            }
            if(dragPart>=0 && e.type==EventType.MouseDrag)
            {
                var offset=(e.mousePosition-deckGrab)/s;
                draftDeck.x[dragPart]=Mathf.Round(offset.x);draftDeck.y[dragPart]=Mathf.Round(offset.y);
                e.Use();
            }
            if(dragPart>=0 && (e.rawType==EventType.MouseUp || e.rawType==EventType.Ignore))
            {
                if(!valid || e.rawType==EventType.Ignore)
                {
                    draftDeck=dragStart;reverted=true;testedUntil=Time.unscaledTime+1.25f;
                }
                else if(draftDeck.x[dragPart]!=dragStart.x[dragPart]||draftDeck.y[dragPart]!=dragStart.y[dragPart])
                    priorDeck=dragStart;
                dragPart=-1;dragStart=null;
            }
        }
    }
}
