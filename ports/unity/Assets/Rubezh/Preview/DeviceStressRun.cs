#nullable enable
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
        private const double FiveMinutes=300000d;
        // 60 minutes at up to 240 Hz. Raw samples are never silently rounded to a millisecond.
        private const int MaxFrames=60*60*240;
        private readonly double[] raw;
        private int samples;
        private bool saturated;
        internal double Quantile(int percent)
        {
            if(percent<1||percent>100)throw new ArgumentOutOfRangeException(nameof(percent));
            if(samples==0||saturated)return double.NaN;
            var ordered=new double[samples];
            Array.Copy(raw,ordered,samples);Array.Sort(ordered);
            return ordered[(percent*samples+99)/100-1];
        }
        internal string LongBudget()
        {
            if(Minutes!=60||!Completed||saturated||Interruptions>0||First.frames==0||Last.frames==0)return "INCOMPLETE";
            double early=First.frames/First.ElapsedMs,late=Last.frames/Last.ElapsedMs;
            return Quantile(95)>1250d/TargetFps||late<.85*early?"INVESTIGATE":"PASS";
        }
        internal void SaveRaw(string path)
        {
            if(!Completed||saturated||samples==0)return;
            using var stream=new System.IO.BinaryWriter(System.IO.File.Create(path));
            stream.Write(0x33465052);stream.Write(TargetFps);stream.Write(samples);
            for(int i=0;i<samples;i++)stream.Write(raw[i]);
        }
        private string ExactSummary()
        {
            if(!Completed||saturated||samples==0)return "Incomplete raw frame series";
            // Sort a copy at completion only, never on a running frame or checkpoint.
            var ordered=new double[samples];Array.Copy(raw,ordered,samples);Array.Sort(ordered);
            double At(int percent)=>ordered[(percent*samples+99)/100-1];
            double drop=First.frames==0||Last.frames==0?double.NaN:100d*(1d-Last.frames*First.ElapsedMs/(First.frames*Last.ElapsedMs));
            return FormattableString.Invariant($"p50/p95/p99 ms {At(50):0.000}/{At(95):0.000}/{At(99):0.000}, limit {1250d/TargetFps:0.000}, FPS loss {drop:0.00}%, 60 min {LongBudget()}");
        }
        internal readonly int Minutes;
        private readonly double duration;
        internal readonly DevicePerformanceReport First=new DevicePerformanceReport();
        internal readonly DevicePerformanceReport Last=new DevicePerformanceReport();
        // Assign whole frames by their start time, so boundary stutters count once.
        private DevicePerformanceReport? Segment=>Report.ElapsedMs<FiveMinutes?First:
            Report.ElapsedMs>=duration-FiveMinutes?Last:null;
        internal readonly DevicePerformanceReport Report;
        internal readonly int RequestedFps,TargetFps;
        private bool matchActive;
        internal int StartedMatches {get;private set;}
        // Deterministic progression and neutral setup for comparisons across
        // launches and devices. Regular matches still use a random seed.
        internal int MatchSeed=>77900+37*Math.Max(0,StartedMatches-1);
        internal int Interruptions {get;private set;}
        internal bool Running {get;private set;}=true;
        internal bool Completed {get;private set;}
        internal bool Stopped {get;private set;}
        internal double RemainingMs=>Math.Max(0,duration-Report.ElapsedMs);

        internal DeviceStressRun(string version,int requestedFps,int targetFps,int minutes=60)
        {
            if(string.IsNullOrEmpty(version)||targetFps<=0)throw new ArgumentException("Version and compatible frame target required.");
            if(minutes!=20 && minutes!=60)throw new ArgumentOutOfRangeException(nameof(minutes));
            Minutes=minutes;
            raw=new double[Math.Min(MaxFrames,minutes*60*Math.Min(240,Math.Max(90,targetFps*2)))];
            duration=minutes*60000d;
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
            if(samples<raw.Length)raw[samples++]=milliseconds;else saturated=true;
            Segment?.Frame(milliseconds,true);
            Report.Frame(milliseconds,true);
            if(Report.ElapsedMs>=duration)
            {
                Running=false;Completed=true;matchActive=false;
            }
        }

        internal void Thermal(int state)
        {
            if(!Running||!matchActive)return;
            Report.NoteThermal(state);
            Segment?.NoteThermal(state);
        }

        // Memory samples are attributed to the instant they are taken.
        internal void Memory(long managed,long unity)
        {
            if(!Running||!matchActive)return;
            Segment?.Window(0,0,0,0,0,0,0,0,0,0,managed,unity);
        }

        private static string WindowText(DevicePerformanceReport w)
        {
            if(w.frames==0)return "n/a";
            string F(double value)=>value.ToString("0.00",CultureInfo.InvariantCulture);
            string Peak(long n,long count)=>count==0?"n/a":n.ToString(CultureInfo.InvariantCulture);
            int p95=w.PercentileUpper95();
            return $"{w.frames} frames, {F(w.frames*1000/w.ElapsedMs)} FPS, p95 ms {(p95==DevicePerformanceReport.Bins-1?">250":p95.ToString(CultureInfo.InvariantCulture))}, "+
                $"max ms {F(w.worstMs)}, thermal peak {Peak(w.thermalPeak,w.thermalSamples)}, "+
                $"peak bytes managed / Unity {Peak(w.managedPeak,w.memorySamples)} / {Peak(w.unityPeak,w.unityMemorySamples)}";
        }

        internal string FrameBudget
        {
            get
            {
                if(Minutes!=20||TargetFps!=30||RequestedFps!=30)return "N/A";
                if(!Completed||Interruptions>0||First.frames==0||Last.frames==0)return "INCOMPLETE";
                return Report.frames*1000d/Report.ElapsedMs>=29d&&Report.PercentileUpper95()<=40?"PASS":"FAIL";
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
            return $"DEVICE SOAK {Minutes} MIN: {status}\n"+
                   $"Seed sequence 77900 + 37 per match, latest seed {MatchSeed}\n"+
                   $"First 5 active min: {WindowText(First)}\n"+
                   $"Final 5 active min: {WindowText(Last)}\n"+
                   $"20 min at cap 30, FPS >=29 and p95 <=40 ms (frame budget only): {FrameBudget}\n"+
                   $"Started matches: {StartedMatches}; interruptions: {Interruptions}; requested/target FPS: {RequestedFps}/{TargetFps}\n"+
                   ExactSummary()+"\n"+Report.Summary();
        }
    }
}
