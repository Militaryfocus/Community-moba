using System;
using Rubezh.Simulation;
using UnityEngine;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        public TextAsset lobbyTexts;
        public GameObject lobbyStage;
        private bool lobbyPicking,lobbySkillOpen;
        private int lobbyChoice;
        private bool lobbyDiagnostics;
        private Animation showcase;
        private int showcasedSkill = -1;
        private static GUIStyle skyLabel, skyButton;
        private const string LastHeroKey = "Arena.SkyCourt.Hero";
        private int PreferredHero()
        {
            string id = PlayerPrefs.GetString(LastHeroKey,"ratibor");
            int choice = Array.FindIndex(selectorSlots, x => heroKits[x].id == id);
            if(choice >= 0) return choice;
            return Mathf.Max(0,Array.FindIndex(selectorSlots,x => heroKits[x].id=="ratibor"));
        }

        private void FramePanorama()
        {
            if(lobbyPanorama==null || battleCamera==null || panoramaAspect<=0f) return;
            var eye=battleCamera.transform;
            const float depth=16f;
            float height=2.01f*depth*Mathf.Tan(battleCamera.fieldOfView*.5f*Mathf.Deg2Rad);
            height*=Mathf.Max(1f,battleCamera.aspect/panoramaAspect);
            lobbyPanorama.SetPositionAndRotation(eye.position+eye.forward*depth,eye.rotation);
            lobbyPanorama.localScale=new Vector3(height*panoramaAspect,height,1f);
        }

        private void PreviewAbility(int slot)
        {
            if(showcase==null) return;
            string[] clips=OriginalSkillClips(heroKits[selectorSlots[lobbyChoice]].id);
            if(slot<0 || slot>=clips.Length || showcase.GetClip(clips[slot])==null) return;
            string clip=clips[slot];
            showcase[clip].wrapMode=WrapMode.Once;
            showcase[clip].time=0f;
            showcase.CrossFade(clip,.065f);
            showcasedSkill=slot;
        }

        private void DrawTrySkills(Rect area,float s)
        {
            var kit=heroKits[selectorSlots[lobbyChoice]];
            float size=Mathf.Min(69*s,area.width/3f-5*s);
            for(int i=0;i<kit.skills.Length && i<3;i++)
            {
                float x=area.x+area.width*(i+.5f)/3f;
                var face=BattleHud.Centered(new Vector2(x,area.y+size*.5f),size);
                if(GUI.Button(face,GUIContent.none,GUIStyle.none))PreviewAbility(i);
                var tint=i==2 ? BattleHud.Amber : BattleHud.Cyan;
                DrawSigil(face,ArenaPresentation.SkillIcon(kit.id,i+1),tint,showcasedSkill==i,fallback:kit.skills[i].kind);
            }
            string hint=showcasedSkill>=0 ? Label(kit.skills[showcasedSkill].name_key) : Label("UNITY_TRY_ABILITY");
            BattleHud.Text(new Rect(area.x,area.y+size+5*s,area.width,26*s),hint,
                Mathf.RoundToInt(16*s),showcasedSkill>=0 ? BattleHud.Amber : LobbyCream);
        }

        private GameObject lobbyActor;
        private readonly HeroPreviewOrbit lobbyOrbit = new HeroPreviewOrbit();
        private Quaternion lobbyDefaultRotation;
        private const int LobbyMousePointer = -2;
        private static Texture2D lobbyShade, lobbyMainShade, lobbyGold, lobbyGoldDown, lobbyInk, lobbyChosen, lobbyHover;
        private static readonly Color LobbyCream = new Color(.97f, .93f, .83f);
        private static readonly Color LobbyQuiet = new Color(.72f, .80f, .81f);

        private void SetLobbyCamera(bool picker)
        {
            if (battleCamera == null) return;
            if (lobbyStage != null) lobbyStage.SetActive(true);
            var anchor = lobbyStage != null ? lobbyStage.transform.position : new Vector3(0,0,-12);
            var subject = anchor + new Vector3(0f, 1.24f, 0f);
            var view = new Vector3(.65f, .85f, -5.2f);
            var facing = Quaternion.LookRotation(-view);
            float aspect = Mathf.Max(1f, battleCamera.aspect);
            float fraction = picker ? -.46f : .26f;
            var shift = (facing * Vector3.right) * (fraction * view.magnitude * Mathf.Tan(19f * Mathf.Deg2Rad) * aspect);
            // User's Android reference: lift the whole model above its lower info
            // panel, moving the camera rather than floating the hero off the plinth.
            shift -= (facing * Vector3.up) * (picker ? .36f : .14f);
            battleCamera.transform.SetPositionAndRotation(subject + view + shift, facing);
            battleCamera.fieldOfView = 38f;
            FramePanorama();
            battleCamera.backgroundColor = new Color(.055f,.09f,.16f);
            if (!picker && selectorSlots != null && selectorSlots.Length > 0)
            {
                PickLobbyHero(PreferredHero());
            }
        }

        private void EndLobbyPreview()
        {
            lobbyOrbit.Reset();
            if (lobbyActor != null)
            {
                lobbyActor.SetActive(false);
                Destroy(lobbyActor);
                lobbyActor = null;
            }
            if (lobbyStage != null) lobbyStage.SetActive(false);
            if (battleCamera != null) { battleCamera.fieldOfView = 36f; battleCamera.backgroundColor=new Color(.06f,.09f,.12f); }
        }

        private void PickLobbyHero(int choice)
        {
            if (lobbyActor != null)
            {
                lobbyActor.SetActive(false);
                Destroy(lobbyActor);
            }
            lobbyChoice=choice;
            showcasedSkill=-1;
            lobbyDiagnostics=false;
            lobbySkillOpen=false;
            lobbyAttributesOpen=false;
            lobbyOrbit.Reset();
            int slot = selectorSlots[choice];
            lobbyActor = Instantiate(avatars[slot], transform);
            if (heroKits[slot].id == "ratibor") lobbyActor.transform.localScale *= .92f;
            foreach (var lod in lobbyActor.GetComponentsInChildren<LODGroup>(true)) lod.ForceLOD(0);
            var anchor = lobbyStage != null ? lobbyStage.transform.position : new Vector3(0,0,-12);
            lobbyActor.transform.SetPositionAndRotation(anchor + new Vector3(0f, .13f, 0f),
                Quaternion.LookRotation(new Vector3(.20f, 0f, -1f)));
            lobbyDefaultRotation = lobbyActor.transform.rotation;
            var anim = lobbyActor.GetComponentInChildren<Animation>(true);
            showcase = anim;
            HeroChoreography.Attach(lobbyActor, anim, heroKits[slot].id, true);
            if (anim != null && anim.GetClip("idle") != null)
            {
                anim.Stop();
                anim["idle"].wrapMode = WrapMode.Loop;
                anim.Play("idle");
            }
        }

        // The hero lives on the right in selection and center-left in the lobby.
        // Leave the grid, hero info, mode buttons and update panel outside this hit region.
        private Rect LobbyOrbitBounds(Rect safe)
        {
            float s = Mathf.Min(safe.height / 720f, safe.width / 1060f);
            float top = lobbyPicking ? safe.y + 32f * s : safe.y + 135f * s;
            float bottom = safe.yMax - (lobbyPicking ? 194f : 200f) * s;
            float left = safe.x + safe.width * (lobbyPicking ? .53f : .07f);
            float right = safe.x + safe.width * (lobbyPicking ? .97f : .63f);
            return Rect.MinMaxRect(left, top, right, Mathf.Max(top, bottom));
        }

        private void UpdateLobbyOrbit()
        {
            FramePanorama();
            if(showcasedSkill>=0 && showcase!=null && !showcase.isPlaying)
            {
                showcase.Play("idle");
                showcasedSkill=-1;
            }
            if(lobbyActor==null||lobbySkillOpen||lobbyAttributesOpen){lobbyOrbit.Cancel();return;}
            var bounds = LobbyOrbitBounds(BattleHud.SafeArea);
            if (Input.touchCount > 0)
            {
                if (lobbyOrbit.Owns(LobbyMousePointer)) lobbyOrbit.Cancel();
                bool ownerSeen = false;
                for (int i = 0; i < Input.touchCount; i++)
                {
                    var touch = Input.GetTouch(i);
                    var point = new Vector2(touch.position.x, Screen.height - touch.position.y);
                    if (touch.phase == TouchPhase.Began && !lobbyOrbit.Active)
                        lobbyOrbit.Begin(touch.fingerId, point.x, bounds.width, bounds.Contains(point));
                    if (!lobbyOrbit.Owns(touch.fingerId)) continue;
                    ownerSeen = true;
                    if (touch.phase == TouchPhase.Canceled) lobbyOrbit.Cancel();
                    else
                    {
                        lobbyOrbit.Move(touch.fingerId, point.x);
                        if (touch.phase == TouchPhase.Ended) lobbyOrbit.End(touch.fingerId);
                    }
                    // Do not hand over the current gesture to another finger in this frame.
                    break;
                }
                if (!ownerSeen && lobbyOrbit.Active) lobbyOrbit.Cancel();
            }
            else if (!Application.isMobilePlatform)
            {
                if (lobbyOrbit.Active && !lobbyOrbit.Owns(LobbyMousePointer)) lobbyOrbit.Cancel();
                var point = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
                if (Input.GetMouseButtonDown(0))
                    lobbyOrbit.Begin(LobbyMousePointer, point.x, bounds.width, bounds.Contains(point));
                if (Input.GetMouseButton(0) || Input.GetMouseButtonUp(0))
                    lobbyOrbit.Move(LobbyMousePointer, point.x);
                if (!Input.GetMouseButton(0)) lobbyOrbit.End(LobbyMousePointer);
            }
            else lobbyOrbit.Cancel();
            lobbyActor.transform.rotation = Quaternion.AngleAxis(lobbyOrbit.Yaw, Vector3.up) * lobbyDefaultRotation;
        }

        private void ShowLobbyPicker(bool story, bool gallery = false)
        {
            lobbyPicking = true;
            pickStory = story;
            lobbyGallery = gallery;
            SetLobbyCamera(true);
            PickLobbyHero(heroCatalog.Filter(false, 0, PreferredHero()));
        }

        private void ReturnToLobby()
        {
            EndLobbyPreview();
            lobbyPicking = false;
            lobbyGallery = false;
            pickStory = false;
            SetLobbyCamera(false);
        }

        private void DrawLobby()
        {
            if (selectorSlots == null || selectorSlots.Length == 0) return;
            PrepareLobbySkin();
            var safe = BattleHud.SafeArea;
            float s = Mathf.Min(safe.height / 720f, safe.width / 1060f);
            float left = safe.x + 22f * s;
            float width = Mathf.Min(safe.width * .52f - 22f * s, 740f * s);
            GUI.DrawTexture(new Rect(0,0,Screen.width,Screen.height),lobbyPicking?lobbyShade:lobbyMainShade,ScaleMode.StretchToFill);
            if(lobbyAttributesOpen){DrawHeroAttributes(safe,s);return;}
            if(lobbyPicking&&lobbySkillOpen){DrawLobbySkills(safe,s);return;}
            if (lobbyActor != null)
            {
                var orbit = LobbyOrbitBounds(safe);
                BattleHud.Text(new Rect(orbit.xMax - 105f * s, orbit.yMax - 34f * s, 100f * s, 30f * s),
                    "360°", Mathf.Max(12, Mathf.RoundToInt(19f * s)), LobbyCream);
            }
            if (!lobbyPicking)
            {
                // Active 3D hero is the focal point; only functional offline
                // features occupy the peripheral menu. No fake social/store UI.
                var title = new Rect(safe.x+30*s,safe.y+19*s,safe.width*.42f,58*s);
                LobbyText(title,Label("UNITY_LOBBY_NAME"),38,s,LobbyCream,true);
                LobbyText(new Rect(title.x,title.yMax,title.width,29*s),Label("UNITY_LOBBY_MODE"),20,s,LobbyQuiet);
                BattleHud.Fill(new Rect(title.x,title.yMax+31*s,96*s,2*s),BattleHud.Amber);

                float barH=106*s;
                var bar=new Rect(safe.x,safe.yMax-barH,safe.width,barH);
                BattleHud.Fill(bar,new Color(.018f,.035f,.073f,.97f));
                BattleHud.Fill(new Rect(bar.x,bar.y,bar.width,2*s),new Color(.40f,.69f,.84f,.90f));
                float playW=Mathf.Min(324*s,safe.width*.29f);
                var mainPlay=new Rect(safe.xMax-playW-18*s,bar.y-13*s,playW,94*s);
                if(LobbyButton(mainPlay,Label("UNITY_LOBBY_PLAY"),34,s,true)){ShowLobbyPicker(false);return;}
                float menuLeft=safe.x+18*s;
                bool canReplay=lastReplay?.Complete==true;
                int menuCount=canReplay?5:4;
                float menuW=(mainPlay.x-menuLeft-24*s-(menuCount-1)*10*s)/menuCount;
                float y=bar.y+18*s;
                if(LobbyButton(new Rect(menuLeft,y,menuW,65*s),Label("UNITY_LOBBY_STORY"),20,s))
                {ShowLobbyPicker(true);return;}
                if(LobbyButton(new Rect(menuLeft+menuW+10*s,y,menuW,65*s),Label("UNITY_LOBBY_PROLOGUE"),20,s))
                {BeginAcademy(true);return;}
                if(LobbyButton(new Rect(menuLeft+2*(menuW+10*s),y,menuW,65*s),Label("ACADEMY_TITLE"),20,s))
                {BeginAcademy();return;}
                if(LobbyButton(new Rect(menuLeft+3*(menuW+10*s),y,menuW,65*s),Label("UNITY_LOBBY_SPECTATE"),18,s))
                {
                    storyMatch=false;
                    EndLobbyPreview();
                    BeginMatch(selectorSlots[lobbyChoice],true);return;
                }
                if(canReplay&&LobbyButton(new Rect(menuLeft+4*(menuW+10*s),y,menuW,65*s),Label("UNITY_LOBBY_REPLAY"),18,s))
                {BeginReplay(lastReplay);return;}
                if(replayUnavailable)
                    LobbyText(new Rect(safe.center.x,bar.y-32*s,safe.width*.48f,28*s),
                        Label("UNITY_REPLAY_UNAVAILABLE"),16,s,LobbyQuiet);
                if(lobbyActor!=null)
                {
                    float w=Mathf.Min(360f*s,safe.width*.31f);
                    float x=safe.xMax-w-24f*s;
                    if(LobbyButton(new Rect(x,safe.y+130*s,w,42*s),Label("UNITY_DIAGNOSTICS"),17,s,chosen:lobbyDiagnostics))
                        lobbyDiagnostics=!lobbyDiagnostics;
                    if(lobbyDiagnostics)DrawDeviceReport(safe,s);
                    else
                    {
                        if (LobbyButton(new Rect(x,safe.y+184*s,w,50*s),Label("UNITY_LOBBY_HEROES"),21,s))
                        { ShowLobbyPicker(false, true); return; }
                        var panel = new Rect(x,safe.y+248*s,w,273*s);
                        BattleHud.Fill(panel,new Color(.018f,.05f,.105f,.87f));
                        BattleHud.Fill(new Rect(panel.x,panel.y,panel.width,2*s),new Color(.95f,.76f,.48f));
                        LobbyText(new Rect(x+22*s,panel.y+12*s,w-44*s,50*s),selectorNames[lobbyChoice],33,s,LobbyCream,true);
                        LobbyText(new Rect(x+22*s,panel.y+64*s,w-36*s,30*s),heroDetails[lobbyChoice],17,s,BattleHud.Amber,true);
                        BattleHud.Fill(new Rect(x+22*s,panel.y+111*s,w-44*s,s),new Color(.42f,.61f,.69f,.65f));
                        DrawTrySkills(new Rect(x+13*s,panel.y+138*s,w-26*s,105*s),s);
                        if (LobbyButton(new Rect(x,panel.yMax+9*s,w,51*s),Label("UNITY_ATTRIBUTES"),20,s))
                        { OpenHeroAttributes(); return; }
                    }
                }
                DrawClientUpdate(safe,s);
                return;
            }

            if (!DrawHeroCatalog(safe,left,width,s)) { ReturnToLobby(); return; }
            if (lobbyChoice != heroCatalog.Selected) PickLobbyHero(heroCatalog.Selected);
            int selected = selectorSlots[lobbyChoice];
            var role = heroStats[selected].role.ToUpperInvariant();
            var accent = BattleHud.Amber;
            if (ColorUtility.TryParseHtmlString(heroStats[selected].color, out var authored))
                accent = Color.Lerp(authored, Color.white, .34f);
            float infoX = safe.x + safe.width * .56f;
            float infoW = safe.xMax - infoX - 36 * s;
            float infoY = safe.yMax - 186 * s;
            var info = new Rect(infoX, infoY, infoW, 152 * s);
            BattleHud.Fill(info, new Color(.023f, .048f, .064f, .94f));
            BattleHud.Fill(new Rect(infoX, infoY, 3f * s, info.height), accent);
            float detailW=Mathf.Min(164*s,infoW*.405f);
            PickerText(new Rect(infoX+16*s,infoY+9*s,infoW-detailW-36*s,45*s),selectorNames[lobbyChoice],31,s,LobbyCream);
            if(LobbyButton(new Rect(infoX+infoW-detailW-12*s,infoY+10*s,detailW,42*s),Label("UNITY_SKILL_DETAILS"),16,s))
            {lobbySkillOpen=true;lobbyOrbit.Cancel();return;}
            if (LobbyButton(new Rect(infoX+infoW-detailW-12*s,infoY+59*s,detailW,43*s),Label("UNITY_ATTRIBUTES"),16,s))
            { OpenHeroAttributes(); return; }
            PickerText(new Rect(infoX+16*s,infoY+54*s,infoW-detailW-36*s,30*s),heroDetails[lobbyChoice],18,s,accent);
            PickerText(new Rect(infoX+16*s,infoY+84*s,infoW-detailW-36*s,25*s),
                Label("UNITY_ATTR_OFFENSE")+" "+heroStats[selected].attack_damage.ToString("0.#")+"   ·   "+
                Label("UNITY_LIVE_HP")+" "+heroStats[selected].hp_max.ToString("0.#"),16,s,LobbyCream);
            PickerText(new Rect(infoX+16*s,infoY+112*s,infoW-32*s,31*s),Label("UNITY_LOBBY_"+role),17,s,LobbyQuiet);
            DrawTrySkills(new Rect(left,safe.y+522*s,width,102*s),s);
            var play = new Rect(left, safe.yMax - 88 * s, pickStory?width:(width-10*s)*.5f, 68 * s);
            if(!pickStory&&LobbyButton(new Rect(play.xMax+10*s,play.y,play.width,play.height),Label("DRILL_TITLE"),19,s))
            {StartPractice(new PracticeOptions{Slot=selected});return;}
            if (LobbyButton(play, Label(lobbyGallery ? "UNITY_LOBBY_SELECT" : "HERO_SELECT_START"), pickStory?26:19, s, true))
            {
                PlayerPrefs.SetString(LastHeroKey,heroKits[selected].id);
                PlayerPrefs.Save();
                if (lobbyGallery) { ReturnToLobby(); return; }
                storyMatch = pickStory;
                EndLobbyPreview();
                BeginMatch(selected);
            }
        }

        // Results of deterministic practice casts, loaded once when inspecting
        // a kit. These are measurements on a fixed target, not live modifiers.
        public TextAsset skillTrialsJson;
        [Serializable] private sealed class TrialBook
        {
            public TrialHero[] heroes = Array.Empty<TrialHero>();
        }
        [Serializable] private sealed class TrialHero
        {
            public string id = "";
            public int success = 0, attempts = 0;
            public TrialSkill[] skills = Array.Empty<TrialSkill>();
        }
        [Serializable] private sealed class TrialSkill
        {
            public float damage = 0, heal = 0, shield = 0, distance = 0, haste = 0;
            public int controlTicks = 0, slowTicks = 0;
        }
        private TrialBook trialBook;
        private string trialId, trialDifficulty;
        private readonly string[] trialLines = new string[3];
        private int trialRank;

        private void PrepareSkillTrials(string id)
        {
            if (trialId == id) return;
            trialId = id;
            trialRank = 0;
            if (skillTrialsJson == null) return;
            trialBook ??= JsonUtility.FromJson<TrialBook>(skillTrialsJson.text);
            var hero = Array.Find(trialBook.heroes, row => row.id == id);
            if (hero == null || hero.attempts <= 0 || hero.skills.Length != 3) return;
            // Presentation bands: at most 1 in 8 failures, at most 1 in 4, or more.
            int misses = hero.attempts - hero.success;
            trialRank = 8*misses <= hero.attempts ? 1 : 4*misses <= hero.attempts ? 2 : 3;
            trialDifficulty = Label(trialRank == 1 ? "UNITY_TRIAL_EASY" :
                trialRank == 2 ? "UNITY_TRIAL_MEDIUM" : "UNITY_TRIAL_HARD");
            for (int i=0; i<hero.skills.Length; ++i)
            {
                var parts = new System.Collections.Generic.List<string>(3);
                var skill = hero.skills[i];
                void Value(string key, float value, string suffix = "")
                {
                    if (value > 0) parts.Add(Label(key)+" "+value.ToString("0.#")+suffix);
                }
                void Duration(string key, int ticks)
                {
                    if (ticks > 0) parts.Add(Label(key)+" "+Label("UNITY_SKILL_TIME")
                        .Replace("%d",(ticks/(float)MatchMotion.TickRate).ToString("0.##")));
                }
                Value("DRILL_DAMAGE",skill.damage);
                Value("UNITY_TRIAL_HEAL",skill.heal);
                Value("UNITY_LIVE_SHIELD",skill.shield);
                Value("UNITY_TRIAL_DASH",skill.distance);
                Value("UNITY_TRIAL_HASTE",skill.haste,"%");
                Duration("DRILL_CONTROL",skill.controlTicks);
                Duration("UNITY_TRIAL_SLOW",skill.slowTicks);
                trialLines[i] = string.Join("   ·   ",parts);
            }
        }

        // A functional, opt-in ability card: keeps the default 360-degree
        // hero framing unobstructed. Text comes from the actual selected kit.
        private string lobbyTraits;
        private void DrawLobbySkills(Rect safe,float s)
        {
            var kit=heroKits[selectorSlots[lobbyChoice]];
            PrepareSkillTrials(kit.id);
            float w=Mathf.Min(safe.width-48*s,900*s),h=(trialRank>0?648:560)*s;
            var box=new Rect(safe.center.x-w*.5f,safe.center.y-h*.5f,w,h);
            BattleHud.Fill(new Rect(0,0,Screen.width,Screen.height),new Color(.01f,.025f,.045f,.80f));
            BattleHud.Fill(box,new Color(.025f,.055f,.08f,.98f));
            BattleHud.Fill(new Rect(box.x,box.y,box.width,2*s),BattleHud.Amber);
            LobbyText(new Rect(box.x+22*s,box.y+10*s,box.width-158*s,55*s),
                selectorNames[lobbyChoice]+" · "+Label("UNITY_SKILL_DETAILS"),26,s,LobbyCream,true);
            if(LobbyButton(new Rect(box.xMax-125*s,box.y+12*s,105*s,44*s),Label("HERO_SELECT_BACK"),17,s))
            {lobbySkillOpen=false;return;}
            lobbyTraits??=JsonUtility.FromJson<MatchEconomy.EconomyRules>(economyJson.text)?.hero_traits??"";
            bool hasTrait=kit.id is "granit" or "ratibor" or "tikhon" or "veya" or "klin" or "asteria" ||
                lobbyTraits=="all" || lobbyTraits==kit.id;
            float traitHeight=hasTrait?59*s:0f;
            if(hasTrait)LobbyText(new Rect(box.x+22*s,box.yMax-traitHeight,box.width-44*s,traitHeight-4*s),
                Label("TRAIT_"+kit.id.ToUpperInvariant()),17,s,BattleHud.Amber,true);
            float top = 70*s;
            if (trialRank > 0)
            {
                var strip = new Rect(box.x+18*s,box.y+top,w-36*s,39*s);
                BattleHud.Fill(strip,new Color(.052f,.13f,.17f));
                PickerText(new Rect(strip.x+10*s,strip.y,strip.width*.52f,strip.height),
                    Label("UNITY_TRIAL_CONDITIONS"),17,s,LobbyCream);
                PickerText(new Rect(strip.x+strip.width*.54f,strip.y,strip.width*.46f-85*s,strip.height),
                    trialDifficulty,17,s,BattleHud.Amber,TextAnchor.MiddleRight);
                for (int mark=0; mark<3; mark++)
                    BattleHud.Fill(new Rect(strip.xMax-(70-20*mark)*s,strip.y+16*s,16*s,7*s),
                        mark<trialRank?BattleHud.Amber:new Color(.2f,.34f,.4f));
                top+=44*s;
            }
            float rowH=(h-top-8*s-traitHeight)/3f;
            for(int i=0;i<kit.skills.Length&&i<3;i++)
            {
                var skill=kit.skills[i];float y=box.y+top+i*rowH;
                var icon=new Rect(box.x+22*s,y+13*s,48*s,48*s);
                DrawSigil(icon,ArenaPresentation.SkillIcon(kit.id,i+1),
                    i==2?BattleHud.Amber:BattleHud.Cyan,fallback:skill.kind);
                LobbyText(new Rect(box.x+86*s,y+5*s,w-222*s,34*s),Label(skill.name_key),23,s,LobbyCream,true);
                LobbyText(new Rect(box.xMax-132*s,y+5*s,112*s,34*s),
                    Label("UNITY_SKILL_COOLDOWN").Replace("%s",skill.cooldown.ToString("0.#",System.Globalization.CultureInfo.InvariantCulture)),17,s,BattleHud.Amber);
                string description=string.IsNullOrEmpty(skill.desc_key)?Label(skill.short_key):Label(skill.desc_key);
                float extra=trialRank>0?29*s:0;
                LobbyText(new Rect(box.x+86*s,y+40*s,w-108*s,rowH-47*s-extra),description,20,s,LobbyQuiet);
                if (trialRank>0)
                    PickerText(new Rect(box.x+86*s,y+rowH-35*s,w-108*s,28*s),trialLines[i],18,s,BattleHud.Cyan);
                BattleHud.Fill(new Rect(box.x+22*s,y+rowH-3*s,w-44*s,1*s),new Color(.22f,.35f,.38f,.7f));
            }
        }

        private static void LobbyText(Rect rect, string value, float font, float scale, Color color, bool bold = false)
        {
            if (Event.current.type != EventType.Repaint) return;
            var style = skyLabel ??= new GUIStyle(GUI.skin.label)
            {
                alignment=TextAnchor.MiddleLeft,wordWrap=true,clipping=TextClipping.Clip,
                padding=new RectOffset(0,0,0,0)
            };
            style.fontStyle=bold ? FontStyle.Bold : FontStyle.Normal;
            style.fontSize=Mathf.Max(10,Mathf.RoundToInt(font*scale));
            style.normal.textColor = color;
            GUI.Label(rect, value, style);
        }

        private static bool LobbyButton(Rect rect, string value, float font, float scale,
            bool primary = false, bool chosen = false)
        {
            var style = skyButton ??= new GUIStyle(GUI.skin.button)
            {
                alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold,
                fontSize = Mathf.Max(10, Mathf.RoundToInt(font * scale)),
                padding = new RectOffset(3, 3, 1, 1), border = new RectOffset(),
                wordWrap = true, clipping = TextClipping.Clip
            };
            style.fontSize = Mathf.Max(10,Mathf.RoundToInt(font*scale));
            style.normal.background = primary ? lobbyGold : chosen ? lobbyChosen : lobbyInk;
            style.hover.background = primary ? lobbyGoldDown : lobbyHover;
            style.active.background = primary ? lobbyGoldDown : lobbyChosen;
            style.focused.background = style.normal.background;
            var text = primary ? new Color(.13f, .076f, .032f) : LobbyCream;
            style.normal.textColor = style.hover.textColor = style.active.textColor = style.focused.textColor = text;
            bool clicked = GUI.Button(rect, value, style);
            var border = primary ? new Color(1f, .86f, .57f) : chosen ? BattleHud.Amber : new Color(.25f, .42f, .44f, .94f);
            BattleHud.Fill(new Rect(rect.x, rect.y, rect.width, Mathf.Max(1, scale)), border);
            if(primary || chosen)
            {
                float u=Mathf.Max(1,scale);
                BattleHud.Fill(new Rect(rect.x,rect.yMax-u,rect.width,u),border);
                BattleHud.Fill(new Rect(rect.x,rect.y,u,rect.height),border);
                BattleHud.Fill(new Rect(rect.xMax-u,rect.y,u,rect.height),border);
                if(primary)
                {
                    BattleHud.Fill(new Rect(rect.x+5*u,rect.y+5*u,rect.width-10*u,u),border);
                    BattleHud.Fill(new Rect(rect.x+5*u,rect.yMax-6*u,rect.width-10*u,u),border);
                }
            }
            return clicked;
        }

        private static Texture2D LobbyTexture(Color start, Color end, bool horizontal)
        {
            const int count = 64;
            var tex = new Texture2D(horizontal ? count : 1, horizontal ? 1 : count, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            for (int i = 0; i < count; i++)
            {
                float t = (float)i / (count - 1);
                tex.SetPixel(horizontal ? i : 0, horizontal ? 0 : i, Color.Lerp(start, end, t));
            }
            tex.Apply(false, true);
            return tex;
        }

        private static void PrepareLobbySkin()
        {
            if (lobbyShade != null) return;
            lobbyMainShade = new Texture2D(32,32,TextureFormat.RGBA32,false);
            lobbyMainShade.hideFlags=HideFlags.HideAndDontSave;
            lobbyMainShade.wrapMode=TextureWrapMode.Clamp; lobbyMainShade.filterMode=FilterMode.Bilinear;
            for(int y=0;y<32;y++)for(int x=0;x<32;x++)
            {
                float u=x/31f,v=y/31f;
                float edge=Mathf.Max(Mathf.Pow(Mathf.Abs(u-.5f)*2f,2f)*.56f,Mathf.Pow(Mathf.Abs(v-.5f)*2f,3f)*.61f);
                edge=Mathf.Max(edge,.74f*Mathf.Clamp01((v-.55f)*3f)*Mathf.Clamp01((.44f-u)*3f));
                lobbyMainShade.SetPixel(x,y,new Color(.015f,.025f,.055f,edge));
            }
            lobbyMainShade.Apply(false,true);
            lobbyShade = LobbyTexture(new Color(.016f, .033f, .05f, .99f), new Color(.016f, .025f, .034f, .12f), true);
            lobbyGold = LobbyTexture(new Color(.70f, .40f, .17f), new Color(.99f, .82f, .51f), false);
            lobbyGoldDown = LobbyTexture(new Color(.82f, .50f, .23f), new Color(1f, .87f, .63f), false);
            lobbyInk = LobbyTexture(new Color(.051f, .096f, .112f, .96f), new Color(.098f, .17f, .18f, .93f), false);
            lobbyHover = LobbyTexture(new Color(.10f, .19f, .21f, .98f), new Color(.16f, .29f, .28f), false);
            lobbyChosen = LobbyTexture(new Color(.25f, .17f, .092f), new Color(.37f, .27f, .14f), false);
        }
    }
}
