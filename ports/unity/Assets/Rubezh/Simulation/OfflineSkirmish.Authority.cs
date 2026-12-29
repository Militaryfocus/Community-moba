#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    // Hero ids are seat indices, not network credentials. Camp ids are stable
    // map slots. A creep id on the wire is always an observer's visible alias.
    public enum AttackMode : byte { Auto, Hero, LastHit, Building, Camp, Spirit, Guardian, Creep, Structure, HeroOnly, WaveOnly }
    public readonly struct CombatTarget
    {
        public readonly AttackMode Mode;
        public readonly int Id;
        public CombatTarget(AttackMode mode,int id=0){Mode=mode;Id=id;}
        public bool Active=>Mode!=AttackMode.Auto;
        public bool Valid=>Mode switch
        {
            AttackMode.Hero=>Id>=0&&Id<10,
            AttackMode.Camp or AttackMode.Structure=>Id>=0&&Id<2048,
            AttackMode.Creep=>Id>=0,
            AttackMode.Auto or AttackMode.HeroOnly or AttackMode.WaveOnly or AttackMode.LastHit or AttackMode.Building or AttackMode.Spirit or AttackMode.Guardian=>Id==0,
            _=>false
        };
    }

    // Server-only assignment of seats. No network packet can change the mask.
    // Nullable input means a bot; a present default input means an idle player.
    internal readonly struct AuthorityInput
    {
        public readonly Vector2 Move;
        public readonly Vector2? Aim;
        public readonly bool Attack,Recall,Pressed;
        public readonly int Skill;
        public readonly CombatTarget Target,SkillTarget;
        public AuthorityInput(Vector2 move,bool attack,int skill=0,Vector2? aim=null,bool recall=false,CombatTarget target=default,CombatTarget skillTarget=default,bool pressed=false)
        {Move=move;Attack=attack;Skill=skill;Aim=aim;Recall=recall;Target=target;SkillTarget=skillTarget;Pressed=pressed;}
    }
    public sealed partial class OfflineSkirmish
    {
        private AuthorityInput?[]? authorityInputs;
        private CombatTarget localSkillTarget;
        internal uint CommandDeadline(int seat,int skill,bool recallRequested) =>
            recallRequested?RecallStatus(seat).End:skill>=1&&skill<=3&&seat<rosterKits.Length?
            rosterKits[seat].Ready[skill-1]:0;

        internal AuthorityInput DefendDisconnected(int i)
        {
            if(hp[i]<=0f||tactics is not {} rules||Lanes is not {HasThreeRoutes:true} lanes)return default;
            var actor=motion.HeroAt(i);
            int team=actor.Spec.Team;
            var point=recallData?.Fountain(team)??EconomyCore(team);
            bool defend=false;
            if(hp[i]>.5f*MaxHealth(i))
            {
                float best=float.MaxValue;
                for(int j=0;j<lanes.Objectives.BuildingCount;j++)
                {
                    var b=lanes.Objectives.BuildingAt(j);
                    if(b.Team!=team||b.IsCore||b.Health<=0f||
                        (PositionRole(i) is not (ArenaRole.Jungle or ArenaRole.Roam)&&LaneCombat.LaneRole(b.Route)!=PositionRole(i))||
                        !lanes.TryVisiblePush(this,team,b,out _))continue;
                    float dist=Vector2.DistanceSquared(actor.Position,b.Position);
                    if(dist>=best)continue;
                    best=dist;point=b.Position;defend=true;
                }
            }
            var move=SafeApproach(actor,StopNear(actor.Position,point,rules.fountain_stop_dist),rules);
            // A restricted manual target prevents fallback to a neutral boss or a camp.
            return new AuthorityInput(move,defend,target:new CombatTarget(AttackMode.LastHit));
        }
        private readonly bool[] blockHeldAttack;
        private readonly uint[] veilNotice;
        private readonly int[] veilReason;

        // Private HUD. Positive values are ticks (10000 offset indicates a
        // detection effect). Negative codes are expiry, attack, or skill.
        public int Veil(int i)
        {
            if(hp[i]<=0f||invisibleThrough.Length<=i)return 0;
            if(invisibleThrough[i]>TickIndex)return (int)(invisibleThrough[i]-TickIndex)
                +(forcedRevealThrough[i]>TickIndex?10000:0);
            if(veilNotice[i]>TickIndex)return veilReason[i];
            return invisibleThrough[i]!=0 && TickIndex-invisibleThrough[i]<MatchMotion.TickRate?-1:0;
        }
        private void OpenVeil(int i,float seconds)
        {
            if(seconds<=0f||!UsesTeamVision)return;
            GrantInvisibility(i,seconds);
            if(IsControlled(i))blockHeldAttack[i]=true;
            veilNotice[i]=0;
        }
        private void BreakVeil(int i,int cause)
        {
            if(invisibleThrough.Length>i&&invisibleThrough[i]!=0)
            {
                // A skill can end the veil before the attack phase runs.
                blockHeldAttack[i]=false;
                if(invisibleThrough[i]>TickIndex)
                {veilNotice[i]=TickIndex+MatchMotion.TickRate;veilReason[i]=cause;}
            }
            RevealHero(i);
        }

        // A missing explicit target fails closed. Never substitute a different
        // target or move the player while waiting to get back into range.
        public float UpgradePreview(int i,int slot,SkillUpgradeState.Choice kind)
        {
            if(Upgrades==null||i>=rosterKits.Length||rosterKits[i].Spec is not {} spec||(uint)slot>=3)return 1f;
            int rank=Upgrades.OfferedRank(slot,Economy?.Level(i)??1);
            return kind==SkillUpgradeState.Choice.Potency?Upgrades.PowerPreview(slot,spec.skills[slot].name_key,rank):
                Upgrades.TempoPreview(slot,rank);
        }
        public float BasicReach(int i)=>attacks[i].Range;
        public bool AttackPreview(int i,CombatTarget choice,out Vector2 point,out bool inReach)
        {
            float damage=BasicPreview(i);
            return TryManualAttack(i,choice,damage,false,out _,out point,out inReach,out _);
        }
        internal bool LastHitHint(int i,out Vector2 point)
        {
            point=default;
            // Practice-only visual hint. No target, timer or command is saved.
            return Training is { Mode:Exercise.Wave, LastHitMarks:true, Lesson:null, Battle:null }&&
                !Ended&&i==humanIndex&&cooldown[i]<=.4+AttackReadyThreshold&&
                TickIndex>=blockActionUntil[i]&&recall?.Active(i)!=true&&!KitCasting(i,TickIndex)&&KitTaunter(i,TickIndex)<0&&
                AttackPreview(i,new CombatTarget(AttackMode.LastHit),out point,out bool reachable)&&reachable;
        }
        internal float DesiredDash(int slot,Vector2 aim)
        {
            if(slot<1||slot>3||LocalKitSkill(slot) is not {} skill||skill.kind!="dash")return 0;
            return DashReach(skill,aim,SkillPowerFactor(humanIndex,slot-1,skill.name_key));
        }
        internal float VisiblePriority(int i,int target)
        {
            if((uint)target>=PlayerCount||hp[target]<=0||!CanSeeHero(motion.HeroAt(i).Spec.Team,target))return float.PositiveInfinity;
            var enemy=motion.HeroAt(target);
            return GetTargetPriority(i) switch
            {
                TargetPriority.HealthPercent=>hp[target]/MaxHealth(target),
                TargetPriority.Nearest=>Math.Max(.0001f,Vector2.Distance(motion.HeroAt(i).Position,enemy.Position)-enemy.Spec.BodyRadius),
                _=>EffectiveDurability(i,target)
            };
        }
        internal CombatTarget NearbyForestTarget(int i)
        {
            if(PositionRole(i)!=ArenaRole.Jungle||Neutrals==null)return default;
            var center=motion.HeroAt(i).Position;
            float best=144;CombatTarget choice=default;
            void Consider(CombatTarget test)
            {
                if(!AttackPreview(i,test,out var p,out _))return;
                float distance=Vector2.DistanceSquared(center,p);
                if(distance>=best)return;
                best=distance;choice=test;
            }
            Consider(new CombatTarget(AttackMode.Spirit));
            Consider(new CombatTarget(AttackMode.Guardian));
            for(int j=0;j<Neutrals.Monsters.Count;j++)Consider(new CombatTarget(AttackMode.Camp,j));
            return choice;
        }

        internal int AttackSuggestion(int i,AttackMode mode)
        {
            TryManualAttack(i,new CombatTarget(mode),BasicPreview(i),false,out _,out _,out _,out int id);
            return id;
        }
        private bool TryManualAttack(int i,CombatTarget choice,float damage,bool apply,
            out int victim,out Vector2 point,out bool inReach,out int entity)
        {
            entity=-1;victim=-1;point=default;inReach=false;
            if(!choice.Active||!choice.Valid||hp[i]<=0f)return false;
            var actor=motion.HeroAt(i);int team=actor.Spec.Team;
            float range=attacks[i].Range;
            bool Visible(Vector2 p,float r)=>!UsesTeamVision||CanSeePoint(team,p,r);
            bool Reaches(Vector2 p,float r)=>Vector2.Distance(actor.Position,p)-r<=range;
            int id=choice.Id;
            switch(choice.Mode)
            {
                case AttackMode.HeroOnly:
                    id=PreferredFoe(i,range);
                    if(id<0)return false;
                    entity=id;
                    goto case AttackMode.Hero;
                case AttackMode.Hero:
                    if(id>=hp.Length||hp[id]<=0f||motion.HeroAt(id).Spec.Team==team||!CanSeeHero(team,id))return false;
                    var h=motion.HeroAt(id);point=h.Position;inReach=Reaches(point,h.Spec.BodyRadius);
                    if(!apply)return true;
                    if(!inReach)return false;
                    victim=id;FaceContact(i,point,target:id);
                    Damage(id,damage+(Neutrals?.OrangeHeroDamage(i,TickIndex)??0f),team,source:i,basic:true);
                    Neutrals?.OrangeHit(this,i,id);return true;
                case AttackMode.WaveOnly:
                case AttackMode.LastHit:
                case AttackMode.Creep:
                    if(Lanes==null)return false;
                    LaneCombat.Creep? target=null;
                    foreach(var c in Lanes.Creeps)
                    {
                        if(c.Team==team||c.Health<=0||!Visible(c.Position,c.BodyRadius))continue;
                        if(choice.Mode==AttackMode.Creep){if(id==c.Id){target=c;break;}continue;}
                        if(!Reaches(c.Position,c.BodyRadius)||choice.Mode==AttackMode.LastHit&&
                            c.Health>Lanes.ExpectedCreepDamage(c,damage,this,apply?-1:team))continue;
                        if(target==null||c.Health<target.Health||c.Health==target.Health&&c.Id<target.Id)target=c;
                    }
                    if(target==null)return false;
                    entity=target.Id;point=target.Position;inReach=Reaches(point,target.BodyRadius);
                    if(!apply)return true;
                    if(!inReach)return false;
                    FaceContact(i,point);Lanes.DamageCreep(target,damage,i,this);return true;
                case AttackMode.Building:
                case AttackMode.Structure:
                    if(Lanes==null)return false;
                    int selected=-1;float best=float.PositiveInfinity;
                    for(int j=0;j<Lanes.Objectives.BuildingCount;j++)
                    {
                        if(choice.Mode==AttackMode.Structure&&j!=id)continue;
                        var b=Lanes.Objectives.BuildingAt(j);float radius=Lanes.KitBuildingRadius(j);
                        if(b.Team==team||b.Health<=0f||Lanes.Objectives.IsProtected(j)||!Visible(b.Position,radius))continue;
                        float dist=Vector2.Distance(actor.Position,b.Position)-radius;
                        if(dist>=best||choice.Mode==AttackMode.Building&&dist>range)continue;
                        selected=j;best=dist;point=b.Position;
                    }
                    if(selected<0)return false;
                    entity=selected;inReach=best<=range;
                    if(!apply)return true;
                    if(!inReach||!Lanes.KitHitBuilding(selected,team,damage,TickIndex,i,this))return false;
                    FaceContact(i,point);return true;
                case AttackMode.Guardian:
                    if(Guardian==null||!Guardian.Alive||!CanSeeGuardian(team))return false;
                    point=Guardian.Position;inReach=Guardian.CanAutoAttack(actor,range,TickIndex);
                    return !apply||inReach&&TryVisibleGuardianAttack(actor,range,damage);
                case AttackMode.Camp:
                case AttackMode.Spirit:
                    if(Neutrals==null)return false;
                    var m=choice.Mode==AttackMode.Spirit?Neutrals.Spirit:
                        id<Neutrals.Monsters.Count?Neutrals.Monsters[id]:null;
                    if(m==null||!m.Alive||m.Phase==NeutralObjectives.CampPhase.Return||!Visible(m.Position,m.Radius))return false;
                    point=m.Position;inReach=Reaches(point,m.Radius);
                    return !apply||inReach&&Neutrals.TryAttackObjective(this,actor,m,range,damage);
                default:return false;
            }
        }

        private bool IsControlled(int index)=>authorityInputs!=null?authorityInputs[index].HasValue:!BotScrimmage&&index==humanIndex;
        internal void ConfigureAuthoritySeats(IReadOnlyCollection<int> seats)
        {
            if(TickIndex!=0||authorityInputs!=null||Watch!=null||IsRecordingReplay||!UsesTeamVision||
                teamTrial!=TeamTrial.None||chasing.Length!=0||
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
                    authorityInputs[i]=new AuthorityInput(input.Move,input.Attack,target:input.Target);
        }
        internal int AuthorityActionActor(int order)=>CombatActor(order);
        internal MapHeroKind SeatArchetype(int index)=>MapMatchWire.HeroKind(rosterKits[index].Spec?.id);
        internal int SeatAimMask(int index)
        {
            int mask=0;var spec=rosterKits[index].Spec;
            if(spec==null)return mask;
            for(int i=0;i<3;i++)
                if(SkillUnlocked(index,i+1)&&NeedsDirection(spec.skills[i]))mask|=1<<i;
            return mask;
        }
        internal float SeatSkillCooldown(int index,int slot)=>
            rosterKits.Length>index&&slot>=1&&slot<=3&&rosterKits[index].Ready[slot-1]>TickIndex?
                (rosterKits[index].Ready[slot-1]-TickIndex)/(float)MatchMotion.TickRate:0f;
    }
}
