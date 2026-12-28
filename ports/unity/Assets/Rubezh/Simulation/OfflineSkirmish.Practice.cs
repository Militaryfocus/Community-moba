#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    // Local exercises only. No wire command can enter practice, grant currency
    // or change a match already in progress. A retry creates a new simulation.
    public sealed partial class OfflineSkirmish
    {
        internal const int PracticeBonusGold=20000;
        public enum Exercise { Dummy, Wave, Moving, Rescue, Cover, Siege }
        public enum DrillEvent { Cast, Hit, Control, Released, Trait, Cancel, Reject, Restore, Hide, Visible, Miss }
        public sealed class Drill
        {
            public readonly Exercise Mode;
            public readonly int Me, Ally, Enemy, Other;
            public int Hits, SecondHits, Casts, Cancels, Rejected, Traits, Misses, FollowUps;
            public float Damage, SecondaryDamage, LastRange, LastError, Cooldown;
            public uint FirstResponse, Preventive, ControlTicks, OverlapTicks;
            public int ConnectedZones;
            internal double ProtectedAlly;
            public double HealedSelf, HealedAlly, Absorbed, CreepDamage, SiegeDamage;
            public bool Visible, StructureReady;
            internal bool WaveReady, Controlled;
            internal readonly uint[] LastStrike = new uint[10];
            internal Vector2 Origin, Prediction;
            internal readonly Vector2[] Starting = new Vector2[10], Facing = new Vector2[10];
            public readonly List<(uint Tick,DrillEvent Kind,int Value)> Events=new List<(uint,DrillEvent,int)>(24);
            internal Drill(Exercise mode,int me,int ally,int enemy,int other)
            { Mode=mode;Me=me;Ally=ally;Enemy=enemy;Other=other; }
            internal void Log(uint tick,DrillEvent kind,int value=0)
            {
                if(Events.Count>=24)Events.RemoveAt(0);
                Events.Add((tick,kind,value));
            }
        }
        public Drill? Training {get;private set;}
        private bool PracticeShop(int actor)=>Training!=null&&actor==humanIndex;

        internal void BeginPractice(Exercise mode,int level=1)
        {
            if(TickIndex!=0||Training!=null||IsRecordingReplay||BotScrimmage||authorityInputs!=null||
                !UsesTeamVision||Lanes?.HasThreeRoutes!=true||!AlternateMapCombat||rosterKits.Length!=10||
                mode>Exercise.Siege||(int)mode<0||level<1||level>MatchEconomy.LevelCap)
                throw new InvalidOperationException("Practice requires a new local three-lane match.");
            int ally=-1,enemy=-1,other=-1;
            for(int i=0;i<PlayerCount;i++)
            {
                if(i==humanIndex)continue;
                if(motion.HeroAt(i).Spec.Team==LocalTeam){if(ally<0)ally=i;}
                else if(enemy<0)enemy=i;
                else if(other<0)other=i;
            }
            if(ally<0||enemy<0||other<0)throw new InvalidOperationException("Missing practice players.");
            var d=new Drill(mode,humanIndex,ally,enemy,other);
            Training=d;
            Upgrades?.UnlockForPractice();
            EnableCombatAudit();
            // The same input path as private matches. Only the siege partner
            // keeps its normal bot policy; other seats receive explicit inputs.
            authorityInputs=new AuthorityInput?[PlayerCount];
            for(int i=0;i<PlayerCount;i++)
                if(i!=ally||mode!=Exercise.Siege)authorityInputs[i]=default(AuthorityInput);
            if(Economy!=null)
            {
                double xp=Economy.XpForLevel(level);
                if(!double.IsInfinity(xp)&&xp>0)Economy.GrantXp(humanIndex,xp);
                Economy.GrantMapGold(humanIndex,PracticeBonusGold);
                SyncEconomyHealth(humanIndex);
            }
            var facing=LocalTeam==0?Vector2.UnitY:-Vector2.UnitY;
            Vector2 origin=Vector2.Zero;
            if(mode==Exercise.Siege)
            {
                for(int j=0;j<Lanes.Objectives.BuildingCount;j++)
                {
                    var b=Lanes.Objectives.BuildingAt(j);
                    if(b.Team==LocalTeam||b.IsCore||b.Route!=1||b.Tier!=0)continue;
                    facing=Vector2.Normalize(b.Position);
                    origin=b.Position-facing*7.5f;
                    break;
                }
            }
            if(mode==Exercise.Cover&&brush.Length>0)
            {
                var area=brush[0];
                facing=Vector2.Normalize(area.Center);
                if(!ReplayFrame.Finite(facing))facing=Vector2.UnitY;
                origin=area.Center-facing*4.5f;
            }
            var cross=new Vector2(facing.Y,-facing.X);
            motion.PracticePlace(humanIndex,origin,facing);
            motion.PracticePlace(enemy,origin+facing*(mode==Exercise.Cover?4.5f:mode==Exercise.Moving?5f:2.75f),-facing);
            if(mode==Exercise.Moving||mode==Exercise.Siege)
                motion.PracticePlace(other,origin+facing*4.6f+cross*2.2f,-facing);
            if(mode==Exercise.Rescue||mode==Exercise.Siege)
                motion.PracticePlace(ally,origin+facing*1.35f+cross*.8f,facing);
            if(mode==Exercise.Rescue)
            {
                hp[ally]=MaxHealth(ally)*.55f;
                hp[humanIndex]=MaxHealth(humanIndex)*.75f;
            }
            if(mode==Exercise.Siege)
                TrySendTacticalSignal(humanIndex,TacticalSignalKind.Attack,motion.HeroAt(enemy).Position);
            for(int i=0;i<PlayerCount;i++)
            {
                var hero=motion.HeroAt(i);
                d.Starting[i]=hero.Position;
                d.Facing[i]=new Vector2(MathF.Cos(hero.Facing),MathF.Sin(hero.Facing));
            }
            d.Visible=CanSeeHero(LocalTeam,enemy);
        }

        private void ReturnToPractice(Drill d,int i)
        {
            motion.PracticePlace(i,d.Starting[i],d.Facing[i]);
            d.LastStrike[i]=0;
            if(i==d.Me||i==d.Ally)Array.Clear(d.LastStrike,0,d.LastStrike.Length);
        }

        // Rescue's attacker starts on the 31st tick. Keep early protection
        // separate from useful actions once the attack window has opened.
        private void RecordRescue(Drill d)
        {
            if(hp[d.Ally]<=0f)return;
            if(TickIndex<=MatchMotion.TickRate)
            { if(d.Preventive==0)d.Preventive=TickIndex; }
            else if(d.FirstResponse==0)d.FirstResponse=TickIndex;
        }

        public bool PracticeRestore()
        {
            if(Training is not {} d||Ended)return false;
            for(int i=0;i<PlayerCount;i++)
            {
                if(hp[i]<=0f)
                {
                    ReturnToPractice(d,i);
                    ResetKit(i);ResetVisionLife(i);respawnAt[i]=0;blockActionUntil[i]=0;
                    shields[i]=neutralShield[i]=0;controls?.Clear(i);
                }
                hp[i]=MaxHealth(i);cooldown[i]=0;
                d.LastStrike[i]=0;
                Array.Clear(rosterKits[i].Ready,0,3);
            }
            d.Log(TickIndex,DrillEvent.Restore);
            return true;
        }

        internal void PracticeCancel()
        {
            if(Training is not {} d)return;
            d.Cancels++;d.Log(TickIndex,DrillEvent.Cancel);
        }
        private void PracticeInput(Drill d,AuthorityInput input)
        {
            authorityInputs![d.Me]=input;
            if(d.Mode==Exercise.Moving)
            {
                float dx=motion.HeroAt(d.Enemy).Position.X-d.Starting[d.Enemy].X;
                float sign=(TickIndex/30)%4 is 0 or 3?1f:-1f;
                if(MathF.Abs(dx)>2.7f&&MathF.Sign(dx)==sign)sign=0;
                authorityInputs[d.Enemy]=new AuthorityInput(Vector2.UnitX*(.5f*sign),false);
            }
            if(d.Mode==Exercise.Rescue)
                authorityInputs[d.Enemy]=new AuthorityInput(Vector2.Zero,TickIndex>=MatchMotion.TickRate,
                    target:new CombatTarget(AttackMode.Hero,d.Ally));
            d.Origin=motion.HeroAt(d.Me).Position;
            if(input.Skill>0&&input.Skill<=3)
            {
                if(!TryAimPreview(input.Skill,input.Aim??Vector2.Zero,out d.Prediction,out _,input.SkillTarget))
                    d.Prediction=d.Origin;
            }
        }
        private void PracticeHit(Drill d,int source,int victim,float amount)
        {
            if(victim!=d.Enemy&&victim!=d.Other)return;
            if(source==d.Ally&&d.LastStrike[victim]>0&&TickIndex-d.LastStrike[victim]<=60)
            { d.FollowUps++;d.LastStrike[victim]=0; }
            if(source!=d.Me)return;
            if(victim==d.Enemy){d.Hits++;d.Damage+=amount;}
            else {d.SecondHits++;d.SecondaryDamage+=amount;}
            d.LastStrike[victim]=TickIndex;
            d.Log(TickIndex,DrillEvent.Hit,(int)Math.Round(amount));
        }
        // A wall has a visual impact but is still a miss. An arrow that has
        // pierced a minion already connected, even if its second leg expires.
        private void PracticeMiss(Drill d,KitBolt shot)
        {
            if(shot.Owner!=d.Me||shot.Pierced!=null)return;
            d.Misses++;
            d.Log(TickIndex,DrillEvent.Miss,Array.IndexOf(rosterKits[d.Me].Spec!.skills,shot.Skill)+1);
        }
        private void ObservePractice(Drill d,int slot)
        {
            if(!d.WaveReady&&(d.Mode==Exercise.Wave||d.Mode==Exercise.Siege))
            {
                int n=0;
                foreach(var c in Lanes!.Creeps)
                {
                    if(c.Route!=1||c.IsSummon||c.Team!=(d.Mode==Exercise.Wave?1-LocalTeam:LocalTeam))continue;
                    var direction=Vector2.Normalize(d.Starting[d.Enemy]-d.Starting[d.Me]);
                    var position=d.Starting[d.Me]+direction*(d.Mode==Exercise.Wave?1.35f:3.2f)+
                        new Vector2(direction.Y,-direction.X)*(n==0?0:(n%2==0?1:-1)*.8f*((n+1)/2));
                    if(motion.IsBodyLegal(position,c.BodyRadius))c.Position=position;
                    if(d.Mode==Exercise.Wave)
                    {
                        if(n==0)c.Health=Math.Min(c.Health,Math.Max(1f,BasicPreview(d.Me)*.6f));
                        c.StunnedUntil=TickIndex+4*MatchMotion.TickRate;
                    }
                    n++;
                }
                d.WaveReady=n>0;
            }
            var audit=CombatAuditAt(d.Me);
            if(d.Mode==Exercise.Rescue&&audit.HealAlly>d.HealedAlly)RecordRescue(d);
            d.HealedSelf=audit.HealSelf;d.HealedAlly=audit.HealAlly;
            d.Absorbed=d.Mode==Exercise.Rescue?d.ProtectedAlly:audit.ShieldAbsorbed;
            d.CreepDamage=audit.MinionDamage;d.SiegeDamage=audit.BuildingDamage;
            if(d.Traits!=audit.TraitProcs)
            {d.Traits=audit.TraitProcs;d.Log(TickIndex,DrillEvent.Trait,d.Traits);}
            if(slot>0&&slot<=3)
            {
                if(SkillCue(slot)==TickIndex)
                {
                    d.Casts++;d.Log(TickIndex,DrillEvent.Cast,slot);
                    d.Cooldown=SkillCooldown(slot);
                    var skill=rosterKits[d.Me].Spec!.skills[slot-1];
                    var p=motion.HeroAt(d.Me).Position;
                    d.LastRange=Vector2.Distance(d.Origin,skill.kind=="dash"?p:d.Prediction);
                    d.LastError=skill.kind=="dash"?Vector2.Distance(d.Prediction,p):
                        CanSeeHero(LocalTeam,d.Enemy)?Vector2.Distance(d.Prediction,motion.HeroAt(d.Enemy).Position):-1f;
                }
                else{d.Rejected++;d.Log(TickIndex,DrillEvent.Reject,slot);}
            }
            bool visible=CanSeeHero(LocalTeam,d.Enemy);
            if(visible!=d.Visible)
            { d.Visible=visible;d.Log(TickIndex,visible?DrillEvent.Visible:DrillEvent.Hide); }
            bool controlled=(VisualStatus(d.Enemy)&(KitVisualStatus.Stun|KitVisualStatus.Taunt|KitVisualStatus.Root))!=0;
            if(controlled)d.ControlTicks++;
            if(d.Mode==Exercise.Rescue&&controlled&&!d.Controlled)RecordRescue(d);
            if(controlled!=d.Controlled)
            {d.Controlled=controlled;d.Log(TickIndex,controlled?DrillEvent.Control:DrillEvent.Released);}
            if(d.Mode==Exercise.Siege)
                d.StructureReady=AttackPreview(d.Me,new CombatTarget(AttackMode.Building),out _,out bool ready)&&ready;
        }
    }
}
