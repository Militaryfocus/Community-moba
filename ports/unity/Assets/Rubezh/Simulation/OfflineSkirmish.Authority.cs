#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    // Server-only assignment of seats. No network packet can change the mask.
    // Nullable input means a bot; a present default input means an idle player.
    internal readonly struct AuthorityInput
    {
        public readonly Vector2 Move;
        public readonly Vector2? Aim;
        public readonly bool Attack,Recall;
        public readonly int Skill;
        public AuthorityInput(Vector2 move,bool attack,int skill=0,Vector2? aim=null,bool recall=false)
        {Move=move;Attack=attack;Skill=skill;Aim=aim;Recall=recall;}
    }
    public sealed partial class OfflineSkirmish
    {
        private AuthorityInput?[]? authorityInputs;
        private bool IsControlled(int index)=>authorityInputs!=null?authorityInputs[index].HasValue:!BotScrimmage&&index==humanIndex;
        internal void ConfigureAuthoritySeats(IReadOnlyCollection<int> seats)
        {
            if(TickIndex!=0||authorityInputs!=null||IsRecordingReplay||!UsesTeamVision||
                Lanes?.HasThreeRoutes!=true||!AlternateMapCombat||rosterKits.Length!=PlayerCount||
                seats.Count<1||seats.Count>PlayerCount)
                throw new InvalidOperationException("Authority requires a fresh, fully configured three-lane match.");
            for(int i=0;i<PlayerCount;i++)
                if(MapMatchWire.HeroKind(rosterKits[i].Spec?.id)==MapHeroKind.Unknown)
                    throw new InvalidOperationException("Unknown network hero: compatible authored roster required.");
            var input=new AuthorityInput?[PlayerCount];
            foreach(int i in seats)
            {
                if((uint)i>=(uint)PlayerCount||input[i].HasValue||rosterKits[i].Spec==null)
                    throw new ArgumentException("Invalid authoritative seat.",nameof(seats));
                input[i]=default(AuthorityInput);
            }
            authorityInputs=input;
            EnableAuthorityVisuals();
        }
        internal void SetAuthorityInput(int seat,AuthorityInput input)
        {
            if(authorityInputs==null||(uint)seat>=(uint)PlayerCount||!authorityInputs[seat].HasValue)
                throw new InvalidOperationException("No controlled seat.");
            authorityInputs[seat]=input;
        }
        internal void AdvanceAuthoritative()
        {
            if(authorityInputs==null)throw new InvalidOperationException("No authority seats configured.");
            Advance(Vector2.Zero,false);
            for(int i=0;i<authorityInputs.Length;i++)
                if(authorityInputs[i] is {} input)
                    authorityInputs[i]=new AuthorityInput(input.Move,input.Attack);
        }
        internal int AuthorityActionActor(int order)=>CombatActor(order);
        internal MapHeroKind SeatArchetype(int index)=>MapMatchWire.HeroKind(rosterKits[index].Spec?.id);
        internal int SeatAimMask(int index)
        {
            int mask=0;var spec=rosterKits[index].Spec;
            if(spec==null)return mask;
            for(int i=0;i<3;i++)
            {
                var skill=spec.skills[i];
                if(skill.kind is "dash" or "projectile" or "target" ||
                    skill.kind=="aoe"&&skill.place_frac>0f)mask|=1<<i;
            }
            return mask;
        }
        internal float SeatSkillCooldown(int index,int slot)=>
            rosterKits.Length>index&&slot>=1&&slot<=3&&rosterKits[index].Ready[slot-1]>TickIndex?
                (rosterKits[index].Ready[slot-1]-TickIndex)/(float)MatchMotion.TickRate:0f;
    }
}
