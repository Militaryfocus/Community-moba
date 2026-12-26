#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    // Optional, bounded presentation stream. Never feeds back into the match.
    public sealed partial class OfflineSkirmish
    {
        public enum SkillVisualKind { Cast, Link, Dash, Impact, Heal, Shield, Zone }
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
        public KitVisualStatus VisualStatus(int index)
        {
            if (index < 0 || index >= rosterKits.Length || hp[index] <= 0f) return KitVisualStatus.None;
            var state=rosterKits[index];
            var status=KitVisualStatus.None;
            if (TickIndex < blockActionUntil[index]) status |= KitVisualStatus.Stun;
            if (TickIndex < state.Rooted) status |= KitVisualStatus.Root;
            if (TickIndex < state.Slowed) status |= KitVisualStatus.Slow;
            if (TickIndex < state.Hasted) status |= KitVisualStatus.Haste;
            if (TickIndex < state.Taunted) status |= KitVisualStatus.Taunt;
            if(TickIndex<state.Reducing||ActiveSkillShield(index)>0f||TeamGuardActive(index))status|=KitVisualStatus.Guard;
            return status;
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
