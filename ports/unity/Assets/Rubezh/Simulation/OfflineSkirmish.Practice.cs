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
            internal CombatCheck? Battle;
            internal Race? Racer;
            internal Scouting? Scout;
            internal RetreatSession? Retreat;
            internal double HealAtPress,ShieldAtPress;
            internal double ProtectedAlly;
            public double HealedSelf, HealedAlly, Absorbed, CreepDamage, SiegeDamage;
            public bool Visible, StructureReady;
            internal bool WaveReady, Controlled;
            internal bool LastHitMarks { get; set; }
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
        // REV-08. A separate local exercise, never a replay fork. The only
        // input from the clip is the player's own escape or movement direction.
        // Enemy movement, HP, visibility and the exit window start from scratch.
        internal enum RetreatResult { Running, Escaped, TooSoon, Short, Toward, Unavailable, Late, Fallen }
        internal sealed class RetreatSession
        {
            internal const uint Limit=3*MatchMotion.TickRate;
            internal const float Minimum=1.5f;
            internal readonly int Pass;
            internal readonly Vector2 Approach;
            internal Vector2 Away,Guide;
            internal int ReadyTicks,Slot,Cast;
            internal uint End;
            internal float Distance;
            internal RetreatResult Result;
            internal bool Passed=>Result==RetreatResult.Escaped;
            internal RetreatSession(int pass,Vector2 approach)
            {Pass=pass;Approach=approach;}
        }
        internal void BeginRetreat(int pass,Vector2 path)
        {
            if(Training is not {} d||TickIndex!=0||d.Lesson!=null||d.Mode!=Exercise.Dummy||
               d.Scout!=null||d.Racer!=null||rules==null||Economy==null||Economy.OwnedCount(d.Me)!=0||
               (uint)pass>=3||!ReplayFrame.Finite(path)||float.IsInfinity(path.LengthSquared()))
                throw new InvalidOperationException("Retreat training needs a fresh local practice");
            bool dash=false;
            for(int slot=1;slot<=3;slot++)
                dash|=LocalKitSkill(slot)?.kind=="dash"&&SkillUnlocked(d.Me,slot);
            if(!dash)throw new InvalidOperationException("No unlocked movement skill");
            var forward=path.LengthSquared()>.0001f?Vector2.Normalize(path):d.Facing[d.Me];
            var left=new Vector2(-forward.Y,forward.X);
            var toward=pass==0?forward:forward*.5f+left*(pass==1?.8660254f:-.8660254f);
            d.Retreat=new RetreatSession(pass,toward);
            d.Lesson=new Trial("",0,false,Mission.None); // Shop and manual restores stay locked.
            for(int i=0;i<PlayerCount;i++)RefillSkillPool(i);
            hp[d.Me]=MaxHealth(d.Me)*.25f;
            motion.PracticePlace(d.Me,Vector2.Zero,toward);
            motion.PracticePlace(d.Enemy,toward*3.6f,-toward);
            d.Starting[d.Enemy]=motion.HeroAt(d.Enemy).Position;
            d.Visible=CanSeeHero(LocalTeam,d.Enemy);
        }
        private void PrepareRetreat(Drill d,RetreatSession run)
        {
            authorityInputs![d.Enemy]=default(AuthorityInput);
            run.Slot=0;
            if(run.End!=0||hp[d.Enemy]<=0||hp[d.Me]<=0)return;
            var here=motion.HeroAt(d.Me).Position;
            var foe=motion.HeroAt(d.Enemy);
            var offset=here-foe.Position;
            if(offset.LengthSquared()<.0001f)return;
            var away=Vector2.Normalize(offset);
            if(CanSeeHero(foe.Spec.Team,d.Me))
                authorityInputs[d.Enemy]=new AuthorityInput(offset.LengthSquared()>1.6f*1.6f?away*.65f:Vector2.Zero,
                    TickIndex>=18,target:new CombatTarget(AttackMode.Hero,d.Me));
            // No hint about an unseen enemy, and no credit for a move that
            // merely became available on the current command.
            if(!CanSeeHero(LocalTeam,d.Enemy)||HeroCastLocked(d.Me)||
                (VisualStatus(d.Me)&(KitVisualStatus.Root|KitVisualStatus.Stun|KitVisualStatus.Taunt))!=0)return;
            for(int slot=1;slot<=3;slot++)
            {
                if(LocalKitSkill(slot)?.kind!="dash"||!SkillUnlocked(d.Me,slot)||SkillCooldown(slot)>0||!CanFundSkill(d.Me,slot))continue;
                for(int k=0;k<5;k++)
                {
                    float angle=((k+1)/2)*(k%2==1?1:-1)*.5235988f;
                    var aim=away*MathF.Cos(angle)+new Vector2(-away.Y,away.X)*MathF.Sin(angle);
                    if(!TryAimPreview(slot,aim,out var end,out _)||Vector2.Dot(end-here,away)<RetreatSession.Minimum)continue;
                    run.Slot=slot;run.Guide=end;run.Away=away;
                    return;
                }
            }
        }
        private void ObserveRetreat(Drill d,RetreatSession run,int slot)
        {
            if(run.End!=0)return;
            if(hp[d.Me]<=0)run.Result=RetreatResult.Fallen;
            else if(slot>=1&&slot<=3&&LocalKitSkill(slot)?.kind=="dash"&&SkillCue(slot)==TickIndex)
            {
                // LocalDashDelta is solved by motion, excluding ordinary
                // walking, a subsequent knockback, and failed skill requests.
                run.Cast=slot;
                run.Distance=run.Slot==0?0:Vector2.Dot(LocalDashDelta,run.Away);
                run.Result=run.Slot==0?RetreatResult.Unavailable:run.ReadyTicks<6?RetreatResult.TooSoon:
                    run.Distance<=0?RetreatResult.Toward:run.Distance<RetreatSession.Minimum?
                        RetreatResult.Short:RetreatResult.Escaped;
            }
            else if(TickIndex>=RetreatSession.Limit)run.Result=RetreatResult.Late;
            if(run.Result!=RetreatResult.Running)run.End=TickIndex;
            else run.ReadyTicks=run.Slot==0?0:run.ReadyTicks+1;
        }

        // A trial advances on confirmed effects, never on a button press. Lowercase
        // markers require two different victims in the *same* cast. This state exists only in a local exercise.
        // A combat check is a new, non-recordable scene. It shares the normal
        // cast, damage, resource and targeting paths. Only the opponent is
        // scripted. No auto-cast, free cooldown or player input is injected.
        internal enum Fault { None, Order, Miss, Early, Shortage, Lost, Guard, Overlap, Side, Shield, Target, Window, Split, Wall, Range, Channel }
        internal sealed class Feedback
        {
            internal Fault Reason;
            internal int Expected, Actual;
            internal uint At;
            internal void Note(uint tick,Fault reason,int expected=0,int actual=0)
            {
                if(Reason!=Fault.None)return;
                At=tick;
                Reason=reason;
                // Do not preserve an id, health, direction or even the intended
                // skill in a diagnostic about a vanished recipient.
                if(reason!=Fault.Lost){Expected=expected;Actual=actual;}
            }
        }
        // Only the view owns retry telemetry. Never serialize it in a
        // replay, result, profile, network message or a simulation digest.
        internal sealed class RetryTimings
        {
            private readonly uint[] samples=new uint[100];
            private readonly uint[] ordered=new uint[100];
            private int next;
            internal int Count{get;private set;}
            internal uint Add(uint milliseconds)
            {
                samples[next]=milliseconds;
                next=(next+1)%samples.Length;
                Count=Math.Min(Count+1,samples.Length);
                Array.Copy(samples,ordered,Count);
                Array.Sort(ordered,0,Count);
                return ordered[(95*Count+99)/100-1];
            }
        }
        internal enum KitExperiment { None,GRA_RELEASE,AST_CANCEL,MGL_MARK,ISK_FORK,RAT_SHORT,STR_RECALL,
            OME_QUIET,GOR_OPEN,LAD_ECHO,TIK_TRIAGE,VEY_DRIFT,KLI_BACK }
        private bool Experiment(int i,KitExperiment flag)=>i==humanIndex&&Training?.Battle?.Experiment==flag;
        internal sealed class CombatCheck
        {
            internal KitExperiment Experiment;
            internal bool Recall;
            internal uint Repeated,BarrierAt,BarrierEnd,EchoAt,StunEnd,ReturnUntil;
            internal float EchoAmount;
            internal Vector2 BarrierCenter;
            internal readonly string Hero;
            internal readonly bool Variant;
            // Presentation-only identifier. A retry or a change of approach
            // gets a fresh sequence number without affecting any match seed.
            internal string AttemptId(uint serial)=>(Variant?"B":"A")+"·"+serial;
            internal uint RefundTick;
            internal float HammerPower,SequenceCost,HammerHit;
            internal bool HammerLanded=>HammerHit>0f;
            internal float BaseBalance=>Initial+Recovered-SequenceCost;
            internal readonly Feedback First=new Feedback();
            internal readonly string Steps;
            internal const uint Limit=24*MatchMotion.TickRate;
            internal int Stage,Partner=-1,Responder=-1,Hooked=-1,Intercepts,HealedMask,WovenMask;
            internal uint End,HookAt,ReplyAt,StartShot,ShotWindow,Interrupted,Deadline,FieldAt;
            internal float Initial,Spent,Regen,Recovered,Sideways,FirstDistance,SecondDistance;
            internal Vector2 Point,Wall,Opening;
            internal bool Passed,Charged,Extra,Aligned,Pierced,Crossed,Extended,Guard,ActiveSeries,Phase,Response;
            internal readonly int[] Pulses=new int[2];
            internal int Expected=>Stage<Steps.Length?Steps[Stage]-'0':0;
            internal CombatCheck(string hero,bool variant)
            {
                Hero=hero;Variant=variant;
                // Zero denotes a real basic attack, 4 a delayed contact.
                Steps=hero switch
                {
                    "granit"=>"12","asteria"=>"0234","mgla"=>"3201","iskra"=>"0324",
                    "ratibor"=>"123","strizh"=>"30102","omela"=>"2134","gorn"=>"231",
                    "lada"=>"213","tikhon"=>"231","veya"=>"013204","klin"=>"1032",
                    _=>throw new ArgumentException("Unknown combat exercise")
                };
            }
            internal void Finish(uint tick)
            {
                if(End!=0||Experiment!=KitExperiment.None)return;
                Passed=true;End=tick;Stage=Steps.Length;
            }
            internal void Fail(uint tick,Fault fault,int actual=0)
            {
                if(End!=0||Experiment!=KitExperiment.None)return;
                First.Note(tick,fault,Expected,actual);
                End=tick;
            }
        }

        // Slot 7 in the roster has the first opposing participant id (2).
        // Keep the friendly roster and the player's hero intact on retries.
        internal static void CombatRoster(int[] picks,string[] names,string me)
        {
            int Seat(string key)
            {
                int slot=Array.IndexOf(names,key);
                if(slot<0)throw new ArgumentException("Missing training kit");
                return slot;
            }
            picks[7]=Seat(me=="tikhon"?"asteria":me=="strizh"?"ratibor":"veya");
            picks[5]=Seat(me=="tikhon"?"veya":"iskra");
            picks[6]=Seat(me=="strizh"?"veya":"tikhon");
            picks[8]=Seat("gorn");
            picks[9]=Seat("mgla");
            if(me=="ratibor"){picks[1]=picks[0];picks[0]=Seat("strizh");}
        }

        internal void BeginCombatCheck(bool variant=false,bool experiment=false)
        {
            if(Training is not {} d||TickIndex!=0||d.Lesson!=null||d.Mode!=Exercise.Dummy||
               d.Racer!=null||rules==null||Economy==null||Economy.OwnedCount(d.Me)!=0)
                throw new InvalidOperationException("Combat check needs a fresh unmodified practice session");
            int me=d.Me;
            var c=d.Battle=new CombatCheck(HeroKey(me),variant);
            if(experiment)c.Experiment=c.Hero switch
            {
                "granit"=>KitExperiment.GRA_RELEASE,"asteria"=>KitExperiment.AST_CANCEL,
                "mgla"=>KitExperiment.MGL_MARK,"iskra"=>KitExperiment.ISK_FORK,
                "ratibor"=>KitExperiment.RAT_SHORT,"strizh"=>KitExperiment.STR_RECALL,
                "omela"=>KitExperiment.OME_QUIET,"gorn"=>KitExperiment.GOR_OPEN,
                "lada"=>KitExperiment.LAD_ECHO,"tikhon"=>KitExperiment.TIK_TRIAGE,
                "veya"=>KitExperiment.VEY_DRIFT,"klin"=>KitExperiment.KLI_BACK,
                _=>KitExperiment.None
            };
            d.Lesson=new Trial("",0,false,Mission.None); // close restore and shop
            for(int i=0;i<PlayerCount;i++)
            {
                RefillSkillPool(i);
                if(motion.HeroAt(i).Spec.Team==LocalTeam)
                {
                    if(i!=me&&i!=d.Ally&&c.Partner<0)c.Partner=i;
                }
                else if(i!=d.Enemy&&i!=d.Other&&c.Responder<0)c.Responder=i;
            }
            var forward=LocalTeam==0?Vector2.UnitY:-Vector2.UnitY;
            Vector2 Point(float x,float y)=>Vector2.UnitX*x+forward*y;
            void Place(int seat,float x,float y)
            {
                motion.PracticePlace(seat,Point(x,y),motion.HeroAt(seat).Spec.Team==LocalTeam?forward:-forward);
                d.Starting[seat]=motion.HeroAt(seat).Position;
            }
            float distance=c.Hero switch
            {
                "tikhon"=>6.5f,"mgla" or "ratibor"=>4f,"klin"=>4.2f,"omela"=>8.7f,
                "lada"=>2.5f,"gorn"=>4.8f,_=>5f
            };
            Place(d.Enemy,0,distance);
            switch(c.Hero)
            {
                case "granit":
                    Place(d.Ally,variant?6f:3f,0);Place(d.Other,2.4f,1);
                    break;
                case "asteria":
                    c.Point=Point(3,0);
                    Place(d.Other,1.8f,distance);
                    Place(c.Responder,variant?-3.8f:-5.5f,0);
                    break;
                case "iskra":case "veya":
                    Place(d.Other,c.Hero=="iskra"?(variant?4f:3f):(variant?4.7f:1.9f),distance);
                    break;
                case "mgla":case "klin":
                    if(experiment&&c.Hero=="mgla")Place(d.Other,1.3f,4f);
                    c.Wall=Point(2,c.Hero=="klin"?3.2f:1.9f);
                    c.Point=c.Wall+Vector2.UnitX*2f;
                    var wall=new MapMotion.Circle(c.Wall,.66f,new MapMotion.ObstacleRules
                    {blocks_movement=true,allows_teleport=true,allows_flight=true});
                    if(!motion.TryAddTemporaryBarrier(wall,CombatCheck.Limit+1,0))
                        throw new InvalidOperationException("Invalid phase gate");
                    if(c.Hero=="klin")hp[d.Enemy]=MaxHealth(d.Enemy)*.45f;
                    break;
                case "ratibor":
                    Place(d.Ally,.8f,variant?5.4f:2.6f);break;
                case "strizh":
                    Lanes!.PracticeMinion(1-LocalTeam,Point(.65f,2.5f),CombatCheck.Limit);
                    if(variant)Lanes.PracticeMinion(1-LocalTeam,Point(.35f,3.8f),CombatCheck.Limit);
                    break;
                case "gorn":
                    reserves[me].Amount=1;
                    c.Point=Point(0,3f);
                    // An allied minion occupies the anvil footprint without
                    // being pulled onto the hammer's path by the area effect.
                    if(variant)Lanes!.PracticeMinion(LocalTeam,Point(.9f,3f),CombatCheck.Limit);
                    break;
                case "omela":
                    c.Point=Point(0,3.2f);
                    if(variant)Place(d.Other,2.8f,3.2f);
                    break;
                case "lada":
                    reserves[me].Amount=1;
                    Place(d.Ally,0,-6f);Place(c.Partner,variant?5:0,-7f);
                    hp[me]=MaxHealth(me)*.85f;
                    hp[d.Ally]=MaxHealth(d.Ally)*.55f;hp[c.Partner]=MaxHealth(c.Partner)*.55f;
                    c.Point=Point(0,-4f);
                    break;
                case "tikhon":
                    Place(d.Ally,0,5f);
                    hp[d.Ally]=MaxHealth(d.Ally)*.55f;
                    if(variant){Place(c.Partner,1.5f,5f);hp[c.Partner]=MaxHealth(c.Partner)*.65f;}
                    reserves[me].Amount=150;
                    break;
            }
            if(experiment&&c.Hero=="iskra")
            {Place(d.Other,2,5);Place(c.Responder,0,8);}
            if(experiment&&c.Hero=="tikhon")
            {Place(c.Partner,2,4);hp[c.Partner]=MaxHealth(c.Partner)*.50f;}
            if(experiment&&c.Hero=="lada")
            {Place(d.Ally,1,1);Place(c.Partner,0,-6);}
            c.Initial=ResourceAmount(me);
            for(int index=0;index<3;index++)c.SequenceCost+=ReserveCost(me,index);
            d.Visible=CanSeeHero(LocalTeam,d.Enemy);
        }

        private void CombatOpponent(Drill d,CombatCheck c,AuthorityInput input)
        {
            int foe=d.Enemy;
            var commands=authorityInputs!;
            commands[foe]=commands[c.Responder]=commands[d.Other]=default(AuthorityInput);
            uint now=TickIndex+1;
            if(c.End!=0||c.Experiment!=KitExperiment.None)return;
            if(input.SkillTarget.Active&&input.SkillTarget.Mode==AttackMode.Hero&&
               (uint)input.SkillTarget.Id<(uint)PlayerCount&&!CanSeeHero(LocalTeam,input.SkillTarget.Id))
                c.First.Note(now,Fault.Lost);
            if(c.Hero=="tikhon")
            {
                int ally=c.Variant?c.Partner:d.Ally;
                if(c.ReplyAt!=0&&now==c.ReplyAt)
                    commands[foe]=new AuthorityInput(Vector2.Zero,true,target:new CombatTarget(AttackMode.Hero,ally));
                if(c.ReplyAt!=0&&now==c.ReplyAt+1)
                    commands[foe]=new AuthorityInput(Vector2.Zero,false,3,
                        (motion.HeroAt(ally).Position-motion.HeroAt(foe).Position)/rosterKits[foe].Spec!.skills[2].range);
            }
            else if(c.Hero=="strizh")
            {
                if(c.ReplyAt!=0&&now==c.ReplyAt)
                    commands[foe]=new AuthorityInput(Vector2.Zero,false,2,motion.HeroAt(d.Me).Position-motion.HeroAt(foe).Position);
            }
            else if(c.Hero=="omela")
            {
                if(c.Stage>=2)commands[foe]=new AuthorityInput(c.Point-motion.HeroAt(foe).Position,false);
                if(c.Variant&&c.Stage>0)commands[d.Other]=new AuthorityInput(c.Point-motion.HeroAt(d.Other).Position,false);
            }
            else if(c.Hero=="asteria")
            {
                if(c.ReplyAt>0&&now==c.ReplyAt)
                    commands[c.Responder]=new AuthorityInput(Vector2.Zero,false,3,target:default,
                        skillTarget:new CombatTarget(AttackMode.Hero,d.Me));
            }
            else if(c.Hero=="mgla"&&now==1&&CanSeeHero(1-LocalTeam,d.Me))
            {
                // Commit to the last visible direction before the shroud.
                // The projectile has no lock and never tracks a hidden target.
                commands[foe]=new AuthorityInput(Vector2.Zero,false,1,
                    motion.HeroAt(d.Me).Position-motion.HeroAt(foe).Position);
            }
            else if(now==1)
                commands[foe]=new AuthorityInput(Vector2.Zero,true,
                    target:new CombatTarget(AttackMode.Hero,c.Hero=="ratibor"?d.Ally:d.Me));
        }



        private void CombatImpact(Drill d,CombatCheck c,int victim,KitSkill skill,float amount)
        {
            int index=Array.IndexOf(rosterKits[d.Me].Spec!.skills,skill);
            int recipient=victim==d.Enemy?0:1;
            if(index==2)c.Pulses[recipient]++;
            switch(c.Hero)
            {
                case "granit":
                    if(index==0&&c.Stage==0){c.Hooked=victim;c.HookAt=TickIndex;c.Stage=1;}
                    if(index==1&&victim==c.Hooked)c.Guard=TeamGuardActive(d.Me);
                    break;
                case "asteria":
                    if(index==1&&c.Stage>=1)c.WovenMask|=1<<recipient;
                    break;
                case "iskra":
                    if(index==2&&recipient==0&&TickIndex==c.FieldAt)c.Aligned=blockActionUntil[victim]>TickIndex;
                    break;
                case "ratibor":case "veya":case "omela":
                    if(index==0&&recipient==0)
                    {
                        if(c.Hero=="ratibor"&&c.Stage==0||c.Hero!="ratibor"&&c.Stage==1)c.Stage++;
                    }
                    break;
                case "strizh":
                    if(index==0&&recipient==0&&c.Stage==2&&c.Intercepts==1&&c.Sideways>=Passives!.strizh_reposition_m)
                    {c.Pierced=true;c.Stage=3;}
                    break;
                case "gorn":
                    if(index==0&&recipient==0&&c.Stage==2)
                    {
                        c.HammerHit=amount;
                        c.Extra=progress[d.Me].ProcUntil==TickIndex+MatchMotion.TickRate;
                        if(c.Extra)c.HammerPower*=Passives!.gorn_hammer_multiplier;
                        if(c.Charged&&c.Extra)c.Finish(TickIndex);
                        else c.Fail(TickIndex,progress[d.Me].BarrierResult<0?Fault.Wall:Fault.Range);
                    }
                    break;
            }
        }

        private void ObserveCombat(Drill d,CombatCheck c,int button)
        {
            if(c.End!=0)return;
            if(c.Experiment!=KitExperiment.None)
            {
                if(TickIndex>=CombatCheck.Limit)c.End=TickIndex;
                return;
            }
            int me=d.Me,enemy=d.Enemy;
            if(hp[me]<=0f||TickIndex>CombatCheck.Limit){c.Fail(TickIndex,Fault.Window);return;}
            var state=rosterKits[me];
            bool Cast(int slot)=>SkillCue(slot)==TickIndex;
            bool Hit(int slot)=>(d.Lesson!.Victims[slot-1]&1)!=0;
            var at=motion.HeroAt(me).Position;
            var before=d.Origin;
            bool shot=lastShot[me]==TickIndex&&shotTarget[me]==motion.HeroAt(enemy).Spec.Id;
            if(button>=1&&button<=3&&!Cast(button))
            {
                Fault reason=!CanFundSkill(me,button)?Fault.Shortage:!CanSeeHero(LocalTeam,enemy)?Fault.Lost:
                    state.Ready[button-1]>TickIndex||HeroCastLocked(me)||blockActionUntil[me]>TickIndex?Fault.Early:Fault.Miss;
                c.First.Note(TickIndex,reason,c.Expected,button);
            }
            if(button>=1&&button<=3&&Cast(button)&&c.Expected!=button&&
                !(button==1&&(c.Hero is "iskra" or "asteria")&&c.Stage==0)&&
                !(button==1&&(c.Hero is "omela" or "veya" or "ratibor")&&Hit(1))&&
                !(button==2&&c.Hero=="iskra"&&c.FieldAt==TickIndex))
                c.First.Note(TickIndex,c.Expected==4?Fault.Early:Fault.Order,c.Expected,button);
            if(c.Deadline>0&&TickIndex>c.Deadline){c.Fail(TickIndex,Fault.Window);return;}
            if(HeroSkillCue(enemy,1)==TickIndex||HeroSkillCue(enemy,2)==TickIndex||HeroSkillCue(enemy,3)==TickIndex||
                lastShot[enemy]==TickIndex||HeroSkillCue(c.Responder,3)==TickIndex||
                c.Hero=="omela"&&motion.HeroAt(enemy).Position!=d.Starting[enemy])c.Response=true;
            switch(c.Hero)
            {
                case "granit":
                    if(c.Stage!=1)break;
                    if(TickIndex>c.HookAt+45){c.Fail(TickIndex,Fault.Window);break;}
                    if(!Cast(2)&&SkillCue(2)>0&&TickIndex==SkillCue(2)+SkillTiming.Ticks(state.Spec!.skills[1].windup_sec))
                    {
                        int mask=c.Hooked==enemy?1:2;
                        if((d.Lesson!.Victims[1]&mask)==0)c.Fail(TickIndex,d.Lesson.Victims[1]==0?Fault.Miss:Fault.Target);
                        else if(!c.Guard)c.Fail(TickIndex,Fault.Guard);
                        else if(!c.Extended)c.Fail(TickIndex,Fault.Overlap);
                        else c.Finish(TickIndex);
                    }
                    break;
                case "asteria":
                    if(c.Stage==0&&state.Hasted>TickIndex){c.Stage=1;c.Deadline=state.Hasted-1;}
                    if(Cast(2))
                    {
                        if(c.Stage!=1)c.Fail(TickIndex,Fault.Early);
                        else if(Vector2.DistanceSquared(at,c.Point)>1f)c.Fail(TickIndex,Fault.Side);
                        else c.Stage=2;
                    }
                    if(Cast(3))
                    {
                        if(c.Stage!=2){c.Fail(TickIndex,Fault.Early);break;}
                        c.Stage=3;c.Deadline=0;c.ReplyAt=TickIndex+18;
                    }
                    if(c.Stage==3)
                    {
                        if(c.Pulses[0]>=2&&c.Pulses[1]>=2&&c.WovenMask==3)c.Finish(TickIndex);
                        else if(state.CastingUntil<=TickIndex)
                        {c.Interrupted=TickIndex;c.Fail(TickIndex,Fault.Channel);}
                    }
                    break;
                case "mgla":case "klin":
                    bool mist=c.Hero=="mgla";
                    if(mist&&Cast(3)&&c.Stage==0){c.Stage=1;c.Opening=at;}
                    if(mist&&Cast(2)&&c.Stage==1&&Hit(2))
                    {
                        if(!c.Phase||Vector2.DistanceSquared(at,c.Opening)<.25f)c.Fail(TickIndex,Fault.Early);
                        else c.Stage=2;
                    }
                    if(!mist&&Cast(1)&&c.Stage==0&&Hit(1))c.Stage=1;
                    if(shot&&c.Stage==(mist?2:1))
                    {
                        if(c.RefundTick==TickIndex)c.Stage++;
                        else c.First.Note(TickIndex,Fault.Shield,0);
                    }
                    if(!mist&&Cast(3)&&c.Stage==2&&Hit(3))
                    {
                        if(!c.Extra)c.Fail(TickIndex,Fault.Range);
                        else c.Stage=3;
                    }
                    if(Cast(mist?1:2))
                    {
                        c.Crossed=before.X<c.Wall.X&&at.X>=c.Point.X-.6f&&
                            !float.IsPositiveInfinity(MapMotion.SegmentEntry(before,at,c.Wall,.66f));
                        if(c.Stage!=3)c.Fail(TickIndex,Fault.Early);
                        else if(!c.Crossed)c.Fail(TickIndex,Fault.Wall);
                        else c.Finish(TickIndex);
                    }
                    break;
                case "iskra":
                    if(c.Stage==0&&TraitView(me).Count==2)c.Stage=1;
                    if(Cast(3))
                    {
                        if(c.Stage!=1){c.Fail(TickIndex,Fault.Early);break;}
                        c.Stage=2;c.FieldAt=TickIndex+SkillTiming.Ticks(state.Spec!.skills[2].windup_sec);
                    }
                    if(Cast(2))
                    {
                        if(c.Stage!=2||TickIndex>c.FieldAt||!c.Charged){c.Fail(TickIndex,Fault.Early);break;}
                        c.Stage=3;
                    }
                    if(c.FieldAt!=0&&TickIndex==c.FieldAt)
                    {
                        if(c.Stage!=3||!c.Aligned)c.Fail(TickIndex,Fault.Window);
                        else if(d.Lesson!.Victims[1]!=3)c.Fail(TickIndex,Fault.Split);
                        else c.Finish(TickIndex);
                    }
                    break;
                case "ratibor":
                    if(Cast(2))
                    {
                        if(c.Stage!=1||!Hit(2)||rosterKits[enemy].Slowed<=TickIndex)c.Fail(TickIndex,Fault.Miss);
                        else if(!c.Aligned)c.Fail(TickIndex,Fault.Side);
                        else {c.Stage=2;c.Deadline=blockActionUntil[enemy]-1;}
                    }
                    if(Cast(3))
                    {
                        if(c.Stage==2&&c.Extended&&hp[d.Ally]>0)c.Finish(TickIndex);
                        else c.Fail(TickIndex,Fault.Overlap);
                    }
                    break;
                case "strizh":
                    if(Cast(3)&&c.Stage==0)
                        foreach(var minion in Lanes!.Creeps)
                            if(minion.IsSummon&&minion.SummonOwner==me&&minion.Health>0)c.Stage=1;
                    if(c.Stage==1&&shot)
                    {
                        c.Stage=2;c.Opening=at;c.StartShot=TickIndex;c.Deadline=progress[me].ActiveUntil-1;
                    }
                    if(c.Stage==2)c.Sideways=Math.Abs(at.X-c.Opening.X);
                    if(c.Stage==3&&shot)
                    {
                        c.Sideways=Vector2.Distance(at,c.Opening);
                        if(progress[me].ProcUntil<=TickIndex)c.Fail(TickIndex,Fault.Side);
                        else {c.Stage=4;c.ReplyAt=TickIndex+6;c.Deadline=0;}
                    }
                    if(Cast(2))
                    {
                        if(c.Stage==4&&HeroSkillCue(enemy,2)>0&&TickIndex>HeroSkillCue(enemy,2))c.Finish(TickIndex);
                        else c.Fail(TickIndex,Fault.Early);
                    }
                    break;
                case "omela":
                    if(c.Stage==0)foreach(var trap in kitZones)if(trap.Owner==me&&trap.Armed(TickIndex))c.Stage=1;
                    if(Cast(3))
                    {
                        if(c.Stage==2)c.Stage=3;else c.Fail(TickIndex,Fault.Early);
                    }
                    if(c.Phase)
                    {
                        if(c.Extra&&c.Stage==3)c.Finish(TickIndex);else c.Fail(TickIndex,Fault.Early);
                    }
                    else if(c.Stage>=1&&!kitZones.Exists(z=>z.Owner==me&&z.IsTrap))
                        c.Fail(TickIndex,c.Intercepts>0?Fault.Target:Fault.Window);
                    break;
                case "gorn":
                    if(c.Stage==0&&Cast(2)&&ResourceAmount(me)==2)c.Stage=1;
                    if(c.Stage==1&&Cast(3)&&EmpoweredCast(me))c.Stage=2;
                    // Even a blocked placement paid its charge. Keep the hammer
                    // playable so its actual impact can be compared with the
                    // two-bonus result of a successful placement.
                    break;
                case "lada":
                    if(c.Stage==0&&Cast(2)&&Hit(2)){c.Stage=1;c.Deadline=rosterKits[enemy].Slowed-1;}
                    if(c.Stage==1&&Cast(1)&&at.Y*(LocalTeam==0?1:-1)<before.Y*(LocalTeam==0?1:-1))c.Stage=2;
                    if(Cast(3))
                    {
                        c.FirstDistance=Vector2.Distance(at,motion.HeroAt(d.Ally).Position);
                        c.SecondDistance=Vector2.Distance(at,motion.HeroAt(c.Partner).Position);
                        if(c.Stage==2&&c.Charged&&c.HealedMask==3&&rosterKits[enemy].Slowed>TickIndex)c.Finish(TickIndex);
                        else c.Fail(TickIndex,Fault.Range);
                    }
                    break;
                case "tikhon":
                    if(Cast(2)&&c.ReplyAt==0)c.ReplyAt=TickIndex+12;
                    if(c.Stage==0&&c.ReplyAt!=0&&TickIndex==c.ReplyAt)
                    {
                        if(lastShot[enemy]==TickIndex&&CombatAuditAt(me).TimelyShields>0)c.Stage=1;
                        else c.Fail(TickIndex,Fault.Shield);
                    }
                    if(Cast(3))
                    {
                        if(c.Stage==1&&CombatAuditAt(me).InterruptedCasts>0)c.Stage=2;
                        else c.Fail(TickIndex,Fault.Channel);
                    }
                    if(Cast(1))
                    {
                        if(c.Stage==2&&(c.HealedMask&(c.Variant?2:1))!=0)c.Finish(TickIndex);
                        else c.Fail(TickIndex,Fault.Range);
                    }
                    break;
                case "veya":
                    if(c.Stage==0&&shot){c.Stage=1;c.StartShot=TickIndex;}
                    if(c.Stage<=2&&shot)c.StartShot=TickIndex;
                    if(Cast(3))
                    {
                        if(c.Stage!=2||rosterKits[enemy].Slowed<=TickIndex||TraitView(me).Count==0)
                        {c.Fail(TickIndex,Fault.Early);break;}
                        c.Stage=3;c.FieldAt=TickIndex+SkillTiming.Ticks(state.Spec!.skills[2].windup_sec);
                        c.ShotWindow=c.StartShot+SkillTiming.Ticks(Passives!.veya_window_sec);
                    }
                    if(Cast(2))
                    {
                        if(c.Stage!=3||TickIndex<=c.FieldAt||TickIndex>=c.FieldAt+36||Math.Abs(at.X-before.X)<1f)
                        {c.Fail(TickIndex,Fault.Side);break;}
                        c.Stage=4;
                    }
                    if(c.Stage==4&&shot&&TickIndex<c.ShotWindow){c.ActiveSeries=true;c.Stage=5;}
                    if(c.Stage>=3&&TickIndex>=c.FieldAt+36)
                    {
                        if(c.Pulses[0]==0||c.Pulses[1]==0)c.Fail(TickIndex,Fault.Split);
                        else if(c.ActiveSeries)c.Finish(TickIndex);
                        else if(TickIndex>=c.ShotWindow)c.Fail(TickIndex,Fault.Window);
                    }
                    break;
            }
            if(TickIndex>=CombatCheck.Limit)c.Fail(TickIndex,Fault.Window);
        }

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
            internal bool InRange;
            internal uint ComboAt;
            internal bool Failed;
            internal uint Finished,NextDemo=22;
            internal int Progress;
            internal readonly byte[] Victims=new byte[3];
            internal int Wrong;
            internal readonly Feedback First=new Feedback();
            internal void Error(uint tick,Fault reason,int actual=0)
            {
                if(Finished>0||Demo||Failed||Objective)return;
                Wrong++;
                First.Note(tick,reason,Slot,actual);
            }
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
            if(TickIndex==t.Limit&&t.AwaitHit)t.First.Note(TickIndex,Fault.Miss,t.Slot);
            if(t.Goal==Mission.Rescue&&hp[d.Ally]<=0f){t.Failed=true;return;}
            if(t.Goal!=Mission.None&&hp[d.Me]<=0f){t.Failed=true;return;}
            if(t.Objective)
            {
                // Only confirmed hero attacks after the combination count. Allied
                // summons, scenery and auto-attacks before the combo give no credit.
                var pos=motion.HeroAt(d.Me).Position;
                var foe=motion.HeroAt(d.Enemy);
                bool shot=lastShot[d.Me]==TickIndex&&shotTarget[d.Me]==foe.Spec.Id;
                if(t.Goal==Mission.Pursuit)
                {
                    bool near=hp[d.Enemy]>0f&&CanSeeHero(LocalTeam,d.Enemy)&&
                        Vector2.Distance(pos,foe.Position)<=attacks[d.Me].Range+foe.Spec.BodyRadius;
                    if(!near&&hp[d.Enemy]>0f)t.Strikes=0;
                    t.InRange=near;
                }
                if(shot)t.Strikes++;
                bool success=t.Goal switch
                {
                    Mission.Retreat=>(LocalTeam==0?-pos.Y:pos.Y)>=3f&&Vector2.Distance(pos,d.Starting[d.Me])<9f,
                    Mission.Rescue=>hp[d.Enemy]<=0f||TickIndex>=t.ComboAt+4*MatchMotion.TickRate,
                    _=>t.Strikes>=3&&t.InRange||hp[d.Enemy]<=0f&&d.LastStrike[d.Enemy]>=t.ComboAt
                };
                if(success)t.Finished=TickIndex;
                return;
            }
            if(slot>0&&slot<=3&&SkillCue(slot)==TickIndex)
            {
                if(slot!=t.Slot)t.Error(TickIndex,t.AwaitHit?Fault.Early:Fault.Order,slot);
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

        // Time trials run only in fresh practice sessions. An opponent is driven by
        // normal skill inputs and checkpoints read the same creatures and lane paths.
        internal enum ShadowCourse { Forest, Lanes, Dodge, Targets }
        internal sealed class Race
        {
            internal readonly ShadowCourse Course;
            internal readonly Vector2[] Gates=new Vector2[3];
            internal readonly int[] Camps=new int[3];
            internal int Progress,Shooter=-1,Misses;
            internal bool Failed,Hit;
            internal uint Finished,Fired,Due,AttemptAt=30;
            internal Vector2 Origin,Direction;
            internal Race(ShadowCourse c){Course=c;}
            internal Vector2 Goal=>Gates[Math.Min(Progress,2)];
            internal uint Limit=>(uint)(Course==ShadowCourse.Forest?180:90)*MatchMotion.TickRate;
        }

        internal bool StartCourse(ShadowCourse course,ArenaRoute[] routes)
        {
            if(Training is not {} d||d.Mode!=Exercise.Dummy||TickIndex!=0||d.Lesson!=null||
                (uint)course>3||routes.Length!=3||Economy==null||Economy.OwnedCount(d.Me)>0)return false;
            var race=new Race(course);
            Vector2 forward=LocalTeam==0?Vector2.UnitY:-Vector2.UnitY;
            if(course==ShadowCourse.Forest)
            {
                if(Neutrals==null||Neutrals.CampSiteCount<3)return false;
                var origin=motion.HeroAt(d.Me).Position;
                for(int gate=0;gate<3;gate++)
                {
                    int nearest=-1;
                    float best=float.PositiveInfinity;
                    for(int i=0;i<Neutrals.CampSiteCount;i++)
                    {
                        if(Array.IndexOf(race.Camps,i,0,gate)>=0)continue;
                        var center=Neutrals.CampSitePosition(i);
                        if((center.X+center.Y)*(LocalTeam==0?1:-1)>=0)continue;
                        float dist=Vector2.DistanceSquared(origin,center);
                        if(dist<best){best=dist;nearest=i;}
                    }
                    if(nearest<0)return false;
                    race.Camps[gate]=nearest;
                    origin=race.Gates[gate]=Neutrals.CampSitePosition(nearest);
                }
            }
            else if(course==ShadowCourse.Lanes)
            {
                for(int i=0;i<3;i++)
                {
                    var route=routes[i];
                    if(route==null||route.Length<=0)return false;
                    race.Gates[i]=route.TeamAt(LocalTeam,route.Length*(i==1?.44f:.35f));
                }
            }
            else if(course==ShadowCourse.Dodge)
            {
                float cooldown=float.PositiveInfinity;
                for(int i=0;i<PlayerCount;i++)
                {
                    if(motion.HeroAt(i).Spec.Team==LocalTeam)continue;
                    var skill=rosterKits[i].Spec!.skills[0];
                    if(skill.kind!="projectile"||skill.range<7||skill.speed<=0||skill.cooldown>=cooldown)continue;
                    race.Shooter=i;cooldown=skill.cooldown;
                }
                if(race.Shooter<0)return false;
                for(int i=0;i<3;i++)race.Gates[i]=Vector2.Zero;
            }
            else
            {
                race.Gates[0]=forward*3f;
                race.Gates[1]=forward*2f+Vector2.UnitX*4f;
                race.Gates[2]=forward*2f-Vector2.UnitX*4f;
            }
            // Reserve the ordinary lesson gate. It closes the shop and free
            // restore commands for the full run, including the end panel.
            d.Lesson=new Trial("",0,false,Mission.None);
            d.Racer=race;
            motion.ResetHero(d.Enemy);
            if(course==ShadowCourse.Dodge)motion.PracticePlace(race.Shooter,forward*6.2f,-forward);
            if(course==ShadowCourse.Targets)PlaceRaceTarget(d,race);
            return true;
        }

        private void PlaceRaceTarget(Drill d,Race race)
        {
            d.Starting[d.Enemy]=race.Goal;
            if(hp[d.Enemy]<=0)return; // ordinary respawn moves the next target
            motion.PracticePlace(d.Enemy,race.Goal,-Vector2.Normalize(race.Goal));
        }

        private void FireCourseShot(Drill d,Race race)
        {
            if(race.Course!=ShadowCourse.Dodge||race.Failed||race.Finished!=0)return;
            int shooter=race.Shooter;
            authorityInputs![shooter]=default(AuthorityInput);
            if(race.Fired!=0||TickIndex<race.AttemptAt)return;
            var from=motion.HeroAt(shooter).Position;
            var origin=motion.HeroAt(d.Me).Position;
            var offset=origin-from;
            var spec=rosterKits[shooter].Spec!.skills[0];
            float length=offset.Length();
            if(length<3f||length>spec.range-.1f||origin.Length()>3.9f||!CanSeeHero(1-LocalTeam,d.Me))return;
            race.Origin=origin;race.Direction=offset/length;
            authorityInputs[shooter]=new AuthorityInput(Vector2.Zero,false,1,race.Direction);
        }

        private bool PracticeCampCleared(int site)
        {
            if(Neutrals==null)return false;
            int members=0;
            var center=Neutrals.CampSitePosition(site);
            foreach(var m in Neutrals.Monsters)
            {
                // A camp includes both of its starting monsters. The nearest
                // authored site is fixed even if the creature is chasing a hero.
                float distance=Vector2.DistanceSquared(m.Home,center);
                bool same=true;
                for(int i=0;i<Neutrals.CampSiteCount;i++)
                    if(Vector2.DistanceSquared(m.Home,Neutrals.CampSitePosition(i))<distance){same=false;break;}
                if(!same)continue;
                if(m.Phase!=NeutralObjectives.CampPhase.Dead)return false;
                members++;
            }
            return members>0;
        }

        private void ObserveCourse(Drill d,Race r)
        {
            if(r.Failed||r.Finished!=0)return;
            if(TickIndex>r.Limit||hp[d.Me]<=0f){r.Failed=true;return;}
            var pos=motion.HeroAt(d.Me).Position;
            if(r.Course==ShadowCourse.Lanes)
            {
                if(Vector2.DistanceSquared(pos,r.Goal)<=2.2f*2.2f)r.Progress++;
            }
            else if(r.Course==ShadowCourse.Forest)
            {
                if(PracticeCampCleared(r.Camps[r.Progress]))r.Progress++;
            }
            else if(r.Course==ShadowCourse.Targets)
            {
                if(hp[d.Enemy]<=0f&&r.Fired==0)
                {
                    r.Progress++;
                    r.Fired=TickIndex;
                    if(r.Progress<3)PlaceRaceTarget(d,r);
                }
                else if(hp[d.Enemy]>0f)r.Fired=0;
            }
            else
            {
                if(hp[r.Shooter]<=0f){r.Failed=true;return;}
                if(HeroSkillCue(r.Shooter,1)==TickIndex)
                {
                    var shot=rosterKits[r.Shooter].Spec!.skills[0];
                    r.Fired=TickIndex;r.Hit=false;
                    r.Due=TickIndex+SkillTiming.Ticks(shot.windup_sec+shot.range/shot.speed+.10f);
                }
                if(r.Fired>0&&TickIndex>=r.Due)
                {
                    var delta=pos-r.Origin;
                    float sidestep=Math.Abs(delta.X*r.Direction.Y-delta.Y*r.Direction.X);
                    if(!r.Hit&&sidestep>=1.15f)r.Progress++;
                    else r.Misses++;
                    r.Fired=0;r.AttemptAt=TickIndex+MatchMotion.TickRate;
                }
            }
            if(r.Progress==3)r.Finished=TickIndex;
        }

        // Local observer only. No counter is consulted by combat, bot policy or replays.
        internal sealed class Merits
        {
            internal uint LowSince,PullCast,HookCast,LastContact;
            internal int Saved,HookHits,Consecutive,HookBest,PullMask,Bunched,Claims;
            internal int Solutions;
            internal bool LowSurvived,LongShot;
            internal readonly uint[] RescueDue=new uint[10];
            internal readonly uint[] Spells=new uint[3];
            internal readonly uint[] TowerHits=new uint[32];
            internal static int Count(int bits)
            {
                int n=0;
                while(bits!=0){bits&=bits-1;n++;}
                return n;
            }
        }
        private Merits? honors;
        internal Merits? Honors=>honors;
        internal void BeginHonors()
        {
            if(honors!=null||Training!=null||BotScrimmage||!IsRecordingReplay||PlayerCount!=10||
               Lanes?.HasThreeRoutes!=true||heroAudit==null)return;
            honors=new Merits();
            Lanes.StructureDamaged+=ObserveMeritTower;
            TeamDecision+=ObserveMeritDecision;
        }
        private void ObserveMeritTower(LaneCombat.StructureHit strike)
        {
            if(honors is {} m&&strike.HeroIndex==humanIndex&&(uint)strike.Index<32&&strike.Hp+strike.Shield>0)
                m.TowerHits[strike.Index]=TickIndex;
        }
        private void ObserveMeritDecision(TeamEvent kind,int owner,int target)
        {
            if(honors is not {} m||owner!=humanIndex||kind!=TeamEvent.HookHit)return;
            if(m.HookCast==0||m.HookCast!=SkillCue(1))
            {
                m.HookCast=SkillCue(1);
                m.HookHits++;
                m.HookBest=Math.Max(m.HookBest,++m.Consecutive);
            }
        }
        private void ObserveMeritCamp(int killer)
        {
            if(honors is {} m&&killer==humanIndex)m.Claims++;
        }
        private void ObserveMeritSave(int owner,int target,float gained=0f)
        {
            if(honors is not {} m||owner!=humanIndex||owner==target||
                hp[target]<=0||hp[target]-gained>MaxHealth(target)*.40f||heroCombatUntil[target]<TickIndex)return;
            if(m.RescueDue[target]==0)m.RescueDue[target]=TickIndex+3*MatchMotion.TickRate;
        }
        private void ObserveMeritPull(int owner,int victim,KitSkill skill)
        {
            if(honors is not {} m||owner!=humanIndex||HeroKey(owner)!="asteria"||
                skill!=rosterKits[owner].Spec!.skills[2])return;
            uint cast=SkillCue(3);
            if(cast!=m.PullCast){m.PullCast=cast;m.PullMask=0;}
            m.PullMask|=1<<victim;
            m.Bunched=Math.Max(m.Bunched,Merits.Count(m.PullMask));
        }
        // A retreating shooter must not earn a long shot by moving away from a
        // close target after release. Recover the launch point from the active bolt.
        private void ObserveMeritProjectile(int owner,int victim,BoltMotion.State bolt,BoltMotion.Config cfg)
        {
            if(honors is not {} m||owner!=humanIndex||hp[victim]<=0)return;
            float flown=cfg.SpawnOffset+cfg.Range-(float)bolt.Life*cfg.Speed;
            var origin=bolt.Position-bolt.Direction*flown;
            if(Vector2.Distance(origin,motion.HeroAt(victim).Position)>=cfg.Range*.95f)m.LongShot=true;
        }
        private void ObserveMeritHit(int owner,int target,KitSkill? skill,float damage)
        {
            if(honors is not {} m)return;
            if(target==humanIndex&&damage>0&&hp[target]>damage&&hp[target]-damage<MaxHealth(target)*.05f)
                m.LowSince=TickIndex;
            if(owner!=humanIndex||skill==null)return;
            int slot=Array.IndexOf(rosterKits[owner].Spec!.skills,skill);
            if(slot<0||slot>=3)return;
            // Direct hits resolve before TryKit writes this cast's cue. A dash
            // or chain striking several heroes still contributes only once.
            uint cast=skill.kind=="target"||skill.kind=="dash"?TickIndex:SkillCue(slot+1);
            if(cast==0||m.Spells[slot]==cast)return;
            m.Spells[slot]=cast;
            uint first=Math.Min(m.Spells[0],Math.Min(m.Spells[1],m.Spells[2]));
            if(first>0&&TickIndex-first<=6*MatchMotion.TickRate&&first>m.LastContact)
            {m.Solutions++;m.LastContact=TickIndex;}
        }
        internal void ObserveHonors()
        {
            if(honors is not {} m)return;
            if(hp[humanIndex]<=0f)m.LowSince=0;
            if(m.LowSince>0&&TickIndex-m.LowSince>=3*MatchMotion.TickRate)m.LowSurvived=true;
            if(HeroKey(humanIndex)=="granit"&&SkillCue(1)==TickIndex)
            {
                if(m.HookCast==0)m.Consecutive=0;
                m.HookCast=0;
            }
            for(int i=0;i<PlayerCount;i++)
            {
                if(m.RescueDue[i]==0)continue;
                if(hp[i]<=0f)m.RescueDue[i]=0;
                else if(TickIndex>=m.RescueDue[i])
                {m.Saved|=1<<i;m.RescueDue[i]=0;}
            }
        }
        internal (int total,int assisted) HonorTowers()
        {
            int total=0,assisted=0;
            if(honors!=null&&Lanes!=null)
                for(int i=0;i<Lanes.Objectives.BuildingCount;i++)
                {
                    var tower=Lanes.Objectives.BuildingAt(i);
                    if(tower.Team==LocalTeam||tower.IsCore||tower.Health>0)continue;
                    total++;
                    if(i<32&&honors.TowerHits[i]>0)assisted++;
                }
            return(total,assisted);
        }

        public Drill? Training {get;private set;}
        private bool PracticeShop(int actor)=>Training is {Scout:null}&&actor==humanIndex;

        // The live exercise never exposes the randomized seat placement to the HUD.
        // Its only positive results require team sight at the instant of contact.
        internal enum ScoutResult { Wait, Distant, Outside, Entered, Together, Detected, NoEffect, NoContact }
        internal sealed class Scouting
        {
            internal readonly int Pass;
            internal readonly Vector2 Left, Right;
            internal readonly bool Reveals;
            internal ScoutResult Result;
            internal bool Covered;
            internal int Inspected;
            internal uint ShotEnd;
            internal bool Done=>Result!=ScoutResult.Wait;
            internal bool Contact=>Result==ScoutResult.Together||Result==ScoutResult.Detected;
            internal Scouting(int pass,Vector2 left,Vector2 right,bool reveals)
            {Pass=pass;Left=left;Right=right;Reveals=reveals;}
        }
        internal void BeginScouting(int pass,int spot)
        {
            if(TickIndex!=0||Training is not {Mode:Exercise.Cover,Scout:null} d||(uint)pass>2||(uint)spot>2||
               brush.Length<4||brush[0].Radii!=brush[3].Radii||brushGroups[0]==brushGroups[3]||
               rosterKits[d.Me].Spec!.skills[0].kind!="projectile")
                throw new InvalidOperationException("Scouting requires a new cover drill, two equal bushes and a projectile.");
            var lesson=new Scouting(pass,brush[0].Center,brush[3].Center,
                rosterKits[d.Me].Spec!.skills[0].vision_reveal_sec>0);
            var open=Vector2.UnitY*(heroSight*.45f);
            void Place(int seat,Vector2 position,Vector2 facing)
            {
                motion.PracticePlace(seat,position,facing);
                d.Starting[seat]=motion.HeroAt(seat).Position;
                d.Facing[seat]=facing;
            }
            Place(d.Me,Vector2.Zero,Vector2.UnitY);
            if(pass==1)Place(d.Ally,-Vector2.UnitY*(heroSight*.2f),Vector2.UnitY);
            Place(d.Enemy,spot==0?lesson.Left:spot==1?lesson.Right:open,-Vector2.UnitY);
            d.Visible=CanSeeHero(LocalTeam,d.Enemy);
            d.Scout=lesson;
        }
        internal bool ScoutLook(int side)
        {
            if((uint)side>1||Training is not {} d||d.Scout is not {Pass:0,Done:false} lesson)return false;
            var center=side==0?lesson.Left:lesson.Right;
            if(!TeamSees(LocalTeam,center,0,-1))return false;
            lesson.Inspected|=1<<side;
            if(lesson.Inspected==3)
                lesson.Result=CanSeeHero(LocalTeam,d.Enemy)&&!InBrush(d.Enemy)?ScoutResult.Outside:ScoutResult.Distant;
            return true;
        }
        private AuthorityInput ScoutInput(Drill d,Scouting lesson,AuthorityInput input)
        {
            if(lesson.Done){authorityInputs![d.Ally]=default(AuthorityInput);return default;}
            if(lesson.Pass==1)
            {
                var trail=motion.HeroAt(d.Me).Position-motion.HeroAt(d.Ally).Position;
                var follow=trail.Length()>heroSight*.2f?Vector2.Normalize(trail):Vector2.Zero;
                authorityInputs![d.Ally]=new AuthorityInput(follow,false);
                return new AuthorityInput(input.Move,false);
            }
            if(lesson.Pass!=2||input.Skill!=1||lesson.ShotEnd!=0||input.Aim is not Vector2 aim||
               aim.LengthSquared()<.0001f)return default;
            var origin=motion.HeroAt(d.Me).Position;
            var axis=Vector2.Normalize(aim);
            var skill=rosterKits[d.Me].Spec!.skills[0];
            bool AimedAt(Brush bush)
            {
                var to=(bush.Center-origin)/bush.Radii;
                var ray=axis/bush.Radii;
                float t=Math.Clamp(Vector2.Dot(to,ray)/ray.LengthSquared(),0,skill.range+skill.spawn_offset);
                return (to-ray*t).LengthSquared()<=1;
            }
            // A tap on an auto-selected opponent in the open is not a brush check.
            if(!AimedAt(brush[0])&&!AimedAt(brush[3]))return default;
            return new AuthorityInput(Vector2.Zero,false,1,aim);
        }
        private void ObserveScouting(Drill d,Scouting lesson)
        {
            if(lesson.Done)return;
            if(lesson.Pass==1)
            {
                var actor=motion.HeroAt(d.Me).Position;
                var ally=motion.HeroAt(d.Ally).Position;
                lesson.Covered=hp[d.Ally]>0&&Vector2.Distance(actor,ally)<=heroSight*.5f;
                if(!lesson.Covered||!brush[0].Contains(actor)&&!brush[3].Contains(actor))return;
                bool saw=CanSeeHero(LocalTeam,d.Enemy)&&BrushAt(actor)==BrushAt(motion.HeroAt(d.Enemy).Position);
                lesson.Result=saw?ScoutResult.Together:ScoutResult.Entered;
            }
            else if(lesson.Pass==2)
            {
                if(SkillCue(1)==TickIndex)
                {
                    var skill=rosterKits[d.Me].Spec!.skills[0];
                    lesson.ShotEnd=TickIndex+SkillTiming.Ticks(skill.windup_sec+skill.range/skill.speed)+2;
                }
                if(lesson.ShotEnd!=0&&TickIndex>=lesson.ShotEnd)
                    lesson.Result=lesson.Reveals?ScoutResult.NoContact:ScoutResult.NoEffect;
            }
        }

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
            if(GiftPractice&&IsLaner(humanIndex)&&Economy!=null)
            {
                for(int seat=0;seat<PlayerCount;seat++)
                {
                    if(seat==humanIndex||!IsLaner(seat)||motion.HeroAt(seat).Spec.Team!=LocalTeam)continue;
                    int junior=Math.Max(1,Economy.Level(humanIndex)-LabRules!.gift_level_gap);
                    Economy.GrantXp(seat,Economy.XpForLevel(junior));
                    SyncEconomyHealth(seat);
                    motion.PracticePlace(seat,origin-cross*2,facing);
                    break;
                }
            }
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
            if(Training is not {} d||d.Lesson!=null||d.Scout!=null||Ended)return false;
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

        internal void PracticeDenied(int button,bool hasRecipient)
        {
            if(Training is not {} d||button<1||button>3||d.Racer!=null||d.Lesson==null)return;
            Fault reason=!CanFundSkill(d.Me,button)?Fault.Shortage:hasRecipient?Fault.Early:Fault.Miss;
            if(d.Battle is {} c)c.First.Note(TickIndex,reason,c.Expected,button);
            else d.Lesson.Error(TickIndex,reason,button);
        }

        internal void PracticeCancel()
        {
            if(Training is not {} d)return;
            d.Cancels++;d.Log(TickIndex,DrillEvent.Cancel);
        }
        private void PracticeInput(Drill d,AuthorityInput input)
        {
            if(d.Retreat is {} run)PrepareRetreat(d,run);
            else if(d.Scout is {} lesson)input=ScoutInput(d,lesson,input);
            else if(d.Racer is {} race)FireCourseShot(d,race);
            else if(d.Battle is {} check)CombatOpponent(d,check,input);
            else if(d.Lesson is {} trial)
            {
                if(trial.Demo)input=TrialDemo(d,trial);
                if(input.SkillTarget.Mode==AttackMode.Hero&&(uint)input.SkillTarget.Id<(uint)PlayerCount&&
                    !CanSeeHero(LocalTeam,input.SkillTarget.Id))trial.Error(TickIndex+1,Fault.Lost);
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
            if(d.Racer is {Course:ShadowCourse.Dodge} race&&source==race.Shooter&&victim==d.Me&&ability!=null)
                race.Hit=true;
            if(victim!=d.Enemy&&victim!=d.Other)return;
            if(source==d.Ally&&d.LastStrike[victim]>0&&TickIndex-d.LastStrike[victim]<=60)
            { d.FollowUps++;d.LastStrike[victim]=0; }
            if(source!=d.Me)return;
            if(d.Scout is {Pass:2,Done:false} scout&&victim==d.Enemy&&ability is {kind:"projectile"}&&
               ReferenceEquals(ability,rosterKits[d.Me].Spec!.skills[0])&&ability.vision_reveal_sec>0&&
               forcedRevealThrough[victim]>TickIndex&&CanSeeHero(LocalTeam,victim)&&InBrush(victim))
                scout.Result=ScoutResult.Detected;
            if(d.Lesson is {} trial&&ability!=null)
            {
                int index=Array.IndexOf(rosterKits[d.Me].Spec!.skills,ability);
                if(d.Battle is {Experiment:KitExperiment.None} battle)CombatImpact(d,battle,victim,ability,amount);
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
            int slot=Array.IndexOf(rosterKits[d.Me].Spec!.skills,shot.Skill)+1;
            d.Log(TickIndex,DrillEvent.Miss,slot);
            if(d.Battle is {} c)c.Fail(TickIndex,Fault.Miss,slot);
            else d.Lesson?.Error(TickIndex,Fault.Miss,slot);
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
                else if(d.Battle?.Repeated!=TickIndex)
                {
                    d.Rejected++;d.Log(TickIndex,DrillEvent.Reject,slot);
                    if(d.Battle==null&&d.Racer==null&&d.Retreat==null&&d.Lesson is {} lesson)
                        lesson.Error(TickIndex,!CanFundSkill(d.Me,slot)?Fault.Shortage:
                            lesson.AwaitHit||SkillCooldown(slot)>0||HeroCastLocked(d.Me)?Fault.Early:
                            slot!=lesson.Slot?Fault.Order:Fault.Miss,slot);
                }
            }
            if(d.Retreat is {} run)ObserveRetreat(d,run,slot);
            else if(d.Scout!=null)ObserveScouting(d,d.Scout);
            else if(d.Racer!=null)ObserveCourse(d,d.Racer);
            else if(d.Battle is {} check)ObserveCombat(d,check,slot);
            else if(d.Lesson!=null)ObserveTrial(d,d.Lesson,slot);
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

