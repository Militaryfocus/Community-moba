using Rubezh.Simulation;
using UnityEngine;
using Cut=Rubezh.Preview.ArenaSkillLight.Cut;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private SpireState finishingHeart;
        private float finaleAge;

        private void CrownLight(SpireState state,uint tick,Vector3 at,bool allied,int index)
        {
            // The final two structure markers are the cores (BuildJadeFortresses).
            bool core=index>=spires.Length-2;
            var lens=at+Vector3.up*(core?2.38f:3.08f);
            var team=allied?new Color(.31f,.81f,1f):new Color(1f,.45f,.13f);
            if(state.Fire>0f)
            {
                team.a=state.Fire;
                Motif(lens,Cut.Nova,team,.39f+.63f*state.Fire,.34f+.92f*state.Fire);
                if(RichLight)
                {
                    float lift=(1f-state.Fire)*.28f;
                    for(int s=-1;s<=1;s+=2)
                        Motif(lens+rayRight*s*(.42f+lift),Cut.Ray,team,.61f,s*(1.17f+lift));
                }
            }
            else if(state.Focus)
            {
                var heat=new Color(1f,.24f,.06f,.74f);
                for(int s=-1;s<=1;s+=2)
                    Motif(lens+rayRight*(s*.38f),Cut.Eclipse,heat,.57f,s>0?0:Mathf.PI);
            }
            if(!RichLight || !ArtMotion || state.Wear<=.6f || !MotifRoom)return;
            // Smoke rolls out of the worn stone. On the first hidden tick
            // the entire effect disappears with the observed health value.
            float wear=(state.Wear-.6f)*2.5f;
            for(int j=0;j<3;j++)
            {
                float t=((tick+(uint)(index*13+j*23))%72u)/72f;
                var dir=Heading17(index*.56f+j*2.39f);
                var center=at+dir*(.53f+.36f*t)+Vector3.up*(.84f+1.23f*t);
                float fade=4f*t*(1f-t);
                var soot=new Color(.29f,.22f,.17f,wear*fade*.76f);
                var crest=center+Vector3.up*(.61f+.49f*t)+rayRight*(.18f*t);
                if(TakeAccent(soot.a))
                {
                    var dx=rayRight*(.31f+.38f*t);
                    LightQuad(center-dx,center+dx,crest+dx,crest-dx,soot,soot,(int)Accent.Dust,0f,1f);
                }
                Motif(center,Cut.Flame,new Color(1f,.48f,.13f,wear*fade),.29f-.19f*t,-.28f);
            }
        }

        // Two separate materials in flight: cold splinters from a broken
        // barrier, tumbling masonry and copper when the foundation gives way.
        private void Rupture(Vector3 at,Color tint,float t,bool falling)
        {
            if(!ArtMotion || t>=1)return;
            int n=RichLight?(falling?13:7):2;
            for(int j=0;j<n && MotifRoom;j++)
            {
                float u=Mathf.Clamp01((t-(j%4)*.044f)*1.21f);
                if(u<=0 || u>=1)continue;
                float angle=j*2.39996f;
                var ray=Heading17(angle);
                float rise=falling?(.86f+.33f*(j%4)):1.62f;
                float lift=rise*(1f-u*u)+(falling?1.9f:1.04f)*u*(1f-u);
                var p=at+ray*(.49f+(1.17f+.29f*(j%3))*u)+Vector3.up*lift;
                var stone=j%3==0?new Color(.83f,.53f,.21f):new Color(.52f,.56f,.59f);
                var color=falling?Color.Lerp(stone,tint,.22f):tint;
                color.a=Mathf.Clamp01((1f-u)*3.2f);
                Motif(p,falling?Cut.Flint:Cut.Seal,color,.18f+.059f*(j%4),angle+u*5.61f);
            }
        }

        // Match time freezes upon victory. Advance just the witnessed core
        // collapse on the unscaled presentation clock for at most 1.5 s.
        private void DrawFinale(uint tick,MapSnapshot frame)
        {
            if(spires==null)return;
            if(frame!=null)
            {
                for(int j=0;j<frame.Entities.Length;j++)
                {
                    var e=frame.Entities[j];
                    if(e.Kind==MapEntityKind.Building && e.Variant==3 && e.Health==0 && (e.Flags&1)==0)
                        HeartBreak(e.Id,tick,Raised(e.Position,0f),e.Team==frame.Team);
                }
            }
            else if(lanes!=null)
            {
                for(int j=0;j<lanes.Objectives.BuildingCount;j++)
                {
                    var b=lanes.Objectives.BuildingAt(j);
                    if(b.IsCore && b.Health<=0)
                        HeartBreak(j,tick,Raised(b.Position,0f),b.Team==sim.LocalTeam);
                }
            }
        }

        private void HeartBreak(int index,uint tick,Vector3 at,bool allied)
        {
            if((uint)index>=(uint)spires.Length)return;
            var s=spires[index];
            if(s==null || s.Alive || !s.Known || s.Tick!=tick)return;
            if(finishingHeart!=s)
            {
                if(s.Collapse<=0)return;
                finishingHeart=s;
                finaleAge=0;
            }
            float t=finaleAge/1.5f;
            if(!matchPaused && !playbackPaused)finaleAge+=Time.unscaledDeltaTime;
            if(t>=1 || !InShot(at))return;
            if(s.Collapse>0)FractureLight(index,tick,at,allied);
            Impulse(at,1f,t*5.8f);
            var tint=allied?new Color(.36f,.81f,1f):new Color(1f,.51f,.11f);
            CoreBurst(at,tint,t);
        }

        private void CoreBurst(Vector3 at,Color tint,float t)
        {
            float fade=(1f-t)*(1f-t);
            float front=1f-fade;
            tint.a=1f-t;
            var jewel=at+Vector3.up*(2.37f-.72f*front);
            Motif(jewel,Cut.Nova,tint,1.39f+.74f*front,.61f*front);
            LightColumn(at,tint,1.41f-.86f*front,2.7f+2.42f*front,.79f*fade);
            GroundLight(at,tint,1.7f+1.68f*front,.91f*fade,Accent.Fault);
            if(!RichLight || !ArtMotion)return;
            DebrisWake(at,tint,t,2.54f);
            int n=ArtTier>1?12:6;
            for(int j=0;j<n && MotifRoom;j++)
            {
                float angle=j*6.283185f/n+front*.37f;
                var p=at+Heading17(angle)*(.24f+2.13f*front);
                p+=Vector3.up*(2.21f*(1f-t*t)+(j%3-1)*front*.56f);
                if(p.y<.14f)continue;
                Motif(p,j%2==0?Cut.Plume:Cut.Seal,tint,.44f-.19f*front,angle+front*2.51f);
            }
        }
    }
}
