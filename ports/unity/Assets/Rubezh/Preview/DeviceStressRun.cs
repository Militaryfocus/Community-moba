#nullable enable
using System;
using System.Globalization;

namespace Rubezh.Preview
{
    // Only kept in RAM until the process exits. No account or pointer IDs.
    // Split per action and thermal window across scene reloads. Count the
    // first 100 attempts, including missing events, to avoid cherry-picking.
    internal sealed class TouchTiming
    {
        internal const int WarmTicks=20*60*30;
        private const int Limit=100;
        private struct Row
        {
            internal int Start,Response,Age,Fps,Match;
            internal uint Request,Result;
            internal float Local;
        }
        private readonly Row[,] rows=new Row[6,Limit];
        private readonly int[] used=new int[6];
        private readonly int[] active={-1,-1,-1};
        private int matches;
        private bool suspended;
        internal int Returns {get; private set;}
        internal int Ticks {get; private set;}
        internal void Step(){if(Ticks<WarmTicks)Ticks++;}
        internal void NewMatch(){matches++;suspended=false;Cancel();}
        internal void Cancel(){for(int i=0;i<3;i++)active[i]=-1;}
        internal void Pause(bool away,bool inBattle=true)
        {
            if(away)Cancel();
            // The counter spans local matches, but each pause and its return
            // must belong to the same battle, never the scoreboard or a replay.
            if(suspended&&!away&&inBattle)Returns++;
            suspended=away&&inBattle;
        }
        internal void Begin(int kind,int frame,uint tick,int age,int fps)
        {
            int group=kind+(Ticks<WarmTicks?0:3);
            int i=used[group];
            active[kind]=-1;
            if(i==Limit)return;
            used[group]++;
            active[kind]=group*Limit+i;
            rows[group,i]=new Row{Start=frame,Request=tick,Age=age,Fps=fps,Match=matches,Response=-1,Local=-1};
        }
        internal void Finish(int kind,int frame,uint tick,float localMs)
        {
            int n=active[kind];active[kind]=-1;
            if(n<0||!(localMs>=0)||float.IsInfinity(localMs))return;
            ref var row=ref rows[n/Limit,n%Limit];
            if(row.Match!=matches||frame<row.Start||tick<row.Request)return;
            row.Result=tick;row.Response=frame;row.Local=localMs;
        }
        internal (int Count,int Missing,int Unconfirmed,int Fps,float? P95) Summary(int group)
        {
            int count=used[group],missing=0,unconfirmed=0;
            int fps=count>0?rows[group,0].Fps:0;
            var samples=new float[count];
            for(int i=0;i<count;i++)
            {
                ref var row=ref rows[group,i];
                if(row.Age<0)missing++;
                if(row.Response<0)unconfirmed++;
                if(row.Fps!=fps)fps=0;
                samples[i]=row.Age+row.Local;
            }
            if(count!=Limit||fps<=0||missing!=0||unconfirmed!=0)return (count,missing,unconfirmed,fps,null);
            Array.Sort(samples);
            return (count,0,0,fps,samples[94]);
        }
        internal void Append(System.Text.StringBuilder log)
        {
            string F(float ms)=>ms.ToString("F3",CultureInfo.InvariantCulture);
            log.AppendLine("5v5 session, first 100 attempts per class, window changes after 36000 active ticks. Missing native timestamps excluded from acceptance.");
            log.Append("activeTicksToWarm=").Append(Ticks).Append(" returns=").Append(Returns).AppendLine();
            for(int k=0;k<6;k++)
            {
                var s=Summary(k);
                log.Append(k<3?"initial ":"warm ").Append(k%3==0?"movement":k%3==1?"roll":"cancel")
                    .Append(" count=").Append(s.Count).Append(" missingNative=").Append(s.Missing)
                    .Append(" unconfirmed=").Append(s.Unconfirmed).Append(" fps=").Append(s.Fps)
                    .Append(" p95Ms=").AppendLine(s.P95.HasValue?F(s.P95.Value):"n/a");
            }
            log.AppendLine("warm,class,match,fps,unityFrame,unityTick,responseFrame,responseTick,androidToUnityMs,unityToResponseMs,androidToResponseMs");
            for(int k=0;k<6;k++)for(int i=0;i<used[k];i++)
            {
                ref var r=ref rows[k,i];
                log.Append(k/3).Append(',').Append(k%3).Append(',').Append(r.Match).Append(',').Append(r.Fps)
                    .Append(',').Append(r.Start).Append(',').Append(r.Request).Append(',');
                if(r.Response>=0)log.Append(r.Response).Append(',').Append(r.Result);
                else log.Append(',');
                log.Append(',');if(r.Age>=0)log.Append(r.Age);
                log.Append(',');if(r.Response>=0)log.Append(F(r.Local));
                log.Append(',');if(r.Response>=0&&r.Age>=0)log.Append(F(r.Age+r.Local));
                log.AppendLine();
            }
        }
    }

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
        // Android process RSS, sampled on the local soak only. Ignore unavailable samples.
        private readonly long[] warmRss=new long[32],lateRss=new long[32];
        private int warmSamples,lateSamples;
        private double nextRss;
        internal bool DueRss=>Running&&matchActive&&Report.ElapsedMs>=nextRss;
        internal void MemoryRss(long kb)
        {
            if(!DueRss)return;
            var at=Report.ElapsedMs;nextRss=at+10000;
            if(kb<=0)return;
            if(at>=FiveMinutes&&at<2*FiveMinutes&&warmSamples<warmRss.Length)warmRss[warmSamples++]=kb;
            if(at>=duration-FiveMinutes&&lateSamples<lateRss.Length)lateRss[lateSamples++]=kb;
        }
        internal static long ParseRss(string line)
        {
            if(!line.StartsWith("VmRSS:",StringComparison.Ordinal))return 0;
            string[] parts=line.Split(new[]{' ','\t'},StringSplitOptions.RemoveEmptyEntries);
            return parts.Length==3&&parts[2]=="kB"&&long.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out long n)?n:0;
        }
        internal double? RssChange()
        {
            if(!Completed||cadenceChanged||Interruptions>0||warmSamples<10||lateSamples<10)return null;
            double Median(long[] data,int n)
            {
                var values=new long[n];Array.Copy(data,values,n);Array.Sort(values);
                return (.5*values[(n-1)/2]+.5*values[n/2]);
            }
            return 100d*(Median(lateRss,lateSamples)-Median(warmRss,warmSamples))/Median(warmRss,warmSamples);
        }
        private string RssReport()
        {
            string label=$"Process RSS, 5–10 min vs last 5 min, n={warmSamples}/{lateSamples}";
            if(RssChange() is not double delta)return label+" (incomplete)";
            return label+FormattableString.Invariant($", median change {delta:+0.00;-0.00;0.00}% ")+(delta>10?"INVESTIGATE":"PASS");
        }
        internal string LongBudget()=>Budget(Quantile(95));
        private string Budget(double p95)
        {
            if(Minutes!=60||!Completed||saturated||cadenceChanged||Interruptions>0||First.frames==0||Last.frames==0)return "INCOMPLETE";
            double early=First.frames/First.ElapsedMs,late=Last.frames/Last.ElapsedMs;
            return p95>1250d/TargetFps||late<.85*early?"INVESTIGATE":"PASS";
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
            return FormattableString.Invariant($"p50/p95/p99 ms {At(50):0.000}/{At(95):0.000}/{At(99):0.000}, limit {1250d/TargetFps:0.000}, FPS loss {drop:0.00}%, 60 min frames {Budget(At(95))}");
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
        private bool cadenceChanged;
        internal void DisplayBudget(int actual)
        {
            if(Running&&matchActive&&actual>0&&actual!=TargetFps)cadenceChanged=true;
        }
        // Repeat the opening scene at the start of the final five active
        // minutes, without awarding a completed match for a truncated scene.
        internal bool RepeatOpening {get;private set;}
        internal bool BeginComparison()
        {
            if(Minutes!=60||!Running||!matchActive||RepeatOpening||Report.ElapsedMs<duration-FiveMinutes)return false;
            RepeatOpening=true;matchActive=false;return true;
        }
        private bool matchActive;
        internal int StartedMatches {get;private set;}
        // Deterministic progression and neutral setup for comparisons across
        // launches and devices. Regular matches still use a random seed.
        internal int MatchSeed=>RepeatOpening?77900:77900+37*Math.Max(0,StartedMatches-1);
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
                if(!Completed||cadenceChanged||Interruptions>0||First.frames==0||Last.frames==0)return "INCOMPLETE";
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
                   $"Seed sequence 77900 + 37 per match, latest seed {MatchSeed}, repeated opening {RepeatOpening}, changed cadence {cadenceChanged}\n"+
                   $"First 5 active min: {WindowText(First)}\n"+
                   $"Final 5 active min: {WindowText(Last)}\n"+
                   $"20 min at cap 30, FPS >=29 and p95 <=40 ms (frame budget only): {FrameBudget}\n"+
                   $"Started matches: {StartedMatches}; interruptions: {Interruptions}; requested/target FPS: {RequestedFps}/{TargetFps}\n"+
                   ExactSummary()+"\n"+RssReport()+"\n"+Report.Summary();
        }
    }
}
