#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    // Optional, bounded presentation stream. Never feeds back into the match.
    public sealed partial class OfflineSkirmish
    {
        // Optional HUD feed, local victim only. Resolve anonymity on the
        // actual hit, before death clears vision. No position or hidden id is
        // retained, even if the attacker becomes visible later.
        internal enum Injury { Physical, Magic, Pure, Other }
        internal readonly struct LocalBlow
        {
            internal readonly int Owner, Slot;
            internal readonly uint Tick;
            internal readonly Injury Kind;
            internal readonly float Health, Shield,Raw,Mitigation,Guard,Excess,BreakBonus;
            internal readonly bool Lethal;
            internal LocalBlow(int owner,int slot,uint tick,Injury kind,float health,float shield,bool lethal,float raw=0,float mitigation=0,float guard=0,float excess=0,float breakBonus=0)
            { Owner=owner;Slot=slot;Tick=tick;Kind=kind;Health=health;Shield=shield;Lethal=lethal;
              Raw=raw;Mitigation=mitigation;Guard=guard;Excess=excess;BreakBonus=breakBonus; }
        }
        internal event Action<LocalBlow>? LocalImpact;
        private void RecordImpact(int source,bool basic,bool pure,bool spell,bool reflected,KitSkill? skill,
            float lost,float shield,bool lethal,float raw,float mitigation,float guard,float excess,float bonus)
        {
            bool known=source>=0 && source<rosterKits.Length && hp[source]>0 && CanSeeHero(LocalTeam,source);
            int slot=-1;
            if(known)
            {
                if(basic)slot=0;
                else if(skill!=null && rosterKits[source].Spec is {} kit)
                {
                    int k=Array.IndexOf(kit.skills,skill);
                    if(k>=0 && k<3)slot=k+1;
                }
                else if(reflected)slot=-2;
            }
            // Environment and redacted attacks have no disclosed damage school.
            var kind=!known ? Injury.Other : pure ? Injury.Pure :
                spell || (!basic && Magical(source)) ? Injury.Magic : Injury.Physical;
            LocalImpact?.Invoke(new LocalBlow(known?source:-1,slot,TickIndex,kind,Math.Max(0,lost),shield,lethal,
                known?raw:0,known?mitigation:0,known?guard:0,known?excess:0,known?bonus:0));
        }

        internal int VisibleControlTicks(int i)
        {
            if(i<0||i>=rosterKits.Length||hp[i]<=0||!CanSeeHero(LocalTeam,i))return 0;
            uint end=Math.Max(blockActionUntil[i],Math.Max(KitTaunter(i,TickIndex)>=0?rosterKits[i].Taunted:0u,rosterKits[i].Rooted));
            return end>TickIndex?(int)(end-TickIndex):0;
        }
        internal int LocalControlTicks()
        {
            int i=humanIndex;
            if(hp[i]<=0 || i>=rosterKits.Length)return 0;
            var state=rosterKits[i];
            // Match the priority of the one label displayed by DrawFightVitals.
            uint until=blockActionUntil[i]>TickIndex?blockActionUntil[i]:
                KitTaunter(i,TickIndex)>=0?state.Taunted:state.Rooted>TickIndex?state.Rooted:state.Slowed;
            return until<=TickIndex?0:(int)Math.Min(until-TickIndex,60000u);
        }

        public enum SkillVisualKind { Cast, Link, Dash, Impact, Heal, Shield, Zone, Control }
        public readonly struct SkillVisualCue
        {
            public readonly SkillVisualKind Kind;
            public readonly int Owner, Slot, Target;
            public readonly Vector2 Origin, Point;
            public readonly float Radius, Amount;
            public readonly bool HasOrigin;
            public SkillVisualCue(SkillVisualKind kind, int owner, int slot, int target,
                Vector2 origin, Vector2 point, float radius, float amount, bool hasOrigin)
            {
                Kind=kind; Owner=owner; Slot=slot; Target=target;
                Origin=origin; Point=point; Radius=radius; Amount=amount; HasOrigin=hasOrigin;
            }
        }

        [Flags] public enum KitVisualStatus { None=0, Stun=1, Root=2, Slow=4, Haste=8, Taunt=16, Guard=32 }
        public KitVisualStatus VisualStatus(int index)=>VisualStatus(index,LocalTeam);
        internal KitVisualStatus VisualStatus(int index,int team)
        {
            if (index < 0 || index >= rosterKits.Length || hp[index] <= 0f) return KitVisualStatus.None;
            var state=rosterKits[index];
            var status=KitVisualStatus.None;
            if (TickIndex < blockActionUntil[index]) status |= KitVisualStatus.Stun;
            if (TickIndex < state.Rooted) status |= KitVisualStatus.Root;
            if (TickIndex < state.Slowed) status |= KitVisualStatus.Slow;
            if (TickIndex < state.Hasted) status |= KitVisualStatus.Haste;
            if (KitTaunter(index,TickIndex)>=0) status |= KitVisualStatus.Taunt;
            if(TickIndex<state.Reducing||ActiveSkillShield(index)>0f||TeamGuardActive(index,team))status|=KitVisualStatus.Guard;
            return status;
        }

        // Rendering-only contact bearings. No target ID, world position,
        // replay input or outgoing network data is retained here.
        private (uint Tick, float Angle, bool Skill)[]? bearings;
        internal void FaceContact(int index,Vector2 point,bool skill=false,int target=-1)
        {
            if(bearings==null||index<0||index>=PlayerCount||!CanSeeHero(visualTeam,index))return;
            if(target>=0 ? !CanSeeHero(visualTeam,target) : !CanSeePoint(visualTeam,point))return;
            if(!skill&&bearings[index].Tick==TickIndex&&bearings[index].Skill)return;
            var offset=point-motion.HeroAt(index).Position;
            if(offset.LengthSquared()>.000001f)
                bearings[index]=(TickIndex,MathF.Atan2(offset.Y,offset.X),skill);
        }
        public bool TryContactFacing(int index,out float angle,out bool skill)
        {
            angle=0f;skill=false;
            if(bearings==null||index<0||index>=PlayerCount||TickIndex==0||
                bearings[index].Tick!=TickIndex||hp[index]<=0f||!CanSeeHero(visualTeam,index))return false;
            angle=bearings[index].Angle;skill=bearings[index].Skill;
            return true;
        }

        private int visualTeam = -1;
        private List<SkillVisualCue>[]? authorityVisuals;
        internal void EnableAuthorityVisuals() =>
            authorityVisuals=new[]{new List<SkillVisualCue>(96),new List<SkillVisualCue>(96)};
        internal IReadOnlyList<SkillVisualCue> AuthorityVisuals(int team)=>authorityVisuals?[team]??throw new InvalidOperationException();
        private void ClearVisuals()
        {
            skillVisuals.Clear();
            if(authorityVisuals!=null)foreach(var list in authorityVisuals)list.Clear();
        }
        private readonly List<SkillVisualCue> skillVisuals = new List<SkillVisualCue>();
        public IReadOnlyList<SkillVisualCue> SkillVisuals => skillVisuals;
        public void EnableSkillVisuals(int team)
        {
            if (team != 0 && team != 1) throw new ArgumentOutOfRangeException(nameof(team));
            visualTeam=team;
            bearings=new (uint Tick,float Angle,bool Skill)[PlayerCount];
            skillVisuals.Clear();
            Lanes?.EnableCreepDeathPresentation(this,team);
        }
        private void SkillVisual(SkillVisualKind kind, int owner, int slot, int target,
            Vector2 origin, Vector2 point, float radius=0f, float amount=0f)
        {
            if(visualTeam>=0) AddFilteredVisual(visualTeam,skillVisuals,kind,owner,slot,target,origin,point,radius,amount);
            if(authorityVisuals!=null)
                for(int team=0;team<2;team++)AddFilteredVisual(team,authorityVisuals[team],kind,owner,slot,target,origin,point,radius,amount);
        }
        private void AddFilteredVisual(int team,List<SkillVisualCue> result,SkillVisualKind kind,int owner,int slot,int target,
            Vector2 origin,Vector2 point,float radius,float amount)
        {
            if(result.Count>=96)return;
            bool targetVisible=target >= 0
                ? hp[target] > 0f && CanSeeHero(team,target)
                : CanSeePoint(team,point);
            if (!targetVisible) return;
            bool originVisible=hp[owner]>0f && CanSeeHero(team,owner) &&
                (motion.HeroAt(owner).Spec.Team==team || CanSeePoint(team,origin));
            // No hidden caster location or identity in visible victim effects.
            result.Add(new SkillVisualCue(kind,originVisible?owner:-1,
                originVisible?slot:0,target,originVisible?origin:point,point,
                radius,amount,originVisible));
        }
    }
}
