using System;
using UnityEngine;
using Rubezh.Simulation;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private bool memoryWarning;
        private int thermalState=-1;
        private float nextPowerRead;
        private bool powerUnavailable;
        private bool lightPressure=>memoryWarning || thermalState>=3;

        private void OnLowMemory()
        {
            // Callbacks must not re-enter pools while a frame is being built.
            memoryWarning=true;
            if(qaReport!=null)qaReport.NoteMemoryPressure();
            if(qaStressScene)qaStress?.Report.NoteMemoryPressure();
        }

        private void UpdatePower()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if(!powerUnavailable && Time.realtimeSinceStartup>=nextPowerRead)
            {
                nextPowerRead=Time.realtimeSinceStartup+10f;
                try
                {
                    using var version=new AndroidJavaClass("android.os.Build$VERSION");
                    if(version.GetStatic<int>("SDK_INT")<29){powerUnavailable=true;return;}
                    using var player=new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                    using var activity=player.GetStatic<AndroidJavaObject>("currentActivity");
                    if(activity==null)return;
                    using var power=activity.Call<AndroidJavaObject>("getSystemService","power");
                    if(power==null){powerUnavailable=true;return;}
                    int value=power.Call<int>("getCurrentThermalStatus");
                    thermalState=value>=0 && value<=6?value:-1;
                    qaReport?.NoteThermal(thermalState);
                    if(qaStressScene && RecordableQaFrame && !qaStressBackground)qaStress?.Thermal(thermalState);
                }
                catch(AndroidJavaException)
                {
                    thermalState=-1;
                    powerUnavailable=true;
                }
            }
#endif
        }

        private void TrimInactiveActors()
        {
            for(int team=0;team<2;team++)
            {
                // Active and dying actors are in creepActors, never in the reserve.
                while(creepPool[team].Count>3)Destroy(creepPool[team].Pop().Root);
                while(lordPool[team].Count>0)Destroy(lordPool[team].Pop().Root);
            }
            memoryWarning=false;
        }

        // Count only actors presented in the preceding frame. A crowded
        // respawn or the hero picker is not a team fight. Damage and vision
        // use the same confirmed state as the floating health bars.
        private void SampleFight(double milliseconds)
        {
            if(proxies==null || battleCamera==null)return;
            int friends=0,foes=0;
            bool damage=false;
            for(int i=0;i<proxies.Length;i++)
            {
                var actor=proxies[i];
                if(actor==null || !actor.activeInHierarchy || !sim.PlayerAt(i).Alive)continue;
                var point=battleCamera.WorldToViewportPoint(actor.transform.position+Vector3.up);
                if(point.z<=0 || point.x<0 || point.x>1 || point.y<0 || point.y>1)continue;
                if(sim.PlayerAt(i).Hero.Spec.Team==sim.LocalTeam)friends++;else foes++;
                if(impactTicks!=null && impactTicks[i]!=0 && sim.TickIndex-impactTicks[i]<MatchMotion.TickRate)
                    damage=true;
            }
            qaReport.FightFrame(milliseconds,friends,foes,damage);
            if(qaStressScene&&qaStress?.Running==true&&!qaStressBackground)
                qaStress.Report.FightFrame(milliseconds,friends,foes,damage);
        }
    }
}
