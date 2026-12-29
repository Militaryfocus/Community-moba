using UnityEngine;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private GameObject artTrial;
        private Animation[] trialActors;
        private int trialBatch,trialFrames;
        private float trialClock,trialSample;
        private readonly int[] trialHistogram=new int[251];
        private string trialResult;

        private void BeginArtTrial()
        {
            if(artTrial!=null || sim!=null || projectedQa!=null || battleCamera==null ||
                lobbyActor==null || selectorSlots==null || selectorSlots.Length==0)return;
            trialResult=null;
            trialClock=trialSample=0;
            trialBatch=-1;
            trialFrames=0;
            System.Array.Clear(trialHistogram,0,trialHistogram.Length);
            artTrial=new GameObject("Costume test");
            artTrial.transform.SetParent(transform,false);
            var position=lobbyActor.transform.position;
            trialActors=new Animation[10];
            for(int i=0;i<trialActors.Length;i++)
            {
                int slot=selectorSlots[(i+lobbyChoice)%selectorSlots.Length];
                var actor=Instantiate(avatars[slot],artTrial.transform);
                AttachAttire(actor,slot);
                actor.transform.SetPositionAndRotation(position+
                    new Vector3((i%5-2)*.98f+(i/5)*.24f,.62f*(i/5),1.10f*(i/5)-.43f),
                    Quaternion.Euler(0,175+(i%5-2)*14,0));
                var anim=trialActors[i]=actor.GetComponentInChildren<Animation>(true);
                HeroChoreography.Attach(actor,anim,heroKits[slot].id);
            }
            lobbyActor.SetActive(false);
        }

        private void CloseArtTrial()
        {
            if(artTrial==null)return;
            artTrial.SetActive(false);
            Destroy(artTrial);
            artTrial=null;
            trialActors=null;
            if(lobbyActor!=null)lobbyActor.SetActive(true);
        }

        // A short rendering test in the actual camera, using the current
        // device, resolution, materials and animation system. This measures
        // presentation only. The independent 5 vs 5 soak still exercises AI.
        private void AdvanceArtTrial()
        {
            if(artTrial==null)return;
            if(homePanel!=HomePanel.Graphics || !lobbyModes || !fineOpen || sim!=null ||
                !qaApplicationFocused || qaApplicationPaused || projectedQa!=null)
            {CloseArtTrial();return;}
            float dt=Time.unscaledDeltaTime;
            trialClock+=dt;
            int batch=Mathf.FloorToInt(trialClock/.85f);
            if(batch!=trialBatch)
            {
                trialBatch=batch;
                for(int i=0;i<trialActors.Length;i++)
                {
                    var anim=trialActors[i];
                    if(anim==null)continue;
                    int slot=selectorSlots[(i+lobbyChoice)%selectorSlots.Length];
                    var skills=OriginalSkillClips(heroKits[slot].id);
                    int action=(batch+i)%5;
                    string clip=action==3?"attack":action==4?"run":skills[action];
                    if(anim.GetClip(clip)==null)continue;
                    anim[clip].wrapMode=WrapMode.Loop;
                    anim.CrossFade(clip,.09f);
                }
            }
            if(trialClock<1.6f || dt<=0f)return;
            trialSample+=dt;
            trialFrames++;
            trialHistogram[Mathf.Min(250,Mathf.CeilToInt(1000*dt))]++;
            if(trialSample<8f || trialFrames<16)return;
            CloseArtTrial();
            int p95=0,count=0;
            while(p95<250 && (count+=trialHistogram[p95])*100<trialFrames*95)p95++;
            float fps=trialFrames/trialSample;
            int target=Application.targetFrameRate>0?Application.targetFrameRate:60;
            float ratio=Mathf.Max(p95*target/1000f,target/fps);
            int requested=ratio>2f?0:ratio>1.45f?ArtTier-2:ratio>1.16f?ArtTier-1:
                ratio<=1.09f && fps>=target*.96f?ArtTier+1:ArtTier;
            // Do not increase the resolution and tier together on a device
            // tested below the next tier's render budget.
            if(Application.isMobilePlatform && requested>ArtTier &&
                renderLimit<ArenaArtPolicy.Edge(requested,Mathf.Min(mobileNativeWidth,mobileNativeHeight)))
                requested=ArtTier;
            int level=ArenaArtPolicy.Resolve(Mathf.Clamp(requested,0,3),
                SystemInfo.systemMemorySize,SystemInfo.graphicsShaderLevel,mobileSurfaceReduced);
            trialResult=Mathf.RoundToInt(fps)+" FPS  ·  p95 "+p95+" ms  ·  "+Label(ArtLabel(level));
            artRequest=level;
        }

        private void TrialOverlay(Rect safe,float s)
        {
            var r=new Rect(safe.center.x-282*s,safe.yMax-107*s,564*s,79*s);
            int percent=Mathf.Min(99,Mathf.FloorToInt(100*trialSample/8));
            if(HomeButton(r,Label("EART_TESTING")+"  "+percent+"%   ·   "+Label("LEG_BACK"),20,s))CloseArtTrial();
        }
    }
}
