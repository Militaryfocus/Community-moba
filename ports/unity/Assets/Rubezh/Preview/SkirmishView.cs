using System;
using System.Collections.Generic;
using UnityEngine.SceneManagement;
using Unity.Profiling;
using Rubezh.Simulation;
using UnityEngine;
using N2 = System.Numerics.Vector2;
using BadgeSlot = Rubezh.Preview.ArenaPresentation.HeroBars.BadgeSlot;

namespace Rubezh.Preview
{
    // Deliberately isolated QA scene; no game-service, network or authentication dependency.
    public sealed partial class SkirmishView : MonoBehaviour
    {
        public TextAsset mapJson, progressionJson, creepJson, towerJson, coreJson, textsCsv, guardianJson, recallJson, botJson, guardianTextsCsv;
        public TextAsset[] heroJson;
        public TextAsset minimapJson, controlJson;
        private BattleMinimap minimap;
        private CameraConfig arenaCamera;
        private Vector2 desktopPanAt;
        private int deathSpectateIndex=-1;
        private int observerIndex=-1;
        private bool spectatorMode,playbackPaused;
        private float playbackSpeed=1f;
        private ReplayTape recording;
        private ReplayPlayer replayPlayback;
        private static ReplayTape lastReplay,pendingReplay;
        private ReplayTape botReplay;
        private const string HistoryReplayKey = "jade.results.latest-tape.v1";
        private bool replayUnavailable;
        private bool ReadOnlyView=>spectatorMode||replayPlayback!=null;
        private int CameraSubjectIndex=>ReadOnlyView&&observerIndex>=0?observerIndex:
            !sim.PlayerAt(playerIndex).Alive&&deathSpectateIndex>=0?deathSpectateIndex:playerIndex;
        public TextAsset economyJson, itemsJson, bountyJson, upgradeJson;
        public NeutralObjectiveView neutralView;
        private readonly EconomyOverlay economyOverlay = new EconomyOverlay();
        private readonly ArenaPresentation.HeroBars heroBars=new ArenaPresentation.HeroBars();
        private int[] shownLevels;
        private string[] levelText;
        private string[] resultNames;
        public GameObject[] avatars;
        public Camera battleCamera;
        public CombatAudioPlayer combatAudio;
        public ArenaEnvironmentAudio environmentAudio;
        public GameObject boltOrb, fieldMarker, guardianModel;
        public GameObject[] creepPrefabs,lordPrefabs;
        public GameObject[] structureMarkers;
        public BrushCoverVisual[] brushCoverVisuals;
        public Material brushVeilMaterial;

        [Serializable] public sealed class Obstacle { public float[] pos; public float radius, lair_radius; public int team; public int route = -1, tier; public bool inner; public string kind; public MapMotion.ObstacleRules rules; }
        [Serializable] public sealed class BrushZone { public float[] pos, radii; public int group; }
        [Serializable] public sealed class TrailRoute { public string id; }
        [Serializable] public sealed class CampArtSite { public float[] center; public string reward; }
        [Serializable] public sealed class CampArtLayout { public CampArtSite[] sites; }
        [Serializable] public sealed class Map
        {
            public float half_width, half_length, move_margin, hero_spawn_z, core_z, core_radius, max_match_sec, max_practice_sec;
            public float fountain_regen_hp, fountain_radius, kill_credit_sec, assist_sec, brush_reveal_sec;
            public float fountain_regen_fraction, brush_transition_sec;
            public float core_x, hero_spawn_x;
            public N2 Core(int team) => (team == 0 ? -1f : 1f) * new N2(core_x, core_z);
            public float hero_spawn_spacing = 1.7f;
            public OfflineSkirmish.CourseRules chronicles;
            public OfflineSkirmish.RiverWatchRules river_watch;
            public float hero_sight_radius, creep_sight_radius, role_opening_sec, roam_mid_sec, roam_follow_dist;
            public CameraConfig camera;
            public string arena_id;
            public int layout_version;
            public MapMotion.ObstacleRules core_obstacle_rules;
            public ArenaRoute[] routes;
            public Obstacle[] towers, stones, obstacles;
            public BrushZone[] brushes;
            public CampArtLayout side_camps;
            public TrailRoute[] side_paths;
            public Obstacle strazh;
        }
        [Serializable] public sealed class Hero
        {
            public string name_key, role, color;
            public float hp_max, move_speed, body_radius, attack_range, attack_damage, attack_cooldown;
        }
        [Serializable] public sealed class Progression
        {
            public float respawn_base_sec, respawn_per_minute_sec, respawn_max_sec;
        }

        private OfflineSkirmish sim;
        private LaneCombat lanes;
        private int blessingRouteCount;
        private Transform guardianArm, guardianChest, guardianLeft, guardianHead;
        private Quaternion restArm, restChest, restLeft, restHead;
        private float guardianFloor;
        private int? queuedBlessingRoute;
        private uint queuedBlessingDeadline;
        private readonly GuardianBrief.RouteTap blessingTap = new GuardianBrief.RouteTap();
        private sealed class CreepActor
        {
            public GameObject Root;
            public Animation Animation;
            public SkinnedMeshRenderer Armor;
            public uint SeenTick;
            public uint PlayedAttack;
            public Vector3 Position, BaseScale;
            public float RecycleAt;
            public Transform Wheels, Standard;
            public float Turn,Impact,LastHp;
            public bool Lord;
        }

        private readonly Dictionary<int, CreepActor> creepActors = new Dictionary<int, CreepActor>();
        private readonly HashSet<int> visibleCreepIds = new HashSet<int>();
        // Visibility for the minimap comes from team vision. Only the 3D
        // presentation is additionally limited by the current camera.
        private readonly Plane[] creepCameraPlanes = new Plane[6];
        private Vector3 lastCreepCamera;
        private float lastCreepAspect;
        private readonly Stack<CreepActor>[] creepPool = { new Stack<CreepActor>(), new Stack<CreepActor>() };
        private readonly Stack<CreepActor>[] lordPool = { new Stack<CreepActor>(), new Stack<CreepActor>() };
        private readonly List<int> expiredCreeps = new List<int>();
        private readonly Dictionary<int, int> creepTeams = new Dictionary<int, int>();
        private const float CreepArtScale = 0.78f;
        // Presentation only. The simulation continues to use the original body/range values.
        private const float HeroArtScale = 1.25f;
        // Fit the 2.53 m spear under the existing health bar in both match views.
        private static float MatchArtScale(string heroId) =>
            HeroArtScale * (heroId == "ratibor" ? .82f : 1f);
        private GameObject[] proxies;
        private Animation[] legacy;
        private HeroChoreography localRig;
        private float basicAttackReach;
        private float[] previousHealth;
        private float[] deathUntil;
        private double timeBank;
        private ArenaPresentation.SkillBuffer skillBuffer;
        private ArenaPresentation.AttackPointer attackPointer;
        private ArenaPresentation.StrikePose[] strikePoses;
        private int aimingFinger = -1, aimingSkill;
        private float aimStarted;
        private string aimHintTitle,aimHintText;
        private Vector2 aimOrigin, aimTouch;
        private int playerIndex, activeHeroSlot;
        private Vector2 touchOrigin;
        private int stick = -1;
        private const int PlayerRosterSlot = 2;
        private int humanId;
        private string[][] actorSkillClips;
        private Hero[] heroStats;
        private OfflineSkirmish.KitSpec[] heroKits;
        private OfflineSkirmish.KitSpec localKit;
        private bool lobbyMapRoles;
        private int[] selectorSlots;
        private string[] selectorNames;
        private readonly List<GameObject> projectiles = new List<GameObject>();
        private readonly List<GameObject> fieldMarkers = new List<GameObject>();
        private readonly List<GameObject> armedTrapMarkers = new List<GameObject>();
        private readonly List<GameObject> mapBarrierActors = new List<GameObject>();

        private static void ConfigureChannelAnimation(Animation anim,OfflineSkirmish.KitSpec kit)
        {
            if(anim==null || kit==null || kit.id!="asteria")return;
            var state=anim["black_hole"];
            var seconds=kit.skills[2].cast_lock_sec;
            if(state!=null && seconds>0f)state.speed=state.length/seconds;
        }

        public static string[] OriginalSkillClips(string id) => HeroSkillClips.TryGetValue(id, out var clips) ? clips : Array.Empty<string>();
        // Presentation mapping mirrors scripts/client/hero_avatars.gd and ratibor_avatar.gd.
        private static readonly Dictionary<string, string[]> HeroSkillClips = new Dictionary<string, string[]>
        {
            ["veya"] = new[] { "sun_dart", "sidestep", "volley" },
            ["klin"] = new[] { "rush", "cross_cut", "last_edge" },
            ["asteria"] = new[] { "star", "weave", "black_hole" },
            ["iskra"] = new[] { "bolt", "chain", "field" },
            ["granit"] = new[] { "ram", "stone_skin", "quake" },
            ["lada"] = new[] { "wolf_leap", "bite", "pack_howl" },
            ["strizh"] = new[] { "piercing_arrow", "roll", "tailwind" },
            ["mgla"] = new[] { "shadow_throw", "mist_strike", "dissolve" },
            ["tikhon"] = new[] { "prayer", "ward", "gentle_word" },
            ["omela"] = new[] { "poison_thorn", "binds", "mire" },
            ["gorn"] = new[] { "hammer", "forge_heat", "anvil" },
            ["ratibor"] = new[] { "spear_throw", "shield_dash", "warcry" },
        };
        private string[] skillLabels;
        private bool attackPressed, recallPressed,battleSpellPressed;
        private readonly Dictionary<string, string> shortText = new Dictionary<string, string>();
        private static readonly int[] Ids = { 130, 131, 1, 132, 133, 134, 135, 2, 136, 137 };
        private static readonly Color Blue = new Color(.22f, .62f, .97f);
        private static readonly Color Red = new Color(.98f, .28f, .26f);

        // A rolling QA measurement on the actual rendered match, not the
        // simulation tick rate. Report every 300 active frames; sorting once
        // per window avoids per-frame allocations and never affects gameplay.
        private readonly float[] qaFrameMs = new float[300];
        private int qaFrameIndex;
        private int mobileNativeWidth, mobileNativeHeight;
        private const string RenderLimitKey="arena-qa-render-height-v1";
        private int renderLimit=MobileRenderBudget.ShortEdgeCap;
        private bool changeRenderLimit;

        // A new scene may start at the last battle's reduced resolution.
        // Cache the physical landscape bounds, independent of the current tier.
        private void ReadRenderLimit()
        {
            if (!Application.isMobilePlatform) return;
            int w=Screen.width,h=Screen.height;
            int sw=Display.main.systemWidth,sh=Display.main.systemHeight;
            if ((sw>sh)!=(w>h)) (sw,sh)=(sh,sw);
            if(sw>=w && sh>=h && Math.Abs((double)sw/sh-(double)w/h)<.03)
            { w=sw; h=sh; }
            mobileNativeWidth=w; mobileNativeHeight=h;
            renderLimit=MobileRenderBudget.Available(PlayerPrefs.GetInt(RenderLimitKey,
                ArenaArtPolicy.Edge(ResolveArtLevel(),Math.Min(w,h))),Math.Min(w,h));
        }

        private void ApplyRenderLimit()
        {
            changeRenderLimit=false;
            mobileGovernor = new MobileRenderBudget.Governor(renderLimit);
            mobileGovernor.RespondToPressure(thermalState,memoryWarning,true);
            var resolution=MobileRenderBudget.CappedResolution(mobileNativeWidth,mobileNativeHeight,mobileGovernor.Cap);
            if (resolution.Width!=Screen.width || resolution.Height!=Screen.height)
                Screen.SetResolution(resolution.Width,resolution.Height,true);
            ResetQaFrameWindow();
        }

        private void ChangeRenderLimitWhenIdle()
        {
            if (!changeRenderLimit || Input.touchCount!=0 || Input.GetMouseButton(0)) return;
            changeRenderLimit=false;
            if (sim!=null || qaStress?.Running==true || !(lobbyDiagnostics || (lobbyModes && homePanel==HomePanel.Graphics))) return;
            SaveDevicePerformance();
            renderLimit=MobileRenderBudget.Next(renderLimit,Math.Min(mobileNativeWidth,mobileNativeHeight));
            PlayerPrefs.SetInt(RenderLimitKey,renderLimit);
            PlayerPrefs.Save();
            ApplyRenderLimit();
            ConfigureRiftShadows();
            qaReport=null; qaReportDirty=false; LoadDevicePerformance();
        }
        private MobileRenderBudget.Governor mobileGovernor;
        private float qaElapsed, qaHudElapsed;
        private int qaHudFrames;
        private double qaSimulationMs, qaPresentationMs;
        private const string LowTerrainKeyword="RUBEZH_TERRAIN_LOW";
        private bool mobileSurfaceReduced;
        private const string QaReportKey="arena-qa-performance-v1";
        private DevicePerformanceReport qaReport;
        private bool qaReportDirty,qaReportEndSaved,qaSkipReportFrame;
        private bool qaApplicationPaused,qaApplicationFocused=true;
        private float qaNextSaveAt,qaCopyFeedbackUntil;
        private string qaCopyFeedbackKey;
        private bool RecordableQaFrame=>!secondChanceActive&&!economyOverlay.IsOpen&&practice==null&&qaReport!=null&&sim!=null&&!sim.Ended&&replayPlayback==null&&!matchPaused&&!playbackPaused&&!qaApplicationPaused&&qaApplicationFocused;
        private void LoadDevicePerformance()
        {
            if(Application.identifier!="ru.moblg.arena.unityqa")return;
            try
            {
                string saved=PlayerPrefs.GetString(ModeReportKey,"");
                if(saved.Length>0&&saved.Length<=16384)
                {
                    var previous=JsonUtility.FromJson<DevicePerformanceReport>(saved);
                    if(previous!=null&&previous.ValidFor(Application.version))qaReport=previous;
                }
            }
            catch(Exception e){Debug.LogWarning("QA local report read: "+e.GetType().Name);}
            qaReport??=new DevicePerformanceReport{version=Application.version};
            LoadStressSummary();
            qaNextSaveAt=Time.realtimeSinceStartup+60f;
        }
        private void SaveDevicePerformance()
        {
            if(qaReport==null||!qaReportDirty)return;
            try
            {
                PlayerPrefs.SetString(ModeReportKey,JsonUtility.ToJson(qaReport));
                SaveStressSummary();
                if(!qaStressScene)ArenaQaTelemetry.Capture(qaReport,"gameplay","active",qaRequestedFps,Application.targetFrameRate,DisplayRefresh);
                PlayerPrefs.Save();
                qaReportDirty=false;
            }
            catch(Exception e){Debug.LogWarning("QA local report save: "+e.GetType().Name);}
            qaNextSaveAt=Time.realtimeSinceStartup+60f;
        }
        private void RecordDevicePerformance(float delta)
        {
            if(!RecordableQaFrame)return;
            if(qaSkipReportFrame){qaSkipReportFrame=false;return;}
            SampleNote(delta);
            qaReport.Frame(delta*1000.0,spectatorMode);
            SampleFight(delta*1000.0);
            if(qaStressScene&&qaStress?.Running==true&&!qaStressBackground)qaStress.Frame(delta*1000.0);
            qaReportDirty=true;
            float now=Time.realtimeSinceStartup;
            if(now>=qaNextSaveAt&&(now>=qaNextSaveAt+60f||(Input.touchCount==0&&!Input.GetMouseButton(0))))
                SaveDevicePerformance();
        }
        private void SaveDeviceMatchEnd()
        {
            if(secondChanceActive || qaReportEndSaved)return;
            qaReportEndSaved=true;
            if(practice!=null||qaReport==null||replayPlayback!=null)return;
            qaReport.MatchCompleted();
            if(qaStressScene)qaStress?.FinishMatch();
            qaReportDirty=true;
            SaveDevicePerformance();
        }
        private void DrawDeviceReport(Rect safe,float s)
        {
            if(qaReport==null)return;
            float w=502*s,x=safe.center.x-w*.5f,y=safe.center.y-216*s;
            string reading=qaReport.ElapsedMs>0
                ? Label("UNITY_QA_MEAN")+"  "+(1000d*qaReport.frames/qaReport.ElapsedMs).ToString("0.0")
                : Label("UNITY_QA_EMPTY");
            PickerText(new Rect(x,y,w,42*s),reading,22,s,SeaGlass,TextAnchor.MiddleCenter);
            y+=52*s;
            bool Action(string caption)
            {
                bool clicked=HomeButton(new Rect(x,y,w,51*s),caption,19,s);
                y+=58*s;
                return clicked;
            }
            if(qaReport.frames>0&&Action(Label("UNITY_QA_REPORT")))
                CopyQaText(qaReport.Summary()+PerformanceDeviceHeader()+"\nAndroid exit: "+ArenaQaTelemetry.LocalExitReport());
            if(Application.isMobilePlatform&&Action(Label("UNITY_QA_FPS_CAP")+" "+Application.targetFrameRate))
                CycleFrameCap();
            if(Application.isMobilePlatform && Action(Label("HD_GRAPHICS")+"  "+renderLimit+"p   ·   "+Screen.width+" × "+Screen.height+"   ›"))
                changeRenderLimit=true;
            if(Action(Label("UNITY_QA_STRESS_JADE"))){StartStress(20);return;}
            if(Action(Label("UNITY_QA_STRESS_START"))){StartStress(60);return;}
            if(qaSavedStressSummary.Length>0&&Action(Label("UNITY_QA_STRESS_COPY")))
                CopyQaText(qaSavedStressSummary);
            if(ArenaQaTelemetry.Available&&Action(Label(ArenaQaTelemetry.Enabled?"UNITY_QA_AUTO_UPLOAD_ON":"UNITY_QA_AUTO_UPLOAD_OFF")))
                ArenaQaTelemetry.Toggle();
            if(Time.realtimeSinceStartup<qaCopyFeedbackUntil)
                PickerText(new Rect(x,y,w,32*s),Label(qaCopyFeedbackKey),17,s,LobbyCream,TextAnchor.MiddleCenter);
        }
        private ProfilerRecorder qaGcAlloc,qaGcUsed,qaDrawCalls,qaTriangles;
        private readonly FrameTiming[] qaTiming=new FrameTiming[1];
        private ulong qaLastTiming;
        private double qaCpuMs,qaGpuMs;
        private int qaCpuSamples,qaGpuSamples,qaGcSamples,qaDrawSamples,qaTriangleSamples;
        private long qaGcBytes,qaDrawTotal,qaTriangleTotal;
        private static ProfilerRecorder OpenQaCounter(ProfilerCategory category,string name)
        {
            // Release players and different graphics APIs may not expose all
            // counters. Missing counters are reported as "n/a", never zero.
            try{return ProfilerRecorder.StartNew(category,name);}
            catch(ArgumentException){return default;}
            catch(InvalidOperationException){return default;}
        }
        private void BeginQaProfiling()
        {
            LoadDevicePerformance();
            ArenaQaTelemetry.Begin(qaRequestedFps,Application.targetFrameRate,DisplayRefresh);
            qaGcAlloc=OpenQaCounter(ProfilerCategory.Memory,"GC Allocated In Frame");
            qaGcUsed=OpenQaCounter(ProfilerCategory.Memory,"GC Used Memory");
            qaDrawCalls=OpenQaCounter(ProfilerCategory.Render,"Draw Calls Count");
            qaTriangles=OpenQaCounter(ProfilerCategory.Render,"Triangles Count");
        }
        private void ResetQaCounters()
        {
            qaCpuMs=qaGpuMs=0;qaCpuSamples=qaGpuSamples=qaGcSamples=qaDrawSamples=qaTriangleSamples=0;
            qaGcBytes=qaDrawTotal=qaTriangleTotal=0;
        }
        private static string QaAverage(double total,int count)=>count==0?"n/a":
            (total/count).ToString("0.00",System.Globalization.CultureInfo.InvariantCulture);
        private void SampleHardwareTimer(double ms,ref double sum,ref int count)
        {
            if(DevicePerformanceReport.ValidTimer(ms)){sum+=ms;count++;}
            else if(ms>0 && RecordableQaFrame)
            {
                qaReport.RejectTimer();
                if(qaStressScene&&qaStress?.Running==true)qaStress.Report.RejectTimer();
            }
        }

        private void SampleQaCounters()
        {
            if(FrameTimingManager.IsFeatureEnabled())
            {
                FrameTimingManager.CaptureFrameTimings();
                if(FrameTimingManager.GetLatestTimings(1,qaTiming)>0)
                {
                    var timing=qaTiming[0];
                    if(timing.frameStartTimestamp!=0&&timing.frameStartTimestamp!=qaLastTiming)
                    {
                        qaLastTiming=timing.frameStartTimestamp;
                        SampleHardwareTimer(timing.cpuFrameTime,ref qaCpuMs,ref qaCpuSamples);
                        SampleHardwareTimer(timing.gpuFrameTime,ref qaGpuMs,ref qaGpuSamples);
                    }
                }
            }
            if(qaGcAlloc.Valid&&qaGcAlloc.Count>0){qaGcBytes+=qaGcAlloc.LastValue;qaGcSamples++;}
            if(qaDrawCalls.Valid&&qaDrawCalls.Count>0){qaDrawTotal+=qaDrawCalls.LastValue;qaDrawSamples++;}
            if(qaTriangles.Valid&&qaTriangles.Count>0){qaTriangleTotal+=qaTriangles.LastValue;qaTriangleSamples++;}
        }

        private static double QaMilliseconds(long ticks) => ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        private string qaFpsLabel = "";
        private void ResetQaFrameWindow()
        {
            qaFrameIndex = 0;
            qaElapsed = qaHudElapsed = 0f;
            qaHudFrames = 0;
            qaFpsLabel = "… FPS";
            qaSimulationMs = qaPresentationMs = 0;
            ResetQaCounters();
        }

        private void SampleQaFrame()
        {
            float delta = Time.unscaledDeltaTime;
            if (!(delta > 0f) || float.IsInfinity(delta)) return;
            SampleQaCounters();
            RecordDevicePerformance(delta);
            qaHudFrames++;
            qaHudElapsed += delta;
            if (qaHudElapsed >= 1f)
            {
                qaFpsLabel = $"{qaHudFrames / qaHudElapsed:0} FPS";
                qaHudFrames = 0; qaHudElapsed = 0f;
            }
            qaFrameMs[qaFrameIndex++] = delta * 1000f;
            qaElapsed += delta;
            if (qaFrameIndex != qaFrameMs.Length) return;
            Array.Sort(qaFrameMs);
            float fps = qaFrameMs.Length / qaElapsed;
            float p95 = qaFrameMs[Mathf.CeilToInt(.95f * qaFrameMs.Length) - 1];
            Debug.Log($"RUBEZH_QA_FPS frames={qaFrameMs.Length} meanFPS={fps:0.0} p95ms={p95:0.0} worstMs={qaFrameMs[qaFrameMs.Length-1]:0.0} simMs={qaSimulationMs/qaFrameMs.Length:0.00} presentationMs={qaPresentationMs/qaFrameMs.Length:0.00} resolution={Screen.width}x{Screen.height}");
            long gcUsedValue=qaGcUsed.Valid&&qaGcUsed.Count>0?qaGcUsed.LastValue:0;
            long unityUsed=UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
            string gcUsed=gcUsedValue>0?gcUsedValue.ToString(System.Globalization.CultureInfo.InvariantCulture):"n/a";
            if(RecordableQaFrame)
            {
                qaReport.Window(qaCpuMs,qaCpuSamples,qaGpuMs,qaGpuSamples,qaGcBytes,qaGcSamples,qaDrawTotal,
                    qaDrawSamples,qaTriangleTotal,qaTriangleSamples,gcUsedValue,unityUsed);
                if(qaStressScene&&qaStress!=null)
                {
                    qaStress.Memory(gcUsedValue,unityUsed);
                    MeasureProcessRss(qaStress);
                }
                if(qaStressScene&&qaStress!=null)
                    qaStress.Report.Window(qaCpuMs,qaCpuSamples,qaGpuMs,qaGpuSamples,qaGcBytes,qaGcSamples,qaDrawTotal,
                        qaDrawSamples,qaTriangleTotal,qaTriangleSamples,gcUsedValue,unityUsed);
                qaReportDirty=true;
            }
            Debug.Log($"RUBEZH_QA_PROFILE frames={qaFrameMs.Length} cpuMs={QaAverage(qaCpuMs,qaCpuSamples)} cpuSamples={qaCpuSamples} gpuMs={QaAverage(qaGpuMs,qaGpuSamples)} gpuSamples={qaGpuSamples} allocBperFrame={QaAverage(qaGcBytes,qaGcSamples)} managedUsedB={gcUsed} unityAllocatedB={unityUsed} drawCalls={QaAverage(qaDrawTotal,qaDrawSamples)} triangles={QaAverage(qaTriangleTotal,qaTriangleSamples)} terrainLow={mobileSurfaceReduced} tier={mobileGovernor?.Level??0}");
            qaFrameIndex = 0;
            qaElapsed = 0f;
            qaSimulationMs = qaPresentationMs = 0;
            ResetQaCounters();
        }

        private void OnDestroy()
        {
            ObserveTouches(false);
            Application.quitting-=RetryJournal;
            RetryJournal();
            ReleaseEpochProgress();
            ReleaseColossus();
            Application.lowMemory-=OnLowMemory;
            if(sim!=null)sim.LocalImpact-=NoteImpact;
            if(reviewOverlay!=null)Destroy(reviewOverlay);
            DropChampion();
            EndAcoustics();
            if(raysMesh!=null)Destroy(raysMesh);
            if(footing!=null)Destroy(footing);
            DisposeWildlife();
            if(BattleHud.Enamel==enamel)BattleHud.Enamel=null;
            if(jadeSight!=null)
            {
                Shader.SetGlobalVector(SightUvId,Vector4.zero);
                Shader.SetGlobalTexture(SightId,null);
                Destroy(jadeSight);
            }
            if(cooldownMask!=null)Destroy(cooldownMask);
            if(rangeMesh!=null)Destroy(rangeMesh);
            CancelUnexpectedStressScene();
            SaveDevicePerformance();
            if(qaGcAlloc.Valid)qaGcAlloc.Dispose();
            if(qaGcUsed.Valid)qaGcUsed.Dispose();
            if(qaDrawCalls.Valid)qaDrawCalls.Dispose();
            if(qaTriangles.Valid)qaTriangles.Dispose();
            ResetArtSettings();
            ClearRiftLight();
            DisposeProjectedQa();minimap?.Dispose();DisposeGromhardHooks();DisposeShotArt();
        }

        private void OnApplicationPause(bool paused)
        {
            if(paused){ObserveTouches(false);StopAccents();RetryJournal();}
            qaApplicationPaused=paused;SuspendLatency(true);
            StressPauseChanged(paused||!qaApplicationFocused);
            if(paused){ResetCombatTouch();SaveDevicePerformance();lobbyOrbit.Cancel();ResetAcademyInput();PauseBackgroundMatch();}
            qaSkipReportFrame=true;ResetQaFrameWindow();mobileGovernor?.ResetWindow();nextDisplayRead=0;
        }

        private void OnApplicationFocus(bool focused)
        {
            if(!focused){ObserveTouches(false);StopAccents();RetryJournal();}
            qaApplicationFocused=focused;SuspendLatency();
            StressPauseChanged(qaApplicationPaused||!focused);
            if(!focused){ResetCombatTouch();SaveDevicePerformance();lobbyOrbit.Cancel();ResetAcademyInput();PauseBackgroundMatch();}
            qaSkipReportFrame=true;ResetQaFrameWindow();mobileGovernor?.ResetWindow();nextDisplayRead=0;
        }

        private void Start()
        {
            Application.quitting+=RetryJournal;
            BattleHud.Enamel=enamel;
            economyOverlay.Art=homeArt;
            economyOverlay.ItemsC=sigilSheetC;
            economyOverlay.ItemsD=sigilSheetD;
            academyLeft=PlayerPrefs.GetInt(LeftHandedKey,0)!=0;
            LoadEpochControls();
            ReadArtSettings();
            ReadRenderLimit();
            ConfigureFrameCap();
            BeginQaProfiling();
            Shader.DisableKeyword(LowTerrainKeyword);
            QualitySettings.shadows = ShadowQuality.All;
            if (Application.isMobilePlatform)
            {
                // Mobile QA budget: reduce fragment work without changing the
                // aspect ratio, camera, pointer geometry or fixed simulation tick.
                ApplyRenderLimit();
                Application.lowMemory+=OnLowMemory;
                QualitySettings.shadows = ShadowQuality.HardOnly;
                QualitySettings.shadowResolution = ShadowResolution.Medium;
                QualitySettings.shadowDistance = 30f;
                QualitySettings.shadowCascades = 0;
                QualitySettings.antiAliasing = 0;
                QualitySettings.pixelLightCount = 1;

            }
            ApplyArtSettings();
            if(Application.isMobilePlatform)
                Debug.Log($"RUBEZH_QA_RENDER native={mobileNativeWidth}x{mobileNativeHeight} cap={renderLimit} art={ArtTier} shadows={QualitySettings.shadowDistance} msaa={QualitySettings.antiAliasing}");
            int column = LocaleColumn();
            LoadLocalizedTable(textsCsv, column);
            LoadLocalizedTable(guardianTextsCsv, column);
            LoadLocalizedTable(prologueTextsCsv, column);
            LoadLocalizedTable(lobbyTexts, column);
            heroStats = new Hero[heroJson.Length];
            heroKits = new OfflineSkirmish.KitSpec[heroJson.Length];
            var slots = new List<int>();
            var names = new List<string>();
            var seen = new HashSet<string>();
            for (int i = 0; i < heroJson.Length; i++)
            {
                heroStats[i] = JsonUtility.FromJson<Hero>(heroJson[i].text);
                heroKits[i] = JsonUtility.FromJson<OfflineSkirmish.KitSpec>(heroJson[i].text);
                if (!seen.Add(heroKits[i].id)) continue;
                slots.Add(i);
                names.Add(Label(heroStats[i].name_key));
            }
            lobbyMapRoles = JsonUtility.FromJson<Map>(mapJson.text).role_opening_sec > 0f;
            if (lobbyMapRoles && botJson != null)
            {
                var rules = JsonUtility.FromJson<OfflineSkirmish.TacticsRules>(botJson.text);
                learnedBotsAvailable = rules != null && rules.map_tactical_roles &&
                    rules.self_play?.schema == 1 && rules.self_play.weights?.Length == 32;
                combatBotsAvailable = learnedBotsAvailable &&
                    rules.self_play_combat?.schema == 2 && rules.self_play_combat.weights?.Length == 64;
                trial2000Available = combatBotsAvailable &&
                    rules.self_play_trial_2000?.schema == 2 && rules.self_play_trial_2000.weights?.Length == 64;
                squadAvailable = trial2000Available && rules.team_plans;
                if (learnedBotsAvailable)
                {
                    int saved = PlayerPrefs.GetInt(BotMixKey, 0);
                    lobbyBotMix = BotProfileSession.Restore(saved, LastSavedPreset, LastBotPreset);
                }
            }
            selectorSlots = slots.ToArray();
            selectorNames = names.ToArray();
            InitHeroCatalog();
            cooldownMask = BuildCooldownMask();
            SetRiftLight(null);
            if(TryStartProjectedQa())return;
            SetLobbyCamera(false);
            LoadLastReplay();
            if(qaStress?.Running==true){BeginStressMatch();return;}
            if(pendingPractice!=null)
            {
                var options=pendingPractice;pendingPractice=null;
                if(Array.IndexOf(selectorSlots,options.Slot)>=0){StartPractice(options);return;}
            }
            if(pendingReplay!=null)
            {
                var tape=pendingReplay;pendingReplay=null;
                BeginReplay(tape);
                return;
            }
            if(!ResumeDuel())ResumeRematch();
        }

        internal static int LocaleColumn()
        {
            var language = Application.systemLanguage;
            var locale = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            return language == SystemLanguage.Russian ? 1 :
                language == SystemLanguage.Indonesian ? 3 :
                locale == "fil" || locale == "tl" ? 4 :
                language == SystemLanguage.Chinese || language == SystemLanguage.ChineseSimplified ||
                language == SystemLanguage.ChineseTraditional ? 5 : 2;
        }

        private void LoadLocalizedTable(TextAsset table, int column)
        {
            if (table == null) return;
            foreach (var line in table.text.Split('\n'))
            {
                var values = ReadTextLine(line);
                if (values.Count == 6) shortText[values[0].TrimStart('\uFEFF')] = values[column];
            }
        }

        internal static List<string> ReadTextLine(string line)
        {
            var fields = new List<string>(6);
            var field = new System.Text.StringBuilder();
            bool quoted = false;
            for (int i = 0; i < line.Length; ++i)
            {
                char c = line[i];
                if (c == '"')
                {
                    if (quoted && i + 1 < line.Length && line[i + 1] == '"') { field.Append(c); i++; }
                    else quoted = !quoted;
                }
                else if (c == ',' && !quoted) { fields.Add(field.ToString()); field.Clear(); }
                else if (c != '\r') field.Append(c);
            }
            if (!quoted) fields.Add(field.ToString());
            return fields;
        }

        private string Label(string key) => shortText.TryGetValue(key, out var value) ? value : key;
        private string PositionLabel(ArenaRole role) => Label("UNITY_POSITION_" + role.ToString().ToUpperInvariant());

        private string BuildReplayFingerprint()
        {
            // Same APK and exact source configs/roster, not just a seed.
            using var stream=new System.IO.MemoryStream();
            using var w=new System.IO.BinaryWriter(stream);
            w.Write(Application.version);
            // Reject older tapes even when rebuilding the same editor / APK version.
            w.Write("simulation:jade-plans-v10");
            var assets=new[]{mapJson,progressionJson,creepJson,towerJson,coreJson,guardianJson,
                recallJson,botJson,economyJson,itemsJson,bountyJson,upgradeJson,controlJson,
                neutralView.neutralLayout};
            foreach(var asset in assets)w.Write(asset==null?"":asset.text);
            foreach(var asset in heroJson)w.Write(asset.text);
            w.Flush();stream.Position=0;
            using var sha=System.Security.Cryptography.SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
        }

        private static string ReplayPath(bool observed)=>System.IO.Path.Combine(Application.persistentDataPath,
            observed?"observed-replay-v1.bin":"last-replay-v1.bin");

        private bool CompatibleReplay(ReplayTape tape)
        {
            if(tape==null||!tape.Complete||tape.BuildFingerprint!=BuildReplayFingerprint()||
                (tape.BotMix != 0 && !learnedBotsAvailable)||tape.BotMix > LastBotPreset||tape.SelectedSlot<0||tape.SelectedSlot>=heroJson.Length)return false;
            foreach(int slot in tape.CopyRoster())if(slot<0||slot>=heroJson.Length)return false;
            return true;
        }

        private ReplayTape ReadReplay(bool observed)
        {
            string path=ReplayPath(observed);
            if(!System.IO.File.Exists(path))return null;
            try
            {
                using var input=System.IO.File.OpenRead(path);
                var tape=ReplayTape.Load(input);
                if(CompatibleReplay(tape) && !RejectedReplay(tape) && (tape.BotMatch || !observed))return tape;
            }
            catch(Exception e)
            {
                Debug.LogWarning("Local replay unavailable: "+e.GetType().Name);
            }
            if(!observed)replayUnavailable=true;
            return null;
        }

        private void LoadLastReplay()
        {
            // Previous builds could put an observed match in the personal slot.
            // Classify that tape by its own flag and never link it to a history row.
            lastReplay=ReadReplay(false);
            botReplay=ReadReplay(true);
            if(lastReplay?.BotMatch==true)
            {
                if(botReplay==null)
                {
                    botReplay=lastReplay;
                    // Copy first, retaining the original until the next personal save.
                    try
                    {
                        if(!System.IO.File.Exists(ReplayPath(true)))
                            System.IO.File.Copy(ReplayPath(false),ReplayPath(true));
                    }
                    catch(System.IO.IOException e){Debug.LogWarning(e.GetType().Name);}
                    catch(UnauthorizedAccessException e){Debug.LogWarning(e.GetType().Name);}
                }
                lastReplay=null;
            }
        }

        private bool CanReplayHistory(int index)=>index==0 && lastReplay?.Complete==true &&
            !lastReplay.BotMatch && PlayerPrefs.GetString(HistoryReplayKey,"")==lastReplay.FinalDigest;

        private void PlayHistoryReplay()
        {
            if(!CanReplayHistory(0))return;
            historyOpen=false;
            BeginReplay(lastReplay);
        }

        private void BeginReplay(ReplayTape tape)
        {
            if(!CompatibleReplay(tape)){replayUnavailable=true;return;}
            lastReplay=tape; // Results and replay markers follow the selected tape.
            storyMatch=false;
            EndLobbyPreview();
            BeginMatch(tape.SelectedSlot,false,tape);
            StartHighlight(tape);
        }

        private void BeginMatch(int slot,bool spectate=false,ReplayTape replay=null,BattlePlan? rematchPlan=null)
        {
            if (sim != null) return;
            qaSkipReportFrame=true;qaReportEndSaved=false;
            spectatorMode=spectate&&replay==null;
            economyOverlay.QuickEnabled=practice==null && !qaStressScene && !spectate && replay==null;
            playbackPaused=false;playbackSpeed=1f;
            observerIndex=deathSpectateIndex=-1;
            bool custom=!launchCourse&&replay==null&&!storyMatch&&!spectatorMode&&!qaStressScene&&practice==null;
            humanId = Ids[PlayerRosterSlot];
            int[] sourceSlots;
            activeHeroSlot = slot;
            localKit = heroKits[slot];
            skillLabels = Array.ConvertAll(localKit.skills, skill => Label(skill.short_key));
            var map = JsonUtility.FromJson<Map>(mapJson.text);
            lightGroves=map.brushes;
            Array.Clear(slashTicks,0,slashTicks.Length);
            var seed = replay!=null?replay.Seed:practice!=null||launchCourse?6731:
                qaStressScene?qaStress.MatchSeed:UnityEngine.Random.Range(0, int.MaxValue);
            BattlePlan plan=replay!=null?replay.Plan:
                practice!=null&&map.role_opening_sec>0f?PracticePlan(slot):
                custom&&map.role_opening_sec>0f?(rematchPlan??ReadPlan(slot)):default;
            startedPlan=plan;
            positionRecorded=false;
            if(replay!=null) sourceSlots=replay.CopyRoster();
            else if (map.role_opening_sec > 0f)
            {
                var classes = Array.ConvertAll(heroStats, h => h.role);
                if (!storyMatch && !qaStressScene)
                {
                    if(custom&&lockedDraft!=null&&lockedDraft[PlayerRosterSlot]==slot)
                    {
                        seed=lockedSeed;
                        sourceSlots=lockedDraft;
                    }
                    else sourceSlots=ArenaRoles.DraftMatch(classes,selectorSlots,seed,slot,PlayerRosterSlot);
                }
                else
                {
                    // Keep the authored story and repeatable device benchmark.
                    var blue = ArenaRoles.Draft(classes, selectorSlots, slot, PlayerRosterSlot);
                    var reverseOrder = (int[])selectorSlots.Clone();
                    Array.Reverse(reverseOrder);
                    var red = ArenaRoles.Draft(classes, reverseOrder);
                    sourceSlots=new int[Ids.Length];
                    Array.Copy(blue, 0, sourceSlots, 0, 5);
                    Array.Copy(red, 0, sourceSlots, 5, 5);
                }
            }
            else
            {
                // Compact tutorial map has no positions.
                sourceSlots=new int[Ids.Length];
                for(int i=0;i<sourceSlots.Length;i++)sourceSlots[i]=i;
                sourceSlots[PlayerRosterSlot]=slot;
                if(slot<sourceSlots.Length)sourceSlots[slot]=PlayerRosterSlot;
            }
            if(launchCourse && courseKind==OfflineSkirmish.CourseKind.Duel)
                sourceSlots[7]=selectorSlots[courseOpponent];
            if(practice?.Combat==true)
                OfflineSkirmish.CombatRoster(sourceSlots,Array.ConvertAll(heroKits,k=>k?.id??""),localKit.id);
            lockedDraft=null;
            var progression = JsonUtility.FromJson<Progression>(progressionJson.text);
            var roster = new List<MatchMotion.HeroSpec>();
            var weapons = new Dictionary<int, OfflineSkirmish.BasicAttack>();
            var circles = new List<MapMotion.Circle>();
            var kits = new Dictionary<int, OfflineSkirmish.KitSpec>();
            var roles = new Dictionary<int, string>();
            foreach (var t in map.towers) AddObstacle(t, circles, map.layout_version>=3);
            AddObstacle(map.strazh, circles);
            foreach (var s in map.stones) AddObstacle(s, circles);
            if (map.obstacles != null) foreach (var o in map.obstacles) AddObstacle(o, circles);
            circles.Add(new MapMotion.Circle(map.Core(0), map.core_radius,map.core_obstacle_rules));
            circles.Add(new MapMotion.Circle(map.Core(1), map.core_radius,map.core_obstacle_rules));

            for (var i = 0; i < Ids.Length; i++)
            {
                int source = sourceSlots[i];
                var h = heroStats[source];
                int team=i/5;
                if(launchCourse && courseKind==OfflineSkirmish.CourseKind.Duel && mirrorDuel)team=1-team;
                roster.Add(new MatchMotion.HeroSpec(Ids[i], team, i % 5 - 2, h.hp_max, h.move_speed, h.body_radius));
                weapons.Add(Ids[i], new OfflineSkirmish.BasicAttack(h.attack_range, h.attack_damage, h.attack_cooldown));
                kits.Add(Ids[i], heroKits[source]);
                roles.Add(Ids[i], h.role);
            }

            var motion = new MatchMotion(roster, circles, new N2(map.half_width, map.half_length),
                map.move_margin, map.hero_spawn_z, map.hero_spawn_spacing, map.hero_spawn_x);
            var creep = JsonUtility.FromJson<LaneCombat.CreepData>(creepJson.text);
            if(practice!=null&&!practice.Normal)
            {
                creep.enabled=practice.Mode==OfflineSkirmish.Exercise.Wave||practice.Mode==OfflineSkirmish.Exercise.Siege;
                if(creep.enabled)creep.first_wave_sec=.1f;
            }
            var tower = JsonUtility.FromJson<LaneCombat.DefenseData>(towerJson.text);
            var core = JsonUtility.FromJson<LaneCombat.DefenseData>(coreJson.text);
            var structures = new List<LaneObjectives.Building>();
            var radii = new List<float>();
            foreach (var t in map.towers)
            {
                structures.Add(new LaneObjectives.Building(t.team, new N2(t.pos[0], t.pos[1]), tower.hp_max, false, t.inner, map.layout_version >= 3 ? t.route : -1, t.tier));
                radii.Add(t.radius);
            }
            structures.Add(new LaneObjectives.Building(0, map.Core(0), core.hp_max, true, false));
            structures.Add(new LaneObjectives.Building(1, map.Core(1), core.hp_max, true, false));
            radii.Add(map.core_radius);
            radii.Add(map.core_radius);
            lanes = new LaneCombat(structures, radii, creep, tower, core, map.core_z, map.layout_version >= 3 ? map.routes : null);
            var bossData = JsonUtility.FromJson<GuardianEncounter.Data>(guardianJson.text);
            var guardian = new GuardianEncounter(bossData, new N2(map.strazh.pos[0], map.strazh.pos[1]), map.strazh.radius, map.strazh.lair_radius);
            blessingRouteCount = lanes.BlessingRouteCount;
            arenaCamera=map.camera??new CameraConfig();
            sightExtent=2f*Mathf.Max(map.half_width,map.half_length);
            sightPhase=0;sightWindow=default;
            sightInitialized=false;
            var recall = JsonUtility.FromJson<OfflineSkirmish.RecallData>(recallJson.text);
            recall.FountainX = map.core_x;
            if(launchCourse && courseKind!=OfflineSkirmish.CourseKind.Fortress)recall.enabled=false;
            recall.FountainZ = map.core_z;
            recall.FountainRadius = map.fountain_radius;
            recall.FountainRegen = map.fountain_regen_hp;
            recall.FountainRegenFraction = map.fountain_regen_fraction;
            var tactics = botJson == null ? null : JsonUtility.FromJson<OfflineSkirmish.TacticsRules>(botJson.text);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            // The alternate siege vote belongs to a fresh, unrecorded local
            // practice match only. Never reinterpret an existing replay.
            if(tactics!=null&&practice is {Normal:true}&&replay==null&&!qaStressScene&&
                Environment.GetEnvironmentVariable("RUBEZH_QA_LOCAL_RALLY_VOTE")=="1")
                tactics.rally_vote_trial=true;
#endif
            bool enableTactics = tactics != null && tactics.opening_staging_z > 0f;
            var neutrals = neutralView.Create(progressionJson, seed, enableTactics);
            minimap = new BattleMinimap(new N2(map.half_width, map.half_length), creep.lanes,
                minimapJson.text, map.routes, arenaCamera, map.routes?.Length==3 ?
                    new[]{PositionLabel(ArenaRole.Exp),PositionLabel(ArenaRole.Mid),PositionLabel(ArenaRole.Gold)} : null,
                neutrals.SpiritBasinCenter, guardian.Position);
            ResetQaFrameWindow();
            noteCount=noteEnd=0;markFinger=-1;
            Array.Clear(gestureStart,0,3);
            localMatchId=Guid.NewGuid().ToString("N");
            sim = new OfflineSkirmish(motion, humanId, weapons, progression.respawn_base_sec,
                progression.respawn_per_minute_sec, progression.respawn_max_sec,
                practice!=null&&map.max_practice_sec>0f?map.max_practice_sec:map.max_match_sec,
                lanes: lanes, guardian: guardian, recallData: recall, kits: kits, neutrals: neutrals);
            var economy = new MatchEconomy.Config(JsonUtility.FromJson<MatchEconomy.EconomyRules>(economyJson.text),
                JsonUtility.FromJson<MatchEconomy.ProgressionRules>(progressionJson.text),
                JsonUtility.FromJson<MatchEconomy.ItemRules>(itemsJson.text),
                JsonUtility.FromJson<MatchEconomy.BountyRules>(bountyJson.text));
            sim.ConfigureEconomy(economy, roles, map.core_z, map.fountain_radius,
                JsonUtility.FromJson<SkillUpgradeState.Rules>(upgradeJson.text), (uint)seed, map.core_x);
            if (map.role_opening_sec > 0f && !launchCourse)
                sim.ConfigureMapRoles(map.role_opening_sec, map.roam_mid_sec, map.roam_follow_dist,plan);
            sim.ConfigureTally(map.kill_credit_sec, map.assist_sec);
            // Practice starts its own counters. Stress runs never open results.
            if (practice == null && !qaStressScene) sim.EnableCombatAudit();
            sim.ConfigureHardControl(JsonUtility.FromJson<HardControlChain.Rules>(controlJson.text));
            sim.ConfigureBrush(Array.ConvertAll(map.brushes, b => new OfflineSkirmish.Brush(
                new N2(b.pos[0], b.pos[1]), new N2(b.radii[0], b.radii[1]), b.group)), map.brush_reveal_sec, map.hero_sight_radius, map.creep_sight_radius, map.brush_transition_sec);
            if (botJson != null) sim.BotSkillPolicy = JsonUtility.FromJson<OfflineSkirmish.KitBotPolicy>(botJson.text);
            if (enableTactics && tactics != null)
                sim.ConfigureBotTactics(tactics, laneCare: true, waveSiege: true, firstWaveOpening: true);
            bool botMatch=replay!=null?replay.BotMatch:spectatorMode;
            timingInMatch=!botMatch&&replay==null&&!launchCourse&&practice==null&&sim.PlayerCount==10;
            if(timingInMatch)touchTiming.NewMatch();
            if(botMatch)sim.ConfigureBotScrimmage();
            if(replay?.HasWatch==true||practice is {Normal:true,RiverWatch:true})
            {
                if(!sim.ConfigureWatch(map.river_watch,map.routes,replay?.WatchBots??true))
                {
                    if(replay!=null)throw new InvalidOperationException("Incompatible watch replay.");
                    watchMapError=true;
                }
            }
            // The tape owns its tactics. Never apply the lobby choice to lessons, story or performance QA.
            int mix = replay != null ? replay.BotMix :
                (custom || spectatorMode) && learnedBotsAvailable && !qaStressScene ? lobbyBotMix : 0;
            if (mix > 0) sim.ConfigureBotMix(mix);
            sim.ConfigureLocalRallies(OfflineSkirmish.LocalRallyProtocol,OfflineSkirmish.RallyTapeVersion);
            ResetMapPlan();
            minimap.CoverLabel=Label("LANE_COVER");
            minimap.UncoveredLabel=Label("LANE_UNCOVERED");
            if(launchCourse)
            {
                launchCourse=false;
                int opponent=0;
                while(sim.PlayerAt(opponent).Hero.Spec.Id!=Ids[7])opponent++;
                sim.StartCourse(courseKind,opponent,courseDifficulty,map.chronicles);
            }
            else if(practice!=null)SetupPractice();
            else if(replay!=null)
            {
                replayPlayback=new ReplayPlayer(replay,sim);
                replayPlayback.VerifiedTick+=ObserveReplayVision;
            }
            else if(!qaStressScene)
            {
                recording=new ReplayTape(seed,slot,sourceSlots,BuildReplayFingerprint(),botMatch,plan,mix);
                sim.EnableReplayRecording(recording);
            }
            guardianFloor = guardianModel.transform.position.y;
            foreach (var bone in guardianModel.GetComponentsInChildren<Transform>(true))
            {
                if (bone.name == "ArmR") { guardianArm = bone; restArm = bone.localRotation; }
                if (bone.name == "ArmL") { guardianLeft = bone; restLeft = bone.localRotation; }
                if (bone.name == "Head") { guardianHead = bone; restHead = bone.localRotation; }
                if (bone.name == "Chest") { guardianChest = bone; restChest = bone.localRotation; }
            }
            proxies = new GameObject[Ids.Length];
            resultNames = new string[Ids.Length];
            legacy = new Animation[Ids.Length];
            actorSkillClips = new string[Ids.Length][];
            actorArtKits = new OfflineSkirmish.KitSpec[Ids.Length];
            shownLevels=new int[Ids.Length];levelText=new string[Ids.Length];
            heroMotion = new ArenaPresentation.Motion[Ids.Length];
            performanceRigs=new HeroChoreography[Ids.Length];
            strikePoses = new ArenaPresentation.StrikePose[Ids.Length];
            waveWarmup=default;
            warmupUntil=lanes.HasThreeRoutes?SkillTiming.Ticks(lanes.FirstWaveSeconds):0;
            firstWaveCount=lanes.HasThreeRoutes ? lanes.WaveSize(0,warmupUntil)+lanes.WaveSize(1,warmupUntil)+
                lanes.WaveSize(2,warmupUntil) : 0;
            ResetCombatTouch();
            wounds = new Wound[Ids.Length];
            Array.Clear(skillCycle,0,skillCycle.Length);
            basicAttackReach = heroStats[slot].attack_range;
            timeBank = 0;
            previousHealth = new float[Ids.Length];
            deathUntil = new float[Ids.Length];
            var audioHeroes = new string[Ids.Length];
            var visualColors = new string[Ids.Length];
            for (var i = 0; i < proxies.Length; i++)
            {
                var idx = Array.IndexOf(Ids, sim.PlayerAt(i).Hero.Spec.Id);
                if (Ids[idx] == humanId) playerIndex = i;
                int source = sourceSlots[idx];
                resultNames[i] = Label(heroStats[source].name_key);
                proxies[i] = Instantiate(avatars[source], transform);
                proxies[i].transform.localScale *= MatchArtScale(heroKits[source].id);
                legacy[i] = proxies[i].GetComponentInChildren<Animation>(true);
                ConfigureChannelAnimation(legacy[i],heroKits[source]);
                if(Ids[idx]==humanId)DressEpoch(proxies[i],source);
                CullOffscreenAnimation(proxies[i], legacy[i]);
                HeroChoreography.Attach(proxies[i], legacy[i], heroKits[source].id);
                performanceRigs[i]=proxies[i].GetComponent<HeroChoreography>();
                actorSkillClips[i] = OriginalSkillClips(heroKits[source].id);
                actorArtKits[i] = heroKits[source];
                audioHeroes[i] = heroKits[source].id;
                visualColors[i] = heroStats[source].color;
                if (legacy[i] == null) continue;
                legacy[i].Stop();
                foreach (AnimationState clip in legacy[i])
                    clip.wrapMode = clip.name == "idle" || clip.name == "run" ? WrapMode.Loop : WrapMode.Once;
            }
            localRig=proxies[playerIndex].GetComponent<HeroChoreography>();
            combatAudio?.Begin(sim, playerIndex, audioHeroes);
            environmentAudio?.Begin(map,sim);
            BeginSkillVisuals(visualColors);
            BeginChronicle(sourceSlots);
            if(sim.Expedition!=null)introducing=false;
            if(rangeMesh==null){rangeMesh=BuildRangeMesh();rangeTint=new MaterialPropertyBlock();}
            RenderActors();
            PresentHeroes();
            ApplyCameraFocus();
            StartCourseScene();
            RenderCreeps();
        }

        private static void AddObstacle(Obstacle value, List<MapMotion.Circle> circles,bool destructibleFallback=false) =>
            circles.Add(new MapMotion.Circle(new N2(value.pos[0], value.pos[1]), value.radius,
                value.rules??(destructibleFallback?new MapMotion.ObstacleRules{is_destructible=true}:null)));

        private CombatTarget selectedTarget,pressedTarget,gestureTarget,bufferedRecipient;
        private FightLayout Fight => BattleHud.Layout(academyLeft,minimap?.Expanded==true);
        private Rect AttackButton=>BattleHud.Bounds(Fight.Attack);
        private Rect FinishButton=>BattleHud.Bounds(Fight.LastHit);
        private Rect StructureButton=>BattleHud.Bounds(Fight.Building);
        private Vector2 attackOrigin;
        private bool attackSector;
        private ArenaPresentation.SoftFocus softAim;
        private CombatTarget ForestPick(MapSnapshot frame)
        {
            if(frame==null)return sim.NearbyForestTarget(playerIndex);
            if(frame.Role!=(int)ArenaRole.Jungle)return default;
            var location=Array.Find(frame.Entities,h=>h.Kind==MapEntityKind.Hero&&h.Id==frame.Seat).Position;
            float best=144;CombatTarget result=default;
            foreach(var e in frame.Entities)
            {
                if(e.Kind is not (MapEntityKind.Camp or MapEntityKind.Turtle or MapEntityKind.Lord)||e.Health<=0)continue;
                var pick=EntitySelection(e);
                float distance=N2.DistanceSquared(location,e.Position);
                if(!pick.Active||distance>=best)continue;
                best=distance;result=pick;
            }
            return result;
        }
        private void DragAttack(Vector2 screen,MapSnapshot projected=null)
        {
            if(!attackSector)return;
            var delta=screen-attackOrigin;
            if(delta.sqrMagnitude<24*Scale*24*Scale){pressedTarget=selectedTarget;return;}
            float side=academyLeft?-delta.x:delta.x;
            if(delta.y>Mathf.Abs(side)*.8f)
            {
                var forest=ForestPick(projected);
                if(forest.Active)
                {
                    pressedTarget=selectedTarget.Mode is AttackMode.Spirit or AttackMode.Guardian or AttackMode.Camp?selectedTarget:forest;
                    return;
                }
                // Do not fall through to a tower after the last visible monster disappears.
                if(pressedTarget.Mode is AttackMode.Spirit or AttackMode.Guardian or AttackMode.Camp)return;
            }
            var mode=delta.y< -Mathf.Abs(side)*.56f?AttackMode.HeroOnly:
                side<0?AttackMode.WaveOnly:AttackMode.Building;
            var match=mode==AttackMode.HeroOnly?AttackMode.Hero:mode==AttackMode.WaveOnly?AttackMode.Creep:AttackMode.Structure;
            bool explicitLock=selectedTarget.Mode==match&&
                (projected==null?sim.AttackPreview(playerIndex,selectedTarget,out _,out bool close)&&close:
                    ProjectedLock(projected,selectedTarget,out _,out bool near)&&near);
            pressedTarget=explicitLock?selectedTarget:new CombatTarget(mode);
        }
        private void DrawClassChoices(MapSnapshot frame)
        {
            if(!attackPointer.Active||!attackSector)return;
            var at=AttackButton.center;
            void Sector(Vector2 d,string key,AttackMode mode)
            {
                var safe=BattleHud.SafeArea;
                var point=at+d*(AttackButton.width*.85f);
                var r=new Rect(Mathf.Clamp(point.x-46*Scale,safe.x,safe.xMax-92*Scale),
                    Mathf.Clamp(point.y-13*Scale,safe.y,safe.yMax-26*Scale),92*Scale,26*Scale);
                BattleHud.Fill(r,new Color(.03f,.08f,.12f,.9f));
                bool empty=false;
                if(frame==null&&mode is AttackMode.HeroOnly or AttackMode.WaveOnly or AttackMode.Building)
                    empty=sim.AttackSuggestion(playerIndex,mode)<0;
                BattleHud.Text(r,(empty?"○ ":"")+Label(key),Mathf.RoundToInt(14*Scale),
                    empty?Color.gray:pressedTarget.Mode==mode?BattleHud.Amber:Color.white);
            }
            var forest=ForestPick(frame);
            if(forest.Active)Sector(Vector2.up,"FIELD_FOREST",forest.Mode);
            Sector(Vector2.down,"FIELD_HERO",AttackMode.HeroOnly);
            Sector(academyLeft?Vector2.right:Vector2.left,"FIELD_WAVE",AttackMode.WaveOnly);
            Sector(academyLeft?Vector2.left:Vector2.right,"FIELD_TOWER",AttackMode.Building);
        }
        private void ObserveReplayVision()=>minimap?.Observe(sim,lanes);
        private CombatTarget ResolveHeldTarget(CombatTarget requested,bool held)
        {
            if(!held||ReadOnlyView||!sim.PlayerAt(playerIndex).Alive||requested.Mode is not (AttackMode.Auto or AttackMode.HeroOnly))
            {softAim=default;return requested;}
            int next=sim.AttackSuggestion(playerIndex,AttackMode.HeroOnly),old=softAim.Current;
            bool available=old>=0&&sim.AttackPreview(playerIndex,new CombatTarget(AttackMode.Hero,old),out _,out bool reach)&&reach;
            int id=softAim.Select(sim.TickIndex,next,sim.VisiblePriority(playerIndex,next),
                available?sim.VisiblePriority(playerIndex,old):0,available);
            return id<0?requested:new CombatTarget(AttackMode.Hero,id);
        }
        private void ClearInvisibleLock()
        {
            if(pressedTarget.Mode==selectedTarget.Mode&&pressedTarget.Id==selectedTarget.Id)
            {attackPointer.Reset();attackPressed=false;pressedTarget=default;}
            selectedTarget=default;
        }
        private bool StartAttack(int finger,Vector2 screen)
        {
            var command=BattleHud.Hits(FinishButton,screen)?new CombatTarget(AttackMode.LastHit):
                BattleHud.Hits(StructureButton,screen)?new CombatTarget(AttackMode.Building):selectedTarget;
            if(!attackPointer.Begin(finger,BattleHud.Hits(AttackButton,screen)||
                BattleHud.Hits(FinishButton,screen)||BattleHud.Hits(StructureButton,screen)))return false;
            lockedSiege=default;
            if(projectedQa==null&&command.Mode==AttackMode.LastHit&&selectedTarget.Mode==AttackMode.Creep&&
                sim.ManualSiege(playerIndex,selectedTarget)!=OfflineSkirmish.SiegeHold.Canceled)
                command=lockedSiege=selectedTarget;
            attackOrigin=screen;softAim=default;
            attackSector=BattleHud.Controls?.noSectors!=true&&BattleHud.Hits(AttackButton,screen)&&!BattleHud.Hits(FinishButton,screen)&&!BattleHud.Hits(StructureButton,screen);
            pressedTarget=command;return true;
        }

        private string VeilLabel(int ticks)=>ticks switch
        {
            -1=>Label("DRILL_EXPIRED"), -2=>Label("DRILL_REVEAL_ATTACK"), -3=>Label("DRILL_REVEAL_SKILL"), 0=>"",
            _=>Label(ticks>=10000?"DRILL_REVEALED":"DRILL_STEALTH")+" "+
                ((ticks%10000)/(float)MatchMotion.TickRate).ToString("0.0")+" s"
        };

        // Hit-test only visible entity centres. Movement, skills, mini-map and
        // overlays have priority. Re-tapping the marked unit clears the lock.
        private bool SelectVisibleUnit(Vector2 screen,MapSnapshot frame=null)
        {
            if(SkillButtonAt(screen)!=0||BattleHud.Hits(AttackButton,screen)||
                BattleHud.Hits(FinishButton,screen)||BattleHud.Hits(StructureButton,screen))return false;
            float best=36*Scale;
            CombatTarget pick=default;
            void Consider(CombatTarget c,N2 p)
            {
                float d=Vector2.Distance(screen,AimScreen(p)-Vector2.up*(c.Mode==AttackMode.Hero?23:9)*Scale);
                if(d>=best)return;
                best=d;pick=c;
            }
            if(frame!=null)
            {
                foreach(var e in frame.Entities)
                    if(e.Team!=frame.Team&&e.Health>0&&EntitySelection(e) is {Active:true} c)
                        Consider(c,e.Position);
            }
            else
            {
                void Probe(CombatTarget c)
                {
                    if(sim.AttackPreview(playerIndex,c,out var at,out _))Consider(c,at);
                }
                for(int i=0;i<sim.PlayerCount;i++)Probe(new CombatTarget(AttackMode.Hero,i));
                Probe(new CombatTarget(AttackMode.Guardian));Probe(new CombatTarget(AttackMode.Spirit));
                if(sim.Neutrals!=null)
                    for(int i=0;i<sim.Neutrals.Monsters.Count;i++)Probe(new CombatTarget(AttackMode.Camp,i));
                if(sim.Lanes!=null)
                {
                    for(int i=0;i<sim.Lanes.Objectives.BuildingCount;i++)Probe(new CombatTarget(AttackMode.Structure,i));
                    foreach(var creep in sim.Lanes.Creeps)
                        if(creep.Team!=sim.LocalTeam&&creep.Health>0f&&sim.CanSeePoint(sim.LocalTeam,creep.Position,creep.BodyRadius))
                            Consider(new CombatTarget(AttackMode.Creep,creep.Id),creep.Position);
                }
            }
            if(!pick.Active)return false;
            if(attackPointer.Active)
            {
                if(pressedTarget.Mode is AttackMode.LastHit or AttackMode.Building or AttackMode.WaveOnly ||
                    (pressedTarget.Mode==AttackMode.HeroOnly&&pick.Mode!=AttackMode.Hero)||lockedSiege.Active)return false;
            }
            selectedTarget=pick.Mode==selectedTarget.Mode&&pick.Id==selectedTarget.Id?default:pick;
            softAim=default;
            if(attackPointer.Active)pressedTarget=selectedTarget;
            return true;
        }
        private static CombatTarget EntitySelection(MapEntityView e)=>e.Kind switch
        {
            MapEntityKind.Hero=>new CombatTarget(AttackMode.Hero,e.Id),
            MapEntityKind.Minion=>new CombatTarget(AttackMode.Creep,e.Id),
            MapEntityKind.Building when (e.Flags&2)==0=>new CombatTarget(AttackMode.Structure,e.Id),
            MapEntityKind.Camp when e.Flags!=(int)NeutralObjectives.CampPhase.Return=>new CombatTarget(AttackMode.Camp,e.Id),
            MapEntityKind.Turtle=>new CombatTarget(AttackMode.Spirit),
            MapEntityKind.Lord=>new CombatTarget(AttackMode.Guardian),
            _=>default
        };
        private bool ProjectedLock(MapSnapshot frame,CombatTarget choice,out N2 point,out bool inReach)
        {
            point=default;inReach=false;
            if(choice.Mode==AttackMode.LastHit)choice=new CombatTarget(AttackMode.Creep,frame.LastHitAlias);
            if(choice.Mode==AttackMode.Building)choice=new CombatTarget(AttackMode.Structure,frame.BuildingId);
            if(!choice.Valid)return false;
            N2 origin=default;
            foreach(var e in frame.Entities)if(e.Kind==MapEntityKind.Hero&&e.Id==frame.Seat)origin=e.Position;
            foreach(var e in frame.Entities)
            {
                if(e.Team==frame.Team||e.Health<=0)continue;
                var c=EntitySelection(e);
                if(c.Mode!=choice.Mode||c.Id!=choice.Id)continue;
                point=e.Position;inReach=N2.Distance(origin,point)-e.Radius<=frame.AttackReach;
                return true;
            }
            return false;
        }
        private void DrawTargetActions(MapSnapshot frame=null)
        {
            DrawClassChoices(frame);
            var choice=attackPointer.Active?pressedTarget:selectedTarget;
            if(frame==null&&choice.Mode is (AttackMode.Auto or AttackMode.HeroOnly)&&softAim.Current>=0&&!ReadOnlyView&&sim.CanSeeHero(sim.LocalTeam,softAim.Current))
                choice=new CombatTarget(AttackMode.Hero,softAim.Current);
            if(frame==null&&practice!=null&&!ReadOnlyView&&Event.current.type==EventType.Repaint&&
                sim.LastHitHint(playerIndex,out var mark))
            {
                var location=AimScreen(mark);
                // A short notched bar stays distinct from the selected target ring.
                BattleHud.Fill(new Rect(location.x-11*Scale,location.y-23*Scale,22*Scale,6*Scale),Color.black);
                BattleHud.Fill(new Rect(location.x-10*Scale,location.y-22*Scale,20*Scale,4*Scale),BattleHud.Amber);
                BattleHud.Fill(new Rect(location.x-2*Scale,location.y-18*Scale,4*Scale,5*Scale),BattleHud.Amber);
            }
            bool finish=choice.Mode==AttackMode.LastHit,structure=choice.Mode==AttackMode.Building;
            var actionBase=GUI.color;
            GUI.color=BattleHud.ControlTint(actionBase,1);
            DrawAttackMode(FinishButton,finish,false);
            GUI.color=BattleHud.ControlTint(actionBase,2);
            DrawAttackMode(StructureButton,structure,true);
            GUI.color=actionBase;
            if(!choice.Active||Event.current.type!=EventType.Repaint)return;
            N2 point;bool ready;
            bool exists=frame==null?sim.AttackPreview(playerIndex,choice,out point,out ready):
                ProjectedLock(frame,choice,out point,out ready);
            if(exists)
            {
                var p=AimScreen(point);
                BattleHud.Text(BattleHud.Centered(p,64*Scale),"◎",Mathf.RoundToInt(48*Scale),
                    ready?BattleHud.Amber:Color.gray);
            }
            else if(finish||structure)
                BattleHud.Text(BattleHud.Centered((finish?FinishButton:StructureButton).center,48*Scale),"×",Mathf.RoundToInt(36*Scale),Red);
        }

        private Rect BoltButton=>BattleHud.Bounds(Fight.First);
        private Rect ChainButton=>BattleHud.Bounds(Fight.Second);
        private Rect FieldButton=>BattleHud.Bounds(Fight.Ultimate);
        private AimViewport AimBounds
        {
            get
            {
                var safe=BattleHud.SafeArea;
                var map=BattleMinimap.Bounds(Scale,minimap.Expanded);
                return new AimViewport(new N2(Screen.width,Screen.height),new N2(safe.x,safe.y),
                    new N2(safe.width,safe.height),new N2(map.xMax,map.yMax),academyLeft,2.1f*HeroArtScale,
                    Fight.MapTool(0).Right);
            }
        }
        private Rect CancelAimButton=>BattleHud.Bounds(Fight.Cancel);
        private int SkillButtonAt(Vector2 point) => BattleHud.Hits(BoltButton,point)?1:
            BattleHud.Hits(ChainButton,point)?2:BattleHud.Hits(FieldButton,point)?3:0;
        private Rect BlessingButton(int route)=>BattleHud.Bounds(Fight.Route(route,blessingRouteCount));
        private int RouteAt(Vector2 point)
        {
            for (int i = 0; i < blessingRouteCount; i++)
                if (BlessingButton(i).Contains(point)) return i;
            return -1;
        }
        private Rect RecallButton=>BattleHud.Bounds(Fight.Recall(projectedQa!=null||HasBattleAction));
        private Rect RetributionButton=>BattleHud.Bounds(Fight.Retribution);
        private bool HasBattleAction=>sim!=null&&sim.BattleSpell(playerIndex)>=0;
        private float Scale => BattleHud.Scale;
        private Vector2 stickDirection;
        private bool attackHeld;

        // A shop pause is independent of the pause menu and application focus.
        // OnGUI can close the panel before another Update, so synchronize on both edges.
        private void SyncShopPause()
        {
            ResetCombatTouch();
            timeBank=0;
            qaSkipReportFrame=true;
            ResetQaFrameWindow();
            mobileGovernor?.ResetWindow();
            bool paused=economyOverlay.IsOpen||matchPaused||qaApplicationPaused||!qaApplicationFocused;
            if(paused)StopAccents();
            combatAudio?.SetPlaybackPaused(paused);
            environmentAudio?.SetPaused(paused);
        }

        private void Update()
        {
            ObserveTouches(qaApplicationFocused&&!qaApplicationPaused&&!matchPaused&&
                (projectedQa!=null||sim!=null&&!sim.Ended&&!spectatorMode&&replayPlayback==null));
            if(pendingMastery.Journal!=null&&Time.realtimeSinceStartup>=retryMasteryAt)RetryJournal();
            RestoreEye();
            if(UpdateEpochWindow())return;
            if(UpdateCourseScene())return;
            if(UpdateIntroduction())return;
            ApplyArtRequest();
            if(changeRenderLimit)ChangeRenderLimitWhenIdle();
            if(projectedQa!=null)
            {
                if(qaApplicationPaused||!qaApplicationFocused)
                {projectedAwaitRelease=true;ResetCombatTouch();return;}
                UpdateProjectedQa();return;
            }
            if(sim!=null && UpdateDirector())return;
            if(!matchPaused && sim!=null && !sim.Ended && economyOverlay.IsOpen)
            {
                if(Input.GetKeyDown(KeyCode.Escape) && economyOverlay.BackIfOpen()){SyncShopPause();return;}
                if(sim.Expedition?.Defence!=true)return;
            }
            if(!matchPaused && sim!=null && Input.GetKeyDown(KeyCode.Escape) && economyOverlay.CancelQuick())return;
            if(PracticePaused())return;
            if (academy != null) { UpdateAcademy(); return; }
            if (sim == null)
            {
                if (Input.GetKeyDown(KeyCode.Escape) && planOpen) BackFromPreparation();
                else if (Input.GetKeyDown(KeyCode.Escape) && historyOpen) { historyOpen=false; lobbyModes=true; }
                else if (Input.GetKeyDown(KeyCode.Escape) && positionsOpen) { positionsOpen=false; lobbyModes=true; }
                else if (Input.GetKeyDown(KeyCode.Escape) && lobbyAttributesOpen) lobbyAttributesOpen=false;
                else if (Input.GetKeyDown(KeyCode.Escape) && lobbySkillOpen) lobbySkillOpen=false;
                else if (Input.GetKeyDown(KeyCode.Escape) && (lobbyModes||lobbyDiagnostics)) BackHomePanel();
                else if (lobbyPicking && Input.GetKeyDown(KeyCode.Escape)) ReturnToLobby();
                else UpdateLobbyOrbit();
                return;
            }
            if (sim.Ended)
            {
                SaveDeviceMatchEnd();SaveCompletedTape();
                if(ContinueStressAfterMatch())return;
                if(!qaStressScene&&Input.GetKeyDown(KeyCode.Escape))
                {
                    if(championPanel){CloseChampion();return;}
                    if(resultTeams&&!ReadOnlyView)resultTeams=false;
                    else LeaveArena();
                    return;
                }
                RenderCreeps();return;
            }
            if(HandleMatchNavigation())return;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if(Input.GetKeyDown(KeyCode.F7))visionDebug=!visionDebug;
#endif
            SampleQaFrame();
            if(qaStressScene&&qaStress?.Completed==true){StopStressAndReturn();return;}
            if(qaStressScene&&qaStress?.BeginComparison()==true){ContinueStressAfterMatch();return;}
            if(!playbackPaused&&!qaApplicationPaused&&qaApplicationFocused)ApplyMobileQualityFallback();
            bool muted=qaApplicationPaused||!qaApplicationFocused||economyOverlay.IsOpen;
            bool playing=!muted&&!ReadOnlyView&&sim.PlayerAt(playerIndex).Alive;
            bool keyboardAttack=fallenView.Attack(sim.PlayerAt(playerIndex).Alive,Input.GetKey(KeyCode.Space));
            if(sim.Watch!=null&&!ReadOnlyView)ReadWatchInput(playing);
            var mapBounds = BattleMinimap.Bounds(Scale,minimap.Expanded);
            var blessing = sim.Guardian.Reward(sim.LocalTeam);
            uint blessingDeadline = !ReadOnlyView&&blessing.Selecting ? blessing.Deadline : 0;
            bool blessingPointerSeen = false;
            var mapPointerSeen = false;
            var dir=Vector2.zero;
            bool attack=false;
            if(playing)
            {
                dir=new Vector2((Input.GetKey(KeyCode.D)?1f:0f)-(Input.GetKey(KeyCode.A)?1f:0f),
                    (Input.GetKey(KeyCode.W)?1f:0f)-(Input.GetKey(KeyCode.S)?1f:0f));
                attack=keyboardAttack;
                if(keyboardAttack&&Input.GetKeyDown(KeyCode.Space)){attackPressed=true;pressedTarget=selectedTarget;}
                recallPressed|=Input.GetKeyDown(KeyCode.B);
                if(HasBattleAction)battleSpellPressed|=Input.GetKeyDown(KeyCode.T);
                regenPressed|=Input.GetKeyDown(KeyCode.G);
                cloakPressed|=Input.GetKeyDown(KeyCode.V);
                if(Input.GetKeyDown(KeyCode.Q))QueueSkill(1,null);
                if(Input.GetKeyDown(KeyCode.E))QueueSkill(2,null);
                if(Input.GetKeyDown(KeyCode.R))QueueSkill(3,null);
            }
            if (!playing && (stick>=0||aimingFinger>=0||attackPointer.Active||skillBuffer.Slot!=0||
                selectedTarget.Active||attackPressed||battleSpellPressed||regenPressed||cloakPressed||recallPressed)) ResetCombatTouch();
            if(!ReadOnlyView&&selectedTarget.Active&&!sim.AttackPreview(playerIndex,selectedTarget,out _,out _))
                ClearInvisibleLock();
            var attackSeen=false;
            var stickSeen = false;
            var aimSeen = false;
            int releasedRoll=0;
            bool freeSeen=false;
            TrackRallyPress(muted);
            int contactCount=muted?0:CollectTouches(aimingFinger);
            for (var i=0;i<contactCount;i++)
            {
                var touch=orderedTouches[i];
                if(sim.Watch!=null&&touch.fingerId==watchPointer)continue;
                var screen = new Vector2(touch.position.x, Screen.height - touch.position.y);
                if(HandlePerformanceMark(touch,screen))continue;
                if(touch.phase==TouchPhase.Began)
                {
                    if(!BattleHud.SafeArea.Contains(screen))continue;
                    if(DirectorBlocks(screen))continue;
                    if(FallenControlsContain(screen)||ScoutControlsContain(screen))continue;
                    if(!ReadOnlyView && (practice!=null?PracticeButton.Contains(screen):Fight.Pause.Contains(screen.x,screen.y)))continue;
                    if(Fight.Score.Contains(screen.x,screen.y)||Fight.Objective.Contains(screen.x,screen.y))continue;
                    if(aimingFinger>=0 && Fight.CancelAt(screen.x,screen.y))
                    {
                        BeginLatency(2,i);sim.PracticeCancel();skillBuffer.Cancel();bufferedRecipient=default;
                        aimingFinger=-1;
                        aimSeen=true;
                        continue;
                    }
                }
                if(TrackExecute(touch.fingerId,screen,touch.phase==TouchPhase.Ended,touch.phase==TouchPhase.Canceled))continue;
                if (attackPointer.Owns(touch.fingerId))
                {
                    if (touch.phase==TouchPhase.Ended || touch.phase==TouchPhase.Canceled)
                    {
                        attackPointer.End(touch.fingerId);
                        if (touch.phase==TouchPhase.Canceled) attackPressed=false;
                    }
                    else {DragAttack(screen);attackSeen=attack=true;}
                    continue;
                }
                if (minimap.Owns(touch.fingerId))
                {
                    mapPointerSeen = true;
                    if (touch.phase == TouchPhase.Ended || touch.phase == TouchPhase.Canceled)
                        CompleteMapGesture(touch.fingerId, screen, mapBounds, blessingDeadline, touch.phase == TouchPhase.Canceled);
                    else if (touch.phase == TouchPhase.Moved)
                        minimap.Move(touch.fingerId, screen, mapBounds, Scale);
                    continue;
                }
                if(minimap.OwnsFree(touch.fingerId))
                {
                    freeSeen=true;
                    if(touch.phase==TouchPhase.Ended||touch.phase==TouchPhase.Canceled)
                        minimap.EndFreeLook(touch.fingerId);
                    else if(touch.phase==TouchPhase.Moved)
                        minimap.MoveFreeLook(touch.fingerId,CameraPanDelta(touch.position-touch.deltaPosition,touch.position));
                    continue;
                }
                if (touch.fingerId == aimingFinger)
                {
                    aimSeen = true;
                    aimTouch = touch.position;
                    if (touch.phase == TouchPhase.Ended || touch.phase == TouchPhase.Canceled)
                    {
                        if (touch.phase == TouchPhase.Ended && !Fight.CancelAt(screen.x,screen.y))
                        {
                            var aim = AimVector();
                            if(sim.CanRepeatLab(aimingSkill))QueueSkill(aimingSkill,null);
                            else if(aimingSkill==3&&sim.Training?.Battle?.Experiment==OfflineSkirmish.KitExperiment.LAD_ECHO&&
                                    Time.unscaledTime-aimStarted>=.36f)QueueSkill(3,N2.UnitX);
                            else if (sim.SkillNeedsDirection(aimingSkill) && aim.LengthSquared() > 0f)
                            {
                                var rolled=localKit?.skills[aimingSkill-1];
                                if(rolled!=null&&rolled.kind=="dash"&&rolled.damage<=0f)BeginLatency(1,i);
                                QueueSkill(aimingSkill, aim);
                            }
                            else if (sim.TryTapAim(aimingSkill, out var tap, gestureTarget))
                            {
                                var skill = localKit.skills[aimingSkill - 1];
                                bool keepAim=skill.kind=="aoe"&&skill.place_frac>0f&&!gestureTarget.Active ||
                                    skill.kind=="dash"&&tap.LengthSquared()>.000001f;
                                if(skill.kind=="dash"&&skill.damage<=0f){BeginLatency(1,i);releasedRoll=aimingSkill;}
                                else QueueSkill(aimingSkill,keepAim ? tap : (N2?)null);
                            }
                            else ExplainSkill(aimingSkill,false);
                        }
                        else {BeginLatency(2,i);sim.PracticeCancel();}
                        aimingFinger = -1;
                    }
                    continue;
                }
                if (blessingTap.Pointer == touch.fingerId)
                {
                    blessingPointerSeen = true;
                    if (touch.phase == TouchPhase.Ended || touch.phase == TouchPhase.Canceled)
                    {
                        int route = blessingTap.End(touch.fingerId, RouteAt(screen), blessingDeadline, touch.phase == TouchPhase.Canceled);
                        if (route >= 0) QueueBlessing(route, blessingDeadline);
                    }
                    continue;
                }
                if (!ReadOnlyView && stick != touch.fingerId && economyOverlay.BlocksPoint(screen, Scale, sim, playerIndex)) continue;
                if(touch.phase==TouchPhase.Began && stick!=touch.fingerId && HandleMapUtility(screen,touch.fingerId))
                {
                    mapBounds=BattleMinimap.Bounds(Scale,minimap.Expanded);
                    continue;
                }
                if (touch.phase == TouchPhase.Began && mapBounds.Contains(screen) && stick != touch.fingerId)
                {
                    mapPointerSeen |= minimap.Begin(touch.fingerId, screen, mapBounds, blessingDeadline);
                    continue;
                }
                if(playing&&stick!=touch.fingerId&&touch.phase==TouchPhase.Began&&(StartExecute(touch.fingerId,screen)||PlanUtility(screen)))continue;
                if (blessingDeadline != 0 && stick != touch.fingerId && touch.phase == TouchPhase.Began &&
                    blessingTap.Begin(touch.fingerId, RouteAt(screen), blessingDeadline))
                {
                    blessingPointerSeen = true;
                    continue;
                }
                if (touch.phase == TouchPhase.Ended || touch.phase == TouchPhase.Canceled)
                {
                    if(stick==touch.fingerId){stick=-1;stickDirection=Vector2.zero;}
                    continue;
                }
                if (touch.phase==TouchPhase.Began && blessingDeadline!=0 && RouteAt(screen)>=0)continue;
                bool onStick=Fight.Move.Contains(screen.x,screen.y);
                if(!ReadOnlyView&&!playing&&touch.phase==TouchPhase.Began&&!sim.PlayerAt(playerIndex).Alive)
                    ExplainSkill(SkillButtonAt(screen));
                if(playing&&touch.phase==TouchPhase.Began&&!onStick&&aimingFinger<0&&SelectVisibleUnit(screen))continue;
                if(touch.phase==TouchPhase.Began && stick!=touch.fingerId && FreeLookRegion(screen) &&
                    minimap.BeginFreeLook(touch.fingerId,sim.PlayerAt(playerIndex).Hero.Position))
                {
                    freeSeen=true;
                    continue;
                }
                if(!playing)continue;
                if (stick < 0 && touch.phase == TouchPhase.Began && onStick)
                {
                    thumbEngaged=false;touchOrigin = touch.position;
                    stick = touch.fingerId;
                }
                if (stick == touch.fingerId)
                {
                    stickSeen = true;
                    bool beforeThumb=thumbEngaged;
                    dir = stickDirection = BattleHud.StickInput(touch.position - touchOrigin,ref thumbEngaged);
                    if(!beforeThumb&&thumbEngaged)BeginLatency(0,i);
                }
                else
                {
                    if (touch.phase==TouchPhase.Began && sim.PlayerAt(playerIndex).Alive &&
                        StartAttack(touch.fingerId,screen))
                    {
                        attackSeen=attack=attackPressed=true;
                        continue;
                    }
                    if (aimingFinger>=0 || aimSeen || touch.phase!=TouchPhase.Began) continue;
                    var slot = SkillButtonAt(screen);
                    if (ExplainSkill(slot))continue;
                    aimSeen = true;
                    skillBuffer.Cancel();
                    aimingFinger = touch.fingerId;
                    aimingSkill = slot;
                    gestureTarget=selectedTarget;
                    aimStarted=Time.unscaledTime;
                    aimHintText=null;
                    aimOrigin = aimTouch = touch.position;
                }
            }
            if(releasedRoll!=0)
            {
                var heading=Vector2.ClampMagnitude(dir,1f);
                QueueSkill(releasedRoll,new N2(heading.x,heading.y));
            }
            if(minimap.FreePointer is int abandonedFree && abandonedFree!=BattleMinimap.FreeMouse && !freeSeen)
                minimap.EndFreeLook(abandonedFree);
            if (!blessingPointerSeen) blessingTap.Cancel();
            if (minimap.Pointer is int abandoned && abandoned != BattleMinimap.Mouse && !mapPointerSeen)
                CompleteMapGesture(abandoned, Vector2.zero, mapBounds, blessingDeadline, true);

            if (!muted && !Application.isMobilePlatform && Input.touchCount == 0)
            {
                var cursor = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
                bool handledUtility=Input.GetMouseButtonDown(0)&&(FallenControlsContain(cursor)||ScoutControlsContain(cursor)||
                    (ReadOnlyView||!economyOverlay.BlocksPoint(cursor,Scale,sim,playerIndex))&&HandleMapUtility(cursor));
                if(playing&&Input.GetMouseButtonDown(0)&&!handledUtility&&!economyOverlay.BlocksPoint(cursor,Scale,sim,playerIndex))handledUtility=StartExecute(BattleMinimap.Mouse,cursor)||PlanUtility(cursor);
                if(handledUtility)mapBounds=BattleMinimap.Bounds(Scale,minimap.Expanded);
                if(Input.GetKeyDown(KeyCode.F))minimap.FollowHero();
                var raw=(Vector2)Input.mousePosition;
                if(Input.GetMouseButtonDown(1) && FreeLookRegion(cursor) &&
                   (ReadOnlyView||!economyOverlay.BlocksPoint(cursor,Scale,sim,playerIndex)) &&
                   minimap.BeginFreeLook(BattleMinimap.FreeMouse,sim.PlayerAt(playerIndex).Hero.Position))
                    desktopPanAt=raw;
                else if(minimap.OwnsFree(BattleMinimap.FreeMouse))
                {
                    if(Input.GetMouseButton(1))
                    {
                        minimap.MoveFreeLook(BattleMinimap.FreeMouse,CameraPanDelta(desktopPanAt,raw));
                        desktopPanAt=raw;
                    }
                    else minimap.EndFreeLook(BattleMinimap.FreeMouse);
                }
                const int mouse = BattleMinimap.Mouse;
                if(executeFinger==mouse)TrackExecute(mouse,cursor,Input.GetMouseButtonUp(0),false);
                if (!handledUtility && Input.GetMouseButtonDown(0) && mapBounds.Contains(cursor) &&
                    (ReadOnlyView||!economyOverlay.BlocksPoint(cursor, Scale, sim, playerIndex)))
                    minimap.Begin(mouse, cursor, mapBounds, blessingDeadline);
                else if (minimap.Owns(mouse))
                {
                    if (Input.GetMouseButtonUp(0)) CompleteMapGesture(mouse, cursor, mapBounds, blessingDeadline, false);
                    else if (Input.GetMouseButton(0)) minimap.Move(mouse, cursor, mapBounds, Scale);
                    else CompleteMapGesture(mouse, cursor, mapBounds, blessingDeadline, true);
                }
            }
            if(fallenView.FirstAction(playing,dir.sqrMagnitude>.000001f||attack||attackPressed||aimingFinger>=0||
                skillBuffer.Slot!=0||battleSpellPressed||regenPressed||cloakPressed||recallPressed||selectedTarget.Active))
                minimap.FollowHero();
            else if (dir.sqrMagnitude > .000001f) minimap.FollowOnMovement();
            if (!stickSeen) stick = -1;
            if (!attackSeen) attackPointer.Reset();
            attackHeld = attack;
            if (!aimSeen && aimingFinger>=0)
            {
                sim.PracticeCancel();
                aimingFinger=-1;
            }

            const double step = 1.0 / MatchMotion.TickRate;
            timeBank=(replayPlayback?.Seeking!=null||DirectorStep())&&!qaApplicationPaused&&qaApplicationFocused?step:
                playbackPaused?0:Math.Min(.25,timeBank+Time.unscaledDeltaTime*(ReadOnlyView?playbackSpeed:1f));
            var oldTick = sim.TickIndex;
            long simulationStart = System.Diagnostics.Stopwatch.GetTimestamp();
            while (timeBank >= step && !sim.Ended && replayPlayback?.Diverged!=true)
            {
                if (!ReadOnlyView && queuedBlessingRoute.HasValue)
                {
                    if (sim.Guardian.Reward(sim.LocalTeam).Deadline == queuedBlessingDeadline)
                        sim.ChooseBlessingRoute(queuedBlessingRoute.Value);
                    queuedBlessingRoute = null;
                }
                if(replayPlayback!=null)
                {
                    if(replayPlayback.Seeking.HasValue)
                    {
                        // Pause remains latched throughout the seek. Present
                        // the last verified state without replaying bursts of audio.
                        replayPlayback.AdvanceSeek();
                        SkipAccents();
                        minimap?.Observe(sim,lanes);
                        ResumeHighlight();
                        FinishDirectorSeek();
                        timeBank=0;
                        break;
                    }
                    if(directorAims)directorOrigin=sim.PlayerAt(playerIndex).Hero.Position;
                    if(!replayPlayback.Step())break;
                }
                else if(ReadOnlyView)sim.Advance(N2.Zero,false);
                else
                {
                    if(sim.Training?.Scout!=null)battleSpellPressed=regenPressed=cloakPressed=recallPressed=false;
                    if(battleSpellPressed&&HasBattleAction&&!CommitBattleSpell())
                        UtilityFeedback(sim.SpellBlock(playerIndex));
                    if(regenPressed&&!sim.TryRegenerate(playerIndex))UtilityFeedback(sim.RegenBlock(playerIndex));
                    if(cloakPressed&&!sim.TryGroupVeil(playerIndex))UtilityFeedback(sim.VeilBlock(playerIndex));
                    int slot=skillBuffer.Slot;
                    N2? point=null;
                    if (slot>0)
                    {
                        var status=sim.VisualStatus(playerIndex);
                        bool cancel=recallPressed || !sim.PlayerAt(playerIndex).Alive ||
                            (status & (OfflineSkirmish.KitVisualStatus.Stun | OfflineSkirmish.KitVisualStatus.Taunt))!=0;
                        slot=skillBuffer.Poll(sim.TickIndex,Time.unscaledTimeAsDouble,sim.SkillCooldown(slot),
                            sim.HeroCastLocked(playerIndex),cancel,out point);
                    }
                    if(labRepeatButton!=0)
                    {
                        slot=labRepeatButton;labRepeatButton=0;
                        point=null;bufferedRecipient=default;
                    }
                    bool fire=HeldSiegeInput(attack||attackPressed,slot);
                    var heldTarget=ResolveHeldTarget(attackPointer.Active||attackPressed?pressedTarget:selectedTarget,fire);
                    sim.Advance(new N2(dir.x,dir.y),fire,
                        extraSkill:slot,extraAim:point,requestRecall:recallPressed,
                        target:heldTarget,
                        skillTarget:slot!=0?bufferedRecipient:default,attackPressed:attackPressed);
                }
                TickLatency();
                TrackEpochProgress();
                combatAudio?.ReadConfirmedTick();
                environmentAudio?.ConfirmedTick(sim,CameraSubjectIndex);
                ReadSkillVisualTick();
                minimap?.Observe(sim,lanes);
                ReadChronicle();
                SoundTick();
                if(StopDirectorClock()){timeBank=0;break;}
                recallPressed=false;battleSpellPressed=regenPressed=cloakPressed=false;
                attackPressed = false;
                timeBank -= step;
            }

            if(economyOverlay.IsOpen&&sim.Expedition is {Defence:true,InBreak:false}&&economyOverlay.CloseIfOpen())SyncShopPause();
            if(sim.Ended)SaveDeviceMatchEnd();
            SaveCompletedTape();
            long simulationEnd = System.Diagnostics.Stopwatch.GetTimestamp();
            qaSimulationMs += QaMilliseconds(simulationEnd - simulationStart);
            if (sim.TickIndex != oldTick)
            {
                RenderActors(oldTick);
                // Prepare only the allied opening wave. No enemy entity, id
                // or hidden position is consulted by the warm-up.
                var allies=creepPool[sim.LocalTeam];
                if(!sim.Ended&&waveWarmup.ShouldPrepare(sim.TickIndex,warmupUntil,allies.Count,
                    firstWaveCount,Time.unscaledDeltaTime))allies.Push(NewCreepActor(sim.LocalTeam,false));
            }
            PresentHeroes();
            PresentPersonalGhost();
            ApplyCameraFocus();
            PresentColossus();
            if(sim.TickIndex!=oldTick||sim.Ended)RenderCreeps();
            else if(mobileGovernor!=null&&((battleCamera.transform.position-lastCreepCamera).sqrMagnitude>1f
                ||!Mathf.Approximately(lastCreepAspect,battleCamera.aspect)))
                RenderCreeps(cameraOnly:true); // paused replay, minimap pan or camera jump between ticks
            qaPresentationMs += QaMilliseconds(System.Diagnostics.Stopwatch.GetTimestamp() - simulationEnd);
        }

        private void SaveCompletedTape()
        {
            if(sim.Expedition!=null){SaveCourseResult();return;}
            if(secondChanceActive)return;
            if(sim.Ended && !ReadOnlyView)RecordEpochMatch();
            RecordPosition();
            if(recording!=null&&recording.Complete)
            {
                lastReplay=recording;recording=null;
                if(lastReplay.BotMatch)failedObservation=null;
                else if(!storyMatch)failedRecording=null;
                replayUnavailable=false;
                // A story replay belongs to this result only, never to the 5×5 history.
                if(storyMatch)return;
                string path=ReplayPath(lastReplay.BotMatch),temp=path+".tmp";
                try
                {
                    using(var output=System.IO.File.Create(temp))
                    {
                        lastReplay.Save(output);
                        output.Flush(true);
                    }
                    // If replacing fails, retain the previous valid on-disk tape.
                    if(System.IO.File.Exists(path))System.IO.File.Replace(temp,path,null);
                    else System.IO.File.Move(temp,path);
                    if(!lastReplay.BotMatch && positionRecorded)
                    {
                        PlayerPrefs.SetString(HistoryReplayKey,lastReplay.FinalDigest);
                        PlayerPrefs.Save();
                    }
                }
                catch(Exception e)
                {
                    Debug.LogWarning("Local replay save failed: "+e.GetType().Name);
                    try{System.IO.File.Delete(temp);}catch(System.IO.IOException){}catch(UnauthorizedAccessException){}
                }
            }
        }

        private void OpenLastReplay()
        {
            if(flowLeaving||!CompatibleReplay(lastReplay))return;
            pendingReplay=lastReplay;
            LeaveArena();
        }

        private readonly MobileFrameRatePolicy.DisplayPace displayPace=new MobileFrameRatePolicy.DisplayPace();
        private float nextDisplayRead;
        private int displayBudget;

        private void ApplyMobileQualityFallback()
        {
            if(mobileGovernor==null)return;
            UpdatePower();
            // The refresh rate can change without a scene reload. Avoid
            // asking Android for display information on every frame.
            if(Time.realtimeSinceStartup>=nextDisplayRead || displayBudget==0)
            {
                nextDisplayRead=Time.realtimeSinceStartup+.5f;
                displayBudget=displayPace.Sample(DisplayRefresh,Application.targetFrameRate);
                if(qaStressScene)qaStress?.DisplayBudget(displayBudget);
            }
            bool handsFree=Input.touchCount==0&&!Input.GetMouseButton(0);
            bool resize=mobileGovernor.RespondToPressure(thermalState,memoryWarning,handsFree);
            if(memoryWarning)TrimInactiveActors();
            if(!resize)resize=mobileGovernor.Observe(Time.unscaledDeltaTime,handsFree,displayBudget);
            if(!mobileSurfaceReduced&&mobileGovernor.ReducedSurface)
            {
                // Preserve contact and skill silhouettes. Drop animated water,
                // canopy light and decorative particles before shrinking the view.
                mobileSurfaceReduced=true;Shader.EnableKeyword(LowTerrainKeyword);
                ApplyArtSettings(true);
                QualitySettings.shadows=ShadowQuality.HardOnly;
                QualitySettings.shadowResolution=ShadowResolution.Low;
                QualitySettings.shadowDistance=ArenaArtPolicy.ShadowRange(0);
                ResetQaFrameWindow();
                Debug.Log("RUBEZH_QA_ADAPT surface=low shadows=low (pointer geometry unchanged)");
            }
            if(!resize)return;
            var resolution = MobileRenderBudget.CappedResolution(mobileNativeWidth, mobileNativeHeight, mobileGovernor.Cap);
            if (resolution.Width != Screen.width || resolution.Height != Screen.height)
                Screen.SetResolution(resolution.Width, resolution.Height, true);
            QualitySettings.shadowResolution = ShadowResolution.Low;
            QualitySettings.shadowDistance = mobileGovernor.Level == 1 ? 26f : 24f;
            // Do not display stale pre-switch averages as post-switch FPS.
            ResetQaFrameWindow();
            Debug.Log($"RUBEZH_QA_ADAPT sustained-low-fps tier={mobileGovernor.Level} requested={resolution.Width}x{resolution.Height} shadows=low distance={QualitySettings.shadowDistance}");
        }

        private void CompleteMapGesture(int pointer, Vector2 screen, Rect bounds, uint deadline, bool canceled)
        {
            bool tap=!canceled&&!ReadOnlyView&&deadline==0&&minimap.ShortTap(screen,Scale);
            int route = minimap.End(pointer, screen, bounds, Scale, deadline, canceled);
            if (route >= 0 && !ReadOnlyView) QueueBlessing(route, deadline);
            var signal=minimap.ConsumeSignal();
            if(tap&&!signal.HasValue&&minimap.Focus.HasValue)SelectCampStop(minimap.Focus.Value);
            if(signal.HasValue&&!ReadOnlyView)
            {
                var (kind,point)=signal.Value;
                bool sent=placingRally!=RallyAction.None?sim.TryLocalRally(placingRally,point):
                    sim.TrySendTacticalSignal(playerIndex,kind,point);
                placingRally=RallyAction.None;
                mapNotice=sent?Label("HUD_SIGNAL_SENT").Replace("{0}",SignalName(kind)):Label("HUD_SIGNAL_WAIT");
                mapNoticeUntil=sim.TickIndex+MatchMotion.TickRate;
            }
        }

        private void QueueBlessing(int route, uint deadline)
        {
            if (deadline == 0 || ReadOnlyView || queuedBlessingRoute.HasValue) return;
            queuedBlessingRoute = route;
            queuedBlessingDeadline = deadline;
        }

        private void ResetCombatTouch()
        {
            ReleaseWatch();
            ResetRallyGesture();ResetTeamHolds();
            economyOverlay.CancelQuick();
            blessingTap.Cancel();
            queuedBlessingRoute=null;
            minimap?.CancelInput();
            projectedStick=projectedAimPointer=-1;
            projectedDirection=Vector2.zero;
            projectedQa?.CancelMotion();
            attackPointer.Reset();
            skillBuffer.Cancel();
            attackPressed=attackHeld=recallPressed=battleSpellPressed=regenPressed=cloakPressed=false;
            selectedTarget=pressedTarget=gestureTarget=bufferedRecipient=default;
            Array.Clear(gestureStart,0,3);
            if(timingInMatch)touchTiming.Cancel();
            thumbEngaged=false;softAim=default;attackSector=false;
            stick=aimingFinger=-1;labRepeatButton=0;
            stickDirection=Vector2.zero;
        }

        private bool thumbEngaged;
        private Touch[] orderedTouches=new Touch[10];
        private int CollectTouches(int aiming)
        {
            int count=Input.touchCount;
            if(orderedTouches.Length<count)Array.Resize(ref orderedTouches,count);
            int Order(Touch t)
            {
                if(t.phase==TouchPhase.Canceled)return 0;
                if(t.phase==TouchPhase.Began&&aiming>=0&&Fight.CancelAt(t.position.x,Screen.height-t.position.y))return 1;
                return t.phase==TouchPhase.Ended?2:t.phase==TouchPhase.Began?4:3;
            }
            // Use one ordering policy for the whole frame. Mixing known and
            // unknown hardware times pairwise would make sorting non-transitive.
            if(contactClock.Length<count)Array.Resize(ref contactClock,count);
            bool timed=true;
            for(int i=0;i<count;i++)
            {
                var t=orderedTouches[i]=Input.GetTouch(i);
                contactClock[i]=t.phase==TouchPhase.Began?ContactTime(t):0;
                if(t.phase==TouchPhase.Began&&contactClock[i]==0)timed=false;
            }
            for(int i=1;i<count;i++)
            {
                var t=orderedTouches[i];
                long stamp=contactClock[i];
                int pos=i,priority=Order(t);
                while(pos>0&&ArenaPresentation.TouchBefore(priority,t.fingerId,Order(orderedTouches[pos-1]),
                    orderedTouches[pos-1].fingerId,timed?stamp>>10:0,timed?contactClock[pos-1]>>10:0))
                {
                    orderedTouches[pos]=orderedTouches[pos-1];contactClock[pos]=contactClock[pos-1];pos--;
                }
                orderedTouches[pos]=t;contactClock[pos]=stamp;
            }
            return count;
        }

        private int labRepeatButton;
        private readonly string[] refusalKey=new string[4];
        private readonly float[] refusedAt=new float[4];
        private bool ExplainSkill(int slot,bool target=true)
        {
            if(slot<1||slot>3)return true;
            if(sim.CanRepeatLab(slot))return false;
            var flags=sim.VisualStatus(playerIndex);
            string key=ArenaPresentation.Refusal(sim.PlayerAt(playerIndex).Alive,
                (flags&(OfflineSkirmish.KitVisualStatus.Stun|OfflineSkirmish.KitVisualStatus.Taunt))!=0||
                    (flags&OfflineSkirmish.KitVisualStatus.Root)!=0&&localKit?.skills[slot-1]?.kind=="dash",
                sim.SkillUnlocked(playerIndex,slot),sim.SkillCooldown(slot),sim.CanFundSkill(playerIndex,slot),target);
            if(key!=null&&sim.Training!=null)sim.PracticeDenied(slot,target);
            return ShowRefusal(slot,key);
        }
        private bool ShowRefusal(int slot,string key)
        {
            if(key==null)return false;
            if(refusalKey[slot]!=key||Time.unscaledTime-refusedAt[slot]>=.5f)
            {refusalKey[slot]=key;refusedAt[slot]=Time.unscaledTime;}
            return true;
        }
        private void DrawRefusal(int slot,Rect rect)
        {
            if(refusalKey[slot]==null||Time.unscaledTime-refusedAt[slot]>.65f)return;
            var safe=BattleHud.SafeArea;
            float w=Mathf.Min(safe.width,148*Scale);
            var box=new Rect(Mathf.Clamp(rect.center.x-w*.5f,safe.x,safe.xMax-w),Mathf.Max(safe.y,rect.y-25*Scale),w,23*Scale);
            BattleHud.Fill(box,new Color(.13f,.06f,.04f,.93f));
            BattleHud.Text(box,"! "+Label(refusalKey[slot]),Mathf.RoundToInt(14*Scale),BattleHud.Amber);
        }

        private void QueueSkill(int slot, N2? aim)
        {
            if(ReadOnlyView||sim.Ended||ExplainSkill(slot))return;
            if(sim.CanRepeatLab(slot)){labRepeatButton=slot;skillBuffer.Cancel();return;}
            var choice=aimingFinger>=0?gestureTarget:selectedTarget;
            if(sim.Training?.Battle is {} lab&&aimingFinger>=0&&AimVector().LengthSquared()<.000001f&&
                (lab.Experiment==OfflineSkirmish.KitExperiment.RAT_SHORT||lab.Experiment==OfflineSkirmish.KitExperiment.KLI_BACK||
                 lab.Experiment==OfflineSkirmish.KitExperiment.OME_QUIET||lab.Experiment==OfflineSkirmish.KitExperiment.VEY_DRIFT))aim=null;
            var recipient=sim.AimRecipient(slot,aim,choice);
            var skill=localKit?.skills[slot-1];
            if(skill?.kind=="target"&&skill.map_target_mask!=0&&sim.Lanes?.HasThreeRoutes==true&&!recipient.Active)
            {skillBuffer.Cancel();bufferedRecipient=default;ExplainSkill(slot,false);return;}
            refusalKey[slot]=null;
            if(skillBuffer.Begin(slot,aim,sim.TickIndex,Time.unscaledTimeAsDouble,sim.SkillCooldown(slot)))
                bufferedRecipient=recipient;
        }

        private N2 AimVector() => AimVector(aimTouch-aimOrigin,aimOrigin);

        private N2 AimVector(Vector2 delta,Vector2 origin)
        {
            var right = battleCamera.transform.right;
            var forward = battleCamera.transform.forward;
            var flat = new Vector2(forward.x, forward.z).normalized;
            var safe=Screen.safeArea;
            return ArenaPresentation.SkillDrag(new N2(delta.x,delta.y),Scale,
                new N2(right.x,right.z),new N2(flat.x,flat.y),new N2(origin.x-safe.xMin,origin.y-safe.yMin),
                new N2(safe.width,safe.height));
        }

        private Vector2 AimScreen(N2 world)
        {
            var p = battleCamera.WorldToScreenPoint(new Vector3(world.X, .06f, world.Y));
            return new Vector2(p.x, Screen.height - p.y);
        }

        private void DrawAimLine(Vector2 from, Vector2 to)
        {
            var delta = to - from;
            if (delta.sqrMagnitude < .01f) return;
            var matrix = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, from);
            GUI.DrawTexture(new Rect(from.x, from.y - Scale, delta.magnitude, 2 * Scale), Texture2D.whiteTexture);
            GUI.matrix = matrix;
        }

        // A bounded presentation of confirmed simulation hits and current
        // public structure state. Nothing here changes combat or reveals vision.
        private void DrawLaneCombatFeedback()
        {
            if(Event.current.type!=EventType.Repaint)return;
            for(int i=0;i<lanes.Objectives.BuildingCount;i++)
            {
                var b=lanes.Objectives.BuildingAt(i);
                if(b.Health<=0f)continue;
                var top=battleCamera.WorldToScreenPoint(new Vector3(b.Position.X,b.IsCore?3.02f:4.12f,b.Position.Y));
                if(top.z>0f&&top.x>=0f&&top.x<=Screen.width&&top.y>=0f&&top.y<=Screen.height)
                {
                    float hp=lanes.PublicStructureHealthFraction(i);
                    bool details=CanInspectStructure(i,b);
                    float shield=details?lanes.Objectives.ShieldFraction(i,sim.TickIndex):0f;
                    float guard=details?lanes.Objectives.GuardFraction(i,sim.TickIndex):0f;
                    var meter=new Rect(top.x-26f*Scale,Screen.height-top.y,52f*Scale,5f*Scale);
                    BattleHud.Fill(meter,new Color(.03f,.05f,.07f,.88f));
                    var fill=meter;fill.width*=hp;BattleHud.Fill(fill,b.Team==sim.LocalTeam?Blue:Red);
                    if(shield>0f||guard>0f)
                    {
                        meter.y-=5f*Scale;meter.height=3f*Scale;
                        BattleHud.Fill(meter,new Color(.03f,.05f,.07f,.88f));
                        meter.width*=shield>0f?shield:guard;BattleHud.Fill(meter,
                            shield>0f?new Color(1f,.79f,.25f,.95f):new Color(.6f,.87f,1f,.95f));
                    }
                    uint ward=details?lanes.Objectives.BaseWardPulseTick(i):0;
                    if(ward>0&&sim.TickIndex-ward<12)
                    {
                        float pulse=1f-(sim.TickIndex-ward)/12f;
                        BattleHud.Fill(BattleHud.Centered(new Vector2(top.x,Screen.height-top.y+13f*Scale),22f*Scale),
                            new Color(.75f,.91f,1f,.65f*pulse),true);
                    }
                }
                if(jadeRadiance!=null || !lanes.TryDefenseImpact(i,out uint shot,out N2 point))continue;
                var end=battleCamera.WorldToScreenPoint(new Vector3(point.X,.6f,point.Y));
                if(top.z<=0f||end.z<=0f)continue;
                float age=(sim.TickIndex-shot)/9f;
                var start=new Vector2(top.x,Screen.height-top.y);
                var finish=new Vector2(end.x,Screen.height-end.y);
                var front=Vector2.Lerp(start,finish,Mathf.Clamp01(age*1.35f+.15f));
                var back=Vector2.Lerp(start,finish,Mathf.Clamp01(age*1.35f-.15f));
                var previous=GUI.color;
                GUI.color=b.Team==sim.LocalTeam?new Color(.6f,.87f,1f,.85f):new Color(1f,.48f,.23f,.85f);
                DrawAimLine(back,front);
                GUI.DrawTexture(new Rect(front.x-2.5f*Scale,front.y-2.5f*Scale,5f*Scale,5f*Scale),Texture2D.whiteTexture);
                GUI.color=previous;
            }
            foreach(var creep in lanes.Creeps)
            {
                if(creep.Health<=0f||!visibleCreepIds.Contains(creep.Id))continue;
                if(creep.RangedAttack&&creep.AttackTick>0&&sim.TickIndex-creep.AttackTick<=6&&
                    (!sim.UsesTeamVision||(creep.AttackHero>=0?sim.CanSeeHero(sim.LocalTeam,creep.AttackHero):
                        sim.CanSeePoint(sim.LocalTeam,creep.AttackPoint))))
                {
                    var from=battleCamera.WorldToScreenPoint(new Vector3(creep.Position.X,.9f,creep.Position.Y));
                    var to=battleCamera.WorldToScreenPoint(new Vector3(creep.AttackPoint.X,.5f,creep.AttackPoint.Y));
                    if(from.z>0f&&to.z>0f)
                    {
                        var dot=Vector2.Lerp(new Vector2(from.x,Screen.height-from.y),new Vector2(to.x,Screen.height-to.y),
                            Mathf.Clamp01((sim.TickIndex-creep.AttackTick)/6f));
                        var previous=GUI.color;GUI.color=creep.Team==sim.LocalTeam?Blue:Red;
                        GUI.DrawTexture(new Rect(dot.x-1.6f*Scale,dot.y-1.6f*Scale,3.2f*Scale,3.2f*Scale),Texture2D.whiteTexture);
                        GUI.color=previous;
                    }
                }
                bool escort=creep.Kind==LaneCombat.CreepKind.Escort;
                bool companion=creep.Kind==LaneCombat.CreepKind.Companion;
                float height=creep.IsLord?3.2f:escort?2.2f:companion||creep.IsSummon?1.10f:creep.Super?1.8f:1.55f;
                var top=battleCamera.WorldToScreenPoint(new Vector3(creep.Position.X,height,creep.Position.Y));
                if(top.z<=0f||top.x<0f||top.x>Screen.width||top.y<0f||top.y>Screen.height)continue;
                float width=(creep.IsLord?46f:escort?34f:creep.Super?26f:companion||creep.IsSummon?14f:creep.Kind==LaneCombat.CreepKind.Siege?22f:16f)*Scale;
                var meter=new Rect(top.x-width*.5f,Screen.height-top.y,width,3f*Scale);
                BattleHud.Fill(meter,new Color(.03f,.05f,.07f,.85f));
                meter.width*=Mathf.Clamp01(creep.Health/creep.MaxHealth);
                BattleHud.Fill(meter,creep.Team==sim.LocalTeam?Blue:Red);
                if(escort)
                {
                    var mint=new Color(.32f,1f,.77f);
                    BattleHud.Fill(new Rect(top.x-5*Scale,meter.y-9*Scale,10*Scale,3*Scale),mint);
                    BattleHud.Fill(new Rect(top.x-1.5f*Scale,meter.y-12.5f*Scale,3*Scale,10*Scale),mint);
                }
                if(companion)
                    BattleHud.Fill(new Rect(meter.x,meter.y-3f*Scale,width,1.5f*Scale),new Color(.32f,1f,.77f));
                if(creep.IsLord&&creep.LordChargeTick>0&&sim.TickIndex-creep.LordChargeTick<12&&
                    (!sim.UsesTeamVision||(creep.AttackHero>=0?sim.CanSeeHero(sim.LocalTeam,creep.AttackHero):
                        sim.CanSeePoint(sim.LocalTeam,creep.AttackPoint))))
                {
                    var target=battleCamera.WorldToScreenPoint(new Vector3(creep.AttackPoint.X,.8f,creep.AttackPoint.Y));
                    if(target.z>0)
                        BattleHud.Fill(BattleHud.Centered(new Vector2(target.x,Screen.height-target.y),
                            (16+sim.TickIndex-creep.LordChargeTick)*Scale),new Color(1f,.72f,.24f,.55f),true);
                }
                if(creep.IsLord)
                    BattleHud.Text(new Rect(top.x-36*Scale,Screen.height-top.y-20*Scale,72*Scale,16*Scale),
                        Label("UNITY_LORD_NAME"),Mathf.RoundToInt(11*Scale),new Color(1f,.82f,.35f));
                if(creep.IsSummon)
                    BattleHud.Text(new Rect(top.x-36*Scale,Screen.height-top.y-17*Scale,72*Scale,14*Scale),
                        Label("UNITY_SUMMON_NAME"),Mathf.RoundToInt(10*Scale),new Color(.72f,1f,.88f));
                if(creep.Empowered||creep.Super||creep.IsLord)
                    BattleHud.Fill(new Rect(top.x-width*.5f,Screen.height-top.y-3f*Scale,width,1.5f*Scale),new Color(1f,.8f,.3f));
            }
        }

        // The match camera uses perspective. Put ranges on the actual XZ
        // plane, with the existing transparent ring shader and no colliders.
        private Mesh rangeMesh;
        private readonly List<GameObject> rangeMarkers=new List<GameObject>(5);
        private MaterialPropertyBlock rangeTint;
        private int rangeCount;
        private bool attackRangeOnGround;
        private N2? focusedTower,aimMarker,chainMarker;
        private bool barrierBlocked;
        private bool crosshair;

        private static Mesh BuildRangeMesh()
        {
            var shape=ArenaPresentation.RangeShape();
            var mesh=new Mesh { name="Tactical range" };
            mesh.vertices=Array.ConvertAll(shape.Points,v=>new Vector3(v.X,0f,v.Y));
            mesh.triangles=shape.Indices;
            mesh.RecalculateBounds();
            return mesh;
        }

        private void GroundGuide(N2 center,float radius,Color tint)
        {
            if(radius<=0f || rangeCount>=6 || fieldMarker==null || rangeMesh==null)return;
            var obj=EffectAt(rangeMarkers,fieldMarker,rangeCount++);
            obj.transform.position=new Vector3(center.X,.067f,center.Y);
            obj.transform.localScale=new Vector3(radius,1f,radius);
            obj.GetComponent<MeshFilter>().sharedMesh=rangeMesh;
            rangeTint.SetColor("_Color",tint);
            obj.GetComponent<MeshRenderer>().SetPropertyBlock(rangeTint);
        }

        private void LateUpdate()
        {
            if(builtClips<accents.Length)WarmAccent();
            PresentBrushCover();
            ShowRiftLight();
            DrawFooting();
            if(!matchPaused)AnimateJadeSpires();
            DrawRadiance();
            DrawCourtArt();
            DrawWildlife();
            PresentArenaFilm();
            rangeCount=0;
            attackRangeOnGround=false;
            focusedTower=aimMarker=chainMarker=null;
            barrierBlocked=false;
            if(sim!=null && lanes!=null && projectedQa==null && academy==null && !ReadOnlyView &&
                !sim.Ended && playerIndex>=0 && playerIndex<sim.PlayerCount && sim.PlayerAt(playerIndex).Alive)
            {
                var player=sim.PlayerAt(playerIndex).Hero;
                for(int i=0;i<lanes.Objectives.BuildingCount;i++)
                {
                    var b=lanes.Objectives.BuildingAt(i);
                    float limit=lanes.DefenseReach(i)+player.Spec.BodyRadius+2.2f;
                    if(b.Team==sim.LocalTeam||b.Health<=0f||
                        N2.DistanceSquared(player.Position,b.Position)>limit*limit||
                        !lanes.TryLocalTowerThreat(i,sim,playerIndex,out float reach,out bool focused))continue;
                    var amber=new Color(1f,.75f,.23f,.61f);
                    var red=new Color(1f,.23f,.12f,.82f+.15f*Mathf.Cos((sim.TickIndex%20)*Mathf.PI*.1f));
                    GroundGuide(b.Position,reach,focused?red:amber);
                    if(!focused)continue;
                    focusedTower=b.Position;
                    GroundGuide(player.Position,player.Spec.BodyRadius+.38f,red);
                }
                if(aimingFinger>=0 && !OverAimCancel()) ShowAimGuide(player.Position);
                CombatGuide();
                // The attack guide must share the projected ground plane of
                // the actual attack, even off axis and with a pulled-back lens.
                if(attackHeld && aimingFinger<0)
                {
                    int before=rangeCount;
                    GroundGuide(player.Position,basicAttackReach,new Color(.84f,1f,.87f,.52f));
                    attackRangeOnGround=rangeCount>before;
                }
            }
            for(int i=rangeCount;i<rangeMarkers.Count;i++)
                if(rangeMarkers[i].activeSelf)rangeMarkers[i].SetActive(false);
        }

        private bool OverAimCancel()=>Fight.CancelAt(aimTouch.x,Screen.height-aimTouch.y);

        // Resolve once per hold. Same data and upgrades as the impending cast.
        // Damage is the full nominal hit, before mitigation or leaving a field.
        private void PrepareSkillHint()
        {
            int index=aimingSkill-1;
            var skill=localKit.skills[index];
            float power=sim.SkillPowerFactor(playerIndex,index,skill.name_key);
            float cooldown=skill.cooldown*sim.SkillCooldownFactor(playerIndex,index);
            string Number(float value)=>value.ToString("0.##",System.Globalization.CultureInfo.InvariantCulture);
            string Percent(float value)=>Mathf.RoundToInt(100f*value).ToString();
            aimHintTitle=Label(skill.name_key)+"  ·  "+Label("UNITY_SKILL_COOLDOWN").Replace("%s",Number(cooldown));
            if(!shortText.TryGetValue("UNITY_HINT_"+skill.name_key,out var hint))hint=Label(skill.desc_key);
            aimHintText=hint
                .Replace("{hit}",Number(skill.damage*sim.SkillDamagePower(playerIndex)*power))
                .Replace("{amount}",Number(skill.amount*sim.LevelPower(playerIndex)*power))
                .Replace("{stun}",Number(skill.stun_sec)).Replace("{root}",Number(skill.root_sec))
                .Replace("{slow}",Percent(1f-skill.slow_mult)).Replace("{haste}",Percent(skill.mult-1f))
                .Replace("{duration}",Number(skill.duration_sec*(skill.kind=="haste"||skill.kind=="warcry"?power:1f)))
                .Replace("{stealth}",Number(skill.invisibility_sec)).Replace("{reveal}",Number(skill.vision_reveal_sec))
                .Replace("{taunt}",Number(skill.taunt_sec)).Replace("{trap}",Number(skill.map_trap_lifetime_sec))
                .Replace("{summon}",Number(skill.map_summon_sec)).Replace("{barrier}",Number(skill.map_barrier_sec))
                .Replace("{windup}",Number(skill.windup_sec)).Replace("{dot}",Number(skill.dot_sec))
                .Replace("{guard}",Percent(skill.damage_reduction)).Replace("{chain}",Percent(skill.map_chain_fraction))
                .Replace("{pierce}",Percent(skill.map_pierce_fraction));
        }

        private void ShowAimGuide(N2 here)
        {
            var skill=localKit.skills[aimingSkill-1];
            var cyan=new Color(.29f,.91f,1f,.94f);
            if(!sim.SkillNeedsDirection(aimingSkill))
            {
                if(skill.kind=="warcry"||skill.kind=="heal"||skill.kind=="aoe")
                    GroundGuide(here,skill.radius,cyan);
                return;
            }
            var aim=AimVector();
            if(skill.kind=="shield")
            {
                var green=new Color(.39f,1f,.77f,.9f);
                GroundGuide(here,skill.range,new Color(.39f,1f,.77f,.34f));
                if(sim.TryAimPreview(aimingSkill,aim,out var ally,out _))
                {
                    aimMarker=ally;
                    GroundGuide(ally,.82f,green);
                }
                return;
            }
            if(aim.LengthSquared()<.000001f && skill.kind=="dash" && skill.damage<=0f && stick>=0)
                aim=new N2(stickDirection.x,stickDirection.y);
            if(aim.LengthSquared()<.000001f && skill.kind!="target" &&
                (!sim.TryTapAim(aimingSkill,out aim,gestureTarget)||aim.LengthSquared()<.000001f))
            {
                GroundGuide(here,skill.range,new Color(.57f,.85f,1f,.48f));
                return;
            }
            if(!sim.TryAimPreview(aimingSkill,aim,out var end,out var radius,gestureTarget))return;
            aimMarker=end;
            FieldAim(here,aim,end,radius);
            if(skill.kind=="dash"&&aim.LengthSquared()>.000001f)
            {
                float requested=sim.DesiredDash(aimingSkill,aim);
                var wanted=here+N2.Normalize(aim)*requested;
                var ink=GUI.color;
                GUI.color=new Color(.65f,.91f,1f,.42f);
                DrawAimLine(AimScreen(here),AimScreen(wanted));
                GroundGuide(wanted,.36f,new Color(.65f,.91f,1f,.47f));
                GUI.color=ink;
                if(requested-N2.Distance(here,end)>.25f)
                {
                    var perpendicular=N2.Normalize(new N2(-aim.Y,aim.X))*.52f;
                    DrawAimLine(AimScreen(end-perpendicular),AimScreen(end+perpendicular));
                }
            }
            crosshair=radius>0f;
            if(crosshair)
            {
                GroundGuide(end,radius,cyan);
                if(skill.map_barrier_radius>0f)
                {
                    barrierBlocked=!sim.CanPreviewBarrier(aimingSkill,end);
                    GroundGuide(end,skill.map_barrier_radius,barrierBlocked ? BattleHud.Amber : new Color(.39f,1f,.77f,.9f));
                }
            }
            else if(skill.kind=="dash")GroundGuide(end,.48f,cyan);
            else if(skill.kind=="projectile"&&sim.FirstVisibleContact(aimingSkill,end) is {} contact)
                GroundGuide(contact,.62f,BattleHud.Amber);
            else if(skill.kind=="target")
            {
                GroundGuide(end,.82f,cyan);
                if(skill.map_chain_fraction>0f&&(chainMarker=sim.ChainPreview(aimingSkill,aim,gestureTarget)).HasValue)
                    GroundGuide(chainMarker.Value,.66f,BattleHud.Amber);
            }
        }

        // Also show the direction during easing, or when the minimap or
        // free-look deliberately owns the camera. Never use a hidden entity.
        private bool DrawAimEdge(Vector2 origin,Vector2 target)
        {
            var edge=AimBounds.Indicator(new N2(origin.x,origin.y),new N2(target.x,target.y));
            var tip=new Vector2(edge.X,edge.Y);
            if((tip-target).sqrMagnitude<1f)return false;
            var direction=(target-tip).normalized;
            var side=new Vector2(-direction.y,direction.x);
            var prior=GUI.color;
            GUI.color=BattleHud.Amber;
            DrawAimLine(tip-direction*26*Scale,tip);
            DrawAimLine(tip,tip-direction*14*Scale+side*9*Scale);
            DrawAimLine(tip,tip-direction*14*Scale-side*9*Scale);
            GUI.color=prior;
            return true;
        }

        private void DrawSkillAim()
        {
            if(ReadOnlyView || sim.Ended || !sim.PlayerAt(playerIndex).Alive)return;

            if(Event.current.type!=EventType.Repaint)return;
            var old=GUI.color;
            var origin=AimScreen(sim.PlayerAt(playerIndex).Hero.Position);
            if(focusedTower.HasValue)
            {
                var from=AimScreen(focusedTower.Value);
                var delta=origin-from;
                GUI.color=new Color(1f,.3f,.16f,.83f);
                if(delta.sqrMagnitude>60f*60f*Scale*Scale)
                    DrawAimLine(from+delta.normalized*(23f*Scale),origin-delta.normalized*(21f*Scale));
            }
            if(aimingFinger>=0 && aimMarker.HasValue)
            {
                GUI.color=new Color(.35f,.94f,1f,.94f);
                var target=AimScreen(aimMarker.Value);
                if(DrawAimEdge(origin,target)){GUI.color=old;return;}
                if(barrierBlocked)
                {
                    GUI.color=BattleHud.Amber;
                    var slash=new Vector2(8f,8f)*Scale;
                    var backslash=new Vector2(8f,-8f)*Scale;
                    DrawAimLine(target-slash,target+slash);
                    DrawAimLine(target-backslash,target+backslash);
                }
                else if(crosshair)
                {
                    DrawAimLine(target-6f*Scale*Vector2.right,target+6f*Scale*Vector2.right);
                    DrawAimLine(target-6f*Scale*Vector2.up,target+6f*Scale*Vector2.up);
                }
                else
                {
                    var unit=(target-origin).normalized;
                    var side=new Vector2(-unit.y,unit.x);
                    DrawAimLine(origin,target);
                    DrawAimLine(target,target-16f*Scale*unit+7f*Scale*side);
                    DrawAimLine(target,target-16f*Scale*unit-7f*Scale*side);
                    if(chainMarker.HasValue)
                    {
                        GUI.color=BattleHud.Amber;
                        DrawAimLine(target,AimScreen(chainMarker.Value));
                    }
                }
            }
            GUI.color=old;
        }

        // This texture only grades terrain and reeds. Entities, effects and input use
        // live team sight every tick, independently of camera and texture age.
        private const int SightSize=48;
        private static readonly int SightId=Shader.PropertyToID("_JadeVisibility");
        private static readonly int SightUvId=Shader.PropertyToID("_JadeSightUV");
        private readonly Color32[] sightPixels=new Color32[SightSize*SightSize];
        private Texture2D jadeSight;
        private float sightExtent;
        private int sightPhase;
        private uint sightTick;
        private bool sightInitialized;
        private Vector3 sightOrigin;
        private float sightAspect;
        private ArenaPresentation.SightWindow sightWindow;

        private ArenaPresentation.SightWindow CameraSightWindow()
        {
            // Enclose the full view between the lowest outer cliff and the
            // highest reed tips. The camera looks down; a parallel ray must
            // conservatively fall back to the entire field.
            float x0=float.PositiveInfinity,x1=float.NegativeInfinity,z0=x0,z1=x1;
            for(int corner=0;corner<4;corner++)
            {
                var ray=battleCamera.ViewportPointToRay(new Vector3(corner&1,corner>>1,0));
                if(!(ray.direction.y<-.001f))return new ArenaPresentation.SightWindow(
                    SightSize,sightExtent,-sightExtent,-sightExtent,sightExtent,sightExtent);
                for(int face=0;face<2;face++)
                {
                    var p=ray.GetPoint(((face==0?-4.6f:3f)-ray.origin.y)/ray.direction.y);
                    x0=Mathf.Min(x0,p.x);x1=Mathf.Max(x1,p.x);
                    z0=Mathf.Min(z0,p.z);z1=Mathf.Max(z1,p.z);
                }
            }
            return new ArenaPresentation.SightWindow(SightSize,sightExtent,x0,z0,x1,z1);
        }

        private void UpdateGroundSight()
        {
            if(!sim.UsesTeamVision || sightExtent<=0f)
            {
                sightInitialized=false;sightWindow=default;
                Shader.SetGlobalVector(SightUvId,Vector4.zero);
                return;
            }
            if(jadeSight==null)
            {
                jadeSight=new Texture2D(SightSize,SightSize,TextureFormat.RGBA32,false,true)
                    {name="Jade team sight",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
            }
            float cell=sightExtent/SightSize;
            bool advance=!sightInitialized || sightTick!=sim.TickIndex;
            bool moved=!sightInitialized || (battleCamera.transform.position-sightOrigin).sqrMagnitude>cell*cell*.64f ||
                       !Mathf.Approximately(sightAspect,battleCamera.aspect);
            if(!advance && !moved)return;
            var next=sightWindow;
            if(moved)
            {
                sightOrigin=battleCamera.transform.position;
                sightAspect=battleCamera.aspect;
                next=CameraSightWindow();
            }
            // Refresh entering cells immediately, even during a paused replay
            // or minimap jump. Spread retained rows across four updates.
            bool upload=!sightInitialized;
            for(int y=next.Y0;y<next.Y1;y++)
            {
                bool update=advance && (y&3)==sightPhase;
                float worldZ=(y+.5f-SightSize*.5f)*cell;
                for(int x=next.X0;x<next.X1;x++)
                {
                    if(!sightWindow.Covers(x,y))upload=true;
                    else if(!update)continue;
                    var point=new N2((x+.5f-SightSize*.5f)*cell,worldZ);
                    byte value=sim.CanSeePoint(sim.LocalTeam,point)?(byte)255:(byte)0;
                    sightPixels[y*SightSize+x]=new Color32(value,value,value,255);
                }
            }
            sightWindow=next;
            if(advance)
            {
                sightTick=sim.TickIndex;
                sightPhase=(sightPhase+1)&3;
                upload|=sightPhase==0;
            }
            if(!upload)return;
            jadeSight.SetPixels32(sightPixels);
            jadeSight.Apply(false,false);
            Shader.SetGlobalTexture(SightId,jadeSight);
            Shader.SetGlobalVector(SightUvId,new Vector4(.5f,.5f,1f/sightExtent,1f));
            sightInitialized=true;
        }

        // A single shared veil replaces the active subject's materials only.
        // Keep all original slots, including inactive LODs, for immediate
        // restoration after reveal, death or a spectator target change.
        private GameObject veiledSubject;
        private readonly List<SkinnedMeshRenderer> veilSkins=new List<SkinnedMeshRenderer>(4);
        private readonly List<List<Material>> veilOriginals=new List<List<Material>>(4);
        private readonly List<Material> veilSlots=new List<Material>(2);

        private void SetVeiledSubject(GameObject next)
        {
            if(ReferenceEquals(veiledSubject,next))return;
            for(int i=0;i<veilSkins.Count;i++)
            {
                if(veilSkins[i]!=null)veilSkins[i].SetSharedMaterials(veilOriginals[i]);
                veilOriginals[i].Clear();
            }
            veilSkins.Clear();
            veiledSubject=next;
            if(next==null)return;
            next.GetComponentsInChildren(true,veilSkins);
            for(int i=0;i<veilSkins.Count;i++)
            {
                if(i==veilOriginals.Count)veilOriginals.Add(new List<Material>(2));
                veilSkins[i].GetSharedMaterials(veilOriginals[i]);
                veilSlots.Clear();
                for(int j=0;j<veilOriginals[i].Count;j++)veilSlots.Add(brushVeilMaterial);
                veilSkins[i].SetSharedMaterials(veilSlots);
            }
        }

        private void OnDisable()
        {
            SetVeiledSubject(null);
            if(brushCoverVisuals!=null)
                foreach(var cover in brushCoverVisuals)
                    if(cover!=null)cover.SetSubject(Vector2.zero,false,false);
        }

        // Follow the displayed model just like its focus ring. A spectator
        // can switch targets even when the replay clock is paused.
        private void PresentBrushCover()
        {
            GameObject actor=null;
            bool concealed=false;
            if(projectedQa!=null)
            {
                // Projected playback only retains live, filtered entities.
                var snapshot=projectedPlayback.Current;
                if(snapshot!=null && projectedActors.TryGetValue((MapEntityKind.Hero,snapshot.Seat),out actor))
                {
                    foreach(var e in snapshot.Entities)
                        if(e.Kind==MapEntityKind.Hero && e.Id==snapshot.Seat)
                        {
                            concealed=ArenaPresentation.ProjectedVeil(snapshot.Seat,snapshot.Team,
                                e.Id,e.Team,e.Flags,e.Health);
                            break;
                        }
                }
            }
            else if(sim!=null && proxies!=null && academy==null)
            {
                int subject=CameraSubjectIndex;
                var frame=sim.PlayerAt(subject);
                if(frame.Alive&&sim.CanSeeHero(sim.LocalTeam,subject))
                {
                    actor=proxies[subject];
                    concealed=frame.Hero.Spec.Team==sim.LocalTeam && sim.IsConcealedByBrush(subject);
                }
            }
            bool visible=actor!=null && actor.activeInHierarchy;
            bool veil=visible && concealed && brushVeilMaterial!=null;
            SetVeiledSubject(veil?actor:null);
            if(brushCoverVisuals==null)return;
            var pos=visible?actor.transform.position:Vector3.zero;
            var point=new Vector2(pos.x,pos.z);
            foreach(var cover in brushCoverVisuals)if(cover!=null)cover.SetSubject(point,visible,veil);
        }

        private void RenderActors(uint since = 0)
        {
            for (int i = 0; i < structureMarkers.Length; i++)
            {
                bool active = lanes.Objectives.BuildingAt(i).Health > 0;
                if (structureMarkers[i].activeSelf != active) structureMarkers[i].SetActive(active);
                if(sim.Expedition==null || lanes.Objectives.BuildingAt(i).IsCore ||
                    sim.Expedition.OpenSide && lanes.Objectives.BuildingAt(i).Route==1 && lanes.Objectives.BuildingAt(i).Tier==0)
                    PresentJadeSpire(i);
            }
            if(sim.Expedition==null)
            {
                RenderGuardian();
                neutralView.Render(sim);
            }
            else if(guardianModel.activeSelf)guardianModel.SetActive(false);

            RenderSkillEffects();

            for (var i = 0; i < proxies.Length; i++)
            {
                var frame = sim.PlayerAt(i);
                var now = Time.unscaledTime;
                var anim = legacy[i];
                var wasAlive=previousHealth[i]>0;
                bool witnessed=frame.Alive ? sim.CanSeeHero(sim.LocalTeam,i) : sim.CanSeeCorpse(sim.LocalTeam,i);
                bool wasVisible=proxies[i].activeSelf;
                if(!witnessed)
                {
                    if(wasVisible)proxies[i].SetActive(false);
                    // Do not advance a hidden render transform, hit history,
                    // or animation using authoritative offline coordinates.
                    heroMotion[i].Clear();
                    wounds[i]=default;
                    impactTicks[i]=0;
                    impactAmounts[i]=0;
                    previousHealth[i]=0;deathUntil[i]=0;
                    continue;
                }
                if (!frame.Alive && wasAlive && anim != null && anim.GetClip("death") != null)
                {
                    anim.Rewind("death");
                    anim["death"].wrapMode=WrapMode.ClampForever;
                    anim.CrossFade("death",.065f);
                    deathUntil[i]=now+anim["death"].length;
                }
                bool visible=frame.Alive || now<deathUntil[i];
                if(!visible)
                {
                    if(wasVisible)proxies[i].SetActive(false);
                    heroMotion[i].Clear();
                    wounds[i]=default;
                    previousHealth[i]=0;
                    continue;
                }
                var entity = frame.Hero;
                bool continuous = wasVisible && wasAlive && frame.Alive;
                float heading=frame.Alive ? strikePoses[i].Heading(sim.TickIndex,entity.Facing) : entity.Facing;
                bool isMoving = heroMotion[i].Confirm(entity.Position, heading, sim.TickIndex, continuous);
                bool hit = continuous && frame.Health < previousHealth[i];
                if (!continuous) wounds[i]=default;
                else if (hit)
                    wounds[i]=new Wound { Start=now, OldFraction=Mathf.Clamp01(previousHealth[i]/sim.MaxHealth(i)) };
                previousHealth[i] = frame.Health;
                if(!wasVisible)proxies[i].SetActive(true);
                PresentCombatPose(i,frame.Alive,frame.Hero.Spec.Team,hit);
                if (frame.Alive && anim != null && (!sim.UsesTeamVision || visible))
                {
                    if (!wasAlive)
                    {
                        deathUntil[i] = 0;
                        anim.Stop();
                    }
                    var clips = actorSkillClips[i];
                    string cast = null;
                    bool casting = false;
                    uint visibleSince = (wasVisible && wasAlive) || sim.TickIndex==0 ? since : sim.TickIndex-1;
                    uint newest = visibleSince;
                    for (int slot = 0; slot < clips.Length; slot++)
                    {
                        uint cue = sim.HeroSkillCue(i, slot + 1);
                        if (cue > newest) { newest = cue; cast = clips[slot]; }
                        if (anim.IsPlaying(clips[slot])) casting = true;
                    }
                    bool gromhard=clips.Length==3&&clips[0]=="ram";
                    if (cast != null && anim.GetClip(cast) != null)
                    {
                        anim.Rewind(cast);
                        anim.CrossFade(cast,.045f);
                    }
                    else if(casting && clips.Length==3 && clips[2]=="black_hole" && anim.IsPlaying(clips[2]) && !sim.HeroCastLocked(i))
                        anim.CrossFade(isMoving?"run":"idle",.08f);
                    else if(gromhard&&casting&&(sim.VisualStatus(i)&OfflineSkirmish.KitVisualStatus.Stun)!=0)
                        anim.CrossFade("hit",.08f);
                    else if(gromhard&&casting&&isMoving&&!sim.HeroCastLocked(i))
                        anim.CrossFade("run",.12f);
                    else if (frame.LastShot > visibleSince && !casting && anim.GetClip("attack") != null)
                    {
                        anim.Rewind("attack");
                        anim.CrossFade("attack",.045f);
                    }
                    else if (hit && !casting && !anim.IsPlaying("attack") && !anim.IsPlaying("hit") && anim.GetClip("hit")!=null)
                        anim.CrossFade("hit",.04f);
                    else if (!casting && isMoving && anim.IsPlaying("attack") &&
                        anim["attack"].normalizedTime>=.62f && !anim.IsPlaying("run") && anim.GetClip("run")!=null)
                        anim.CrossFade("run",.085f);
                    else if (!anim.IsPlaying("attack") && !anim.IsPlaying("hit") && !casting)
                    {
                        var clip = isMoving ? "run" : "idle";
                        if (anim.GetClip(clip) != null && !anim.IsPlaying(clip))
                        {
                            anim[clip].wrapMode = WrapMode.Loop;
                            anim.CrossFade(clip, .1f);
                        }
                    }
                }
            }
            if(!ReadOnlyView)
                for(int i=0;i<3;i++)
                {
                    float left=sim.SkillCooldown(i+1);
                    skillCycle[i]=left<=0f ? 0f : Mathf.Max(left,skillCycle[i]);
                }
        }

        private Rect CameraReturnButton=>BattleHud.Bounds(Fight.MapTool(4));
        private Rect MapExpandButton=>BattleHud.Bounds(Fight.MapTool(0));
        private Rect MapSignalButton(TacticalSignalKind kind)=>BattleHud.Bounds(Fight.MapTool((int)kind));
        private bool HandleMapUtility(Vector2 point,int finger=BattleMinimap.Mouse)
        {
            if(PickRallyAction(point)||ChooseMarch(point))return true;
            if(CameraControlVisible && CameraReturnButton.Contains(point)){HandleCameraControl();return true;}
            if(MapExpandButton.Contains(point)){if(aimingFinger<0)minimap.ToggleExpanded();return true;}
            if(!ReadOnlyView && minimap.Expanded && minimap.GuideRole.HasValue && Fight.Guide.Contains(point.x,point.y))
            {
                minimap.ArmSignal(TacticalSignalKind.None);
                minimap.ShowRoute(sim.TickIndex);
                return true;
            }
            for(int i=1;!ReadOnlyView&&i<=3;i++)
            {
                var kind=(TacticalSignalKind)i;
                if(!MapSignalButton(kind).Contains(point))continue;
                mapNoticeUntil=0;
                if(minimap.ArmSignal(kind))BeginSignalHold(finger,kind);return true;
            }
            return false;
        }
        private string mapNotice;
        private uint mapNoticeUntil;
        private string SignalName(TacticalSignalKind kind)=>Label(kind==TacticalSignalKind.Attack?
            "HUD_SIGNAL_ATTACK":kind==TacticalSignalKind.Retreat?"HUD_SIGNAL_RETREAT":"HUD_SIGNAL_HELP");
        private void DrawMapUtilities()
        {
            if(Event.current.type!=EventType.Repaint)return;
            BattleHud.Dial(MapExpandButton,minimap.Expanded?"−":"+",BattleHud.Cyan,minimap.Expanded);
            for(int i=1;!ReadOnlyView&&i<=3;i++)DrawSignalDial((TacticalSignalKind)i);
            if(!ReadOnlyView && minimap.Expanded && minimap.GuideRole is ArenaRole role)
            {
                var box=BattleHud.Bounds(Fight.Guide);
                bool showing=minimap.ShowingRoute(sim.TickIndex);
                BattleHud.Fill(box,new Color(.02f,.09f,.14f,.95f));
                string text=role==ArenaRole.Jungle?Label("HUD_GUIDE_CAMPS"):role==ArenaRole.Roam?
                    Label("HUD_GUIDE_ROAM"):Label("HUD_GUIDE_LANE").Replace("{0}",PositionLabel(role));
                PickerText(new Rect(box.x,box.y,box.width,26*Scale),text,16,Scale,Color.white,TextAnchor.MiddleCenter);
                var action=new Rect(box.x,box.y+26*Scale,box.width,box.height-26*Scale);
                BattleHud.Fill(action,new Color(.03f,.23f,.28f,.98f));
                PickerText(action,Label(showing?"HUD_GUIDE_ACTIVE":"HUD_GUIDE_SHOW"),17,Scale,
                    showing?BattleHud.Amber:Color.white,TextAnchor.MiddleCenter);
            }
            DrawTeamHints();
            DrawRallyPanel();
            if(CameraControlVisible)BattleHud.Dial(CameraReturnButton,minimap.HasManualFocus?"↩":"⇄",BattleHud.Cyan);
        }

        private bool CameraControlVisible => minimap.HasManualFocus ||
            ((ReadOnlyView||!sim.PlayerAt(playerIndex).Alive) && sim.PublicAliveCount(sim.LocalTeam)>0);

        private void HandleCameraControl()
        {
            if(minimap.HasManualFocus){minimap.FollowHero();return;}
            if(!ReadOnlyView&&sim.PlayerAt(playerIndex).Alive)return;
            int current=ReadOnlyView?observerIndex:deathSpectateIndex;
            for(int step=1;step<=sim.PlayerCount;step++)
            {
                int next=(current+step+sim.PlayerCount)%sim.PlayerCount;
                var ally=sim.PlayerAt(next);
                if(!ally.Alive||ally.Hero.Spec.Team!=sim.LocalTeam)continue;
                if(ReadOnlyView)observerIndex=next;
                else if(fallenView.Observe(sim,next))deathSpectateIndex=next;
                return;
            }
        }

        // Reserved part of the battlefield viewport, away from the stick,
        // skills, attack, recall, minimap and top scoreboard.
        private bool FreeLookRegion(Vector2 screen)
        {
            var safe=BattleHud.SafeArea;
            if(!ReadOnlyView && (Fight.Move.Contains(screen.x,screen.y) || SkillButtonAt(screen)!=0 ||
                BattleHud.Hits(AttackButton,screen) || BattleHud.Hits(FinishButton,screen) ||
                BattleHud.Hits(StructureButton,screen)))return false;
            return safe.Contains(screen) && screen.x>safe.center.x && screen.y>safe.yMin+62*Scale &&
                screen.y<safe.center.y && !Fight.Objective.Contains(screen.x,screen.y) &&
                (aimingFinger<0 || !Fight.CancelAt(screen.x,screen.y));
        }

        private N2 CameraPanDelta(Vector2 before,Vector2 after)
        {
            var ground=new Plane(Vector3.up,Vector3.zero);
            var first=battleCamera.ScreenPointToRay(before);
            var last=battleCamera.ScreenPointToRay(after);
            if(!ground.Raycast(first,out float a)||!ground.Raycast(last,out float b))return N2.Zero;
            var world=first.GetPoint(a)-last.GetPoint(b);
            return new N2(world.x,world.z);
        }

        private int NearestLivingAlly(N2 from)
        {
            int bestIndex=-1;float best=float.PositiveInfinity;
            for(int i=0;i<sim.PlayerCount;i++)
            {
                var p=sim.PlayerAt(i);
                if(!p.Alive||p.Hero.Spec.Team!=sim.LocalTeam)continue;
                float distance=N2.DistanceSquared(p.Hero.Position,from);
                if(distance>=best)continue;
                best=distance;bestIndex=i;
            }
            return bestIndex;
        }

        private void ApplyCameraFocus()
        {
            var own=sim.PlayerAt(playerIndex);
            N2? ally=null, aimEnd=null;
            if(ReadOnlyView)
            {
                bool valid=observerIndex>=0&&sim.PlayerAt(observerIndex).Alive&&
                    sim.PlayerAt(observerIndex).Hero.Spec.Team==sim.LocalTeam;
                if(!valid)observerIndex=NearestLivingAlly(minimap.CurrentFocus??own.Hero.Position);
                if(observerIndex>=0)ally=sim.PlayerAt(observerIndex).Hero.Position;
            }
            else if(!own.Alive)
            {
                if(!fallenView.Active)
                {
                    fallenView.Begin(own.Hero.Position);
                    fallenView.Observe(sim,NearestLivingAlly(minimap.CurrentFocus??own.Hero.Position));
                    fallenView.Attack(false,Input.GetKey(KeyCode.Space));
                    ResetCombatTouch();
                }
                ally=fallenView.Track(sim);
                deathSpectateIndex=fallenView.Ally;
            }
            else
            {
                if(fallenView.Active){fallenView.Revive();minimap.FollowHero();}
                deathSpectateIndex=-1;
                if(aimingFinger>=0&&!OverAimCancel()&&sim.SkillNeedsDirection(aimingSkill))
                {
                    var direction=AimVector();
                    if(direction.LengthSquared()>.000001f && sim.TryAimPreview(aimingSkill,direction,out var end,out _,gestureTarget))
                        aimEnd=end;
                }
            }
            CameraFocusMode? viewMode=ReadOnlyView?(replayPlayback!=null?CameraFocusMode.Replay:CameraFocusMode.Spectator):(CameraFocusMode?)null;
            var follow=own.Alive && heroMotion[playerIndex].Valid
                ? heroMotion[playerIndex].Sample(playbackPaused || sim.Ended ? 1f : (float)(timeBank*MatchMotion.TickRate), out _)
                : own.Hero.Position;
            if(aimEnd.HasValue)minimap.Viewport=AimBounds;
            var focus=minimap.ResolveFocus(follow,own.Alive,ally,aimEnd,Time.unscaledDeltaTime,viewMode);
            combatAudio?.SetListener(CameraSubjectIndex);
            environmentAudio?.Follow(sim.PlayerAt(CameraSubjectIndex).Hero.Position);
            PositionBattleCamera(focus);
            UpdateGroundSight();
        }

        private void PositionBattleCamera(N2 focus)
        {
            var point=new Vector3(focus.X,.02f,focus.Y);
            // Stable world-north orientation: camera movement never rotates
            // joystick or aim directions and does not change team vision.
            battleCamera.fieldOfView=CameraConfig.VerticalFov(battleCamera.aspect);
            var look=new Vector3(0f,-arenaCamera.look_down,arenaCamera.look_forward);
            var eye=point+new Vector3(0f,arenaCamera.height,-arenaCamera.back)-look.normalized*minimap.Pullback;
            battleCamera.transform.SetPositionAndRotation(eye,Quaternion.LookRotation(look));
        }

        private GameObject EffectAt(List<GameObject> pool, GameObject prefab, int index)
        {
            if (index == pool.Count) pool.Add(Instantiate(prefab, transform));
            var obj = pool[index];
            if (!obj.activeSelf) obj.SetActive(true);
            return obj;
        }

        private GameObject CreateMapBarrierActor()
        {
            var obj=GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Destroy(obj.GetComponent<Collider>());
            obj.transform.SetParent(transform,false);
            if(boltOrb!=null&&boltOrb.GetComponent<MeshRenderer>() is {} source)
                obj.GetComponent<MeshRenderer>().sharedMaterial=source.sharedMaterial;
            return obj;
        }
        private void PlaceMapBarrierActor(GameObject actor,N2 position,float radius)
        {
            actor.SetActive(true);
            actor.transform.position=new Vector3(position.X,.65f,position.Y);
            actor.transform.localScale=new Vector3(radius*2,.65f,radius*2);
            skillPaint.Clear();
            skillPaint.SetColor("_Color",new Color(.72f,.41f,.19f,1f));
            skillPaint.SetColor("_EmissionColor",new Color(.50f,.20f,.06f,1f));
            actor.GetComponent<Renderer>().SetPropertyBlock(skillPaint);
        }

        private void RenderMapBarriers()
        {
            // Physical terrain is public like a wall; do not encode caster
            // identity. Gameplay collides with the exact authoritative radius.
            for(int i=0;i<sim.MapBarrierCount;i++)
            {
                if(i==mapBarrierActors.Count)mapBarrierActors.Add(CreateMapBarrierActor());
                var barrier=sim.MapBarrierAt(i);var actor=mapBarrierActors[i];
                PlaceMapBarrierActor(actor,barrier.Position,barrier.Radius);
            }
            for(int i=sim.MapBarrierCount;i<mapBarrierActors.Count;i++)mapBarrierActors[i].SetActive(false);
        }

        private void RenderSkillEffects()
        {
            RenderMapBarriers();
            if (boltOrb != null)
            {
                int visibleProjectiles = 0;
                for (int i = 0; i < sim.KitProjectileCount; i++)
                {
                    if (!sim.KitProjectileVisible(i, sim.LocalTeam)) continue;
                    var visual = sim.KitProjectileVisualOwner(i, sim.LocalTeam);
                    // The hand and chain require a witnessed caster. A visible
                    // tip emerging from fog still needs an anonymous warning.
                    if (sim.KitProjectileIsHook(i) && visual.Owner>=0)continue;
                    var bolt = sim.KitProjectileAt(i);
                    var obj = EffectAt(projectiles, boltOrb, visibleProjectiles++);
                    PoseShot(obj,bolt.Position,bolt.Direction,visual.Owner);
                    PaintSkill(obj, visual.Owner, visual.Hostile);
                }
                for (int i = visibleProjectiles; i < projectiles.Count; i++)
                    if (projectiles[i].activeSelf) projectiles[i].SetActive(false);
            }
            if (fieldMarker != null)
            {
                int visibleCount=0,armedCount=0;
                for(int i=0;i<sim.KitFieldCount;i++)
                {
                    if (!sim.KitFieldVisible(i, sim.LocalTeam)) continue;
                    var zone = sim.KitFieldAt(i);
                    var obj = EffectAt(fieldMarkers, fieldMarker, visibleCount++);
                    obj.transform.position = new Vector3(zone.Center.X, .04f, zone.Center.Y);
                    obj.transform.localScale = new Vector3(zone.Radius * 2f, 1f, zone.Radius * 2f);
                    var visual = sim.KitFieldVisualOwner(i, sim.LocalTeam);
                    PaintSkill(obj,visual.Owner,visual.Hostile,SkillFieldRingLayout.Opacity(sim.KitFieldDealingDamage(i)));
                    if(sim.KitFieldArmed(i)&&boltOrb!=null)
                    {
                        var token=EffectAt(armedTrapMarkers,boltOrb,armedCount++);
                        token.transform.position=new Vector3(zone.Center.X,.3f,zone.Center.Y);
                        token.GetComponent<MeshFilter>().sharedMesh=visual.Owner<0?anonymousOrb:seedBud;
                        token.transform.localScale=Vector3.one*(visual.Owner<0?.55f:1f);
                        PaintSkill(token,visual.Owner,visual.Hostile);
                    }
                }
                for(int i=visibleCount;i<fieldMarkers.Count;i++)if(fieldMarkers[i].activeSelf)fieldMarkers[i].SetActive(false);
                for(int i=armedCount;i<armedTrapMarkers.Count;i++)if(armedTrapMarkers[i].activeSelf)armedTrapMarkers[i].SetActive(false);
            }
        }

        private static void CullOffscreenAnimation(GameObject actor, Animation animation)
        {
            // All simulation actors remain active. Only evaluation of unseen
            // model poses is skipped by Unity; visible models retain animations.
            if (animation != null) animation.cullingType = AnimationCullingType.BasedOnRenderers;
            foreach (var skin in actor.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                skin.updateWhenOffscreen = false;
        }

        private ArenaPresentation.WaveWarmup waveWarmup;
        private uint warmupUntil;
        private int firstWaveCount;

        private CreepActor NewCreepActor(int team,bool lord)
        {
            var root=Instantiate(lord?lordPrefabs[team]:creepPrefabs[team],transform);
            root.SetActive(false);
            if(!lord)root.transform.localScale*=CreepArtScale;
            var animation=root.GetComponentInChildren<Animation>(true);
            CullOffscreenAnimation(root,animation);
            animation["idle"].wrapMode=animation["run"].wrapMode=WrapMode.Loop;
            animation["attack"].wrapMode=animation["death"].wrapMode=WrapMode.Once;
            return new CreepActor{Root=root,Animation=animation,BaseScale=root.transform.localScale,Lord=lord,
                Armor=root.GetComponentInChildren<SkinnedMeshRenderer>(true)};
        }

        private void RenderCreeps(bool cameraOnly=false)
        {
            if(!cameraOnly)visibleCreepIds.Clear();
            if(mobileGovernor!=null)
            {
                lastCreepCamera=battleCamera.transform.position;
                lastCreepAspect=battleCamera.aspect;
                GeometryUtility.CalculateFrustumPlanes(battleCamera,creepCameraPlanes);
            }
            foreach (var creep in lanes.Creeps)
            {
                bool creepVisible = cameraOnly ? visibleCreepIds.Contains(creep.Id) :
                    !sim.UsesTeamVision || creep.Team == sim.LocalTeam || sim.CanSeePoint(sim.LocalTeam, creep.Position,creep.BodyRadius);
                if (creepVisible&&!cameraOnly) visibleCreepIds.Add(creep.Id);
                var point = new Vector3(creep.Position.X, .02f, creep.Position.Y);
                creepActors.TryGetValue(creep.Id,out var actor);
                bool active = actor!=null&&actor.Root.activeSelf;
                // Keep a generous spawn apron beyond the viewport and an
                // extra metre for existing actors to avoid edge flicker.
                // Never promote an unseen unit, even during a camera pan.
                if (!creepVisible || (mobileGovernor!=null &&
                    !GeometryUtility.TestPlanesAABB(creepCameraPlanes,new Bounds(point+Vector3.up,
                        Vector3.one*ArenaPresentation.CreepBoundsSize(creep.IsLord,active)))))
                {
                    // No GameObject or animation is created for a creep that
                    // has never been observed. Previously visible actors stay
                    // pooled/inactive, with no Transform or animation work.
                    if (actor!=null)
                    {
                        if (active) actor.Root.SetActive(false);
                        actor.SeenTick = sim.TickIndex;
                    }
                    continue;
                }
                if (cameraOnly&&active)continue;
                if (actor==null)
                {
                    bool lord=creep.IsLord&&lordPrefabs!=null&&lordPrefabs.Length==2;
                    var pool=lord?lordPool[creep.Team]:creepPool[creep.Team];
                    actor=pool.Count>0 ? pool.Pop() : NewCreepActor(creep.Team,lord);
                    if(!actor.Lord)DressVanguard(actor.Armor,creep.Team,creep.Kind);
                    actor.Root.SetActive(true);
                    actor.Animation.Stop();
                    actor.Animation.Play("idle");
                    actor.Position = point;
                    actor.PlayedAttack = sim.TickIndex>0?sim.TickIndex-1:0;
                    actor.RecycleAt = 0f;
                    creepActors.Add(creep.Id, actor);
                    creepTeams.Add(creep.Id, creep.Team);
                }
                if (!actor.Root.activeSelf)
                {
                    actor.Root.SetActive(true);
                    actor.Position=point;
                    actor.PlayedAttack=sim.TickIndex>0?sim.TickIndex-1:0;
                    actor.Animation.Stop();
                    actor.Animation.Play("idle");
                }
                float strideLength=active?Vector3.Distance(actor.Position,point):0;
                bool moving = (actor.Position - point).sqrMagnitude > .000001f;
                actor.Position = point;
                actor.SeenTick = sim.TickIndex;
                var forward = new Vector3(creep.Facing.X, 0f, creep.Facing.Y);
                actor.Root.transform.SetPositionAndRotation(point, Quaternion.LookRotation(forward));
                Vector3 shape=creep.Kind switch
                {
                    LaneCombat.CreepKind.Ranged=>new Vector3(.84f,1.04f,.84f),
                    LaneCombat.CreepKind.Siege=>new Vector3(1.23f,.95f,1.23f),
                    LaneCombat.CreepKind.Enhanced=>new Vector3(1.34f,1.18f,1.34f),
                    LaneCombat.CreepKind.EnhancedMelee=>new Vector3(1.18f,1.22f,1.18f),
                    LaneCombat.CreepKind.EnhancedRanged=>new Vector3(1.02f,1.2f,1.02f),
                    LaneCombat.CreepKind.Lord=>actor.Lord?new Vector3(1f,creep.LordEvolved?1.14f:1f,1f):new Vector3(2.0f,2.2f,2.0f),
                    LaneCombat.CreepKind.Summon=>new Vector3(.66f,.69f,.66f),
                    LaneCombat.CreepKind.Escort=>new Vector3(1.46f,1.33f,1.46f),
                    LaneCombat.CreepKind.Companion=>new Vector3(.81f,.66f,.81f),
                    _=>Vector3.one
                };
                actor.Root.transform.localScale=Vector3.Scale(actor.BaseScale,shape)*(creep.Banner&&!actor.Lord?1.28f:1f);
                PresentConvoy(actor,creep.Team,creep.Kind,creep.Super || creep.Empowered || creep.Banner,
                    strideLength,creep.Health,sim.TickIndex,creep.AttackTick,creep.Id,actor.Root.transform.localScale,active);
                if (creep.AttackTick > actor.PlayedAttack)
                {
                    actor.PlayedAttack = creep.AttackTick;
                    actor.Animation.CrossFade("attack",.035f);
                }
                else if (!actor.Animation.IsPlaying("attack"))
                {
                    var clip = moving ? "run" : "idle";
                    if (!actor.Animation.IsPlaying(clip))
                    {
                        actor.Animation.CrossFade(clip,.08f);
                        // Stagger the gait of adjacent soldiers without touching attack ticks.
                        if(moving && actor.Animation[clip] is {} stride)
                            stride.normalizedTime=(creep.Id*37%101)/101f;
                    }
                }
            }

            expiredCreeps.Clear();
            float now = Time.unscaledTime;
            foreach (var entry in creepActors)
            {
                var actor = entry.Value;
                if (actor.SeenTick == sim.TickIndex) continue;
                if (actor.RecycleAt == 0f)
                {
                    N2 death=default;
                    bool witnessed=actor.Root.activeSelf && lanes.TryCreepDeathCue(entry.Key,out death);
                    if(witnessed)
                    {
                        actor.Root.transform.position=new Vector3(death.X,.02f,death.Y);
                        RetireConvoy(actor,entry.Key);
                        actor.Animation.Play("death");
                    }
                    else if(actor.Root.activeSelf)actor.Root.SetActive(false);
                    actor.RecycleAt = witnessed ? now + actor.Animation["death"].length : now;
                }
                else if (now >= actor.RecycleAt || !lanes.TryCreepDeathCue(entry.Key,out _)) expiredCreeps.Add(entry.Key);
            }
            foreach (int id in expiredCreeps)
            {
                var actor = creepActors[id];
                actor.Root.SetActive(false);
                (actor.Lord?lordPool[creepTeams[id]]:creepPool[creepTeams[id]]).Push(actor);
                creepActors.Remove(id);
                creepTeams.Remove(id);
            }
        }

        private void RenderGuardian()
        {
            var boss = sim.Guardian;
            bool show=sim.CanSeeGuardian(sim.LocalTeam);
            if(!show)
            {
                if(PresentAncientFall(boss))return;
                if(guardianModel.activeSelf)guardianModel.SetActive(false);
                return;
            }
            var phase = boss.Phase;
            var tick = sim.TickIndex;
            var progress = boss.PhaseEnd > boss.PhaseStart && tick >= boss.PhaseStart
                ? Mathf.Clamp01((tick - boss.PhaseStart) / (float)(boss.PhaseEnd - boss.PhaseStart)) : 0f;
            // The arm starts its downswing before the authoritative strike.
            // Both phases meet at full extension on the impact tick.
            bool winding=phase==GuardianEncounter.Stance.Windup;
            bool striking=phase==GuardianEncounter.Stance.Impact;
            float rise=winding?Mathf.SmoothStep(0f,1f,progress/.67f):0f;
            float drop=winding?Mathf.SmoothStep(0f,1f,(progress-.67f)/.33f):0f;
            float recover=striking?1f-Mathf.SmoothStep(0f,1f,progress):0f;
            float swing=rise-2f*drop-recover;
            float brace=rise-drop+recover;
            bool awake=phase==GuardianEncounter.Stance.Ready || winding || striking;
            float fatigue=awake?Mathf.Clamp01(1f-1.6f*boss.Health/Mathf.Max(boss.MaxHealth,1f)):0;
            float breath=awake && ArtMotion ? Mathf.Sin(tick*.10f)*(1f+.56f*fatigue) : 0f;
            float scan=awake && ArtMotion && !winding && !striking ? Mathf.Sin(tick*.047f)*5.5f : 0f;
            float bob=breath*.035f-.052f*brace-.045f*fatigue;
            if(guardianArm!=null)guardianArm.localRotation=restArm*Quaternion.Euler(-48f*swing,0,11f*swing);
            if(guardianLeft!=null)guardianLeft.localRotation=restLeft*Quaternion.Euler(22f*swing,0,-13f*brace);
            if(guardianChest!=null)guardianChest.localRotation=restChest*Quaternion.Euler(-10f*swing-2.6f*breath+4f*fatigue,11f*swing+scan*.4f,4f*brace);
            if(guardianHead!=null)guardianHead.localRotation=restHead*Quaternion.Euler(5f*swing+3f*breath-2f*fatigue,-8f*swing+scan,-.36f*scan);
            if (boss.Alive)
            {
                var f = new Vector3(Mathf.Cos(boss.Facing), 0, Mathf.Sin(boss.Facing));
                guardianModel.transform.SetPositionAndRotation(new Vector3(boss.Position.X, guardianFloor + bob, boss.Position.Y), Quaternion.LookRotation(f));
            }
            if (!guardianModel.activeSelf) guardianModel.SetActive(true);
            PresentAncient(boss);
        }

        private void DrawGuardian(GUIStyle style)
        {
            var boss = sim.Guardian;
            if (Event.current.type == EventType.Repaint)
            {
                var c = GUI.color;
                bool visibleBoss = sim.CanSeeGuardian(sim.LocalTeam);
                if (boss.Alive && visibleBoss)
                {
                    var anchor = battleCamera.WorldToScreenPoint(new Vector3(boss.Position.X, 3.9f, boss.Position.Y));
                    if (anchor.z > 0)
                    {
                        var bar = new Rect(anchor.x - 56 * Scale, Screen.height - anchor.y, 112 * Scale, 8 * Scale);
                        GUI.color = Color.black;
                        GUI.DrawTexture(bar, Texture2D.whiteTexture);
                        GUI.color = new Color(.93f, .73f, .32f);
                        bar.width *= boss.Health / boss.MaxHealth;
                        GUI.DrawTexture(bar, Texture2D.whiteTexture);
                    }
                }
                if (visibleBoss && (boss.Phase == GuardianEncounter.Stance.Windup || boss.Phase == GuardianEncounter.Stance.Impact))
                {
                    var angle = boss.Balance.attack_half_angle_deg * Mathf.Deg2Rad;
                    var reach = boss.Balance.attack_range;
                    var center = AimScreen(boss.Position);
                    const int steps = 30;
                    var previousPoint = center;
                    GUI.color = boss.Phase == GuardianEncounter.Stance.Windup
                        ? new Color(1f, .32f, .15f, .85f) : new Color(1f, .67f, .29f, .8f);
                    for (int i = 0; i <= steps; i++)
                    {
                        float a = boss.Facing - angle + (2f * angle * i / steps);
                        var point = AimScreen(boss.Position + new N2(Mathf.Cos(a), Mathf.Sin(a)) * reach);
                        DrawAimLine(previousPoint, point);
                        previousPoint = point;
                    }
                    DrawAimLine(previousPoint, center);
                }
                GUI.color = c;
            }
            var reward = boss.Reward(sim.LocalTeam);
            int seconds = Mathf.CeilToInt(Mathf.Max(0f, (float)boss.NextSpawn - sim.TickIndex) / MatchMotion.TickRate);
            bool threatened = sim.GuardianDangerFor(CameraSubjectIndex);
            bool wave = false, banner = false;
            foreach (var creep in lanes.Creeps)
            {
                if(creep.Team!=sim.LocalTeam||(!creep.Empowered&&!creep.IsLord)||creep.Health<=0f||creep.Route!=reward.Route)continue;
                wave = true;
                banner|=creep.Banner||creep.IsLord;
            }
            bool rival=boss.LastWinningTeam!=sim.LocalTeam&&
                boss.RecentCapture(sim.TickIndex,GuardianBrief.CaptureNoticeSeconds);
            var phase = GuardianBrief.Resolve(boss.Alive, seconds, threatened, reward.Selecting,
                reward.Remaining, wave, banner, rival);
            string clock = $"{seconds / 60:00}:{seconds % 60:00}";
            string routeLabel = Label(GuardianBrief.RouteKey(reward.Route, blessingRouteCount));
            string prompt = phase switch
            {
                GuardianBrief.Phase.Soon => Label("UNITY_GUARDIAN_SOON").Replace("{0}", clock),
                GuardianBrief.Phase.Available => Label("UNITY_GUARDIAN_AVAILABLE"),
                GuardianBrief.Phase.Danger => Label("UNITY_GUARDIAN_DANGER"),
                GuardianBrief.Phase.Choose => Label("UNITY_GUARDIAN_CHOOSE").Replace("{0}",
                    Mathf.CeilToInt(Mathf.Max(0f, (float)reward.Deadline - sim.TickIndex) / MatchMotion.TickRate).ToString()),
                GuardianBrief.Phase.Push => Label("UNITY_GUARDIAN_PUSH").Replace("{0}", routeLabel),
                GuardianBrief.Phase.Banner => Label("UNITY_GUARDIAN_BANNER").Replace("{0}", routeLabel),
                GuardianBrief.Phase.Rival => Label("UNITY_GUARDIAN_RIVAL"),
                _ => Label("BATTLE_GUARDIAN_CLOCK").Replace("%s", clock)
            };
            if(boss.LordMode)
            {
                if(sim.Neutrals is {CoordinatedTurtle:true,TurtleFinished:false} early)
                {
                    uint next=early.TurtleNextSpawn;
                    if(next==0)prompt=Label("UNITY_TURTLE_AVAILABLE");
                    else
                    {
                        int t=Mathf.CeilToInt(Mathf.Max(0f,(float)next-sim.TickIndex)/MatchMotion.TickRate);
                        prompt=Label("UNITY_TURTLE_SOON").Replace("{0}",$"{t/60:00}:{t%60:00}");
                    }
                }
                else prompt=phase switch
                {
                    GuardianBrief.Phase.Soon=>Label("UNITY_LORD_SOON").Replace("{0}",clock),
                    GuardianBrief.Phase.Available=>Label("UNITY_LORD_AVAILABLE"),
                    GuardianBrief.Phase.Danger=>Label("UNITY_LORD_DANGER"),
                    GuardianBrief.Phase.Push or GuardianBrief.Phase.Banner=>Label("UNITY_LORD_PUSH").Replace("{0}",routeLabel),
                    GuardianBrief.Phase.Rival=>Label("UNITY_LORD_RIVAL"),
                    _=>Label("UNITY_LORD_SOON").Replace("{0}",clock)
                };
            }
            var noteStyle=guardianNoteStyle??=new GUIStyle(style){wordWrap=true,clipping=TextClipping.Clip};
            noteStyle.fontSize=Mathf.Max(11,Mathf.RoundToInt(17f*Scale));
            noteStyle.normal.textColor=phase==GuardianBrief.Phase.Danger?new Color(1f,.69f,.61f):style.normal.textColor;
            var panel=BattleHud.Bounds(Fight.Objective);
            float width=panel.width;
            // Only a deliberate, stationary hold borrows the objective banner.
            // Dragging resumes normal combat UI. Never cover a reward choice.
            if(!ReadOnlyView && phase!=GuardianBrief.Phase.Danger && aimingFinger>=0 && !reward.Selecting && !sim.Ended &&
                sim.PlayerAt(playerIndex).Alive && Time.unscaledTime-aimStarted>=.36f &&
                AimVector().LengthSquared()<.000001f && !OverAimCancel())
            {
                if(aimHintText==null)PrepareSkillHint();
                panel.height=101f*Scale;
                BattleHud.Fill(panel,new Color(.02f,.08f,.11f,.88f));
                BattleHud.Text(new Rect(panel.x,panel.y,width,26f*Scale),aimHintTitle,
                    Mathf.RoundToInt(16f*Scale),BattleHud.Amber);
                noteStyle.fontSize=Mathf.Max(10,Mathf.RoundToInt(15f*Scale));
                noteStyle.normal.textColor=Color.white;
                GUI.Label(new Rect(panel.x+9f*Scale,panel.y+24f*Scale,width-18f*Scale,47f*Scale),aimHintText,noteStyle);
                PickerText(new Rect(panel.x+5*Scale,panel.y+71*Scale,width-10*Scale,28*Scale),
                    Label("UX_HOLD_RELEASE"),16,Scale,SeaGlass,TextAnchor.MiddleCenter);
                return;
            }
            bool danger=phase==GuardianBrief.Phase.Danger;
            BattleHud.Fill(panel,danger?new Color(.31f,.07f,.04f,.93f):new Color(.017f,.061f,.099f,.78f));
            BattleHud.Fill(new Rect(panel.x,panel.yMax-2*Scale,panel.width,2*Scale),danger?Red:BattleHud.Cyan);
            if (!ReadOnlyView && !danger && !reward.Selecting && minimap.ArmedSignal!=TacticalSignalKind.None)
            {
                noteStyle.normal.textColor=BattleMinimap.SignalColor(minimap.ArmedSignal);
                prompt=placingRally!=RallyAction.None?Label("RALLY_PLACE"):Label("HUD_SIGNAL_PLACE").Replace("{0}",SignalName(minimap.ArmedSignal));
            }
            else if(!ReadOnlyView && !danger && !reward.Selecting && sim.TickIndex<mapNoticeUntil)
                prompt=mapNotice;
            GUI.Label(panel, prompt, noteStyle);

            if (reward.Selecting && !ReadOnlyView)
            {
                var button=guardianButtonStyle??=new GUIStyle(GUI.skin.button){wordWrap=true};
                button.fontSize=Mathf.Max(10,Mathf.RoundToInt(15f*Scale));
                for (int i = 0; i < blessingRouteCount; i++)
                {
                    var rect = BlessingButton(i);
                    var name = Label(GuardianBrief.RouteKey(i, blessingRouteCount));
                    // Touch goes through RouteTap, not Unity's touch-to-mouse synthesis.
                    if (Application.isMobilePlatform || Input.touchCount > 0) GUI.Box(rect, name, button);
                    else if (GUI.Button(rect, name, button)) QueueBlessing(i, reward.Deadline);
                }
            }
        }

        private GUIStyle battleLabelStyle,guardianNoteStyle,guardianButtonStyle;

        private void OnGUI()
        {
            if(projectedQa!=null){DrawProjectedQa();return;}
            if (academy != null) { DrawAcademy(); return; }
            if(epochCard && championPanel){DrawEpochCard();return;}
            if (sim == null)
            {
                if(practice!=null)DrawPractice();
                else DrawLobby();
                return;
            }
            if(sim.Expedition!=null && (courseIntro || sim.Ended)){DrawCourseScene();return;}
            if(DrawIntroduction())return;
            if(practice!=null&&(practicePanel||sim.Ended)){DrawPractice();return;}
            if(!ReadOnlyView&&!matchPaused&&economyOverlay.IsOpen&&!sim.Ended)
            {
                economyOverlay.Draw(Scale,sim,playerIndex,Label,skillLabels);
                if(!economyOverlay.IsOpen)SyncShopPause();
                return;
            }
            battleLabelStyle ??= new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold
            };
            var style = battleLabelStyle;
            style.fontSize = Mathf.RoundToInt(24 * Scale);
            if(flowLeaving)return;
            if(replayPlayback?.Diverged==true){DrawReplayFailure();return;}
            if(DrawDirectorOverlay())return;
            if(matchPaused){DrawMatchPause();return;}
            if (sim.Ended)
            {
                bool enabled = GUI.enabled;
                if(DrawFinalFilm())return;
                GUI.enabled = enabled && conclusion.AcceptInput(Time.unscaledTimeAsDouble,
                    Input.touchCount!=0 || Input.GetMouseButton(0));
                try { DrawResult(); }
                finally { GUI.enabled = enabled; }
                return;
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            DrawVisionDebug();
#endif
            DrawLaneCombatFeedback();
            DrawSkillFeedback();
            DrawSkillAim();
            if(sim.Expedition==null)neutralView.Draw(sim, battleCamera, Scale, CameraSubjectIndex, Label);
            if(Event.current.type==EventType.Repaint) DrawHeroBars();
            if(sim.Expedition==null)DrawGuardian(style);
            else DrawStoneWarning();
            if(aimingFinger<0&&!minimap.Expanded&&!sim.Guardian.Reward(sim.LocalTeam).Selecting &&
                sim.Upgrades?.Pending(playerIndex)==null) DrawStoryOpening();
            if(Event.current.type==EventType.Repaint){DrawTraitStatus();DrawFightVitals();DrawFieldForecast();}
            var seconds = (int)sim.TickIndex / MatchMotion.TickRate;
            var score=BattleHud.Bounds(Fight.Score);
            var center=score.center.x;
            var y=score.y;
            var matchTime = new Rect(center - 48 * Scale, y, 96 * Scale, score.height);
            var blueScore = new Rect(score.x, y, matchTime.x-score.x, score.height);
            var redScore = new Rect(matchTime.xMax, y, score.xMax-matchTime.xMax, score.height);
            var scoreSize = Mathf.RoundToInt(23 * Scale);
            BattleHud.Crests(score);
            BattleHud.Text(new Rect(blueScore.x,blueScore.y,blueScore.width,31*Scale),sim.Score(0).ToString(),scoreSize,BattleHud.Cyan);
            if(sim.Expedition==null)DrawPublicAliveMeter(blueScore,sim.PublicAliveCount(0),Blue);
            BattleHud.Text(matchTime, $"{seconds / 60:00}:{seconds % 60:00}", scoreSize, Color.white);
            BattleHud.Text(new Rect(redScore.x,redScore.y,redScore.width,31*Scale),sim.Score(1).ToString(),scoreSize,new Color(1,.54f,.50f));
            if(sim.Expedition==null)DrawPublicAliveMeter(redScore,sim.PublicAliveCount(1),Red);
            if(sim.Expedition==null)DrawMoments();
            else DrawCourseHud(score);
            if(sim.Watch!=null||watchMapError)DrawRiverWatch(score);
            DrawDossier();
            minimap.GuideRole=ReadOnlyView?null:sim.PositionRole(playerIndex);
            if (seconds < 90 && score.x-150*Scale>Fight.MapTool(0).Right && minimap.GuideRole is ArenaRole position)
                BattleHud.Text(new Rect(score.x - 150 * Scale, y, 142 * Scale, score.height),
                    PositionLabel(position), Mathf.RoundToInt(14 * Scale), BattleHud.Amber);
            if (!string.IsNullOrEmpty(qaFpsLabel))
            {
                var fps = BattleHud.Bounds(Fight.Fps);
                BattleHud.Fill(fps, new Color(.02f,.06f,.10f,.83f));
                PickerText(fps,Time.unscaledTime<markDisplay?(markSaved?"✓":"×"):qaFpsLabel,17,Scale,SeaGlass,TextAnchor.MiddleCenter);
            }
            if (!ReadOnlyView && sim.RecallEnabled && !sim.Ended && sim.PlayerAt(playerIndex).Alive)
            {
                var state = sim.RecallStatus(playerIndex);
                var timer = state.End > sim.TickIndex ? state.End : state.Ready;
                var label = Label("BATTLE_RECALL");
                if (timer > sim.TickIndex)
                    label += $"  {(timer - sim.TickIndex) / (float)MatchMotion.TickRate:0.0}";
                var recall = RecallButton;
                BattleHud.Fill(recall,new Color(.02f,.06f,.10f,.77f));
                DrawSigil(new Rect(recall.center.x - 22 * Scale, recall.y, 44 * Scale, 44 * Scale),
                    ArenaPresentation.Recall,BattleHud.Cyan,state.End > sim.TickIndex);
                BattleHud.Text(new Rect(recall.x, recall.y + 45 * Scale, recall.width, 18 * Scale), label,
                    Mathf.RoundToInt(13 * Scale), Color.white);
                if (state.End > sim.TickIndex)
                {
                    var r = RecallButton;
                    r.y += r.height - 3 * Scale;
                    r.height = 3 * Scale;
                    r.width *= 1f - (state.End - sim.TickIndex) / (float)state.Duration;
                    GUI.DrawTexture(r, Texture2D.whiteTexture);
                }
            }
            if(!ReadOnlyView&&sim.PlayerAt(playerIndex).Alive)
            {
                DrawPlanUtilities(sim.BattleSpell(playerIndex),sim.TickIndex,sim.SpellReady(playerIndex),
                    sim.RegenReady(playerIndex),sim.VeilReady(playerIndex),sim.JungleSpellProgress(playerIndex));
                var originalColor=GUI.color;
                GUI.color=BattleHud.ControlTint(originalColor,0);
                DrawSigil(AttackButton,ArenaPresentation.Attack,BattleHud.Amber,attackHeld);
                GUI.color=originalColor;
                DrawTargetActions();
                GUI.color=BattleHud.ControlTint(originalColor,3);
                DrawBattleSkill(1, BoltButton);
                GUI.color=BattleHud.ControlTint(originalColor,4);
                DrawBattleSkill(2, ChainButton);
                GUI.color=BattleHud.ControlTint(originalColor,5);
                DrawBattleSkill(3, FieldButton);
                GUI.color=BattleHud.ControlTint(originalColor,6);
                if(aimingFinger>=0)DrawAimCancel();
                GUI.color=BattleHud.ControlTint(originalColor,7);
                if (Application.isMobilePlatform || stick >= 0)
                    BattleHud.Stick(touchOrigin, stickDirection, stick >= 0,academyLeft);
                GUI.color=originalColor;
            }
            var mapBase=GUI.color;
            if(!ReadOnlyView)GUI.color=BattleHud.ControlTint(mapBase,8);
            minimap.Draw(BattleMinimap.Bounds(Scale,minimap.Expanded), Scale, sim, lanes, CameraSubjectIndex, Blue, Red, visibleCreepIds,battleCamera,!ReadOnlyView);
            DrawMapUtilities();
            GUI.color=mapBase;
            if(ReadOnlyView)DrawReadOnlyControls();
            else
            {
                if(aimingFinger>=0)economyOverlay.HideForecast();
                if(sim.Training?.Scout==null)economyOverlay.Draw(Scale, sim, playerIndex, Label, skillLabels);
                if(economyOverlay.IsOpen){SyncShopPause();return;}
                if(practice==null)DrawMatchPauseButton();
            }
            DrawPractice();
        }

        private void DrawPublicAliveMeter(Rect bounds,int alive,Color tint)
        {
            for(int i=0;i<MatchMotion.TeamSize;i++)
            {
                float s=Scale;
                var point=new Vector2(bounds.center.x+(i-2)*11*s,bounds.yMax-7*s);
                var face=new Rect(point.x-4*s,point.y-3*s,8*s,6*s);
                bool up=i<alive;
                BattleHud.Fill(face,up?tint:new Color(.22f,.26f,.31f));
                BattleHud.Fill(new Rect(face.x,face.y,face.width,Mathf.Max(1f,1.5f*s)),
                    up?new Color(.97f,.98f,1f,.76f):new Color(.49f,.52f,.56f));
                if(up)BattleHud.Fill(new Rect(point.x-2*s,face.yMax,4*s,2*s),tint);
            }
        }

        private void QueueHeroBar(int seat,Vector3 above,float scale)
        {
            // Exclude off-screen actors before packing. Neither a name nor a
            // shift in a visible bar may signal an unseen enemy.
            if(!(scale>0f) || above.z<=0 || above.x<0 || above.x>Screen.width ||
                above.y<0 || above.y>Screen.height+32*scale)return;
            heroBars.Add(seat,above.x/scale,(Screen.height-above.y)/scale);
        }

        private void PackHeroBars(int focus,float scale)
        {
            if(!(scale>0f))return;
            var safe=BattleHud.SafeArea;
            float header=projectedQa!=null?52:sim.Guardian.Reward(sim.LocalTeam).Selecting?170:110;
            heroBars.Pack(focus,safe.xMin/scale,safe.xMax/scale,safe.yMin/scale+header,safe.yMax/scale-116);
        }

        private void CoverBadge(Rect hp,float scale,BadgeSlot slot,bool concealed)
        {
            var center=slot==BadgeSlot.Level ? new Vector2(hp.x-11*scale,hp.center.y) :
                new Vector2(hp.center.x,hp.y+(slot==BadgeSlot.Below?30:-20)*scale);
            var eye=BattleHud.Centered(center,22*scale);
            BattleHud.Fill(eye,new Color(.025f,.045f,.06f,.82f),true);
            if(concealed)BattleHud.Symbol(eye,"concealed",new Color(.72f,1f,.93f));
            else BattleHud.Symbol(eye,"exposed",new Color(1f,.70f,.25f));
        }

        private void DrawTraitStatus()
        {
            if(ReadOnlyView||!sim.PlayerAt(playerIndex).Alive||localKit==null)return;
            var trait=sim.TraitView(playerIndex);
            string time=trait.Remaining.ToString("0.0")+" s";
            string text=localKit.id switch
            {
                "mgla"=>VeilLabel(sim.Veil(playerIndex)),
                "granit" when trait.Guard||trait.Prevented>0f=>Label("TRAIT_GUARD")+(trait.Guard?" 30%":" 0%")+" · "+trait.Prevented.ToString("0"),
                "ratibor"=>(trait.Count==3?"4/4 ★":trait.Count+"/4")+" · "+Label("TRAIT_GUARD")+
                    (trait.Remaining>0f?" "+time:" ✓")+(trait.Guard?" · 12%":""),
                "omela" when trait.Remaining>0f=>Label("TRAIT_TRAP")+" · "+time,
                "gorn" when trait.Barrier<0=>Label("TRAIT_BARRIER_BLOCKED"),
                "gorn" when trait.Remaining>0f=>Label("TRAIT_BARRIER")+" · "+time,
                "tikhon" when aimingFinger>=0&&aimingSkill==1&&!OverAimCancel()=>HealingBalance(),
                "tikhon" when trait.Triggered=>Label("TRAIT_RESCUE"),
                "iskra" or "asteria" when trait.Count>0=>trait.Count+"/3 · "+time,
                "lada" when trait.Count>0=>trait.Count+"/4 · "+time,
                "veya" when trait.Count>0=>trait.Count+"/5 · "+time,
                "strizh" when trait.Remaining>0f=>"1 m · "+time,
                "klin" when trait.Triggered=>"HP ≤ 30% · +18%",
                _=>""
            };
            if(trait.Triggered)text="★ "+text;
            bool danger=sim.Neutrals?.InvasionDamageFactor(sim,playerIndex,sim.TickIndex)>1f;
            if(danger)text=Label("UNITY_INVASION_DANGER");
            if(text.Length==0)return;
            var safe=BattleHud.SafeArea;
            var panel=new Rect(safe.xMax-354*Scale,safe.y+190*Scale,342*Scale,36*Scale);
            BattleHud.Fill(panel,new Color(.02f,.06f,.10f,.78f));
            BattleHud.Text(panel,text,Mathf.RoundToInt((danger?13:15)*Scale),danger?new Color(1f,.57f,.37f):trait.Triggered?BattleHud.Amber:BattleHud.Cyan);
        }

        private string HealingBalance()
        {
            var forecast=sim.HealPreview(1);
            return forecast.Pool>0f?Label("TRAIT_HEAL_LEFT")+$" {forecast.Unassigned:0}/{forecast.Pool:0}":"";
        }

        private void DrawHeroBars()
        {
            economyOverlay.PlaceXpBar(default);
            heroBars.Begin();
            float hudScale=Scale;
            for (var i = 0; i < proxies.Length; i++)
            {
                var frame = sim.PlayerAt(i);
                if (!frame.Alive)continue;
                if (!sim.CanSeeHero(sim.LocalTeam, i)) continue;
                float top=sim.Expedition is { Giant:true } boss && i==boss.Rival ? 4.12f : 2.1f*HeroArtScale;
                var above = battleCamera.WorldToScreenPoint(proxies[i].transform.position + Vector3.up * top);
                QueueHeroBar(i,above,hudScale);
            }
            PackHeroBars(CameraSubjectIndex,hudScale);
            for(int i=0;i<proxies.Length;i++)
            {
                if(!heroBars.Get(i,out var center))continue;
                var frame=sim.PlayerAt(i);
                var hp=new Rect((center.X-47)*hudScale,center.Y*hudScale,94*hudScale,9*hudScale);
                var healthColor = i == CameraSubjectIndex ? new Color(.55f, .94f, .27f) : frame.Hero.Spec.Team == sim.LocalTeam ? Blue : Red;
                float progress=-1f;
                if(!ReadOnlyView && i==playerIndex && sim.Economy is { Enabled:true } wallet)
                {
                    int level=wallet.Level(i);
                    double floor=wallet.XpForLevel(level),next=wallet.XpForLevel(level+1);
                    if(next>floor && !double.IsInfinity(next))
                    {
                        progress=Mathf.Clamp01((float)((wallet.Xp(i)-floor)/(next-floor)));
                        economyOverlay.PlaceXpBar(new Rect(hp.x,hp.y-6*hudScale,hp.width,26*hudScale));
                    }
                }
                BattleHud.Health(hp,frame.Health/sim.MaxHealth(i),healthColor,hudScale,progress,i==CameraSubjectIndex);
                DrawWound(i,hp,Mathf.Clamp01(frame.Health / sim.MaxHealth(i)));
                for (int notch = 1; notch <= 3; notch++)
                    BattleHud.Fill(new Rect(hp.x + notch * hp.width / 4, hp.y, hudScale, hp.height), new Color(.04f, .07f, .08f, .56f));
                bool hasStatus=BattleHud.StatusBadges(hp,hudScale,sim.VisualStatus(i));
                int control=sim.VisibleControlTicks(i);
                if(control>0)
                {
                    var clock=new Rect(hp.xMax-44*hudScale,hp.yMax+2*hudScale,44*hudScale,17*hudScale);
                    BattleHud.Fill(clock,new Color(.1f,.04f,.02f,.95f));
                    BattleHud.Text(clock,(control/30f).ToString("0.0"),Mathf.RoundToInt(13*hudScale),BattleHud.Amber);
                }
                if(sim.Neutrals is {} jungle)
                {
                    // Keep all three indicators inside the packed 144 × 29 slot.
                    float y=hp.y+(hasStatus?15f:0f)*hudScale,h=(hasStatus?3f:9f)*hudScale;
                    if(jungle.PurpleUntil(i)>sim.TickIndex)
                        BattleHud.Fill(new Rect(hp.xMax+3f*hudScale,y,5f*hudScale,h),new Color(.72f,.42f,1f));
                    if(jungle.OrangeUntil(i)>sim.TickIndex)
                        BattleHud.Fill(new Rect(hp.xMax+10f*hudScale,y,5f*hudScale,h),new Color(1f,.45f,.16f));
                    if(jungle.TurtleBuffUntil(i)>sim.TickIndex)
                        BattleHud.Fill(new Rect(hp.xMax+17f*hudScale,y,5f*hudScale,h),
                            frame.Shield>0f?new Color(.35f,.92f,.9f):new Color(.24f,.45f,.5f));
                }
                if (frame.Shield > 0)
                    BattleHud.Fill(new Rect(hp.x, hp.y - 5 * hudScale,
                        hp.width * Mathf.Clamp01(frame.Shield / sim.MaxHealth(i)), 3 * hudScale), new Color(.75f, .9f, 1f));
                bool inCover=i==CameraSubjectIndex && frame.Hero.Spec.Team==sim.LocalTeam && sim.InBrush(i);
                var slot=inCover ? heroBars.CoverBadgeSlot(i,BattleHud.SafeArea.yMin/hudScale,
                    BattleHud.SafeArea.yMax/hudScale) : BadgeSlot.Below;
                if (slot!=BadgeSlot.Above && heroBars.CaptionFits(i) && hp.y>BattleHud.SafeArea.yMin+137*hudScale)
                {
                    var name=new Rect(hp.center.x-62*hudScale,hp.y-25*hudScale,124*hudScale,19*hudScale);
                    if(chronicleSlots!=null)
                    {
                        BattleHud.Symbol(new Rect(name.x,name.y,17*hudScale,17*hudScale),ClassGlyph(i),healthColor);
                        name.x+=18*hudScale;name.width-=18*hudScale;
                    }
                    BattleHud.Text(name,resultNames[i],Mathf.RoundToInt(14*hudScale),
                        i==CameraSubjectIndex?new Color(1f,.91f,.58f):Color.white);
                }
                if(inCover)CoverBadge(hp,hudScale,slot,sim.IsConcealedByBrush(i));
                if (slot!=BadgeSlot.Level && sim.Economy is MatchEconomy economy)
                {
                    var badge = BattleHud.Centered(new Vector2(hp.x - 11 * hudScale, hp.center.y), 26 * hudScale);
                    BattleHud.Fill(badge, new Color(.025f, .045f, .06f, .98f), true);
                    BattleHud.Bezel(badge,i==playerIndex?BattleHud.Amber:healthColor);
                    int level=economy.Level(i);
                    if(levelText[i]==null || shownLevels[i]!=level)
                    {
                        shownLevels[i]=level;levelText[i]=level.ToString();
                    }
                    BattleHud.Text(badge,levelText[i],Mathf.RoundToInt(14*hudScale),healthColor);
                }
            }
        }

        private void DrawSkillShortage(Rect rect,SkillPool pool)
        {
            var shade=new Rect(rect.x,rect.center.y-12*Scale,rect.width,24*Scale);
            BattleHud.Fill(shade,new Color(.03f,.06f,.11f,.95f));
            PickerText(shade,PoolName(pool),15,Scale,BattleHud.Amber,TextAnchor.MiddleCenter);
        }

        private void DrawLockedSkill(Rect rect, int unlock)
        {
            float h = Mathf.Min(rect.height,28*Scale);
            var stripe = new Rect(rect.x,rect.center.y-h*.5f,rect.width,h);
            BattleHud.Fill(stripe,new Color(.012f,.026f,.044f,.95f));
            PickerText(stripe,Label("BATTLE_FINAL_LEVEL").Replace("%d",unlock.ToString()),
                17,Scale,LobbyCream,TextAnchor.MiddleCenter);
        }

        private void DrawBattleSkill(int slot, Rect rect)
        {
            if (Event.current.type != EventType.Repaint) return;
            float remaining = sim.SkillCooldown(slot);
            var tint = slot == 3 ? BattleHud.Amber : BattleHud.Cyan;
            int icon = ArenaPresentation.SkillIcon(localKit.id,slot);
            DrawSigil(rect,icon,tint,(aimingFinger >= 0 && aimingSkill == slot) || skillBuffer.Slot==slot,remaining,
                skillCycle[slot-1],localKit.skills[slot-1].kind,slot);
            if (!sim.SkillUnlocked(playerIndex,slot)) DrawLockedSkill(rect,sim.SkillUnlockLevel(slot));
            else if(remaining<=0f&&!sim.CanFundSkill(playerIndex,slot))DrawSkillShortage(rect,sim.ResourceKind(playerIndex));
            else if(remaining<=0f)ReadyGlint(rect,slot,tint);
            float captionWidth = slot==3?106*Scale:rect.width+32*Scale;
            BattleHud.SkillCaption(new Rect(rect.center.x - captionWidth * .5f, rect.yMax + 2 * Scale, captionWidth, 17 * Scale),
                skillLabels[slot - 1], Mathf.RoundToInt(13 * Scale), Color.white,slot,academyLeft);
            DrawRefusal(slot,rect);
        }
    }
}
