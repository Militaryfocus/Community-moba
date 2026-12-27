using Rubezh.Simulation;
using UnityEngine;
using N2=System.Numerics.Vector2;
using Water=Rubezh.Preview.JadeResponse.Phase;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        public Vector3[] jadeBankOffsets;
        private JadeResponse springState,vaultState;

        private static Water SpringActivity(NeutralObjectives.CampPhase phase)=>phase switch
        {
            NeutralObjectives.CampPhase.Windup=>Water.Danger,
            NeutralObjectives.CampPhase.Chase=>Water.Fight,
            NeutralObjectives.CampPhase.Return=>Water.Returning,
            _=>Water.Rest
        };
        private static Water VaultActivity(GuardianEncounter.Stance phase)=>phase switch
        {
            GuardianEncounter.Stance.Windup or GuardianEncounter.Stance.Impact=>Water.Danger,
            GuardianEncounter.Stance.Ready=>Water.Fight,
            GuardianEncounter.Stance.Absent=>Water.Waiting,
            _=>Water.Rest
        };

        // Authority snapshots carry only observed actors, not a visibility
        // polygon. Limit their response to the visible actor, never infer a
        // kill or a reset from its omission in the next snapshot.
        private void DrawBankResponse(MapSnapshot frame)
        {
            if(frame!=null)
            {
                springState=vaultState=default;
                foreach(var e in frame.Entities)
                {
                    if(!roomForLight)break;
                    bool vault=e.Kind==MapEntityKind.Lord;
                    if(!vault && e.Kind!=MapEntityKind.Turtle)continue;
                    var state=vault?VaultActivity((GuardianEncounter.Stance)e.Flags):
                        SpringActivity((NeutralObjectives.CampPhase)e.Flags);
                    if(state==Water.Waiting || state==Water.Rest)continue;
                    var point=Raised(e.Position,.035f);
                    if(InShot(point))
                        BankRipple(point,Vector3.right,Vector3.forward,state,vault,frame.Tick,0);
                }
                return;
            }
            if(jadeBankOffsets==null || jadeBankOffsets.Length!=6)return;
            int side=sim.LocalTeam;
            if(sim.Neutrals is {} jungle)
            {
                var basin=jungle.SpiritBasinCenter;
                Water seen=Water.Hidden;
                if(!sim.UsesTeamVision || sim.CanSeePoint(side,basin))
                {
                    var spirit=jungle.Spirit;
                    if(spirit==null)seen=Water.Waiting;
                    else if(!sim.UsesTeamVision || sim.CanSeePoint(side,spirit.Position,spirit.Radius))
                        seen=spirit.Alive?SpringActivity(spirit.Phase):Water.Waiting;
                }
                Shore(ref springState,basin,seen,false);
            }
            if(sim.Guardian is {} lord)
            {
                Water seen=Water.Hidden;
                if(!sim.UsesTeamVision || sim.CanSeePoint(side,lord.Position))
                    seen=VaultActivity(lord.Phase);
                Shore(ref vaultState,lord.Position,seen,true);
            }
        }

        private void Shore(ref JadeResponse memory,N2 center,Water seen,bool vault)
        {
            var state=memory.Observe(sim.LocalTeam,sim.TickIndex,seen,MatchMotion.TickRate,out float progress);
            if(state==Water.Hidden)return;
            for(int i=0;i<(RichLight?3:1) && roomForLight;i++)
            {
                var offset=jadeBankOffsets[(vault?3:0)+i];
                var point=Raised(center,0f)+offset;
                if(!InShot(point) || (sim.UsesTeamVision &&
                    !sim.CanSeePoint(sim.LocalTeam,new N2(point.x,point.z))))continue;
                offset.y=0;
                var outward=offset.normalized;
                BankRipple(point,outward,Vector3.Cross(Vector3.up,outward),state,vault,sim.TickIndex,progress);
            }
        }

        // Two short, open crests and a leaf or seam per station. The center
        // stays clear for the actual strike telegraph. Reuse the existing
        // light batch, which has a fixed limit even in a crowded fight.
        private void BankRipple(Vector3 point,Vector3 outward,Vector3 across,Water state,
            bool vault,uint tick,float progress)
        {
            bool danger=state==Water.Danger;
            bool fading=state==Water.Departure || state==Water.Reset;
            float beat=state==Water.Waiting?.13f:state==Water.Rest?.35f:
                state==Water.Returning?.48f:state==Water.Fight?.69f:1f;
            float time=tick/(float)MatchMotion.TickRate;
            float t=Mathf.Repeat(time*(.42f+beat*.93f),1f);
            if(fading)t=progress;
            if(state==Water.Arrival)t=1f-progress;
            if(state==Water.Returning)t=1f-t;
            Color tint=danger?new Color(1f,.32f,.11f):vault?
                new Color(1f,.78f,.36f):new Color(.39f,1f,.83f);
            float swell=4f*t*(1f-t);
            tint.a=beat*(.21f+.52f*swell)*(fading?1f-progress:1f);
            var ridge=point-outward*(t*.52f);
            var brim=across*(.25f+.45f*t);
            var curl=ridge+outward*.12f;
            Filament(curl-brim,ridge,tint,.023f,.066f);
            Filament(ridge,curl+brim,tint,.066f,.023f);
            if(!RichLight || state==Water.Waiting)return;
            if(vault)
            {
                var lintel=point+outward*.15f;
                Filament(point,lintel+Vector3.up*(.15f+.32f*swell),tint,.09f,.033f);
            }
            else
            {
                // A folded blade tilts as each crest reaches the lotus.
                var stem=point+Vector3.up*.12f;
                var tip=stem+across*(.13f+.23f*swell)+Vector3.up*(.28f-.17f*swell);
                LightQuad(stem,stem+outward*.082f,tip,tip-outward*.046f,tint,tint,1,0f,1f);
            }
        }
    }
}
