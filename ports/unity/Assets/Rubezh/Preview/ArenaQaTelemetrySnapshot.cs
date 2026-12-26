#nullable enable
using System;

namespace Rubezh.Preview
{
    // Deliberately limited wire DTO: no profile, login, position, input,
    // device ID, MAC, IP, chat, logs, or replay data. Run ID is an ephemeral
    // random UUID for this application process, not an installation ID.
    [Serializable]
    internal sealed class ArenaQaTelemetrySnapshot
    {
        public int schema=1,sequence,requestedFps,targetFps,startedMatches,interruptions;
        public string run="",version="",scope="",status="",model="",os="",gpu="",api="";
        public double displayHz;
        public ArenaQaTelemetryMetrics metrics=new ArenaQaTelemetryMetrics();
        // Separately serialized only on a dedicated boot diagnostic. Existing
        // telemetry and its durable outbox keep their original wire contract.
        [NonSerialized] internal ArenaQaExitSnapshot? exit=null;
        internal static ArenaQaTelemetrySnapshot? Create(DevicePerformanceReport report,string run,int sequence,string scope,string status,
            int requested,int target,double hz,string model,string os,string gpu,string api,int started,int interruptions)
        {
            if(report==null||!report.ValidFor(report.version)||!Guid.TryParseExact(run,"D",out _)||sequence<=0)return null;
            return new ArenaQaTelemetrySnapshot{run=run,sequence=sequence,version=report.version,
                scope=scope,status=status,requestedFps=MobileFrameRatePolicy.Requested(requested),targetFps=Math.Max(1,Math.Min(120,target)),
                displayHz=double.IsNaN(hz)||double.IsInfinity(hz)||hz<0||hz>1000?0:hz,
                model=Clean(model,80),os=Clean(os,80),gpu=Clean(gpu,100),api=Clean(api,40),
                startedMatches=Math.Max(0,started),interruptions=Math.Max(0,interruptions),
                metrics=ArenaQaTelemetryMetrics.From(report)};
        }
        private static string Clean(string value,int length)
        {
            if(string.IsNullOrEmpty(value))return "";
            var clean=new System.Text.StringBuilder(Math.Min(value.Length,length));
            foreach(char c in value){if(!char.IsControl(c)){clean.Append(c);if(clean.Length>=length)break;}}
            return clean.ToString();
        }
    }

    [Serializable]
    internal sealed class ArenaQaExitSnapshot
    {
        public int schema=1,reason=0,exitStatus=0,importance=0;
        public bool matchedPreviousMarker=false,hasCheckpoint=false;
        public string previousVersion="unknown";
        public long exitAgeSecondsAtCollection=0,exitSamplePssKiB=0,exitSampleRssKiB=0;
        public ArenaQaExitCheckpoint? checkpoint=null;
        // Only a valid bounded native DTO is eligible. JsonUtility reserializes
        // this typed class, so arbitrary native fields can never reach the wire.
        internal bool NormalizeAndValidate()
        {
            if(schema!=1||reason<0||reason>64||exitStatus< -65536||exitStatus>65536||
               importance<0||importance>1000||!MemoryKiB(exitSamplePssKiB)||!MemoryKiB(exitSampleRssKiB)||
               exitAgeSecondsAtCollection<0||exitAgeSecondsAtCollection>604800||
               previousVersion==null||
               (previousVersion!="unknown"&&!System.Text.RegularExpressions.Regex.IsMatch(previousVersion,
                   @"\A0\.1\.[0-9]{1,10}\z"))||
               (!matchedPreviousMarker&&previousVersion!="unknown"))return false;
            if(hasCheckpoint&&(!matchedPreviousMarker||checkpoint==null||string.IsNullOrEmpty(checkpoint.phase)))return false;
            if(!hasCheckpoint)checkpoint=new ArenaQaExitCheckpoint();
            return checkpoint!=null&&checkpoint.Valid();
        }
        internal static bool MemoryKiB(long n)=>n>=0&&n<=1073741824L;
        internal static bool MemoryBytes(long n)=>n>=0&&n<=1099511627776L;
    }

    [Serializable]
    internal sealed class ArenaQaExitCheckpoint
    {
        public string phase="unknown";
        public long secondsSinceStart=0,processPssKiB=0,nativeHeapAllocatedBytes=0,deviceAvailableMemoryBytes=0;
        public int managedExceptions=0,managedErrors=0,unityLowMemorySignals=0;
        public bool deviceLowMemory=false;
        internal bool Valid()=>(phase=="boot"||phase=="gameplay"||phase=="stress"||phase=="pause"||
            phase=="quit"||phase=="unknown")&&secondsSinceStart>=0&&secondsSinceStart<=31536000&&
            managedExceptions>=0&&managedErrors>=0&&unityLowMemorySignals>=0&&
            ArenaQaExitSnapshot.MemoryKiB(processPssKiB)&&ArenaQaExitSnapshot.MemoryBytes(nativeHeapAllocatedBytes)&&
            ArenaQaExitSnapshot.MemoryBytes(deviceAvailableMemoryBytes);
    }

    [Serializable]
    internal sealed class ArenaQaTelemetryMetrics
    {
        public long frames,humanFrames,spectateFrames,budget30,budget60;
        public int p95UpperMs,completedMatches;
        public double humanMs,spectateMs,worstMs,cpuMs,gpuMs;
        public long cpuSamples,gpuSamples,allocSamples,drawSamples,triangleSamples,memorySamples,unityMemorySamples;
        public long allocatedBytes,drawCalls,triangles,managedFirst,managedLast,managedPeak,unityFirst,unityLast,unityPeak;
        internal static ArenaQaTelemetryMetrics From(DevicePerformanceReport r)=>new ArenaQaTelemetryMetrics{
            frames=r.frames,humanFrames=r.humanFrames,spectateFrames=r.spectateFrames,budget30=r.budget30,budget60=r.budget60,
            p95UpperMs=r.PercentileUpper95(),completedMatches=r.completedMatches,
            humanMs=r.humanMs,spectateMs=r.spectateMs,worstMs=r.worstMs,cpuMs=r.cpuMs,gpuMs=r.gpuMs,
            cpuSamples=r.cpuSamples,gpuSamples=r.gpuSamples,allocSamples=r.allocSamples,drawSamples=r.drawSamples,
            triangleSamples=r.triangleSamples,memorySamples=r.memorySamples,unityMemorySamples=r.unityMemorySamples,
            allocatedBytes=r.allocatedBytes,drawCalls=r.drawCalls,triangles=r.triangles,
            managedFirst=r.managedFirst,managedLast=r.managedLast,managedPeak=r.managedPeak,
            unityFirst=r.unityFirst,unityLast=r.unityLast,unityPeak=r.unityPeak};
    }
}
