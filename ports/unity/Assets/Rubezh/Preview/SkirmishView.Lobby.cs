using System;
using Rubezh.Simulation;
using UnityEngine;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        public TextAsset lobbyTexts;
        public GameObject lobbyStage;
        public Texture2D[] courtSkies;
        public Texture2D modeScenes, medallions;
        public Renderer pavilion;
        private MaterialPropertyBlock courtPaint;
        private bool inspectClose;
        private float inspection;

        private void DressCourt(string id)
        {
            var location=epochPage==EpochPage.Photo ? photoCourt : HeroCatalog.Court(id);
            venue=location;entryAt=Time.unscaledTime;previewClip=null;tapClip=0;
            SetRiftLight(location);
            courtPaint ??= new MaterialPropertyBlock();
            courtPaint.Clear();
            if(lobbyPanorama!=null && courtSkies!=null && (int)location<courtSkies.Length)
            {
                var sky=courtSkies[(int)location];
                if(sky!=null)
                {
                    panoramaAspect=sky.width/(float)sky.height;
                    courtPaint.SetTexture("_MainTex",sky);
                    courtPaint.SetFloat("_Venue",(float)location);
                    lobbyPanorama.GetComponent<Renderer>().SetPropertyBlock(courtPaint);
                }
            }
            if (pavilion==null) return;
            Vector4 silk = location switch
            {
                HeroCatalog.Vista.Moon => new Vector4(.44f,.24f,.74f,1),
                HeroCatalog.Vista.Lotus => new Vector4(.05f,.59f,.42f,1),
                HeroCatalog.Vista.Forge => new Vector4(.76f,.16f,.08f,1),
                _ => new Vector4(.076f,.41f,.59f,1)
            };
            courtPaint.Clear();
            courtPaint.SetVector("_Livery",silk);
            pavilion.SetPropertyBlock(courtPaint);
        }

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
            // Shallow sky parallax follows inspection of the physical model.
            float drift=Mathf.Sin(lobbyOrbit.Yaw*Mathf.Deg2Rad)*.011f;
            height*=1.03f;
            lobbyPanorama.SetPositionAndRotation(eye.position+eye.forward*depth+
                eye.right*(height*panoramaAspect*drift),eye.rotation);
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
            HeroChoreography.Touch(lobbyActor,slot);
            previewClip=clip;previewAt=Time.unscaledTime;
            if(pavilion!=null && courtPaint!=null)
            {
                courtPaint.SetFloat("_Echo",Time.timeSinceLevelLoad);
                pavilion.SetPropertyBlock(courtPaint);
            }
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
            FrameCourt(picker);
            FramePanorama();
            battleCamera.backgroundColor = new Color(.055f,.09f,.16f);
            if (!picker && selectorSlots != null && selectorSlots.Length > 0)
            {
                PickLobbyHero(PreferredHero());
            }
        }

        private void FrameCourt(bool picker)
        {
            if(battleCamera==null) return;
            float zoom=Mathf.SmoothStep(0f,1f,inspection);
            float fov=Mathf.Lerp(38f,22f,zoom);
            var anchor=lobbyStage!=null ? lobbyStage.transform.position : new Vector3(0,0,-12);
            float h=Mathf.Lerp(picker ? .88f : 1.10f,1.56f,zoom);
            var view=new Vector3(.65f,Mathf.Lerp(.85f,.18f,zoom),-5.2f);
            if(ArtMotion)
            {
                float glide=1-Mathf.SmoothStep(0,1,(Time.unscaledTime-entryAt)/.69f);
                view.x+=.39f*switchSide*glide+.15f*Mathf.Sin(lobbyOrbit.Yaw*Mathf.Deg2Rad);
                view.z-=.36f*glide;
            }
            var facing=Quaternion.LookRotation(-view);
            // Shift in projected space at the new focal length. On wide devices
            // the face stays in the same column, clear of the catalog and actions.
            float halfWidth=view.magnitude*Mathf.Tan(fov*.5f*Mathf.Deg2Rad)*battleCamera.aspect;
            Vector3 shift=facing*Vector3.right*((epochPage==EpochPage.Photo ? 0f : picker ? -.46f : .26f)*halfWidth);
            battleCamera.transform.SetPositionAndRotation(anchor+Vector3.up*h+view+shift,facing);
            battleCamera.fieldOfView=fov;
        }

        private Rect Magnifier(Rect safe,float s)
        {
            var bounds=LobbyOrbitBounds(safe);
            // On the outside edge, away from the hands and feet.
            return new Rect((lobbyPicking ? bounds.xMax-154*s : bounds.x),bounds.yMax-46*s,154*s,53*s);
        }

        private void DrawInspection(Rect safe,float s)
        {
            var button=Magnifier(safe,s);
            if(HomeButton(button,Label(inspectClose?"HD_FULL":"HD_NEAR"),17,s))inspectClose=!inspectClose;
            var hint=new Rect(button.x,button.y-36*s,button.width,32*s);
            BattleHud.Fill(hint,new Color(.012f,.04f,.072f,.72f));
            PickerText(hint,"‹   360°   ›",18,s,LobbyCream,TextAnchor.MiddleCenter);
        }

        private void EndLobbyPreview()
        {
            ClearGuest();
            SetRiftLight(null);
            inspectClose=false;
            inspection=0f;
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

        private GameObject departing;
        private Vector3 departedFrom,arrivalPoint;
        private Quaternion departedFacing;
        private float switchSide;
        private void ClearGuest()
        {
            if(departing!=null){departing.SetActive(false);Destroy(departing);}
            departing=null;
        }

        private void PlaceGuests()
        {
            if(lobbyActor==null)return;
            float age=Time.unscaledTime-entryAt;
            if(departing!=null)
            {
                float t=Mathf.Clamp01(age/.29f);
                if(t>=1 || !ArtMotion)ClearGuest();
                else
                {
                    float ease=t*t*(3-2*t);
                    var pos=departedFrom+new Vector3(-switchSide*.98f*ease,-2.62f*ease*ease,1.36f*ease);
                    departing.transform.SetPositionAndRotation(pos,Quaternion.AngleAxis(-48*switchSide*ease,Vector3.up)*departedFacing);
                }
            }
            float approach=ArtMotion?1-Mathf.SmoothStep(0,1,age/.41f):0;
            lobbyActor.transform.position=arrivalPoint+new Vector3(.74f*switchSide*approach,
                .055f*Mathf.Sin(Mathf.PI*approach),.64f*approach);
        }

        private void PickLobbyHero(int choice)
        {
            ClearGuest();
            switchSide=0;
            if(lobbyActor!=null)
            {
                departing=lobbyActor;
                departedFrom=departing.transform.position;
                departedFacing=departing.transform.rotation;
                if(!ArtMotion || choice==lobbyChoice || lightPressure)ClearGuest();
                else
                {
                    switchSide=choice>lobbyChoice?1:-1;
                    SoundAccent(LegendSound.Turn,.16f,.31f*switchSide);
                }
            }
            lobbyChoice=choice;
            showcasedSkill=-1;
            lobbyDiagnostics=false;
            lobbyModes=false;
            lobbySkillOpen=false;
            lobbyAttributesOpen=false;
            lobbyOrbit.Reset();
            int slot = selectorSlots[choice];
            DressCourt(heroKits[slot].id);
            lobbyActor = Instantiate(avatars[slot], transform);
            DressPortrait(lobbyActor,slot);
            if (heroKits[slot].id == "ratibor") lobbyActor.transform.localScale *= .92f;
            foreach (var lod in lobbyActor.GetComponentsInChildren<LODGroup>(true)) lod.ForceLOD(0);
            var anchor = lobbyStage != null ? lobbyStage.transform.position : new Vector3(0,0,-12);
            lobbyActor.transform.SetPositionAndRotation(anchor + new Vector3(0f, .13f, 0f),
                Quaternion.LookRotation(new Vector3(.20f, 0f, -1f)));
            arrivalPoint=lobbyActor.transform.position;
            PlaceGuests();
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
            float top = lobbyPicking ? safe.y + 32f * s : safe.y + 106f * s;
            float bottom = safe.yMax - (lobbyPicking ? 210f : 144f) * s;
            float left = safe.x + safe.width * (lobbyPicking ? .53f : .07f);
            float right = safe.x + safe.width * (lobbyPicking ? .97f : .59f);
            return Rect.MinMaxRect(left, top, right, Mathf.Max(top, bottom));
        }

        private void UpdateLobbyOrbit()
        {
            PlaceGuests();
            inspection=Mathf.MoveTowards(inspection,inspectClose?1:0,Time.unscaledDeltaTime*3.4f);
            FrameCourt(lobbyPicking);
            FramePanorama();
            if(showcasedSkill>=0 && showcase!=null && !showcase.isPlaying)
            {
                showcase.Play("idle");
                showcasedSkill=-1;
            }
            if(lobbyActor==null||historyOpen||positionsOpen||planOpen||lobbySkillOpen||lobbyAttributesOpen||lobbyModes||lobbyDiagnostics){lobbyOrbit.Cancel();return;}
            var safe=BattleHud.SafeArea;
            var bounds=LobbyOrbitBounds(safe);
            var magnifier=Magnifier(safe,Mathf.Min(safe.height/720f,safe.width/1060f));
            if (Input.touchCount > 0)
            {
                if (lobbyOrbit.Owns(LobbyMousePointer)) lobbyOrbit.Cancel();
                bool ownerSeen = false;
                for (int i = 0; i < Input.touchCount; i++)
                {
                    var touch = Input.GetTouch(i);
                    var point = new Vector2(touch.position.x, Screen.height - touch.position.y);
                    if (touch.phase == TouchPhase.Began && !lobbyOrbit.Active)
                        BeginTurn(touch.fingerId,point,bounds,magnifier);
                    if (!lobbyOrbit.Owns(touch.fingerId)) continue;
                    ownerSeen = true;
                    if (touch.phase == TouchPhase.Canceled) lobbyOrbit.Cancel();
                    else
                    {
                        Turn(touch.fingerId,point,touch.phase==TouchPhase.Ended);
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
                    BeginTurn(LobbyMousePointer,point,bounds,magnifier);
                if (Input.GetMouseButton(0) || Input.GetMouseButtonUp(0))
                    Turn(LobbyMousePointer,point,Input.GetMouseButtonUp(0));
                if (!Input.GetMouseButton(0)) lobbyOrbit.End(LobbyMousePointer);
            }
            else lobbyOrbit.Cancel();
            lobbyActor.transform.rotation = Quaternion.AngleAxis(lobbyOrbit.Yaw, Vector3.up) * lobbyDefaultRotation;
        }

        private HeroCatalog.View PickerView => lobbyGallery ? HeroCatalog.View.Gallery :
            pickStory ? HeroCatalog.View.Story : HeroCatalog.View.Match;

        private void ShowLobbyPicker(bool story, bool gallery = false)
        {
            lobbyModes = false;
            offeredPosition=0;
            lobbyPicking = true;
            pickStory = story;
            lobbyGallery = gallery;
            SetLobbyCamera(true);
            PickLobbyHero(heroCatalog.Reopen(PickerView,PreferredHero()));
        }

        private void ReturnToLobby()
        {
            offeredPosition=0;
            if (lobbyPicking) heroCatalog.Remember(PickerView);
            EndLobbyPreview();
            lobbyPicking = false;
            lobbyGallery = false;
            pickStory = false;
            SetLobbyCamera(false);
            if (pickerFromModes) { pickerFromModes=false; lobbyModes=true; }
        }

        private Rect recentPlanButton;
        private float blockPlanTapUntil,planNoticeUntil;
        private string planNotice;
        private void GuardPlanTap(Rect button)
        {
            recentPlanButton=button;
            blockPlanTapUntil=Time.realtimeSinceStartup+.35f;
        }
        private void NotifyPreparationSaved(Rect button,string hero)
        {
            GuardPlanTap(button);
            planNoticeUntil=Time.realtimeSinceStartup+1.6f;
            planNotice=hero+"   ·   "+Label("UX_PLAN_SAVED");
        }

        private void DrawLobby()
        {
            if (selectorSlots == null || selectorSlots.Length == 0) return;
            // A second tap can otherwise land on Practice or another hero
            // after the editor closes. Unrelated controls stay responsive.
            if(Event.current.type==EventType.MouseDown)
            {
                if(Time.realtimeSinceStartup<blockPlanTapUntil&&recentPlanButton.Contains(Event.current.mousePosition))
                {Event.current.Use();return;}
                planNoticeUntil=0f;
            }
            PrepareLobbySkin();
            var safe = BattleHud.SafeArea;
            float s = Mathf.Min(safe.height / 720f, safe.width / 1060f);
            if(epochPage!=EpochPage.Closed){DrawEpochWindow(safe,s);return;}
            DrawLobbyContent(safe,s);
            if(Time.realtimeSinceStartup>=planNoticeUntil||Event.current.type!=EventType.Repaint)return;
            var notice=new Rect(safe.center.x-242*s,safe.center.y-28*s,484*s,56*s);
            BattleHud.Fill(notice,new Color(.02f,.10f,.13f,.98f));
            PickerText(notice,planNotice,20,s,SeaGlass,TextAnchor.MiddleCenter);
        }

        private void DrawLobbyContent(Rect safe,float s)
        {
            float left = safe.x + 22f * s;
            float width = Mathf.Min(safe.width * .52f - 22f * s, 820f * s);
            GUI.DrawTexture(new Rect(0,0,Screen.width,Screen.height),lobbyPicking?lobbyShade:lobbyMainShade,ScaleMode.StretchToFill);
            if(lobbyAttributesOpen){DrawHeroAttributes(safe,s);return;}
            if(planOpen){DrawPreparation(safe,s);return;}
            if(historyOpen){DrawHistory(safe,s);return;}
            if(positionsOpen){DrawPositions(safe,s);return;}
            if (!lobbyPicking) { DrawHome(safe,s); return; }
            if(lobbySkillOpen){DrawLobbySkills(safe,s);return;}
            if (!DrawHeroCatalog(safe,left,width,s)) { ReturnToLobby(); return; }
            if (lobbyChoice != heroCatalog.Selected) PickLobbyHero(heroCatalog.Selected);
            if (lobbyActor != null)
            {
                DrawInspection(safe,s);
            }
            DrawPickerFooter(safe,left,width,s);
        }

        // Keep the hero's purpose and reach visible next to the confirmation
        // controls. The gallery entrance on the home screen sits on the other
        // side, so a second tap there cannot start a match.
        private void DrawPickerFooter(Rect safe,float left,float width,float s)
        {
            float y=safe.yMax-200*s;
            var footer=new Rect(safe.x,y,safe.width,200*s);
            BattleHud.Fill(footer,new Color(.014f,.042f,.073f,.97f));
            BattleHud.Fill(new Rect(footer.x,y,footer.width,Mathf.Max(1f,2*s)),new Color(.19f,.44f,.50f));

            float x=safe.x+safe.width*.54f;
            float w=safe.xMax-x-22*s;
            float reachW=Mathf.Min(216*s,w*.46f);
            PickerText(new Rect(x,y+3*s,w-reachW-8*s,36*s),selectorNames[lobbyChoice],30,s,LobbyCream);
            PickerText(new Rect(x+w-reachW,y+3*s,reachW,36*s),heroReach[lobbyChoice],20,s,
                Sunlight,TextAnchor.MiddleRight);
            bool allowPlan=!pickStory&&lobbyMapRoles;
            float editWidth=allowPlan?Mathf.Min(w*.32f,195*s):0f;
            PickerText(new Rect(x,y+39*s,w-editWidth-6*s,27*s),PlannedHeroSummary(PlanSlot,true),19,s,SeaGlass);
            LobbyText(new Rect(x,y+66*s,w-editWidth-6*s,46*s),heroAdvice[lobbyChoice],18,s,LobbyCream,true,fit:true);
            if(allowPlan&&HomeButton(new Rect(x+w-editWidth,y+43*s,editWidth,64*s),Label("UX_CHANGE_POSITION"),18,s))
            {OpenPreparation();return;}

            float strip=Mathf.Min(width,420*s);
            DrawTrySkills(new Rect(left+(width-strip)*.5f,y+8*s,strip,102*s),s);
            float actionY=safe.yMax-84*s, gap=8*s, half=allowPlan?(width-2*gap)/3f:(width-gap)*.5f;
            if(allowPlan&&HomeButton(new Rect(left+2*(half+gap),actionY,half,68*s),Label("PLAN_TITLE"),18,s))
            {OpenPreparation();return;}
            if (HomeButton(new Rect(left,actionY,half,68*s),Label("UNITY_SKILL_DETAILS"),21,s))
            {
                skillDetails=false;
                lobbySkillOpen=true;
                lobbyOrbit.Cancel();
                return;
            }
            if (HomeButton(new Rect(left+half+gap,actionY,half,68*s),Label("UNITY_ATTRIBUTES"),allowPlan?16:20,s,allowPlan?HomeIcon.None:HomeIcon.Stats))
            { OpenHeroAttributes(); return; }

            int selected=selectorSlots[lobbyChoice];
            int count=pickStory ? 1 : lobbyGallery ? 3 : 2;
            float cell=(w+gap)/count-gap;
            Rect Action(int i) => new Rect(x+i*(cell+gap),actionY,cell,68*s);
            if (lobbyMapRoles && !pickStory && HomeButton(Action(0),Label("DRILL_TITLE"),19,s))
            { StartPractice(new PracticeOptions{Slot=selected}); return; }
            if (lobbyGallery && HomeButton(Action(1),Label("UNITY_LOBBY_SELECT"),19,s))
            {
                RememberHero(selected);
                galleryConfirmArea=Action(1);
                galleryConfirmUntil=Time.realtimeSinceStartup+.3f;
                ReturnToLobby();
                return;
            }
            if (HomeButton(Action(count-1),Label("HERO_SELECT_START"),25,s,HomeIcon.Swords,true))
                StartSelectedMatch(pickStory);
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

        private string lobbyTraits;
        private bool skillDetails;

        // Both views are tabs of a single overlay. Back always returns to the
        // same portrait and filter, with no change to the preferred hero.
        private bool DrawHeroWindow(Rect box,float s,string title,ref bool details)
        {
            BattleHud.Fill(new Rect(0,0,Screen.width,Screen.height),new Color(.005f,.016f,.038f,.85f));
            if (homeArt!=null) HomeImage(box,512,256,512,256);
            else BattleHud.Fill(box,PickerInk);
            if (HomeButton(new Rect(box.x+22*s,box.y+17*s,125*s,52*s),Label("HERO_SELECT_BACK"),19,s))
                return false;
            PickerText(new Rect(box.x+165*s,box.y+17*s,box.width-578*s,52*s),title,29,s,Sunlight);
            if (PickerTab(new Rect(box.xMax-396*s,box.y+17*s,184*s,52*s),Label("UNITY_PICK_OVERVIEW"),s,!details))
                details=false;
            if (PickerTab(new Rect(box.xMax-208*s,box.y+17*s,184*s,52*s),Label("UNITY_PICK_DETAILS"),s,details))
                details=true;
            return true;
        }

        private void DrawLobbySkills(Rect safe,float s)
        {
            int slot=selectorSlots[lobbyChoice];
            var kit=heroKits[slot];
            var box=new Rect(safe.center.x-510*s,safe.center.y-342*s,1020*s,684*s);
            Rect At(float x,float y,float w,float h) => new Rect(box.x+x*s,box.y+y*s,w*s,h*s);
            if (!DrawHeroWindow(box,s,Label("UNITY_SKILL_DETAILS"),ref skillDetails))
            { lobbySkillOpen=false;return; }
            if (Event.current.type!=EventType.Repaint) return;

            if (skillDetails) PrepareSkillTrials(kit.id);
            bool measured=skillDetails && trialRank>0;
            BattleHud.Fill(At(26,82,968,84),new Color(.052f,.13f,.17f));
            DrawHeroPortrait(At(26,82,105,84),slot,Sunlight);
            PickerText(At(147,85,820,38),selectorNames[lobbyChoice],26,s,LobbyCream);
            if (measured)
            {
                PickerText(At(147,124,515,35),Label("UNITY_TRIAL_CONDITIONS"),17,s,SeaGlass);
                PickerText(At(680,124,224,35),trialDifficulty,17,s,Sunlight,TextAnchor.MiddleRight);
                for (int mark=0;mark<3;mark++)
                    BattleHud.Fill(At(916+mark*21,138,16,7),mark<trialRank?Sunlight:new Color(.2f,.34f,.4f));
            }
            else PickerText(At(147,124,820,35),heroAdvice[lobbyChoice],21,s,SeaGlass);

            lobbyTraits??=JsonUtility.FromJson<MatchEconomy.EconomyRules>(economyJson.text)?.hero_traits??"";
            bool hasTrait=kit.id is "granit" or "ratibor" or "tikhon" or "veya" or "klin" or "asteria" ||
                lobbyTraits=="all" || lobbyTraits==kit.id;
            if (hasTrait) LobbyText(At(56,607,908,57),Label("TRAIT_"+kit.id.ToUpperInvariant()),17,s,Sunlight,true);
            float rowH=(hasTrait ? 141 : 160);
            for (int i=0;i<kit.skills.Length && i<3;i++)
            {
                var skill=kit.skills[i];
                float y=177+i*rowH;
                DrawSigil(At(38,y+16,70,70),ArenaPresentation.SkillIcon(kit.id,i+1),
                    i==2?BattleHud.Amber:BattleHud.Cyan,fallback:skill.kind);
                PickerText(At(128,y+3,670,36),Label(skill.name_key),23,s,LobbyCream);
                if (skillDetails)
                    PickerText(At(812,y+3,166,36),Label("UNITY_SKILL_COOLDOWN").Replace("%s",
                        skill.cooldown.ToString("0.#",System.Globalization.CultureInfo.InvariantCulture)),
                        18,s,Sunlight,TextAnchor.MiddleRight);
                string description=Label(string.IsNullOrEmpty(skill.desc_key)?skill.short_key:skill.desc_key);
                LobbyText(At(128,y+40,850,rowH-(measured?79:52)),description,20,s,LobbyQuiet);
                if (measured) PickerText(At(128,y+rowH-36,850,29),trialLines[i],18,s,SeaGlass);
                BattleHud.Fill(At(34,y+rowH-3,950,1),new Color(.22f,.35f,.38f,.7f));
            }
        }

        private static void LobbyText(Rect rect, string value, float font, float scale, Color color, bool bold = false, bool fit = false)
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
            if(fit)
            {
                PickerContent.text=value;
                while(style.fontSize>8&&style.CalcHeight(PickerContent,rect.width)>rect.height)style.fontSize--;
            }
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
                float side=Mathf.Clamp01((u-.48f)*4.7f);
                float edge=Mathf.Max(side*side*(3-2*side)*.89f,
                    Mathf.Max(.94f*Mathf.Clamp01((v-.74f)*4.4f),.96f*Mathf.Clamp01((.32f-v)*3.9f)));
                edge=Mathf.Max(edge,.48f*Mathf.Pow(Mathf.Abs(u-.5f)*2f,2f));
                lobbyMainShade.SetPixel(x,y,new Color(.016f,.048f,.088f,edge));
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
