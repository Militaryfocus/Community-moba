using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace Rubezh.Preview
{
    // Dedicated free QA backend, not MOBLG website. The legacy anon JWT
    // is intentionally PUBLIC and grants no storage/read/write privileges.
    // Only the validated, bounded Edge Function is callable by this client.
    public sealed class ArenaQaTelemetry : MonoBehaviour
    {
        private const string Endpoint="https://fdyrsakdoduwsrqigmnu.supabase.co/functions/v1/arena-qa-report";
        private const string PublicAnonKey="eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJpc3MiOiJzdXBhYmFzZSIsInJlZiI6ImZkeXJzYWtkb2R1d3NycWlnbW51Iiwicm9sZSI6ImFub24iLCJpYXQiOjE3OTgyMDE0ODEsImV4cCI6MjExMzc3NzQ4MX0.7TcN9EYb-AJaNT2KpFAYcsEhY9Z2ZbzYWXtRd1o3FSs";
        private const string EnabledKey="arena-qa-upload-enabled-v1", OutboxKey="arena-qa-upload-outbox-v1";
        private const int QueueLimit=8,PayloadLimit=8192;
        private static ArenaQaTelemetry instance;
        private readonly List<ArenaQaTelemetrySnapshot> pending=new List<ArenaQaTelemetrySnapshot>(QueueLimit);
        private readonly Dictionary<string,string> last=new Dictionary<string,string>();
        private string run;
        private int sequence,failures;
        private bool sending,paused;
        private bool uploadEnabled;
        private float nextAttempt;
        private UnityWebRequest activeRequest;
        [Serializable] private sealed class Outbox { public ArenaQaTelemetrySnapshot[] items; }
        private static readonly bool qaAndroid=Application.identifier=="ru.moblg.arena.unityqa"&&Application.platform==RuntimePlatform.Android;
        internal static bool Available=>qaAndroid;
        internal static bool Enabled=>Available&&(instance!=null?instance.uploadEnabled:PlayerPrefs.GetInt(EnabledKey,1)==1);
        // Only a bounded, typed exit summary is eligible for the optional QA
        // boot report. Never send exception messages, traces, or process IDs.
        private const string ExitAckKey="arena-qa-exit-ack-v1";
        private bool exitQueued;
        private float nextExitProbe;
        private int exitProbes;
        private int bootRequested,bootTarget;
        private double bootHz;
        private static bool localDiagnosticsStarted;
        private int diagnosticExceptions, diagnosticErrors, diagnosticLowMemory;
        private string diagnosticPhase="boot";
        private float nextDiagnostic;
        private static AndroidJavaClass diagnosticBridge;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void StartLocalDiagnostics()
        {
            if(!Available||localDiagnosticsStarted)return;
            try
            {
                using(var unity=new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using(var activity=unity.GetStatic<AndroidJavaObject>("currentActivity"))
                {
                    if(activity==null)return;
                    diagnosticBridge=new AndroidJavaClass("ru.moblg.arena.updater.ArenaCrashDiagnostics");
                    diagnosticBridge.CallStatic("begin",activity,Application.version);
                    localDiagnosticsStarted=true;
                }
            }
            catch(Exception){diagnosticBridge?.Dispose();diagnosticBridge=null;}
        }

        // Native local report also remains available for an explicit QA action.
        internal static string LocalExitReport()
        {
            try{return diagnosticBridge?.CallStatic<string>("lastExitReport")??"";}
            catch(Exception){return "";}
        }

        private void DiagnosticLog(string ignoredMessage,string ignoredStack,LogType type)
        {
            if(type==LogType.Exception&&diagnosticExceptions<int.MaxValue)diagnosticExceptions++;
            else if((type==LogType.Error||type==LogType.Assert)&&diagnosticErrors<int.MaxValue)diagnosticErrors++;
        }

        private void DiagnosticMemoryWarning()
        {
            if(diagnosticLowMemory<int.MaxValue)diagnosticLowMemory++;
            DiagnosticCheckpoint(diagnosticPhase);
        }

        private void DiagnosticCheckpoint(string phase)
        {
            try
            {
                diagnosticBridge?.CallStatic("checkpoint",phase,diagnosticExceptions,diagnosticErrors,diagnosticLowMemory);
            }
            catch(Exception){/* Never interrupt gameplay for local diagnostics. */}
            nextDiagnostic=Time.realtimeSinceStartup+15f;
        }

        internal static void Begin(int requested,int target,double hz)
        {
            if(!Available||instance!=null)return;
            var go=new GameObject("Arena QA telemetry");DontDestroyOnLoad(go);
            instance=go.AddComponent<ArenaQaTelemetry>();
            instance.run=Guid.NewGuid().ToString("D");
            instance.uploadEnabled=PlayerPrefs.GetInt(EnabledKey,1)==1;
            instance.bootRequested=requested;instance.bootTarget=target;instance.bootHz=hz;
            StartLocalDiagnostics();
            Application.logMessageReceived+=instance.DiagnosticLog;
            Application.lowMemory+=instance.DiagnosticMemoryWarning;
            instance.DiagnosticCheckpoint("boot");
            instance.Load();
            if(Enabled)instance.Queue(new DevicePerformanceReport{version=Application.version},"boot","active",requested,target,hz,0,0);
        }

        private void Load()
        {
            if(!Enabled){PlayerPrefs.DeleteKey(OutboxKey);return;}
            try
            {
                string saved=PlayerPrefs.GetString(OutboxKey,"");
                if(saved.Length==0||saved.Length>QueueLimit*PayloadLimit)return;
                var box=JsonUtility.FromJson<Outbox>(saved);
                if(box?.items==null||box.items.Length>QueueLimit)return;
                foreach(var item in box.items)
                    if(item!=null&&item.schema==1&&item.sequence>0&&item.sequence<=1000000&&item.metrics!=null&&
                       Guid.TryParseExact(item.run,"D",out _)&&Encoding.UTF8.GetByteCount(JsonUtility.ToJson(item))<=PayloadLimit)
                        pending.Add(item);
            }
            catch(Exception){pending.Clear();}
        }
        internal static void Toggle()
        {
            if(!Available)return;
            bool next=!Enabled;
            PlayerPrefs.SetInt(EnabledKey,next?1:0);
            if(instance!=null)instance.uploadEnabled=next;
            if(!next)
            {
                if(instance!=null)
                {instance.pending.Clear();instance.last.Clear();instance.activeRequest?.Abort();}
                PlayerPrefs.DeleteKey(OutboxKey);
            }
            else if(instance!=null)instance.nextAttempt=0;
            PlayerPrefs.Save();
        }

        internal static void Capture(DevicePerformanceReport report,string scope,string status,int requested,int target,
            double hz,int started=0,int interruptions=0)
        {
            if(instance==null||report==null||report.frames==0)return;
            if(instance.diagnosticPhase!=scope)
            {
                instance.diagnosticPhase=scope;
                instance.DiagnosticCheckpoint(scope);
            }
            if(!Enabled)return;
            instance.Queue(report,scope,status,requested,target,hz,started,interruptions);
        }

        private void Queue(DevicePerformanceReport report,string scope,string status,int requested,int target,double hz,int started,int interruptions)
        {
            // Snapshot only at lifecycle/checkpoint boundaries; no per-frame network.
            if(!Enabled||sequence>=1000000)return;
            var dto=ArenaQaTelemetrySnapshot.Create(report,run,sequence+1,scope,status,requested,target,hz,
                SystemInfo.deviceModel,SystemInfo.operatingSystem,SystemInfo.graphicsDeviceName,
                SystemInfo.graphicsDeviceType.ToString(),started,interruptions);
            if(dto==null)return;
            string marker=scope+":"+requested+":"+target;
            string digest=JsonUtility.ToJson(dto.metrics)+":"+status+":"+started+":"+interruptions;
            if(last.TryGetValue(marker,out var prior)&&prior==digest)return;
            if(Encoding.UTF8.GetByteCount(JsonUtility.ToJson(dto))>PayloadLimit)return;
            last[marker]=digest;sequence++;
            // Coalesce superseded checkpoints while retaining a completed
            // stress report. In-flight requests are acknowledged by run+seq,
            // not by list index, so a newer snapshot cannot be lost.
            pending.RemoveAll(x=>x.exit==null&&x.run==dto.run&&x.scope==dto.scope&&x.targetFps==dto.targetFps&&
                x.status!="completed"&&x.status!="stopped");
            if(pending.Count>=QueueLimit)
            {
                int drop=pending.FindIndex(x=>x.status!="completed"&&x.status!="stopped");
                pending.RemoveAt(drop>=0?drop:0);
            }
            pending.Add(dto);Persist(false);
        }

        private static string Wire(ArenaQaTelemetrySnapshot dto)
        {
            string body=JsonUtility.ToJson(dto);
            return dto.exit==null?body:body.Substring(0,body.Length-1)+",\"exit\":"+JsonUtility.ToJson(dto.exit)+"}";
        }

        private void TryQueuePreviousExit()
        {
            if(!Enabled||paused||!Application.isFocused||exitQueued||pending.Count>=QueueLimit||
               sequence>=1000000||Time.realtimeSinceStartup<nextExitProbe)return;
            if(++exitProbes>12){exitQueued=true;return;}
            nextExitProbe=Time.realtimeSinceStartup+5f;
            try
            {
                string raw=LocalExitReport(); // native worker may still be collecting
                if(string.IsNullOrEmpty(raw)||Encoding.UTF8.GetByteCount(raw)>PayloadLimit)return;
                var exit=JsonUtility.FromJson<ArenaQaExitSnapshot>(raw);
                if(exit==null||!exit.NormalizeAndValidate()){exitQueued=true;return;}
                string canonical=JsonUtility.ToJson(exit);
                if(PlayerPrefs.GetString(ExitAckKey,"")==canonical){exitQueued=true;return;}
                var dto=ArenaQaTelemetrySnapshot.Create(new DevicePerformanceReport{version=Application.version},run,
                    sequence+1,"boot","active",bootRequested,bootTarget,bootHz,SystemInfo.deviceModel,
                    SystemInfo.operatingSystem,SystemInfo.graphicsDeviceName,SystemInfo.graphicsDeviceType.ToString(),0,0);
                if(dto==null)return;
                dto.exit=exit;
                if(Encoding.UTF8.GetByteCount(Wire(dto))>PayloadLimit){exitQueued=true;return;}
                // Separate from ordinary boot: an older Edge can reject this
                // extension without losing the normal boot or gameplay report.
                sequence++;exitQueued=true;pending.Add(dto);
            }
            catch(Exception){exitQueued=true;/* Keep the local report untouched. */}
        }

        private void Persist(bool flush)
        {
            try
            {
                // Native exit history is already durable: retry on the next
                // launch rather than storing a stripped diagnostic in outbox.
                var ordinary=pending.FindAll(x=>x.exit==null);
                if(!Enabled||ordinary.Count==0)PlayerPrefs.DeleteKey(OutboxKey);
                else PlayerPrefs.SetString(OutboxKey,JsonUtility.ToJson(new Outbox{items=ordinary.ToArray()}));
                if(flush)PlayerPrefs.Save();
            }
            catch(Exception){/* Storage failure never stops a match. */}
        }

        private void Update()
        {
            if(!paused&&Time.realtimeSinceStartup>=nextDiagnostic)DiagnosticCheckpoint(diagnosticPhase);
            TryQueuePreviousExit();
            if(!Enabled||paused||!Application.isFocused||sending||pending.Count==0||
               Time.realtimeSinceStartup<nextAttempt||Application.internetReachability==NetworkReachability.NotReachable)return;
            StartCoroutine(Send(pending[0]));
        }

        private IEnumerator Send(ArenaQaTelemetrySnapshot dto)
        {
            sending=true;
            try
            {
            using(var request=new UnityWebRequest(Endpoint,"POST"))
            {
                activeRequest=request;
                request.uploadHandler=new UploadHandlerRaw(Encoding.UTF8.GetBytes(Wire(dto)));
                request.downloadHandler=new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type","application/json");
                request.SetRequestHeader("apikey",PublicAnonKey);
                request.SetRequestHeader("Authorization","Bearer "+PublicAnonKey);
                request.timeout=10;request.redirectLimit=0;
                yield return request.SendWebRequest();
                activeRequest=null;
                if(Enabled&&request.result==UnityWebRequest.Result.Success&&request.responseCode==200&&
                   request.downloadHandler.text=="{\"ok\":true}")
                {
                    if(dto.exit!=null)
                    {
                        try{PlayerPrefs.SetString(ExitAckKey,JsonUtility.ToJson(dto.exit));PlayerPrefs.Save();}
                        catch(Exception){/* Safe to resend on later launch. */}
                    }
                    pending.RemoveAll(x=>x.run==dto.run&&x.sequence==dto.sequence);
                    failures=0;nextAttempt=Time.realtimeSinceStartup+8f;Persist(false);
                }
                else if(Enabled&&(request.responseCode==400||request.responseCode==413||request.responseCode==415))
                {
                    // A rejected schema cannot improve by retrying. Reject
                    // that record only, without leaking request content.
                    pending.RemoveAll(x=>x.run==dto.run&&x.sequence==dto.sequence);
                    nextAttempt=Time.realtimeSinceStartup+30f;Persist(false);
                }
                else
                {
                    failures=Math.Min(failures+1,6);
                    nextAttempt=Time.realtimeSinceStartup+Mathf.Min(300f,15f*Mathf.Pow(2,failures-1));
                }
            }
            }
            finally{activeRequest=null;sending=false;}
        }

        private void OnApplicationPause(bool value)
        {
            paused=value;
            DiagnosticCheckpoint(value?"pause":diagnosticPhase);
            if(value)Persist(true);
        }
        private void OnApplicationQuit(){DiagnosticCheckpoint("quit");Persist(true);}
        private void OnDestroy()
        {
            if(instance!=this)return;
            Application.logMessageReceived-=DiagnosticLog;
            Application.lowMemory-=DiagnosticMemoryWarning;
            activeRequest?.Abort();instance=null;
        }
    }
}
