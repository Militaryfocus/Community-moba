// Arena QA dedicated-project endpoint. The embedded anon key is public;
// telemetry is untrusted diagnostic input, not player identity or proof of authenticity.
const MAX_BODY=8192;
const response=(status:number,body:string)=>new Response(body,{status,headers:{"Content-Type":"application/json","Cache-Control":"no-store"}});
const fields=["schema","run","sequence","version","scope","status","requestedFps","targetFps","displayHz","model","os","gpu","api","startedMatches","interruptions","metrics"];
const ints=["frames","humanFrames","spectateFrames","budget30","budget60","p95UpperMs","completedMatches","cpuSamples","gpuSamples","allocSamples","drawSamples","triangleSamples","memorySamples","unityMemorySamples","allocatedBytes","drawCalls","triangles","managedFirst","managedLast","managedPeak","unityFirst","unityLast","unityPeak"];
const nums=["humanMs","spectateMs","worstMs","cpuMs","gpuMs"];
const finite=(x:unknown,max:number):x is number=>typeof x==="number"&&Number.isFinite(x)&&x>=0&&x<=max;
const integer=(x:unknown,max:number):x is number=>finite(x,max)&&Number.isSafeInteger(x);
const object=(x:unknown):x is Record<string,unknown>=>x!==null&&typeof x==="object"&&!Array.isArray(x);
const exact=(x:Record<string,unknown>,keys:string[])=>Object.keys(x).length===keys.length&&keys.every(k=>Object.hasOwn(x,k));
const short=(x:unknown,max:number)=>typeof x==="string"&&x.length<=max&&!/[\u0000-\u001f\u007f]/.test(x);
export function valid(x:unknown):boolean{
 if(!object(x)||!exact(x,fields))return false;
 if(x.schema!==1||typeof x.run!=="string"||!/^([0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12})$/.test(x.run)||
    !integer(x.sequence,1000000)||x.sequence<1||typeof x.version!=="string"||!/^0\.1\.[0-9]{1,10}$/.test(x.version)||
    !["boot","gameplay","stress"].includes(String(x.scope))||!["active","running","completed","stopped"].includes(String(x.status))||
    (x.scope==="stress" ? x.status==="active" : x.status!=="active")||![30,60,90,120].includes(Number(x.requestedFps))||typeof x.requestedFps!=="number"||
    !integer(x.targetFps,120)||x.targetFps<1||!finite(x.displayHz,1000)||!short(x.model,80)||!short(x.os,80)||!short(x.gpu,100)||!short(x.api,40)||
    !integer(x.startedMatches,10000)||!integer(x.interruptions,10000)||!object(x.metrics)||!exact(x.metrics,[...ints,...nums]))return false;
 const m=x.metrics;
 if(!ints.every(k=>integer(m[k],1e15))||!nums.every(k=>finite(m[k],1e12)))return false;
 const n=(k:string)=>m[k] as number;
 if(n("frames")>100000000||n("humanFrames")+n("spectateFrames")!==n("frames")||
    n("budget60")>n("budget30")||n("budget30")>n("frames")||n("p95UpperMs")>251||
    n("managedFirst")>n("managedPeak")||n("managedLast")>n("managedPeak")||
    n("unityFirst")>n("unityPeak")||n("unityLast")>n("unityPeak"))return false;
 if(x.scope==="boot"&&n("frames")!==0)return false;
 if(x.scope==="stress"&&(n("humanFrames")!==0||n("completedMatches")>Number(x.startedMatches)||
    (x.status==="completed"&&n("spectateMs")<3600000)))return false;
 if(n("frames")>0&&(n("humanMs")+n("spectateMs")<=0||n("worstMs")<=0||n("p95UpperMs")===0))return false;
 if(n("frames")===0&&(n("humanMs")!==0||n("spectateMs")!==0||n("worstMs")!==0||n("p95UpperMs")!==0))return false;
 return true;
}
async function bounded(req:Request):Promise<unknown>{
 const declared=req.headers.get("content-length");
 if(declared!==null&&(!/^\d+$/.test(declared)||Number(declared)>MAX_BODY))throw new Error("size");
 if(!req.body)throw new Error("body");
 const reader=req.body.getReader(), chunks:Uint8Array[]=[];let total=0;
 try{while(true){const {done,value}=await reader.read();if(done)break;total+=value.byteLength;
  if(total>MAX_BODY){await reader.cancel();throw new Error("size");}chunks.push(value);}}
 finally{reader.releaseLock();}
 const bytes=new Uint8Array(total);let off=0;for(const c of chunks){bytes.set(c,off);off+=c.byteLength;}
 return JSON.parse(new TextDecoder("utf-8",{fatal:true}).decode(bytes));
}
Deno.serve(async(req)=>{
 if(req.method!=="POST")return response(405,'{"error":"method"}');
 const anon="eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJpc3MiOiJzdXBhYmFzZSIsInJlZiI6ImZkeXJzYWtkb2R1d3NycWlnbW51Iiwicm9sZSI6ImFub24iLCJpYXQiOjE3OTgyMDE0ODEsImV4cCI6MjExMzc3NzQ4MX0.7TcN9EYb-AJaNT2KpFAYcsEhY9Z2ZbzYWXtRd1o3FSs"; // public QA anon JWT, not a server credential
 // The legacy anon JWT is the only permitted public sender. Never authorize
 // secret/service keys or any account token from the device.
 if(!anon||req.headers.get("authorization")!=="Bearer "+anon)return response(401,'{"error":"unauthorized"}');
 if(!req.headers.get("content-type")?.toLowerCase().startsWith("application/json"))return response(415,'{"error":"type"}');
 let data:unknown;try{data=await bounded(req);}catch{return response(400,'{"error":"invalid_body"}');}
 if(!valid(data)||!object(data))return response(400,'{"error":"invalid_report"}');
 const url=Deno.env.get("SUPABASE_URL"),service=Deno.env.get("SUPABASE_SERVICE_ROLE_KEY");
 if(!url||!service)return response(503,'{"error":"unavailable"}');
 try{
  const result=await fetch(url+"/rest/v1/rpc/arena_qa_ingest_v1",{method:"POST",
   headers:{"apikey":service,"Authorization":"Bearer "+service,"Content-Type":"application/json"},
   body:JSON.stringify({p_run:data.run,p_sequence:data.sequence,p_payload:data}),signal:AbortSignal.timeout(6000)});
  if(!result.ok)return response(503,'{"error":"unavailable"}');
  const ok=await result.json();return ok===true?response(200,'{"ok":true}'):response(429,'{"error":"quota"}');
 }catch{return response(503,'{"error":"unavailable"}');}
});
