using System;
using System.Globalization;

namespace Rubezh.Preview
{
    // A user-launched, foreground-only spectator soak. This distinct report
    // never counts lobby, loading, paused or replay frames. It does not claim
    // continuously running wall time across explicit interruptions.
    internal sealed class DeviceStressRun
    {
        internal const double GoalMs=60d*60*1000;
        internal readonly DevicePerformanceReport Report;
        internal readonly int RequestedFps,TargetFps;
        private bool matchActive;
        internal int StartedMatches {get;private set;}
        internal int Interruptions {get;private set;}
        internal bool Running {get;private set;}=true;
        internal bool Completed {get;private set;}
        internal bool Stopped {get;private set;}
        internal double RemainingMs=>Math.Max(0,GoalMs-Report.ElapsedMs);

        internal DeviceStressRun(string version,int requestedFps,int targetFps)
        {
            if(string.IsNullOrEmpty(version)||targetFps<=0)throw new ArgumentException("Version and compatible frame target required.");
            RequestedFps=MobileFrameRatePolicy.Requested(requestedFps);TargetFps=targetFps;
            Report=new DevicePerformanceReport{version=version};
        }

        internal bool BeginMatch()
        {
            if(!Running||matchActive)return false;
            matchActive=true;StartedMatches++;return true;
        }

        internal void Frame(double milliseconds)
        {
            if(!Running||!matchActive||!(milliseconds>0)||double.IsInfinity(milliseconds))return;
            Report.Frame(milliseconds,true);
            if(Report.ElapsedMs>=GoalMs)
            {
                Running=false;Completed=true;matchActive=false;
            }
        }

        internal bool FinishMatch()
        {
            if(!Running||!matchActive)return false;
            matchActive=false;Report.MatchCompleted();return true;
        }

        internal void Interrupt(){if(Running)Interruptions++;}
        internal void Stop()
        {
            if(!Running)return;
            Running=false;Stopped=true;matchActive=false;
        }

        internal string Summary()
        {
            string status=Completed?"COMPLETED":Stopped?"STOPPED":"INCOMPLETE AT LAST CHECKPOINT";
            return $"DEVICE SOAK 60 MIN: {status}\n"+
                   $"Started matches: {StartedMatches}; interruptions: {Interruptions}; requested/target FPS: {RequestedFps}/{TargetFps}\n"+
                   Report.Summary();
        }
    }
}
