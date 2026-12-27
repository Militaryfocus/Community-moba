using System;
using System.Globalization;

namespace Rubezh.Preview
{
    // Bounded, local-only QA measurements. Unity serializes these primitive
    // fields. The report never includes account, device identifier, match
    // inputs, hero state or other private game data.
    [Serializable]
    internal sealed class DevicePerformanceReport
    {
        internal const int Bins=252; // ceil(ms) 0..250, then overflow.
        public string version="";
        public long frames, humanFrames, spectateFrames, budget30, budget60;
        public double humanMs, spectateMs, worstMs;
        public long[] histogram=new long[Bins];
        public long[] fullFightHistogram=new long[Bins];
        public int completedMatches;
        public long cpuSamples,gpuSamples,allocSamples,drawSamples,triangleSamples,memorySamples,unityMemorySamples;
        public double cpuMs,gpuMs;
        public long allocatedBytes,drawCalls,triangles,managedFirst,managedLast,managedPeak,unityFirst,unityLast,unityPeak;
        // Local diagnostic fields only, never appended to the upload DTO.
        public long fightFrames, fullFightFrames, fightSlowFrames;
        public double fightMs, fullFightMs, fightWorstMs;
        public int thermalSamples, thermalPeak, memoryWarnings;
        public long rejectedTimings;
        // Independent profiling clocks can report multi-minute discontinuities
        // while actual frames continue to arrive. Ignore those timer samples
        // only, without discarding stutters from the frame histogram or FPS.
        internal static bool ValidTimer(double ms)=>ms>0 && ms<=10000;
        internal void RejectTimer()
        {
            if(rejectedTimings<long.MaxValue)rejectedTimings++;
        }
        public double ElapsedMs=>humanMs+spectateMs;

        internal bool ValidFor(string current)
        {
            if(version!=current||histogram==null||histogram.Length!=Bins||frames<0||
               humanFrames<0||spectateFrames<0||humanFrames>frames||spectateFrames!=frames-humanFrames||
               budget30<0||budget30>frames||budget60<0||budget60>budget30||
               !FiniteNonnegative(humanMs)||!FiniteNonnegative(spectateMs)||!FiniteNonnegative(worstMs)||
               (!FiniteNonnegative(ElapsedMs))||(frames>0&&(ElapsedMs<=0||worstMs<=0))||
               (frames==0&&(ElapsedMs!=0||worstMs!=0))||completedMatches<0||
               cpuSamples<0||gpuSamples<0||allocSamples<0||drawSamples<0||triangleSamples<0||memorySamples<0||unityMemorySamples<0||
               !FiniteNonnegative(cpuMs)||!FiniteNonnegative(gpuMs)||allocatedBytes<0||drawCalls<0||
               triangles<0||managedFirst<0||managedLast<0||managedPeak<managedLast||managedPeak<managedFirst||
               unityFirst<0||unityLast<0||unityPeak<unityFirst||unityPeak<unityLast)
                return false;
            if(fightFrames<0 || fightFrames>frames || fullFightFrames<0 || fullFightFrames>fightFrames ||
               fightSlowFrames<0 || fightSlowFrames>fightFrames || !FiniteNonnegative(fightMs) ||
               !FiniteNonnegative(fullFightMs) || !FiniteNonnegative(fightWorstMs) ||
               fullFightMs>fightMs || thermalSamples<0 || thermalPeak<0 || thermalPeak>6 || memoryWarnings<0 || rejectedTimings<0)return false;
            return ValidHistogram(histogram,frames) && ValidHistogram(fullFightHistogram,fullFightFrames);
        }

        private static bool ValidHistogram(long[] bins,long count)
        {
            if(bins==null||bins.Length!=Bins)return false;
            long total=0;
            foreach(long n in bins){if(n<0||n>count-total)return false;total+=n;}
            return total==count;
        }
        private static bool FiniteNonnegative(double x)=>x>=0&&!double.IsInfinity(x);

        internal void Frame(double milliseconds,bool spectate)
        {
            if(!(milliseconds>0)||double.IsInfinity(milliseconds))return;
            int bin=milliseconds>250?Bins-1:(int)Math.Ceiling(milliseconds);
            histogram[bin]++;
            frames++;
            if(spectate){spectateFrames++;spectateMs+=milliseconds;}
            else{humanFrames++;humanMs+=milliseconds;}
            if(milliseconds<=1000.0/30)budget30++;
            if(milliseconds<=1000.0/60)budget60++;
            worstMs=Math.Max(worstMs,milliseconds);
        }

        // Real sampling counts are retained: missing counters do not
        // masquerade as zero time, allocation or memory use.
        internal void Window(double cpu,int cpuCount,double gpu,int gpuCount,long allocations,int allocationCount,
            long draws,int drawCount,long tris,int triangleCount,long managed,long unity)
        {
            if(cpuCount>0&&FiniteNonnegative(cpu)){cpuMs+=cpu;cpuSamples+=cpuCount;}
            if(gpuCount>0&&FiniteNonnegative(gpu)){gpuMs+=gpu;gpuSamples+=gpuCount;}
            if(allocationCount>0&&allocations>=0){allocatedBytes+=allocations;allocSamples+=allocationCount;}
            if(drawCount>0&&draws>=0){drawCalls+=draws;drawSamples+=drawCount;}
            if(triangleCount>0&&tris>=0){triangles+=tris;triangleSamples+=triangleCount;}
            if(managed>0)
            {
                if(memorySamples==0)managedFirst=managed;
                managedLast=managed;managedPeak=Math.Max(managedPeak,managed);memorySamples++;
            }
            if(unity>0)
            {
                if(unityMemorySamples==0)unityFirst=unity;
                unityLast=unity;unityPeak=Math.Max(unityPeak,unity);unityMemorySamples++;
            }
        }

        internal void FightFrame(double ms,int allies,int enemies,bool recentDamage)
        {
            if(!recentDamage || allies<3 || enemies<3 || allies>5 || enemies>5 ||
                !(ms>0) || double.IsInfinity(ms))return;
            fightFrames++;
            fightMs+=ms;
            fightWorstMs=Math.Max(fightWorstMs,ms);
            if(ms>50)fightSlowFrames++;
            if(allies==5 && enemies==5)
            {
                fullFightFrames++;
                fullFightMs+=ms;
                fullFightHistogram[ms>250?Bins-1:(int)Math.Ceiling(ms)]++;
            }
        }
        internal void NoteThermal(int value)
        {
            if(value<0 || value>6)return;
            if(thermalSamples<int.MaxValue)thermalSamples++;
            thermalPeak=Math.Max(thermalPeak,value);
        }
        internal void NoteMemoryPressure()
        {
            if(memoryWarnings<int.MaxValue)memoryWarnings++;
        }

        internal void MatchCompleted(){if(completedMatches<int.MaxValue)completedMatches++;}

        internal int PercentileUpper95()=>Upper95(histogram,frames);
        private static int Upper95(long[] histogram,long frames)
        {
            if(frames==0)return 0;
            long rank=(long)Math.Ceiling(frames*.95),sum=0;
            for(int i=0;i< histogram.Length;i++){sum+=histogram[i];if(sum>=rank)return i;}
            throw new InvalidOperationException("Invalid frame histogram.");
        }

        internal string Summary()
        {
            string Num(double x)=>x.ToString("0.00",CultureInfo.InvariantCulture);
            string Avg(double sum,long n)=>n==0?"n/a":Num(sum/n);
            string P95(long[] bins,long count)
            {
                if(count==0)return "n/a";
                int p95=Upper95(bins,count);
                return p95==Bins-1?">250":p95.ToString(CultureInfo.InvariantCulture);
            }
            string p95Text=P95(histogram,frames);
            return
                "ARENA QA "+version+" (local/offline 5x5)\n"+
                $"Frames: {frames}; matches completed: {completedMatches}\n"+
                $"Active play: {Num(humanMs/60000)} min; bot spectator: {Num(spectateMs/60000)} min\n"+
                $"Mean FPS: {(ElapsedMs>0?Num(frames*1000/ElapsedMs):"n/a")}; p95 upper ms: {p95Text}; worst ms: {(frames>0?Num(worstMs):"n/a")}\n"+
                $"Frames <=33.33ms: {(frames>0?Num(100.0*budget30/frames)+"%":"n/a")}; <=16.67ms: {(frames>0?Num(100.0*budget60/frames)+"%":"n/a")}\n"+
                $"CPU total ms: {Avg(cpuMs,cpuSamples)} ({cpuSamples} samples); GPU ms: {Avg(gpuMs,gpuSamples)} ({gpuSamples} samples)\n"+
                $"Skipped out-of-range CPU/GPU timings {rejectedTimings} (frame times retained)\n"+
                $"GC alloc B/frame: {Avg(allocatedBytes,allocSamples)}; draw calls: {Avg(drawCalls,drawSamples)}; triangles: {Avg(triangles,triangleSamples)}\n"+
                $"Managed B samples: {memorySamples}; first/last/peak: {(memorySamples>0?$"{managedFirst}/{managedLast}/{managedPeak}":"n/a")}\n"+
                $"Unity allocated B samples: {unityMemorySamples}; first/last/peak: {(unityMemorySamples>0?$"{unityFirst}/{unityLast}/{unityPeak}":"n/a")}\n"+
                $"Visible fights (3+ per side, recent damage) | {fightFrames} frames | FPS {(fightMs>0?Num(fightFrames*1000/fightMs):"n/a")} | over 50 ms {fightSlowFrames} | max ms {(fightFrames>0?Num(fightWorstMs):"n/a")}\n"+
                $"All 10 heroes fighting on screen | {fullFightFrames} frames | FPS {(fullFightMs>0?Num(fullFightFrames*1000/fullFightMs):"n/a")} | 5v5 p95 upper ms: {P95(fullFightHistogram,fullFightFrames)}\n"+
                $"Android thermal status max (0-6) {(thermalSamples>0?thermalPeak.ToString(CultureInfo.InvariantCulture):"n/a")} | readings {thermalSamples} | low memory warnings {memoryWarnings}\n"+
                "Cumulative valid active frames for this build; excludes replay and suspension. Not a continuous-duration claim.";
        }
    }
}
