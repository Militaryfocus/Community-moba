using UnityEngine;
using Rubezh.Simulation;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        public Texture2D homeArt;
        private bool lobbyModes;
        private const string BotMixKey = "arena.selfplay.mix.v1";
        private int lobbyBotMix;
        private bool learnedBotsAvailable, combatBotsAvailable;
        private int LastBotPreset => combatBotsAvailable ? OfflineSkirmish.CombatPreset : OfflineSkirmish.MaxBotMix;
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
            if (lobbyModes) { DrawHomeModes(safe,s); return; }
            if (lobbyDiagnostics)
            {
                if (CloseHomeWindow(safe,594*s,620*s,s,Label("UNITY_DIAGNOSTICS")))
                { lobbyDiagnostics=false; return; }
                DrawDeviceReport(safe,s);
                return;
            }

            float left=safe.x+30*s, right=safe.xMax-30*s;
            float top=safe.y+16*s;
            Emblem(new Rect(left,top,70*s,70*s),HomeIcon.Crest);
            PickerText(new Rect(left+82*s,top,safe.width*.37f,42*s),Label("UNITY_LOBBY_NAME"),33,s,LobbyCream);
            PickerText(new Rect(left+83*s,top+42*s,safe.width*.37f,26*s),Label("UNITY_LOBBY_MODE"),18,s,SeaGlass);

            if (HomeButton(new Rect(right-218*s,top+4*s,218*s,63*s),
                Label("UNITY_DIAGNOSTICS"),18,s,HomeIcon.Settings))
            { lobbyDiagnostics=true; lobbyOrbit.Cancel(); return; }
            DrawClientUpdate(safe,s);

            float col=Mathf.Min(504*s,safe.width*.36f);
            float x=right-col, mid=x+col*.5f;
            float y=safe.center.y-218*s;
            int slot=selectorSlots[lobbyChoice];

            void Center(float dy,float height,string value,float font,Color tint) =>
                PickerText(new Rect(x,y+dy*s,col,height*s),value,font,s,tint,TextAnchor.MiddleCenter);

            Center(0,35,PlannedHeroSummary(slot),23,SeaGlass);
            Center(35,76,selectorNames[lobbyChoice],54,LobbyCream);
            float line=col*.32f;
            var trim=new Color(.97f,.78f,.48f,.64f);
            BattleHud.Fill(new Rect(mid-line-16*s,y+122*s,line,Mathf.Max(1f,s)),trim);
            BattleHud.Fill(new Rect(mid+16*s,y+122*s,line,Mathf.Max(1f,s)),trim);
            Emblem(new Rect(mid-13*s,y+109*s,26*s,26*s),HomeIcon.Diamond);
            Center(141,34,homeRoles[lobbyChoice],19,LobbyCream);
            float skills=Mathf.Min(col,352*s);
            DrawTrySkills(new Rect(mid-skills*.5f,y+197*s,skills,105*s),s);
            float actionWidth=lobbyMapRoles?(col-8*s)*.5f:col;
            if (HomeButton(new Rect(x,y+325*s,actionWidth,66*s),Label("UNITY_ATTRIBUTES"),18,s))
            { OpenHeroAttributes(); return; }
            if(lobbyMapRoles&&HomeButton(new Rect(right-actionWidth,y+325*s,actionWidth,66*s),Label("PLAN_TITLE"),18,s))
            { OpenPreparation();return; }

            var orbit=LobbyOrbitBounds(safe);
            PickerText(new Rect(Mathf.Clamp(Screen.width*.37f,safe.x+65*s,safe.xMax-65*s)-65*s,orbit.yMax-26*s,130*s,36*s),
                "‹   360°   ›",18,s,LobbyCream,TextAnchor.MiddleCenter);

            // One line of actions, separated from the model's rotation rectangle.
            float bottom=safe.yMax-25*s, spacing=12*s;
            float width=(x-left-28*s-2*spacing)/3;
            Rect Option(int index) => new Rect(left+index*(width+spacing),bottom-89*s,width,82*s);
            if (HomeButton(Option(0),Label("UNITY_LOBBY_HEROES"),24,s,HomeIcon.Heroes))
            { ShowLobbyPicker(false,true); return; }
            if (HomeButton(Option(1),Label("UNITY_HOME_MODES"),24,s,HomeIcon.Modes))
            { lobbyModes=true; lobbyOrbit.Cancel(); return; }
            if (HomeButton(Option(2),Label("DRILL_TITLE"),23,s,HomeIcon.Practice))
            { StartPractice(new PracticeOptions{Slot=slot}); return; }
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

        private void DrawHomeModes(Rect safe,float s)
        {
            if (CloseHomeWindow(safe,946*s,600*s,s,Label("UNITY_HOME_MODES"),learnedBotsAvailable ? 390f : 0f))
            { lobbyModes=false; return; }

            if (learnedBotsAvailable)
            {
                string label = lobbyBotMix == 0 ? Label("UNITY_BOTS_RULES") :
                    lobbyBotMix == OfflineSkirmish.CombatPreset ? Label("UNITY_BOTS_COMBAT") :
                    Label("UNITY_BOTS_LEARNED") + " " + (100 * lobbyBotMix / OfflineSkirmish.MaxBotMix) + "%";
                if (HomeButton(new Rect(safe.center.x-85*s, safe.center.y-276*s, 366*s, 58*s),
                    label, 20, s, gold: lobbyBotMix != 0))
                {
                    lobbyBotMix = (lobbyBotMix + 1) % (LastBotPreset + 1);
                    PlayerPrefs.SetInt(BotMixKey, lobbyBotMix);
                    PlayerPrefs.Save();
                    return;
                }
            }

            bool Mode(int i,string title,string note,bool enabled=true)
            {
                var cell=new Rect(safe.center.x+(i%2==0?-434:8)*s,
                    safe.center.y+(-188+i/2*122)*s,426*s,110*s);
                bool hit=enabled && HomeHit(cell);
                if(enabled) HomePlate(cell,false);
                else BattleHud.Fill(cell,new Color(.028f,.068f,.099f,.78f));
                PickerText(new Rect(cell.x+22*s,cell.y+17*s,cell.width-44*s,42*s),
                    Label(title),24,s,enabled?LobbyCream:LobbyQuiet,TextAnchor.MiddleCenter);
                PickerText(new Rect(cell.x+20*s,cell.y+59*s,cell.width-40*s,32*s),
                    Label(note),17,s,enabled?SeaGlass:LobbyQuiet,TextAnchor.MiddleCenter);
                if(hit) lobbyModes=false;
                return hit;
            }
            if (Mode(0,"UNITY_LOBBY_PLAY","UNITY_HOME_CHOOSE")) { ShowLobbyPicker(false); return; }
            if (Mode(1,"UNITY_LOBBY_STORY","UNITY_HOME_STORY")) { ShowLobbyPicker(true); return; }
            if (Mode(2,"UNITY_LOBBY_PROLOGUE","UNITY_HOME_INTRO")) { BeginAcademy(true); return; }
            if (Mode(3,"ACADEMY_TITLE","UNITY_HOME_LESSONS")) { BeginAcademy(); return; }
            if (Mode(4,"UNITY_LOBBY_SPECTATE","UNITY_HOME_WATCH"))
            {
                storyMatch=false;
                EndLobbyPreview();
                BeginMatch(selectorSlots[lobbyChoice],true);
                return;
            }
            bool available=lastReplay?.Complete==true;
            string hint=available?"UNITY_HOME_RECORDING":replayUnavailable?"UNITY_REPLAY_UNAVAILABLE":"UNITY_HOME_NO_REPLAY";
            if (Mode(5,"UNITY_LOBBY_REPLAY",hint,available)){BeginReplay(lastReplay);return;}
            if(lobbyMapRoles&&HomeButton(new Rect(safe.center.x-434*s,safe.center.y+188*s,426*s,76*s),Label("PLAN_PREFS"),21,s))
            {lobbyModes=false;OpenPositions();return;}
            if(lobbyMapRoles&&HomeButton(new Rect(safe.center.x+8*s,safe.center.y+188*s,426*s,76*s),Label("PLAN_RECENT"),21,s))
            {
                lobbyModes=false;
                historyOpen=true;
                recentResults=MatchSummary.Read(PlayerPrefs.GetString(HistoryKey,""));
                lobbyOrbit.Cancel();
            }
        }
    }
}
