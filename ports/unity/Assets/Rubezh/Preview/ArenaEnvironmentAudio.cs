using System;
using Rubezh.Simulation;
using UnityEngine;
using N2=System.Numerics.Vector2;

namespace Rubezh.Preview
{
    // Public terrain ambience is independent of actor state. Dynamic sounds
    // are emitted only after the simulation's team-visibility checks.
    public sealed class ArenaEnvironmentAudio : MonoBehaviour
    {
        public AudioClip wind,leaves,campWindup,campStrike,turtleWindup,turtleStrike,towerImpact,towerRubble;
        private AudioSource windVoice,forestVoice;
        private readonly AudioSource[] voices=new AudioSource[4];
        private int next;
        private N2[] forestSites=Array.Empty<N2>();
        private uint[] campImpact=Array.Empty<uint>(),towerSeen=Array.Empty<uint>();
        private bool[] towerAlive=Array.Empty<bool>();
        private uint turtleImpactAt;
        private N2 listener;
        private bool active;

        private AudioSource Voice(string name,bool spatial)
        {
            var obj=new GameObject(name);obj.transform.SetParent(transform,false);
            var voice=obj.AddComponent<AudioSource>();voice.playOnAwake=false;
            voice.spatialBlend=spatial?1:0;voice.dopplerLevel=0;voice.rolloffMode=AudioRolloffMode.Linear;
            voice.minDistance=2;voice.maxDistance=15;voice.volume=.24f;
            return voice;
        }

        public void Begin(SkirmishView.Map map,OfflineSkirmish match=null)
        {
            End();
            forestSites=Array.ConvertAll(map.side_camps.sites,c=>new N2(c.center[0],c.center[1]));
            if(windVoice==null)windVoice=Voice("Public arena wind",false);
            if(forestVoice==null)forestVoice=Voice("Public forest breeze",true);
            for(int i=0;i<voices.Length;i++)if(voices[i]==null)voices[i]=Voice("Confirmed arena effect "+i,true);
            windVoice.clip=wind;windVoice.loop=true;windVoice.volume=.10f;
            forestVoice.clip=leaves;forestVoice.loop=true;forestVoice.volume=0;
            if(wind!=null)windVoice.Play();if(leaves!=null)forestVoice.Play();
            campImpact=new uint[match?.Neutrals?.Monsters.Count??0];
            towerSeen=new uint[match?.Lanes?.Objectives.BuildingCount??0];towerAlive=new bool[towerSeen.Length];
            if(match?.Lanes is {} lanes)
                for(int i=0;i<towerAlive.Length;i++)towerAlive[i]=lanes.Objectives.BuildingAt(i).Health>0;
            turtleImpactAt=0;active=true;
        }

        public void Follow(N2 point)
        {
            if(!active)return;
            listener=point;float nearest=float.PositiveInfinity;N2 site=point;
            foreach(var p in forestSites)
            {
                float distance=N2.DistanceSquared(point,p);
                if(distance<nearest){nearest=distance;site=p;}
            }
            if(forestVoice!=null)
            {
                forestVoice.transform.position=new Vector3(site.X,.8f,site.Y);
                forestVoice.volume=Mathf.MoveTowards(forestVoice.volume,.14f*Mathf.Clamp01(1-Mathf.Sqrt(nearest)/10f),Time.unscaledDeltaTime*.16f);
            }
        }
        private void Emit(AudioClip clip,N2 pos)
        {
            if(!active||clip==null||N2.DistanceSquared(listener,pos)>14f*14f)return;
            var v=voices[next];next=(next+1)%voices.Length;
            v.transform.position=new Vector3(pos.X,.6f,pos.Y);v.clip=clip;v.Play();
        }

        public void ConfirmedTick(OfflineSkirmish match,int observer)
        {
            if(!active)return;
            if(match.Ended){End();return;}
            var viewer=match.PlayerAt(observer);
            listener=viewer.Hero.Position;int team=match.LocalTeam;uint tick=match.TickIndex;
            if(match.Neutrals is {} neutrals)
            {
                var monsters=neutrals.Monsters;
                for(int i=0;i<monsters.Count&&i<campImpact.Length;i++)
                {
                    var c=monsters[i];uint impact=c.ImpactAt;
                    if(c.Alive&&match.CanSeePoint(team,c.Position,c.Radius))
                    {
                        if(impact>tick&&campImpact[i]!=impact)Emit(campWindup,c.Position);
                        else if(campImpact[i]==tick&&impact==0&&c.Phase==NeutralObjectives.CampPhase.Chase)Emit(campStrike,c.Position);
                    }
                    // If the sound was concealed at windup it cannot be
                    // replayed later when the actor is finally discovered.
                    campImpact[i]=impact;
                }
                if(neutrals.Spirit is {} turtle)
                {
                    uint impact=turtle.ImpactAt;
                    if(turtle.Alive&&match.CanSeePoint(team,turtle.Position,turtle.Radius))
                    {
                        if(impact>tick&&impact!=turtleImpactAt)Emit(turtleWindup,turtle.Position);
                        else if(turtleImpactAt==tick&&impact==0&&turtle.Phase==NeutralObjectives.CampPhase.Chase)Emit(turtleStrike,turtle.Position);
                    }
                    turtleImpactAt=impact;
                }
            }
            if(match.Lanes is {} lanes)
                for(int i=0;i<towerSeen.Length;i++)
                {
                    if(lanes.TryDefenseImpact(i,out uint shot,out N2 point)&&shot==tick&&shot!=towerSeen[i])
                    {towerSeen[i]=shot;Emit(towerImpact,point);}
                    var b=lanes.Objectives.BuildingAt(i);
                    if(towerAlive[i]&&b.Health<=0&&match.CanSeePoint(team,b.Position))Emit(towerRubble,b.Position);
                    towerAlive[i]=b.Health>0;
                }
        }
        public void SetPaused(bool value)
        {
            if(!active)return;
            if(value){windVoice.Pause();forestVoice.Pause();foreach(var v in voices)v.Pause();}
            else{windVoice.UnPause();forestVoice.UnPause();foreach(var v in voices)v.UnPause();}
        }
        public void End()
        {
            active=false;
            windVoice?.Stop();forestVoice?.Stop();
            foreach(var v in voices)if(v!=null)v.Stop();
        }
    }
}
