using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        // Device-only ring. Store counters and the visible target class, never player identifiers,
        // other screen contents, world coordinates, credentials or undisclosed actors.
        private struct FrameNote
        {
            internal double At;
            internal uint Tick;
            internal float Frame;
            internal int Slot,Target,Touches,Visible,Pressed;
        }
        private readonly FrameNote[] notes=new FrameNote[2400];
        private int noteEnd,noteCount,markFinger=-1;
        private double markStart;
        private float markDisplay;
        private bool markSaved;
        private readonly double[] gestureStart=new double[3];
        private readonly int[] gestureMiss=new int[3],gestureSeen=new int[3],gestureCount=new int[3];
        private readonly float[,] inputMs=new float[3,100];
        private int gesturePauses;
        private static void MeasureProcessRss(DeviceStressRun stress)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if(!stress.DueRss)return;
            long rss=0;
            try
            {
                using var input=new System.IO.StreamReader("/proc/self/status");
                while(input.ReadLine() is string line)
                {
                    if(!line.StartsWith("VmRSS:",StringComparison.Ordinal))continue;
                    rss=DeviceStressRun.ParseRss(line);break;
                }
            }
            catch(Exception e)when(e is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException){}
            stress.MemoryRss(rss);
#endif
        }
        // Android uptime and Unity time have different epochs. Use only a
        // native duration and a Unity duration, never subtract these clocks.
        private long[] contactClock=new long[10];
        private readonly int[] androidAge=new int[3];
        private readonly int[,] dispatchAge=new int[3,100];
        private readonly int[,] sampleFrame=new int[3,100];
        private readonly uint[,] sampleTick=new uint[3,100];
        private readonly int[] startFrame=new int[3];
        private readonly uint[] startTick=new uint[3];
        private readonly int[,] beginFrame=new int[3,100];
        private readonly uint[,] beginTick=new uint[3,100];
#if UNITY_ANDROID && !UNITY_EDITOR
        private AndroidJavaClass touchClock;
        private int touchOwner;
        private bool clockUnavailable;
        private void ObserveTouches(bool active)
        {
            if(clockUnavailable||active==(touchClock!=null))return;
            try
            {
                using var unity=new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity=unity.GetStatic<AndroidJavaObject>("currentActivity");
                if(active)
                {
                    touchClock=new AndroidJavaClass("ru.moblg.arena.updater.ArenaTouchClock");
                    touchOwner=touchClock.CallStatic<int>("start",activity);
                }
                else touchClock.CallStatic("stop",activity,touchOwner);
            }
            catch(AndroidJavaException){clockUnavailable=true;}
            finally
            {
                if(!active||clockUnavailable){touchClock?.Dispose();touchClock=null;}
            }
        }
        private long ContactTime(Touch t)
        {
            if(touchClock==null||Screen.width<=0||Screen.height<=0)return 0;
            int kind=t.phase==TouchPhase.Began?0:t.phase==TouchPhase.Moved?1:t.phase==TouchPhase.Ended?2:
                t.phase==TouchPhase.Canceled?3:-1;
            if(kind<0)return 0;
            try{return touchClock.CallStatic<long>("read",t.fingerId,kind,t.position.x/Screen.width,1f-t.position.y/Screen.height);}
            catch(AndroidJavaException){ObserveTouches(false);clockUnavailable=true;return 0;}
        }
#else
        private void ObserveTouches(bool active){}
        private long ContactTime(Touch t)=>0;
#endif
        private System.Numerics.Vector2 moveLatencyStart;
        private void BeginLatency(int kind,int index)
        {
            if(!RecordableQaFrame||spectatorMode||sim.Expedition!=null)return;
            if(gestureStart[kind]>0)gestureMiss[kind]++;
            if(kind==0)moveLatencyStart=sim.PlayerAt(playerIndex).Hero.Position;
            long mark=orderedTouches[index].phase==TouchPhase.Began?contactClock[index]:ContactTime(orderedTouches[index]);
            androidAge[kind]=mark>0?(int)(mark&1023):-1;
            startFrame[kind]=Time.frameCount;startTick[kind]=sim.TickIndex;
            gestureStart[kind]=Time.realtimeSinceStartupAsDouble;
            gestureSeen[kind]++;
        }
        private void TickLatency()
        {
            for(int k=0;k<3;k++)
            {
                if(gestureStart[k]<=0)continue;
                double elapsed=(Time.realtimeSinceStartupAsDouble-gestureStart[k])*1000;
                if(elapsed>200){gestureMiss[k]++;gestureStart[k]=0;continue;}
                if(k==0&&sim.PlayerAt(playerIndex).Hero.Position==moveLatencyStart)continue;
                if(k==1&&sim.LocalDashDelta==System.Numerics.Vector2.Zero)continue;
                if(k==2&&aimingFinger>=0)continue;
                if(gestureCount[k]<100)
                {
                    int i=gestureCount[k]++;
                    inputMs[k,i]=(float)elapsed;
                    dispatchAge[k,i]=androidAge[k];
                    beginFrame[k,i]=startFrame[k];beginTick[k,i]=startTick[k];
                    sampleFrame[k,i]=Time.frameCount;sampleTick[k,i]=sim.TickIndex;
                }
                gestureStart[k]=0;
            }
        }
        private void SuspendLatency()
        {
            if(!qaApplicationFocused||qaApplicationPaused)
            {
                gesturePauses++;
                for(int k=0;k<3;k++)if(gestureStart[k]>0){gestureMiss[k]++;gestureStart[k]=0;}
                markFinger=-1;
            }
        }
        private void SampleNote(float delta)
        {
            if(sim.PlayerCount!=10||sim.Expedition!=null)return;
            var target=attackPointer.Active?pressedTarget:selectedTarget;
            int disclosed=target.Active&&sim.AttackPreview(playerIndex,target,out _,out _)?(int)target.Mode:0;
            notes[noteEnd]=new FrameNote{At=Time.realtimeSinceStartupAsDouble,Tick=sim.TickIndex,Frame=delta*1000,
                Slot=skillBuffer.Slot,Target=disclosed,Touches=Input.touchCount,Visible=visibleCreepIds?.Count??0,
                Pressed=attackPressed?1:0};
            noteEnd=(noteEnd+1)%notes.Length;
            noteCount=Math.Min(noteCount+1,notes.Length);
        }
        private bool HandlePerformanceMark(Touch touch,Vector2 point)
        {
            if(sim==null||sim.Expedition!=null||!RecordableQaFrame||string.IsNullOrEmpty(qaFpsLabel))return false;
            var rect=BattleHud.Bounds(Fight.Fps);
            if(touch.phase==TouchPhase.Began&&markFinger<0&&rect.Contains(point))
            {
                markFinger=touch.fingerId;markStart=Time.realtimeSinceStartupAsDouble;return true;
            }
            if(touch.fingerId!=markFinger)return false;
            if(touch.phase==TouchPhase.Canceled||!rect.Contains(point)){markFinger=-1;return true;}
            if(Time.realtimeSinceStartupAsDouble-markStart>=.7)
            {
                markFinger=-1;markSaved=SaveMark();markDisplay=Time.unscaledTime+2;
            }
            if(touch.phase==TouchPhase.Ended)markFinger=-1;
            return true;
        }
        private bool SaveMark()
        {
            double now=Time.realtimeSinceStartupAsDouble;
            var detail=new System.Text.StringBuilder(32768);
            detail.AppendLine("rules=3 version="+Application.version+" targetFps="+Application.targetFrameRate+" deck="+deckNumber+
                " quality="+artPreference+" pauses="+gesturePauses);
            detail.AppendLine("Unity input to first position change, dash or aim dismissal observed after a tick (ms). Empty native values indicate no unambiguous Android match. Display latency is not measured.");
            for(int k=0;k<3;k++)
            {
                detail.Append(k==0?"movement":k==1?"roll":"cancel").Append(" seen=").Append(gestureSeen[k]).Append(" missed=")
                    .Append(gestureMiss[k]).Append(" samples=");
                for(int i=0;i<gestureCount[k];i++)detail.Append(inputMs[k,i].ToString("F3",System.Globalization.CultureInfo.InvariantCulture)).Append(' ');
                detail.AppendLine();
            }
            detail.AppendLine("class,unityFrame,unityTick,responseFrame,responseTick,androidToUnityMs,androidToResponseMs");
            for(int k=0;k<3;k++)for(int i=0;i<gestureCount[k];i++)
            {
                detail.Append(k).Append(',').Append(beginFrame[k,i]).Append(',').Append(beginTick[k,i]).Append(',')
                    .Append(sampleFrame[k,i]).Append(',').Append(sampleTick[k,i]).Append(',');
                int age=dispatchAge[k,i];
                if(age<0)detail.Append(',');
                else detail.Append(age).Append(',').Append((age+inputMs[k,i]).ToString("F3",System.Globalization.CultureInfo.InvariantCulture));
                detail.AppendLine();
            }
            int shortLength=detail.Length;
            detail.AppendLine("ageMs,tick,frameMs,queuedSlot,targetClass,touches,visibleCreeps,attack");
            for(int i=noteCount;i>0;i--)
            {
                var row=notes[(noteEnd+notes.Length-i)%notes.Length];
                if(row.At<now-10||row.Tick>sim.TickIndex||sim.TickIndex-row.Tick>=300)continue;
                detail.AppendLine(FormattableString.Invariant($"{(now-row.At)*1000:F1},{row.Tick},{row.Frame:F3},{row.Slot},{row.Target},{row.Touches},{row.Visible},{row.Pressed}"));
            }
            // One replaceable local file. No analytics or share API is invoked.
            var path=System.IO.Path.Combine(Application.persistentDataPath,"arena-last-10s.txt");
            try
            {
                if(detail.Length<=192*1024){System.IO.File.WriteAllText(path,detail.ToString());return true;}
            }
            catch(Exception e)when(e is System.IO.IOException or UnauthorizedAccessException){}
            try{System.IO.File.WriteAllText(path,detail.ToString(0,shortLength));return true;}
            catch(Exception e)when(e is System.IO.IOException or UnauthorizedAccessException){return false;}
        }

        private const string QaRequestedFpsKey="arena-qa-requested-fps-v1";
        private const string QaStressSummaryKey="arena-qa-stress-v1";
        private int qaRequestedFps=60;
        private static DeviceStressRun qaStress;
        private static int qaPreviousSleep;
        private static bool qaStressSleepHeld,qaStressBackground;
        private bool qaStressScene,qaStressReloadRequested;
        private string qaSavedStressSummary="";
        private double DisplayRefresh=>Screen.currentResolution.refreshRateRatio.value;
        private string ModeReportKey=>QaReportKey+"-"+Application.targetFrameRate+"-"+renderLimit+"-art-"+artPreference;
        private string StressSummaryKey=>QaStressSummaryKey+"-"+Application.targetFrameRate+"-"+renderLimit+"-art-"+artPreference;

        private void ConfigureFrameCap()
        {
            if(!Application.isMobilePlatform)
            {Application.targetFrameRate=60;return;}
            if(qaStress?.Running==true)
            {
                qaRequestedFps=qaStress.RequestedFps;
                Application.targetFrameRate=qaStress.RequestedFps;
                return;
            }
            // Keep the requested ceiling. A one-time 45 FPS lock on a
            // 90 Hz screen would persist even after switching to 120 Hz.
            qaRequestedFps=MobileFrameRatePolicy.AvailableRequest(DisplayRefresh,PlayerPrefs.GetInt(QaRequestedFpsKey,60));
            Application.targetFrameRate=qaRequestedFps;
        }

        private string PerformanceDeviceHeader()=>
            "\nRequested/target FPS: "+qaRequestedFps+"/"+Application.targetFrameRate+
            "; current display Hz: "+DisplayRefresh.ToString("0.##",System.Globalization.CultureInfo.InvariantCulture)+
            "\nLast display budget FPS "+displayPace.Target+" | surface "+(ArtTier==0?"low":"full")+
            " | requested edge "+renderLimit+" | resolution "+Screen.width+"x"+Screen.height+
            "\nSafe area (x,y,w,h): "+Screen.safeArea.ToString()+
            " | quality "+QualitySettings.GetQualityLevel()+" | art "+artPreference+"/"+ArtTier+" | tier "+(mobileGovernor?.Level??0)+
            "\nDevice: "+SystemInfo.deviceModel+"\nOS: "+SystemInfo.operatingSystem+
            "\nGPU: "+SystemInfo.graphicsDeviceName+" / "+SystemInfo.graphicsDeviceType;

        private void CycleFrameCap()
        {
            // Lobby only. Keep metrics from different requested render modes
            // separate, and never change the target during an active stress run.
            if(sim!=null||qaStress?.Running==true)return;
            SaveDevicePerformance();
            qaRequestedFps=MobileFrameRatePolicy.Next(DisplayRefresh,qaRequestedFps);
            Application.targetFrameRate=qaRequestedFps;
            try{PlayerPrefs.SetInt(QaRequestedFpsKey,qaRequestedFps);PlayerPrefs.Save();}
            catch(Exception e){Debug.LogWarning("QA frame preference: "+e.GetType().Name);}
            qaReport=null;qaReportDirty=false;LoadDevicePerformance();
        }

        private string ShortKey(int slot)=>StressSummaryKey+"-20-"+slot;
        private string ReadStress(string key)
        {
            string saved=PlayerPrefs.GetString(key,"");
            string prefix=Application.version+"\n";
            return saved.Length<=8192 && saved.StartsWith(prefix,StringComparison.Ordinal)
                ?saved.Substring(prefix.Length):"";
        }

        // Rotate at user launch only. A scene reload continues the same run.
        private void RotateShortReports()
        {
            for(int i=2;i>=1;i--)
            {
                string earlier=ReadStress(ShortKey(i-1));
                if(earlier.Length>0)PlayerPrefs.SetString(ShortKey(i),Application.version+"\n"+earlier);
                else PlayerPrefs.DeleteKey(ShortKey(i));
            }
        }

        private void LoadStressSummary()
        {
            qaSavedStressSummary="";
            try
            {
                var reports=new System.Collections.Generic.List<string>();
                for(int i=0;i<3;i++)
                {
                    var shortRun=ReadStress(ShortKey(i));
                    if(shortRun.Length>0)reports.Add(shortRun);
                }
                string longRun=ReadStress(StressSummaryKey);
                if(longRun.Length>0)reports.Add(longRun);
                qaSavedStressSummary=string.Join("\n\n",reports);
            }
            catch(Exception e){Debug.LogWarning("QA stress report read: "+e.GetType().Name);}
        }

        private void SaveStressSummary()
        {
            if(qaStress==null||!qaStressScene)return;
            qaSavedStressSummary=qaStress.Summary()+PerformanceDeviceHeader();
            if(qaStress.Completed)
            {
                try{qaStress.SaveRaw(System.IO.Path.Combine(Application.persistentDataPath,"arena-frames-"+qaStress.Minutes+".bin"));}
                catch(System.Exception e)when(e is System.IO.IOException or System.UnauthorizedAccessException)
                {qaSavedStressSummary+="\nRaw frames unavailable";}
            }
            // Keep the existing 60-minute wire contract. The short report stays local.
            if(qaStress.Minutes==60)ArenaQaTelemetry.Capture(qaStress.Report,"stress",qaStress.Completed?"completed":qaStress.Stopped?"stopped":"running",
                qaStress.RequestedFps,qaStress.TargetFps,DisplayRefresh,qaStress.StartedMatches,qaStress.Interruptions);
            PlayerPrefs.SetString(qaStress.Minutes==20?ShortKey(0):StressSummaryKey,
                Application.version+"\n"+qaSavedStressSummary);
        }
        private void PersistStressSummary()
        {
            try{SaveStressSummary();PlayerPrefs.Save();}
            catch(Exception e){Debug.LogWarning("QA stress checkpoint: "+e.GetType().Name);}
        }

        private void HoldStressScreen()
        {
            if(!qaStressSleepHeld)
            {
                qaPreviousSleep=Screen.sleepTimeout;qaStressSleepHeld=true;
            }
            Screen.sleepTimeout=SleepTimeout.NeverSleep;
        }

        private static void ReleaseStressScreen()
        {
            if(!qaStressSleepHeld)return;
            Screen.sleepTimeout=qaPreviousSleep==SleepTimeout.NeverSleep?SleepTimeout.NeverSleep:SleepTimeout.SystemSetting;
            qaStressSleepHeld=false;
        }

        private void StartStress(int minutes)
        {
            if(qaReport==null||sim!=null||selectorSlots==null||selectorSlots.Length==0)return;
            if(minutes==20)
            {
                try{RotateShortReports();}
                catch(Exception e){Debug.LogWarning("QA history: "+e.GetType().Name);}
            }
            int compatible=MobileFrameRatePolicy.CompatibleTarget(DisplayRefresh,qaRequestedFps);
            qaStress=new DeviceStressRun(Application.version,qaRequestedFps,compatible,minutes);
            qaStressBackground=false;
            BeginStressMatch();
        }

        private void BeginStressMatch()
        {
            if(qaStress?.Running!=true)return;
            if(selectorSlots==null||selectorSlots.Length==0)
            {
                qaStress.Stop();ReleaseStressScreen();
                Debug.LogError("QA load match setup failed: no roster");
                return;
            }
            int slot=selectorSlots[qaStress.RepeatOpening?0:qaStress.StartedMatches%selectorSlots.Length];
            if(!qaStress.BeginMatch())return;
            qaStressScene=true;qaStressReloadRequested=false;storyMatch=false;
            try
            {
                HoldStressScreen();
                PersistStressSummary();
                EndLobbyPreview();
                BeginMatch(slot,true);
            }
            catch(Exception e)
            {
                // Don't retain the awake screen or restart indefinitely
                // if the scene can't begin.
                qaStress.Stop();ReleaseStressScreen();PersistStressSummary();
                Debug.LogError("QA load match setup failed: "+e.GetType().Name);
                qaStressScene=false;
            }
        }

        private void StopStressAndReturn()
        {
            if(!qaStressScene||qaStressReloadRequested)return;
            qaStress?.Stop();
            ReleaseStressScreen();
            SaveDevicePerformance();
            PersistStressSummary();
            qaStressReloadRequested=true;qaStressScene=false;
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }

        private bool ContinueStressAfterMatch()
        {
            if(!qaStressScene||qaStressReloadRequested)return qaStressScene;
            if(qaStress?.Running!=true){StopStressAndReturn();return true;}
            // Match completed and accounting was saved before reload. Keep
            // the selected target and screen policy across successive scenes.
            qaStressReloadRequested=true;
            qaStress.FinishMatch();
            PersistStressSummary();
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
            return true;
        }

        private void StressPauseChanged(bool paused)
        {
            if(!qaStressScene||qaStress?.Running!=true)return;
            if(paused)
            {
                if(!qaStressBackground)qaStress.Interrupt();
                qaStressBackground=true;qaSkipReportFrame=true;
                ReleaseStressScreen();
            }
            else
            {
                qaStressBackground=false;qaSkipReportFrame=true;
                if(!playbackPaused)HoldStressScreen();
            }
        }

        private void StressPlaybackChanged(bool paused)
        {
            if(!qaStressScene||qaStress?.Running!=true)return;
            qaSkipReportFrame=true;
            if(paused){qaStress.Interrupt();ReleaseStressScreen();}
            else if(!qaStressBackground)HoldStressScreen();
        }

        private void CancelUnexpectedStressScene()
        {
            if(!qaStressScene||qaStressReloadRequested)return;
            qaStress?.Stop();ReleaseStressScreen();PersistStressSummary();
        }

        private void OnApplicationQuit()
        {
            if(qaStressScene)
            {
                qaStress?.Stop();ReleaseStressScreen();
                PersistStressSummary();
            }
            SaveDevicePerformance();
        }

        private void CopyQaText(string report)
        {
            try
            {
                GUIUtility.systemCopyBuffer=report;
                qaCopyFeedbackKey=GUIUtility.systemCopyBuffer==report?"UNITY_QA_COPIED":"UNITY_QA_COPY_FAILED";
            }
            catch(Exception){qaCopyFeedbackKey="UNITY_QA_COPY_FAILED";}
            qaCopyFeedbackUntil=Time.realtimeSinceStartup+3f;
        }
    }
}
