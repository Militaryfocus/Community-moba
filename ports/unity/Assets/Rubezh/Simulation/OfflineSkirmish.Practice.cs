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
            internal Trial? Lesson;
            internal double HealAtPress,ShieldAtPress;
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
        // A trial advances on confirmed effects, never on a button press. Lowercase
        // markers require two different victims in the *same* cast. This state exists only in a local exercise.
        internal enum Mission { None, Pursuit, Rescue, Retreat }
        internal static Mission DailyMission(string id)=>id switch
        {
            "tikhon" or "lada"=>Mission.Rescue,
            "mgla" or "klin" or "strizh" or "veya"=>Mission.Retreat,
            _=>Mission.Pursuit
        };
        internal sealed class Trial
        {
            internal readonly string Steps;
            internal readonly int Tier;
            internal readonly bool Demo;
            internal readonly Mission Goal;
            internal bool Objective=>Goal!=Mission.None&&Progress==Steps.Length;
            internal int Strikes;
            internal uint ComboAt;
            internal bool Failed;
            internal uint Finished,NextDemo=22;
            internal int Progress;
            internal readonly byte[] Victims=new byte[3];
            internal int Wrong;
            internal bool AwaitHit,MovingHook;
            internal Trial(string steps,int tier,bool demo,Mission goal)
            { Steps=steps;Tier=tier;Demo=demo;Goal=goal; }
            internal char Current=>Progress<Steps.Length?Steps[Progress]:'-';
            internal int Slot=>Button(Current);
            internal static int Button(char c)=>c switch{'b'=>2,'c'=>3,_=>c-'0'};
            internal static int Seconds(int tier,bool daily=false)=>daily?50-tier*10:tier==0?24:tier==1?14:8;
            internal uint Limit=>(uint)(Seconds(Tier,Goal!=Mission.None)*MatchMotion.TickRate);
            internal int Stars=>Finished==0||Finished>Limit||Demo?0:
                1+(Finished<=Limit*3/4?1:0)+(Wrong==0?1:0);
            internal void Confirm(uint tick)
            {
                if(Finished!=0 || tick>Limit)return;
                Progress++;
                AwaitHit=false;
                NextDemo=tick+24;
                if(Progress==Steps.Length)
                {
                    ComboAt=tick;
                    if(Goal==Mission.None)Finished=tick;
                }
            }
        }

        // Every kit has an introduction, follow-up and three-step combination.
        // Tikhon's shield must absorb a real incoming strike; both healers must
        // restore a teammate. Iskra's bounce and area spells can require a pair.
        internal static string TrialCode(string hero,int index)
        {
            string book=hero switch
            {
                "granit"=>"1 12 123", "iskra"=>"1 b3 1b3", "asteria"=>"1 2c 12c",
                "omela"=>"2 21 21c", "gorn"=>"1 23 213", "ratibor"=>"2 23 123",
                "mgla"=>"1 12 312", "lada"=>"3 12 123", "tikhon"=>"1 23 231",
                "strizh"=>"1 21 321", "veya"=>"1 2c 12c", "klin"=>"1 12 123",
                _=>""
            };
            return book.Length==0||(uint)index>=3?"":book.Split(' ')[index];
        }

        internal static Exercise TrialMode(string hero,int index)
        {
            if(hero is "lada" or "tikhon")return Exercise.Rescue;
            if(index>0 && hero is "iskra" or "asteria" or "omela" or "veya")return Exercise.Moving;
            return Exercise.Dummy;
        }

        internal void SelectTrial(int index,int tier,bool demo,bool daily=false)
        {
            var d=Training??throw new InvalidOperationException("Trial requires practice");
            string id=HeroKey(d.Me),steps=TrialCode(id,index);
            if(TickIndex!=0||d.Lesson!=null||(uint)tier>=3||steps.Length==0||d.Mode!=TrialMode(id,index))
                throw new InvalidOperationException("Invalid trial");
            d.Lesson=new Trial(steps,tier,demo,daily?DailyMission(id):Mission.None){MovingHook=id=="granit"};
            if(daily&&d.Mode==Exercise.Rescue)hp[d.Ally]=MaxHealth(d.Ally)*.8f;
            // Give the hero room for a visible approach and a clear throwing line.
            // Fixed stations keep the console demo and the player's retry identical.
            var forward=LocalTeam==0?Vector2.UnitY:-Vector2.UnitY;
            float range=d.Mode==Exercise.Rescue?2.45f:id=="ratibor"?3.6f:5f;
            void Place(int seat,Vector2 point)
            {
                motion.PracticePlace(seat,point,-forward);
                d.Starting[seat]=motion.HeroAt(seat).Position;
            }
            Place(d.Enemy,forward*range);
            if(d.Mode==Exercise.Moving)Place(d.Other,forward*range+Vector2.UnitX*1.65f);
        }

        private AuthorityInput TrialDemo(Drill d,Trial t)
        {
            if(t.Finished>0||t.Failed)return default;
            if(t.Objective)
            {
                if(t.Goal==Mission.Retreat)
                    return new AuthorityInput((LocalTeam==0?-1f:1f)*Vector2.UnitY,false);
                var toward=motion.HeroAt(d.Enemy).Position-motion.HeroAt(d.Me).Position;
                return new AuthorityInput(toward.Length()>attacks[d.Me].Range?toward:Vector2.Zero,
                    true,target:new CombatTarget(AttackMode.Hero,d.Enemy));
            }
            if(TickIndex<t.NextDemo)return default;
            int slot=t.Slot;
            var kit=rosterKits[d.Me].Spec!.skills[slot-1];
            Vector2 delta=motion.HeroAt(d.Enemy).Position-motion.HeroAt(d.Me).Position;
            Vector2? aim=kit.kind switch
            {
                "aoe" when kit.place_frac>0f=>(delta+(t.Current=='c'?Vector2.UnitX*.8f:Vector2.Zero))/kit.range,
                "projectile"=>delta,
                "dash" when kit.damage==0f=>Vector2.UnitX,
                "dash"=>DashAim(kit,delta),
                "shield" when kit.target=="ally"=>motion.HeroAt(d.Ally).Position-motion.HeroAt(d.Me).Position,
                _=>null
            };
            t.NextDemo=TickIndex+30;
            return new AuthorityInput(Vector2.Zero,false,slot,aim);
        }

        private void ObserveTrial(Drill d,Trial t,int slot)
        {
            if(t.Finished!=0||t.Failed||TickIndex>t.Limit)return;
            if(t.Goal==Mission.Rescue&&hp[d.Ally]<=0f){t.Failed=true;return;}
            if(t.Goal!=Mission.None&&hp[d.Me]<=0f){t.Failed=true;return;}
            if(t.Objective)
            {
                // Only confirmed hero attacks after the combination count. Allied
                // summons, scenery and auto-attacks before the combo give no credit.
                if(lastShot[d.Me]==TickIndex&&shotTarget[d.Me]>0)t.Strikes++;
                var pos=motion.HeroAt(d.Me).Position;
                bool success=t.Goal switch
                {
                    Mission.Retreat=>(LocalTeam==0?-pos.Y:pos.Y)>=3f&&Vector2.Distance(pos,d.Starting[d.Me])<9f,
                    Mission.Rescue=>hp[d.Enemy]<=0f||TickIndex>=t.ComboAt+4*MatchMotion.TickRate,
                    _=>t.Strikes>=3||hp[d.Enemy]<=0f
                };
                if(success)t.Finished=TickIndex;
                return;
            }
            if(slot>0&&slot<=3&&SkillCue(slot)==TickIndex)
            {
                if(slot!=t.Slot)t.Wrong++;
                else
                {
                    var ability=rosterKits[d.Me].Spec!.skills[slot-1];
                    bool effect=ability.kind switch
                    {
                        "dash" when ability.damage==0f=>MathF.Abs(motion.HeroAt(d.Me).Position.X-d.Origin.X)>=2f,
                        "shield" when ability.target!="ally"=>ActiveSkillShield(d.Me)>0,
                        "warcry"=>rosterKits[d.Enemy].Taunted>TickIndex,
                        "haste" when ability.invisibility_sec>0=>invisibleThrough[d.Me]>TickIndex,
                        "haste"=>rosterKits[d.Me].Hasted>TickIndex,
                        "heal"=>d.HealedAlly>d.HealAtPress,
                        _=>false
                    };
                    if(effect){t.Confirm(TickIndex);return;}
                    t.AwaitHit=true;
                }
            }
            if(!t.AwaitHit)return;
            int required=t.Slot;
            bool pair=t.Current is 'b' or 'c';
            if((t.Victims[required-1]!=0&&(!pair||t.Victims[required-1]==3)) ||
               (required==2&&HeroKey(d.Me)=="tikhon"&&d.Absorbed>d.ShieldAtPress))
                t.Confirm(TickIndex);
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
            if(Training is not {} d||d.Lesson!=null||Ended)return false;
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
            if(d.Lesson is {} trial)
            {
                if(trial.Demo)input=TrialDemo(d,trial);
                if(input.Skill>=1&&input.Skill<=3&&SkillCooldown(input.Skill)<=0)
                {
                    trial.Victims[input.Skill-1]=0;
                    if(input.Skill==trial.Slot)
                    { d.HealAtPress=d.HealedAlly;d.ShieldAtPress=d.Absorbed; }
                }
            }
            authorityInputs![d.Me]=input;
            if(d.Lesson is {MovingHook:true} hook)
            {
                // A lateral opening tests the hook on a live target. The target
                // stops strafing after contact so the pull is not counter-steered.
                float sign=(TickIndex/30)%4 is 0 or 3?1f:-1f;
                float speed=hook.Progress==0?.14f+hook.Tier*.055f:0f;
                authorityInputs[d.Enemy]=new AuthorityInput(Vector2.UnitX*(speed*sign),false);
            }
            if(d.Mode==Exercise.Moving&&d.Lesson==null)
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
        private void PracticeHit(Drill d,int source,int victim,float amount,KitSkill? ability)
        {
            if(victim!=d.Enemy&&victim!=d.Other)return;
            if(source==d.Ally&&d.LastStrike[victim]>0&&TickIndex-d.LastStrike[victim]<=60)
            { d.FollowUps++;d.LastStrike[victim]=0; }
            if(source!=d.Me)return;
            if(d.Lesson is {} trial&&ability!=null)
            {
                int index=Array.IndexOf(rosterKits[d.Me].Spec!.skills,ability);
                if(index>=0&&index<3)trial.Victims[index]|=(byte)(victim==d.Enemy?1:2);
            }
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
            if(d.Lesson?.Demo==true)slot=authorityInputs![d.Me]!.Value.Skill;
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
            if(d.Lesson!=null)ObserveTrial(d,d.Lesson,slot);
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

