using UnityEngine;
using Rubezh.Simulation;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        public Texture2D homeArt,menuSigns;
        private void DrawMenuSign(Rect cell,int sign)
        {
            if(Event.current.type!=EventType.Repaint || menuSigns==null || (uint)sign>=16)return;
            GUI.DrawTextureWithTexCoords(cell,menuSigns,new Rect((sign%4)*.25f,(3-sign/4)*.25f,.25f,.25f));
        }

        private enum HomePanel { Modes, Learn, Controls, Bots, Graphics, Expeditions }
        private HomePanel homePanel;
        private bool lobbyModes, pickerFromModes, learnFromModes;
        private int pendingBotMix;
        private GUIStyle adviceStyle;
        private const string BotMixKey = "arena.selfplay.mix.v1";
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetBotSession() => BotProfileSession.Reset();

        private static void SaveRegularProfile(int value)
        {
            PlayerPrefs.SetInt(BotMixKey, value);
            PlayerPrefs.Save();
        }

        private int lobbyBotMix;
        private bool learnedBotsAvailable, combatBotsAvailable, trial2000Available, squadAvailable;
        private int LastSavedPreset => combatBotsAvailable ? OfflineSkirmish.CombatPreset : OfflineSkirmish.MaxBotMix;
        private int LastBotPreset => squadAvailable ? OfflineSkirmish.SquadPreset :
            trial2000Available ? OfflineSkirmish.Trial2000Preset : LastSavedPreset;
        private Rect galleryConfirmArea;
        private float galleryConfirmUntil;
        private string[] homeRoles;
        private enum HomeIcon { Crest, Heroes, Modes, Practice, Swords, Settings, Stats, Diamond, None }
        private static readonly Color SeaGlass = new Color(.56f,.90f,.90f);
        private static readonly Color Sunlight = new Color(1f,.831f,.526f);

        private void RememberHero(int slot)
        {
            string id = heroKits[slot].id;
            if (PlayerPrefs.GetString(LastHeroKey,"") == id) return;
            PlayerPrefs.SetString(LastHeroKey,id);
            PlayerPrefs.Save();
        }

        // The catalog cursor can still point at an unconfirmed hero after Back.
        // Match slots are mapped from the model being shown, even on first launch.
        private void StartSelectedMatch(bool story)
        {
            int slot = selectorSlots[lobbyChoice];
            RememberHero(slot);
            storyMatch = story;
            EndLobbyPreview();
            BeginMatch(slot);
        }

        private void HomeImage(Rect rect, int x, int y, int width, int height)
        {
            if (Event.current.type != EventType.Repaint || homeArt == null) return;
            // Preserve the bevel width on tall windows and short buttons.
            // Slice at the shoulders, away from the diagonal inlay.
            if(width==512 && height>=128)
            {
                float cap=height==128?58:46;
                float px=Mathf.Min(rect.width*.24f,Mathf.Min(rect.height/height,Screen.height/720f)*cap);
                float py=Mathf.Min(rect.height*.28f,px);
                int rows=height==128?1:3;
                for(int row=0;row<rows;row++)
                for(int col=0;col<3;col++)
                {
                    float l=col==0?0:col==1?px:rect.width-px;
                    float top=rows==1||row==0?0:row==1?py:rect.height-py;
                    float w=col==1?rect.width-2*px:px;
                    float h=rows==1?rect.height:row==1?rect.height-2*py:py;
                    float u=x+(col==0?0:col==1?cap:width-cap);
                    float v=y+(rows==1||row==0?0:row==1?cap:height-cap);
                    float uw=col==1?width-2*cap:cap;
                    float vh=rows==1?height:row==1?height-2*cap:cap;
                    GUI.DrawTextureWithTexCoords(new Rect(rect.x+l,rect.y+top,w,h),homeArt,
                        new Rect(u/1024f,1f-(v+vh)/512f,uw/1024f,vh/512f));
                }
                return;
            }
            GUI.DrawTextureWithTexCoords(rect,homeArt,
                new Rect(x/1024f,1f-(y+height)/512f,width/1024f,height/512f));
        }

        private void Emblem(Rect rect, HomeIcon icon)
        {
            int cell = (int)icon;
            HomeImage(rect,512+(cell%4)*128,cell/4*128,128,128);
        }

        private int homeControl;
        private Vector2 homePress;

        // Only a button which actually captured the pointer owns the highlight.
        // Sliding off one action and over the next must not arm its neighbour.
        private bool HomeHit(Rect rect)
        {
            int before=GUIUtility.hotControl;
            bool hit=GUI.Button(rect,GUIContent.none,GUIStyle.none);
            if (before==0 && GUIUtility.hotControl!=0)
            {
                homeControl=GUIUtility.hotControl;
                homePress=rect.center;
            }
            return hit;
        }

        private void HomePlate(Rect rect, bool gold)
        {
            if (Event.current.type != EventType.Repaint) return;
            bool pressed = homeControl!=0 && GUIUtility.hotControl==homeControl &&
                rect.Contains(homePress) && rect.Contains(Event.current.mousePosition);
            int row = gold ? (pressed?3:0) : (pressed?2:1);
            if (homeArt != null) HomeImage(rect,0,row*128,512,128);
            else GUI.DrawTexture(rect,gold?lobbyGold:lobbyInk);
        }

        private bool HomeButton(Rect rect, string title, float size, float s,
            HomeIcon icon = HomeIcon.None, bool gold = false)
        {
            bool clicked = HomeHit(rect);
            HomePlate(rect,gold);
            if(gold && icon==HomeIcon.Swords && ArtMotion && Event.current.type==EventType.Repaint)
            {
                float t=Mathf.Repeat(Time.unscaledTime*.245f,1f)*3.1f;
                if(t<1f)
                {
                    float d=rect.width*.19f;
                    var glint=new Rect(rect.x+rect.width*(.08f+t*.65f),rect.y+rect.height*.094f,d,2*s);
                    BattleHud.Fill(glint,new Color(1f,.98f,.82f,.83f*Mathf.Sin(t*Mathf.PI)));
                }
            }
            float inset=rect.width*(icon==HomeIcon.Swords ? .12f : .055f);
            float left=inset;
            if (icon != HomeIcon.None && homeArt != null)
            {
                float side=Mathf.Min(rect.height*.56f,rect.width*.185f);
                Emblem(new Rect(rect.x+inset,rect.center.y-side*.5f,side,side),icon);
                left+=side+5*s;
            }
            PickerText(new Rect(rect.x+left,rect.y,rect.width-left-inset,rect.height),
                title,size,s,gold?new Color(.19f,.10f,.04f):LobbyCream,TextAnchor.MiddleCenter);
            return clicked;
        }

        private void DrawHome(Rect safe,float s)
        {
            if (GUIUtility.hotControl==0) homeControl=0;
            if (lobbyDiagnostics)
            {
                if (CloseHomeWindow(safe,636*s,684*s,s,Label("UX_DIAGNOSTICS")))
                { BackHomePanel(); return; }
                DrawDeviceReport(safe,s);
                return;
            }
            if (lobbyModes)
            {
                switch(homePanel)
                {
                    case HomePanel.Expeditions: DrawCourseMenu(safe,s); break;
                    case HomePanel.Learn: DrawLearning(safe,s); break;
                    case HomePanel.Controls: DrawControls(safe,s); break;
                    case HomePanel.Graphics: DrawArtSettings(safe,s); break;
                    case HomePanel.Bots: DrawBotProfiles(safe,s); break;
                    default: DrawHomeModes(safe,s); break;
                }
                return;
            }

            float left=safe.x+30*s, right=safe.xMax-30*s;
            float top=safe.y+16*s;
            if(medallions!=null) DrawQuarter(new Rect(left,top,70*s,70*s),medallions,3);
            else Emblem(new Rect(left,top,70*s,70*s),HomeIcon.Crest);
            PickerText(new Rect(left+82*s,top,Mathf.Min(safe.width*.37f,330*s),40*s),Label("UNITY_LOBBY_NAME"),33,s,LobbyCream);
            PickerText(new Rect(left+83*s,top+39*s,Mathf.Min(safe.width*.37f,330*s),25*s),Label("UNITY_LOBBY_MODE"),18,s,SeaGlass);

            if(learnedBotsAvailable)
                PickerText(new Rect(left+83*s,top+63*s,326*s,24*s),BotProfile(lobbyBotMix),17,s,Sunlight);
            if (HomeButton(new Rect(right-218*s,top+4*s,218*s,63*s),
                Label("UX_SETTINGS"),20,s,HomeIcon.Settings))
            { OpenPanel(HomePanel.Controls); return; }
            DrawClientUpdate(safe,s);

            float col=Mathf.Min(504*s,safe.width*.36f);
            float x=right-col, mid=x+col*.5f;
            float y=safe.center.y-218*s;
            int slot=selectorSlots[lobbyChoice];

            // Frame the details but keep the sky and rotating model unobstructed.
            if (Event.current.type==EventType.Repaint && homeArt!=null)
            {
                var old=GUI.color;
                GUI.color=new Color(1f,1f,1f,.79f);
                HomeImage(new Rect(x-15*s,y-15*s,col+30*s,424*s),512,256,512,256);
                GUI.color=old;
            }

            void Center(float dy,float height,string value,float font,Color tint) =>
                PickerText(new Rect(x,y+dy*s,col,height*s),value,font,s,tint,TextAnchor.MiddleCenter);

            Center(0,35,PlannedHeroSummary(slot),23,SeaGlass);
            Center(35,76,selectorNames[lobbyChoice],54,LobbyCream);
            float line=col*.32f;
            var trim=new Color(.97f,.78f,.48f,.64f);
            BattleHud.Fill(new Rect(mid-line-16*s,y+122*s,line,Mathf.Max(1f,s)),trim);
            BattleHud.Fill(new Rect(mid+16*s,y+122*s,line,Mathf.Max(1f,s)),trim);
            Emblem(new Rect(mid-13*s,y+109*s,26*s,26*s),HomeIcon.Diamond);
            if(Event.current.type==EventType.Repaint)
            {
                adviceStyle??=new GUIStyle(GUI.skin.label)
                {
                    wordWrap=true,alignment=TextAnchor.MiddleCenter,padding=new RectOffset(),
                    clipping=TextClipping.Clip,fontStyle=FontStyle.Bold
                };
                adviceStyle.normal.textColor=LobbyCream;
                adviceStyle.fontSize=Mathf.Max(10,Mathf.RoundToInt(19*s));
                PickerContent.text=heroAdvice[lobbyChoice];
                while(adviceStyle.fontSize>8&&adviceStyle.CalcHeight(PickerContent,col)>58*s)
                    adviceStyle.fontSize--;
                GUI.Label(new Rect(x,y+136*s,col,58*s),PickerContent,adviceStyle);
            }
            float skills=Mathf.Min(col,352*s);
            DrawTrySkills(new Rect(mid-skills*.5f,y+197*s,skills,105*s),s);
            float actionWidth=lobbyMapRoles?(col-8*s)*.5f:col;
            if (HomeButton(new Rect(x,y+325*s,actionWidth,66*s),Label("UNITY_ATTRIBUTES"),18,s))
            { OpenHeroAttributes(); return; }
            if(lobbyMapRoles&&HomeButton(new Rect(right-actionWidth,y+325*s,actionWidth,66*s),Label("PLAN_TITLE"),18,s))
            { OpenPreparation();return; }

            DrawInspection(safe,s);

            // One line of actions, separated from the model's rotation rectangle.
            float bottom=safe.yMax-25*s, spacing=12*s;
            float width=(x-left-28*s-3*spacing)/4;
            Rect Option(int index) => new Rect(left+index*(width+spacing),bottom-89*s,width,82*s);
            if (HomeButton(Option(0),Label("UNITY_LOBBY_HEROES"),24,s,HomeIcon.Heroes))
            { ShowLobbyPicker(false,true); return; }
            if (HomeButton(Option(1),Label("UNITY_HOME_MODES"),24,s,HomeIcon.Modes))
            { OpenPanel(HomePanel.Modes); return; }
            if (HomeButton(Option(2),Label("UX_LEARN"),21,s,HomeIcon.Practice))
            { OpenPanel(HomePanel.Learn); return; }
            if (HomeButton(Option(3),EpochText("EP_HOME"),21,s,HomeIcon.Diamond))
            { EnterEpoch();return; }
            // A second tap on the gallery's confirmation button would now land
            // on Battle. Ignore only a new press there, even if released later.
            if (Event.current.type==EventType.MouseDown && Time.realtimeSinceStartup<galleryConfirmUntil &&
                galleryConfirmArea.Contains(Event.current.mousePosition)) return;
            if (HomeButton(new Rect(x,bottom-98*s,col,98*s),Label("UNITY_HOME_BATTLE"),37,s,HomeIcon.Swords,true))
                StartSelectedMatch(false);
        }

        // The update bridge only lives on Android. Its absence, a network
        // failure or a download must never disable the offline controls.
        private bool DrawUpdatePanel(Rect safe,float s,string title,string action,bool busy,bool important,int progress=-1)
        {
            float width=Mathf.Min(378*s,safe.width*.31f);
            float x=safe.xMax-264*s-width,y=safe.y+9*s;
            PickerText(new Rect(x,y,width,(busy?79:29)*s),title,busy?19:16,s,
                important?Sunlight:LobbyQuiet,TextAnchor.MiddleCenter);
            if (busy)
            {
                if(progress>=0)
                {
                    var track=new Rect(x+18*s,y+62*s,width-36*s,6*s);
                    BattleHud.Fill(track,new Color(.12f,.26f,.32f));
                    track.width*=progress*.01f;
                    if(track.width>0) BattleHud.Fill(track,SeaGlass);
                }
                return false;
            }
            var button=new Rect(x,y+28*s,width,51*s);
            if (important) return HomeButton(button,action,18,s,HomeIcon.None,true);
            bool clicked=GUI.Button(button,GUIContent.none,GUIStyle.none);
            PickerText(button,action,18,s,SeaGlass,TextAnchor.MiddleCenter);
            return clicked;
        }

        private bool CloseHomeWindow(Rect safe,float width,float height,float s,string title, float reserved = 0f)
        {
            BattleHud.Fill(new Rect(0,0,Screen.width,Screen.height),new Color(.005f,.016f,.038f,.81f));
            var area=new Rect(safe.center.x-width*.5f,safe.center.y-height*.5f,width,height);
            if (homeArt!=null) HomeImage(area,512,256,512,256);
            else BattleHud.Fill(area,new Color(.03f,.10f,.14f));
            PickerText(new Rect(area.x+44*s,area.y+23*s,width-(240+reserved)*s,64*s),title,32,s,Sunlight);
            return HomeButton(new Rect(area.xMax-166*s,area.y+24*s,132*s,58*s),Label("HERO_SELECT_BACK"),20,s);
        }

        private void OpenPanel(HomePanel panel)
        {
            learnFromModes=panel==HomePanel.Learn && lobbyModes && homePanel==HomePanel.Modes;
            homePanel=panel;
            lobbyModes=true;
            lobbyOrbit.Cancel();
            if(panel==HomePanel.Bots)pendingBotMix=lobbyBotMix;
        }

        private void BackHomePanel()
        {
            if(lobbyDiagnostics){lobbyDiagnostics=false;return;}
            if(homePanel==HomePanel.Expeditions){homePanel=HomePanel.Modes;return;}
            if(homePanel==HomePanel.Graphics && fineOpen){fineOpen=false;return;}
            if(homePanel==HomePanel.Graphics){homePanel=HomePanel.Controls;return;}
            lobbyModes=homePanel==HomePanel.Bots || (homePanel==HomePanel.Learn && learnFromModes);
            homePanel=HomePanel.Modes;
            learnFromModes=false;
        }

        private static void DrawQuarter(Rect box,Texture2D sheet,int tile)
        {
            if(Event.current.type!=EventType.Repaint || sheet==null || tile<0 || tile>=4) return;
            float dx=1f/sheet.width,dy=1f/sheet.height;
            GUI.DrawTextureWithTexCoords(box,sheet,
                new Rect(tile%2*.5f+dx,(1-tile/2)*.5f+dy,.5f-2*dx,.5f-2*dy));
        }

        private bool HomeCard(Rect cell,float s,string title,string hint,bool enabled=true,int sign=-1,int portrait=-1,int scene=-1)
        {
            bool hit=enabled && HomeHit(cell);
            if(enabled)HomePlate(cell,false);
            else BattleHud.Fill(cell,new Color(.028f,.068f,.099f,.78f));
            if(scene>=0 && modeScenes!=null && enabled)
            {
                DrawQuarter(new Rect(cell.x+14*s,cell.center.y-40*s,120*s,80*s),modeScenes,scene);
                cell.xMin+=114*s;
                sign=-1;
            }
            if (portrait>=0 && enabled)
            {
                var face=new Rect(cell.x+24*s,cell.center.y-43*s,107*s,86*s);
                BattleHud.Fill(new Rect(face.x-2*s,face.y-2*s,face.width+4*s,face.height+4*s),Sunlight);
                DrawHeroPortrait(face,portrait,Sunlight);
                cell.xMin+=135*s;
            }
            float inset=20;
            if (enabled && sign>=0 && menuSigns!=null)
            {
                var symbol=new Rect(cell.x+22*s,cell.center.y-34*s,34*s,34*s);
                if(sign==16)Emblem(symbol,HomeIcon.Practice);
                else DrawMenuSign(symbol,sign);
                inset=57;
            }
            PickerText(new Rect(cell.x+inset*s,cell.center.y-38*s,cell.width-2*inset*s,42*s),
                title,23,s,enabled?LobbyCream:LobbyQuiet,TextAnchor.MiddleCenter);
            PickerText(new Rect(cell.x+18*s,cell.center.y+4*s,cell.width-36*s,32*s),
                hint,17,s,enabled?SeaGlass:LobbyQuiet,TextAnchor.MiddleCenter);
            return hit;
        }

        private void DrawLearning(Rect safe,float s)
        {
            if(CloseHomeWindow(safe,850*s,568*s,s,Label("UX_LEARN"))){BackHomePanel();return;}
            Rect Card(int i)=>new Rect(safe.center.x-376*s,safe.center.y+(-165+i*139)*s,752*s,123*s);
            if(HomeCard(Card(0),s,Label("UX_BASICS"),Label("UX_BASICS_NOTE"),trainingJson!=null,portrait:System.Array.FindIndex(heroKits,k=>k.id=="ratibor")))
            { BeginAcademy(true); return; }
            if(HomeCard(Card(1),s,Label("UX_COMBAT"),Label("UX_COMBAT_NOTE"),trainingJson!=null,portrait:System.Array.FindIndex(heroKits,k=>k.id=="iskra")))
            { BeginAcademy(); return; }
            if(lobbyMapRoles && HomeCard(Card(2),s,Label("UX_FREE"),selectorNames[lobbyChoice]+"  ·  "+Label("UX_FREE_NOTE"),portrait:selectorSlots[lobbyChoice]))
                StartPractice(new PracticeOptions{Slot=selectorSlots[lobbyChoice]});
        }

        private void DrawControls(Rect safe,float s)
        {
            if(CloseHomeWindow(safe,862*s,572*s,s,Label("UX_SETTINGS")+"  ·  "+Label("UX_CONTROLS")))
            {BackHomePanel();return;}
            Rect At(float x,float y,float w,float h)=>new Rect(safe.center.x+x*s,safe.center.y+y*s,w*s,h*s);
            if(HomeButton(At(-383,-164,375,76),Label("UNITY_LEARN_LEFT"),23,s,gold:academyLeft))
            {SetLeftHanded(true);return;}
            if(HomeButton(At(8,-164,375,76),Label("UNITY_LEARN_RIGHT"),23,s,gold:!academyLeft))
            {SetLeftHanded(false);return;}

            // A live diagram of the two thumb zones, mirrored with the saved setting.
            var pad=At(-353,-56,706,190);
            BattleHud.Fill(pad,new Color(.015f,.054f,.08f));
            var movement=At(academyLeft?104:-312,-5,208,92);
            var attack=At(academyLeft?-312:104,-5,208,92);
            BattleHud.Fill(movement,new Color(.045f,.21f,.27f));
            BattleHud.Fill(attack,new Color(.25f,.16f,.06f));
            PickerText(new Rect(movement.x+40*s,movement.y,movement.width-46*s,movement.height),Label("UX_MOVE"),21,s,SeaGlass,TextAnchor.MiddleCenter);
            PickerText(new Rect(attack.x+52*s,attack.y,attack.width-58*s,attack.height),Label("UNITY_LIVE_ATTACK"),21,s,Sunlight,TextAnchor.MiddleCenter);
            float moveX=movement.x+16*s, attackX=attack.x+16*s;
            BattleHud.Fill(new Rect(moveX,movement.center.y-3*s,21*s,6*s),SeaGlass);
            BattleHud.Fill(new Rect(moveX+7*s,movement.center.y-10*s,6*s,20*s),SeaGlass);
            DrawIconTile(new Rect(attackX,attack.center.y-16*s,32*s,32*s),sigilSheetA,ArenaPresentation.Attack);
            PickerText(At(-96,4,192,76),"5 × 5",25,s,LobbyQuiet,TextAnchor.MiddleCenter);
            if(HomeButton(At(-383,166,375,76),Label("HD_GRAPHICS"),22,s,HomeIcon.Settings,true))
            {OpenPanel(HomePanel.Graphics);return;}
            if(qaReport!=null && HomeButton(At(8,166,375,76),Label("UX_DIAGNOSTICS"),20,s,HomeIcon.Stats))
                lobbyDiagnostics=true;
        }

        private string BotProfile(int value)=>value==0 ? Label("UNITY_BOTS_RULES") :
            value==OfflineSkirmish.SquadPreset ? Label("UNITY_BOTS_SQUAD") :
            value==OfflineSkirmish.Trial2000Preset ? Label("UNITY_BOTS_TRIAL_2000") :
            value==OfflineSkirmish.CombatPreset ? Label("UNITY_BOTS_COMBAT") :
            Label("UNITY_BOTS_LEARNED")+"  ·  "+(value*100/OfflineSkirmish.MaxBotMix)+"%";

        private void DrawBotProfiles(Rect safe,float s)
        {
            if(CloseHomeWindow(safe,920*s,596*s,s,Label("UX_BOTS"))){BackHomePanel();return;}
            Rect At(float x,float y,float w,float h)=>new Rect(safe.center.x+x*s,safe.center.y+y*s,w*s,h*s);
            PickerText(At(-405,-199,810,46),Label("UX_ACTIVE")+"  ·  "+BotProfile(lobbyBotMix),22,s,SeaGlass,TextAnchor.MiddleCenter);
            bool Option(int value, int column, int row)
            {
                bool learned = value == OfflineSkirmish.MaxBotMix;
                bool selected = learned ? pendingBotMix > 0 && pendingBotMix <= value : pendingBotMix == value;
                string title = learned ? Label("UNITY_BOTS_LEARNED") : BotProfile(value);
                float width = row == 2 ? 810 : 398;
                if (!HomeButton(At(-405+column*412,-145+row*68,width,61),title,20,s,gold:selected))
                    return false;
                if (!selected) pendingBotMix = value;
                return true;
            }
            if (Option(0,0,0) || Option(OfflineSkirmish.MaxBotMix,1,0)) return;
            if (combatBotsAvailable && Option(OfflineSkirmish.CombatPreset,0,1)) return;
            if (trial2000Available && Option(OfflineSkirmish.Trial2000Preset,1,1)) return;
            if (squadAvailable && Option(OfflineSkirmish.SquadPreset,0,2)) return;
            bool weighted=pendingBotMix>0 && pendingBotMix<=OfflineSkirmish.MaxBotMix;
            bool trial = pendingBotMix == OfflineSkirmish.Trial2000Preset;
            bool squad = pendingBotMix == OfflineSkirmish.SquadPreset;
            PickerText(At(-405,54,810,39),Label(squad?"UX_SQUAD_NOTE":trial?"UX_TRIAL_2000_NOTE":weighted?"UX_WEIGHT":pendingBotMix==0?"UX_RULES_NOTE":"UX_EXPERIMENT"),
                20,s,Sunlight,TextAnchor.MiddleCenter);
            if(weighted)
            {
                float step=822f/OfflineSkirmish.MaxBotMix;
                for(int i=1;i<=OfflineSkirmish.MaxBotMix;i++)
                    if(HomeButton(At(-405+(i-1)*step,97,step-12,63),i*100/OfflineSkirmish.MaxBotMix+"%",20,s,gold:pendingBotMix==i))
                    {pendingBotMix=i;return;}
            }
            if(!weighted) PickerText(At(-405,102,810,59),Label("UX_PROFILE_NOTE"),18,s,LobbyQuiet,TextAnchor.MiddleCenter);
            if(HomeButton(At(-256,179,512,76),Label("UX_APPLY"),23,s,gold:true))
            {
                lobbyBotMix=pendingBotMix;
                BotProfileSession.Apply(lobbyBotMix, LastSavedPreset, SaveRegularProfile);
                BackHomePanel();
            }
        }

        private void DrawHomeModes(Rect safe,float s)
        {
            if(CloseHomeWindow(safe,946*s,650*s,s,Label("UNITY_HOME_MODES"))){BackHomePanel();return;}
            bool Card(int i,string title,string note,bool enabled=true)=>HomeCard(
                new Rect(safe.center.x+(i%2==0?-434:8)*s,safe.center.y+(-220+i/2*103)*s,426*s,95*s),
                s,Label(title),note,enabled,scene:i<4?i:-1,sign:i switch
                {
                    0=>15, 1=>11, 2=>16, 3=>12, 4=>13, 5=>13, 6=>10, 7=>14, _=>-1
                });
            if(Card(0,"UNITY_LOBBY_PLAY",Label("UNITY_HOME_CHOOSE")))
            {pickerFromModes=true;ShowLobbyPicker(false);return;}
            if(Card(1,"UNITY_LOBBY_STORY",Label("UNITY_HOME_STORY")))
            {pickerFromModes=true;ShowLobbyPicker(true);return;}
            if(Card(2,"UX_LEARN",Label("UNITY_HOME_INTRO")))
            {OpenPanel(HomePanel.Learn);return;}
            if(Card(3,"UNITY_LOBBY_SPECTATE",Label("UNITY_HOME_WATCH")))
            {
                storyMatch=false;
                EndLobbyPreview();
                BeginMatch(selectorSlots[lobbyChoice],true);
                return;
            }
            bool available=lastReplay?.Complete==true;
            string hint=available?"UNITY_HOME_RECORDING":replayUnavailable?"UNITY_REPLAY_UNAVAILABLE":"UNITY_HOME_NO_REPLAY";
            if(Card(4,"UX_PERSONAL_REPLAY",Label(hint),available)){BeginReplay(lastReplay);return;}
            if(Card(5,"UX_BOT_REPLAY",Label(botReplay==null?"UX_BOTS_EMPTY":"UNITY_HOME_WATCH"),botReplay!=null))
            {BeginReplay(botReplay);return;}
            if(lobbyMapRoles&&Card(6,"PLAN_PREFS",Label("UX_POSITION_NOTE")))
            {lobbyModes=false;OpenPositions();return;}
            if(lobbyMapRoles&&Card(7,"PLAN_RECENT",Label("UX_HISTORY_NOTE")))
            {
                lobbyModes=false;
                historyFocus=-1;
                historyOpen=true;
                recentResults=MatchSummary.Read(PlayerPrefs.GetString(HistoryKey,""));
                lobbyOrbit.Cancel();
                return;
            }
            if(learnedBotsAvailable && HomeButton(new Rect(safe.center.x-434*s,safe.center.y+199*s,426*s,84*s),
                Label("UX_BOTS")+"   ·   "+BotProfile(lobbyBotMix),21,s,HomeIcon.Settings))
                OpenPanel(HomePanel.Bots);
            if(lobbyMapRoles && HomeButton(new Rect(safe.center.x+8*s,safe.center.y+199*s,426*s,84*s),
                Label("EX_PLAY"),21,s,HomeIcon.Swords,true))
                OpenPanel(HomePanel.Expeditions);
        }
    }
}
