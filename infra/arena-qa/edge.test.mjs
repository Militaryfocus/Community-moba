// Run locally with Node 24+; no network, credentials, or real database writes.
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
let handler;
globalThis.Deno={serve:(callback)=>{handler=callback},env:{get:(name)=>name==="SUPABASE_URL"?"https://mock.invalid":"mock-service"}};
const { valid }=await import("./edge.ts");
const source=await readFile(new URL("./edge.ts",import.meta.url),"utf8");
const anon=source.match(/const anon="([^"]+)"/)[1];
const numbers="frames humanFrames spectateFrames budget30 budget60 p95UpperMs completedMatches cpuSamples gpuSamples allocSamples drawSamples triangleSamples memorySamples unityMemorySamples allocatedBytes drawCalls triangles managedFirst managedLast managedPeak unityFirst unityLast unityPeak humanMs spectateMs worstMs cpuMs gpuMs".split(" ");
const boot={schema:1,run:"01234567-0123-4567-89ab-0123456789ab",sequence:1,version:"0.1.220448449",
 scope:"boot",status:"active",requestedFps:30,targetFps:30,displayHz:90,model:"QA",os:"Android",
 gpu:"test",api:"Vulkan",startedMatches:0,interruptions:0,metrics:Object.fromEntries(numbers.map(k=>[k,0]))};
const checkpoint={phase:"gameplay",secondsSinceStart:61,processPssKiB:412345,nativeHeapAllocatedBytes:123456,
 deviceAvailableMemoryBytes:4000000000,managedExceptions:0,managedErrors:0,unityLowMemorySignals:1,deviceLowMemory:false};
const exit={schema:1,reason:5,exitStatus:9,importance:100,matchedPreviousMarker:true,hasCheckpoint:true,
 previousVersion:"0.1.220448448",exitAgeSecondsAtCollection:10,exitSamplePssKiB:123456,
 exitSampleRssKiB:234567,checkpoint};
const report={...boot,sequence:2,exit};
const oldGameplay={...boot,scope:"gameplay",metrics:{...boot.metrics,frames:1,humanFrames:1,humanMs:33.33,
 p95UpperMs:34,worstMs:33.33}};
const emptyCheckpoint={...Object.fromEntries(Object.keys(checkpoint).map(k=>[k,0])),phase:"unknown",deviceLowMemory:false};
const noMarker={...report,exit:{...exit,matchedPreviousMarker:false,hasCheckpoint:false,
 previousVersion:"unknown",checkpoint:emptyCheckpoint}};
let n=0;
function check(value,expect,label){assert.equal(valid(value),expect,label);n++}
check(boot,true,"old boot exactly accepted");check(oldGameplay,true,"old gameplay accepted");
check(report,true,"new exit boot accepted");check(noMarker,true,"pre-instrumentation unknown accepted");
for(const [field,value] of Object.entries({reason:65,exitStatus:-65537,importance:1001,matchedPreviousMarker:1,
 hasCheckpoint:1,previousVersion:"0.1.123\n",exitAgeSecondsAtCollection:604801,exitSamplePssKiB:-1,
 exitSampleRssKiB:1.5,checkpoint:null,trace:"no",pid:123,account:"no",stacktrace:"no"}))
 check({...report,exit:{...exit,[field]:value}},false,"reject exit "+field);
for(const [field,value] of Object.entries({phase:"arbitrary",secondsSinceStart:31536001,processPssKiB:1073741825,
 nativeHeapAllocatedBytes:1099511627777,deviceAvailableMemoryBytes:"123",managedExceptions:-1,managedErrors:3.5,
 unityLowMemorySignals:2147483648,deviceLowMemory:1,message:"private",uid:1}))
 check({...report,exit:{...exit,checkpoint:{...checkpoint,[field]:value}}},false,"reject checkpoint "+field);
check({...oldGameplay,exit},false,"reject exit in gameplay");check({...report,scope:"stress"},false,"reject exit in stress");
check({...report,extra:"x"},false,"reject extra top-level field");check({...boot,exit:null},false,"reject null exit");
check({...boot,metrics:{...boot.metrics,extra:1}},false,"old metrics exact contract");
check({...report,exit:{...exit,matchedPreviousMarker:false}},false,"reject unverified previous version");
check({...noMarker,exit:{...noMarker.exit,checkpoint}},false,"reject checkpoint data with no marker");
let forwarded;
globalThis.fetch=async (url,options)=>{
 assert.equal(url,"https://mock.invalid/rest/v1/rpc/arena_qa_ingest_v1");forwarded=JSON.parse(options.body);return new Response("true");
};
const call=body=>handler(new Request("https://mock.invalid/qa",{method:"POST",
 headers:{authorization:"Bearer "+anon,"content-type":"application/json"},body:JSON.stringify(body)}));
assert.equal((await call(report)).status,200);assert.deepEqual(forwarded.p_payload,report);n++;
assert.equal((await call(boot)).status,200);assert.deepEqual(forwarded.p_payload,boot);n++;
assert.equal((await call({...report,exit:{...exit,pid:1}})).status,400);n++;
assert.equal((await call({...boot,model:"a".repeat(9000)})).status,400);n++;
console.log("ARENA_QA_EDGE_EXIT_PASS "+n+" validation/handler checks; no network");
