using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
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
                Application.targetFrameRate=qaStress.TargetFps;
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
            qaStress=new DeviceStressRun(Application.version,qaRequestedFps,Application.targetFrameRate,minutes);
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
            int slot=selectorSlots[qaStress.StartedMatches%selectorSlots.Length];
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
