using UnityEngine;
using Rubezh.Simulation;
using N2=System.Numerics.Vector2;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private const string HapticKey="Arena.Haptics.v1";
        private bool hapticEnabled;
        private float nextVibe;
        private int builtClips,poolHead,priorGold;
        private readonly AudioClip[] accents=new AudioClip[LegendSound.Count];
        private AudioSource[] emitters;
        private Ear[] ears;
        private struct Ear
        {
            internal N2 Position;
            internal bool InSight;
            internal uint Shot,First,Second,Third;
            internal float Walk,Shield;
            internal int Portrait,Strike;
        }

        // Bake one accent at a time during idle/versus frames. A direct
        // rematch without an intro falls back to the existing sound bank.
        private void WarmAccent()
        {
            if(lightPressure || builtClips>=accents.Length || qaApplicationPaused || !qaApplicationFocused ||
                qaStressScene || projectedQa!=null || academy!=null)return;
            EnsureAccents();
            int id=builtClips++;
            var samples=LegendSound.Make(id);
            var clip=AudioClip.Create("Rift "+id,samples.Length,1,LegendSound.Rate,false);
            if(clip!=null && clip.SetData(samples,0))accents[id]=clip;
            else if(clip!=null)Destroy(clip);
        }

        private void BeginAcoustics()
        {
            if(qaStressScene || projectedQa!=null || combatAudio==null)return;
            EnsureAccents();
            priorGold=sim.Economy?.TotalGold(playerIndex)??0;
            ears=new Ear[sim.PlayerCount];
            for(int i=0;i<ears.Length;i++)
            {
                int slot=chronicleSlots[i];
                ears[i].Portrait=HeroCatalog.Portrait(heroKits[slot].id);
                ears[i].Strike=heroStats[slot].role switch
                {"mage" or "support"=>LegendSound.Crystal,"marksman"=>LegendSound.Bow,_=>LegendSound.Steel};
            }
        }

        private void EnsureAccents()
        {
            if(emitters==null)
            {
                emitters=new AudioSource[5];
                for(int i=0;i<emitters.Length;i++)
                {
                    var v=gameObject.AddComponent<AudioSource>();
                    v.playOnAwake=false;v.loop=false;v.spatialBlend=0;v.priority=168;
                    emitters[i]=v;
                }
            }
        }

        private void StopAccents()
        {
            if(emitters!=null)foreach(var voice in emitters)if(voice!=null)voice.Stop();
        }

        private void EndAcoustics()
        {
            StopAccents();
            foreach(var clip in accents)if(clip!=null)Destroy(clip);
        }

        private void SoundAccent(int id,float gain,float pan=0)
        {
            if((uint)id>=accents.Length || accents[id]==null || gain<.012f || emitters==null)return;
            int limit=ArtTier==0 || lightPressure?2:ArtTier==1?3:5;
            int chosen=-1;float quiet=gain;
            for(int j=0;j<limit;j++)
            {
                int i=(poolHead+j)%limit;
                var current=emitters[i];
                if(!current.isPlaying){chosen=i;break;}
                if(current.volume<quiet){chosen=i;quiet=current.volume;}
            }
            if(chosen<0)return;
            poolHead=(chosen+1)%limit;
            var voice=emitters[chosen];
            voice.clip=accents[id];voice.panStereo=Mathf.Clamp(pan,-.88f,.88f);
            voice.volume=gain;voice.Play();
        }

        private int Surface(int index,N2 p)
        {
            if(sim.InBrush(index))return LegendSound.Grass;
            float ax=p.X-jadePools.x,ay=p.Y-jadePools.y,bx=p.X-jadePools.z,by=p.Y-jadePools.w;
            return Mathf.Min(ax*ax+ay*ay,bx*bx+by*by)<16?LegendSound.Water:LegendSound.Stone;
        }

        private void SkipAccents()
        {
            if(ears!=null)for(int i=0;i<ears.Length;i++){ears[i].InSight=false;ears[i].Walk=0;}
            combatAudio?.SkipToPresent();
        }

        private void SoundTick()
        {
            if(ears==null || qaApplicationPaused || !qaApplicationFocused || matchPaused ||
               playbackPaused || economyOverlay.IsOpen || sim.Ended)return;
            int observer=CameraSubjectIndex;
            if((uint)observer>=ears.Length)return;
            var listener=sim.PlayerAt(observer).Hero.Position;
            Vector3 right=battleCamera==null?Vector3.right:battleCamera.transform.right;
            for(int i=0;i<ears.Length;i++)
            {
                ref var e=ref ears[i];
                var p=sim.PlayerAt(i);
                bool here=i==observer;
                bool seen=p.Alive && (here || sim.CanSeeHero(sim.LocalTeam,i));
                if(!seen){e.InSight=false;e.Walk=0;continue;}
                var position=p.Hero.Position;
                var d=position-listener;
                float dist2=d.LengthSquared();
                uint one=sim.HeroSkillCue(i,1),two=sim.HeroSkillCue(i,2),three=sim.HeroSkillCue(i,3);
                if(e.InSight && dist2<144)
                {
                    float gain=here?1:.64f*(1-Mathf.Sqrt(dist2)/12);
                    float pan=(d.X*right.x+d.Y*right.z)*.11f;
                    float step=N2.Distance(e.Position,position);
                    if(step<.65f)e.Walk+=step;
                    if(e.Walk>=1.55f)
                    {
                        e.Walk=0;
                        if(here || (ArtTier>=2 && dist2<15))SoundAccent(Surface(i,position),gain*.071f,pan);
                    }
                    int cast=three!=0 && three!=e.Third?2:two!=0 && two!=e.Second?1:one!=0 && one!=e.First?0:-1;
                    if(cast>=0)
                    {
                        SoundAccent(e.Portrait*3+cast,gain*.32f,pan);
                        if(i==playerIndex)Pulse(cast==2);
                    }
                    else if(p.LastShot!=0 && p.LastShot!=e.Shot)SoundAccent(e.Strike,gain*.17f,pan);
                    if(e.Shield>0 && p.Shield<=0 && sim.CombatHitAt(i).Tick==sim.TickIndex)
                    {
                        SoundAccent(LegendSound.Shield,gain*.25f,pan);
                        if(i==playerIndex)Pulse(true);
                    }
                }
                e.InSight=true;e.Position=position;e.Shot=p.LastShot;
                e.First=one;e.Second=two;e.Third=three;e.Shield=p.Shield;
            }
            if(!ReadOnlyView && sim.Economy is { Enabled:true } purse)
            {
                int gold=purse.TotalGold(playerIndex);
                if(gold-priorGold>=20)SoundAccent(LegendSound.Coins,.13f);
                priorGold=gold;
            }
        }

        private void Pulse(bool heavy)
        {
            float now=Time.unscaledTime;
            if(!LegendRules.CanPulse(hapticEnabled,!qaApplicationPaused && qaApplicationFocused,
                !ReadOnlyView && !qaStressScene,!Application.isMobilePlatform || matchPaused || economyOverlay.IsOpen,
                now,nextVibe))return;
            nextVibe=now+(heavy?.38f:.19f);
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using var unity=new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity=unity.GetStatic<AndroidJavaObject>("currentActivity");
                activity.Call("runOnUiThread",new AndroidJavaRunnable(()=>
                {
                    try
                    {
                        using var player=new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                        using var current=player.GetStatic<AndroidJavaObject>("currentActivity");
                        using var window=current.Call<AndroidJavaObject>("getWindow");
                        using var view=window.Call<AndroidJavaObject>("getDecorView");
                        if(view.Call<bool>("hasWindowFocus"))view.Call<bool>("performHapticFeedback",heavy?0:3);
                    }
                    catch(System.Exception){ /* Optional system feedback. */ }
                }));
            }
            catch(System.Exception){nextVibe=now+5f;}
#endif
        }
    }
}
