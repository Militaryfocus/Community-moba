#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Security.Cryptography;

namespace Rubezh.Simulation
{
    // Concurrent objectives and deaths share one entry and one timeline stop.
    [Flags] internal enum ReplayEvent : byte
    {
        None=0, Kill=1, Death=2, Tower=4, River=8, Guardian=16, Siege=32,
        All=Kill|Death|Tower|River|Guardian|Siege
    }

    internal readonly struct ReplayMarker
    {
        internal readonly int Tick;
        internal readonly ReplayEvent Events;
        internal ReplayMarker(int tick,ReplayEvent events){Tick=tick;Events=events;}
        internal int PreviewFrame=>Math.Max(0,Tick-5*MatchMotion.TickRate);
        internal bool Has(ReplayEvent kind)=>(Events&kind)!=0;
    }

    // Observe completed simulation ticks, including accepted actions committed
    // between ticks. No positions, hidden entities or HUD state are recorded.
    internal readonly struct ReplayMilestones
    {
        private readonly int kills,towers,river,guardian;
        private readonly bool alive,coreDestroyed;
        internal ReplayMilestones(OfflineSkirmish match)
        {
            kills=match.Score(0)+match.Score(1);
            alive=match.ReplayHeroAlive;
            towers=0;
            if(match.Lanes?.Objectives is {} board)
                for(int i=0;i<board.BuildingCount;i++)
                {
                    var b=board.BuildingAt(i);
                    if(!b.IsCore&&b.Health>0)towers++;
                }
            river=match.Neutrals is {} neutral?neutral.SpiritKills(0)+neutral.SpiritKills(1):0;
            guardian=match.Guardian is {Alive:false,LastWinningTeam:>=0} boss?(int)boss.PhaseStart:-1;
            coreDestroyed=match.CoreDestroyed;
        }
        internal ReplayEvent Changes(ReplayMilestones prior)
        {
            ReplayEvent result=ReplayEvent.None;
            if(kills>prior.kills)result|=ReplayEvent.Kill;
            if(!alive&&prior.alive)result|=ReplayEvent.Death;
            if(towers<prior.towers)result|=ReplayEvent.Tower;
            if(river>prior.river)result|=ReplayEvent.River;
            if(guardian>=0&&guardian!=prior.guardian)result|=ReplayEvent.Guardian;
            if(coreDestroyed&&!prior.coreDestroyed)result|=ReplayEvent.Siege;
            return result;
        }
    }

    // Match input recording, not an animation or a network spectator feed.
    // Immutable descriptor binds the tape to the exact authored match.
    internal sealed class ReplayTape
    {
        internal const int MaxFrames=1800*MatchMotion.TickRate;
        private const int MaxActions=4096, CheckpointInterval=600;
        internal readonly int Seed, SelectedSlot;
        internal readonly BattlePlan Plan;
        internal readonly bool BotMatch;
        internal readonly int BotMix;
        internal readonly string BuildFingerprint;
        private readonly int[] rosterSlots;
        private readonly List<ReplayFrame> frames=new List<ReplayFrame>(1024);
        private readonly List<ReplayAction> actions=new List<ReplayAction>(64);
        private readonly List<ReplayMarker> markers=new List<ReplayMarker>(64);
        private ReplayMilestones previousState;
        private readonly Dictionary<uint,string> checkpoints=new Dictionary<uint,string>();
        internal bool Invalid { get; private set; }
        internal string? FinalDigest { get; private set; }
        internal bool Complete=>!Invalid&&FinalDigest!=null;
        internal int FrameCount=>frames.Count;
        internal int ActionCount=>actions.Count;
        internal int MarkerCount=>markers.Count;
        internal ReplayMarker MarkerAt(int index)=>markers[index];
        internal bool HasWatch {get;private set;}
        internal bool WatchBots {get;private set;}
        internal void Begin(OfflineSkirmish match)
        {
            HasWatch=match.Watch!=null;
            WatchBots=match.Watch?.Bots==true;
            previousState=new ReplayMilestones(match);
        }
        internal ReplayTape(int seed,int selectedSlot,int[] roster,string fingerprint,bool botMatch,BattlePlan plan=default,int botMix=0)
        {
            if(seed<0||selectedSlot<0||roster==null||roster.Length!=10||string.IsNullOrEmpty(fingerprint))
                throw new ArgumentException("Invalid match replay descriptor.");
            foreach(int slot in roster)if(slot<0)throw new ArgumentException("Invalid replay roster.");
            if (botMix < 0 || botMix > OfflineSkirmish.MaxBotPreset) throw new ArgumentOutOfRangeException(nameof(botMix));
            BotMix = botMix;
            Seed=seed;SelectedSlot=selectedSlot;rosterSlots=(int[])roster.Clone();
            BuildFingerprint=fingerprint;BotMatch=botMatch;Plan=plan;
        }
        internal bool NeedsRallyProtocol=>HasRallies;
        internal int[] CopyRoster()=>(int[])rosterSlots.Clone();
        internal ReplayFrame FrameAt(int index)=>frames[index];
        internal ReplayAction ActionAt(int index)=>actions[index];
        internal bool TryCheckpoint(uint tick,out string? digest)=>checkpoints.TryGetValue(tick,out digest);
        internal void RecordFrame(uint tick,ReplayFrame frame)
        {
            if(Invalid)return;
            if(Complete||tick!=frames.Count||frames.Count>=MaxFrames||!frame.Valid)
            {Invalid=true;return;}
            frames.Add(frame);
        }
        internal void RecordAction(uint tick,ReplayAction action)
        {
            if(Invalid)return;
            // All accepted external commands occur between simulation ticks.
            if(Complete||tick!=frames.Count||actions.Count>=MaxActions)
            {Invalid=true;return;}
            actions.Add(action);
        }
        // A bounded local file, versioned separately from game data. Hashes
        // detect truncation/corruption; they are not an authentication scheme.
        internal const int MaxFileBytes=4*1024*1024;
        private const uint FileMagic=0x34505252, PolicyMagic=0x35505252, RallyMagic=0x36505252;
        private const uint WatchMagic=0x57505252, FilterMagic=0x37505252, FilterWatchMagic=0x38505252;
        private bool HasClassFilters=>frames.Exists(f=>f.Target.Mode>AttackMode.Structure);
        private bool HasRallies=>actions.Exists(a=>a.Kind==ReplayActionKind.Rally);
        internal void Save(Stream target)
        {
            if(!Complete)throw new InvalidOperationException("Only a completed replay may be saved.");
            bool filtered=HasClassFilters;
            using var payload=new MemoryStream();
            using(var w=new BinaryWriter(payload,System.Text.Encoding.UTF8,true))
            {
                void Point(Vector2 point){w.Write(point.X);w.Write(point.Y);}
                w.Write(Seed);w.Write(SelectedSlot);w.Write(BotMatch);
                if(filtered||HasWatch||HasRallies||BotMix!=0)w.Write((byte)BotMix);
                if(HasWatch)w.Write(WatchBots);
                w.Write(Plan.Code);
                WriteText(w,BuildFingerprint);
                foreach(int slot in rosterSlots)w.Write(slot);
                w.Write(frames.Count);
                foreach(var f in frames)
                {
                    Point(f.Move);Point(f.BoltAim);w.Write(f.Attack);w.Write(f.CastBolt);
                    w.Write(f.Recall);w.Write(f.Skill);w.Write(f.ExtraAim.HasValue);
                    if(f.ExtraAim.HasValue)Point(f.ExtraAim.Value);
                    MapMatchWire.WriteTarget(w,f.Target);MapMatchWire.WriteTarget(w,f.SkillTarget);w.Write(f.Pressed);
                }
                w.Write(actions.Count);
                foreach(var a in actions)
                {w.Write(a.Tick);w.Write((int)a.Kind);w.Write(a.Actor);w.Write(a.Arg);w.Write(a.Value);Point(a.Point);}
                w.Write(checkpoints.Count);
                for(uint tick=CheckpointInterval;tick<=frames.Count;tick+=CheckpointInterval)
                {w.Write(tick);WriteText(w,checkpoints[tick]);}
                WriteText(w,FinalDigest!);
                w.Write(markers.Count);
                foreach(var marker in markers){w.Write(marker.Tick);w.Write((byte)marker.Events);}
            }
            byte[] data=payload.ToArray();
            if(data.Length>MaxFileBytes-40)throw new InvalidDataException("Replay exceeds file budget.");
            using var sha=SHA256.Create();
            using var output=new BinaryWriter(target,System.Text.Encoding.UTF8,true);
            output.Write(filtered?(HasWatch?FilterWatchMagic:FilterMagic):HasWatch?WatchMagic:HasRallies?RallyMagic:BotMix==0?FileMagic:PolicyMagic);
            output.Write(data.Length);output.Write(data);output.Write(sha.ComputeHash(data));
        }
        private static void WriteText(BinaryWriter w,string text)
        {
            var bytes=System.Text.Encoding.UTF8.GetBytes(text);
            if(bytes.Length<1||bytes.Length>128)throw new InvalidDataException("Invalid replay text length.");
            w.Write(bytes.Length);w.Write(bytes);
        }
        private static byte[] ReadExact(BinaryReader r,int length)
        {
            byte[] data=r.ReadBytes(length);
            if(data.Length!=length)throw new EndOfStreamException();
            return data;
        }
        private static string ReadText(BinaryReader r)
        {
            int length=r.ReadInt32();
            if(length<1||length>128)throw new InvalidDataException("Invalid replay text length.");
            return new System.Text.UTF8Encoding(false,true).GetString(ReadExact(r,length));
        }
        private static string ReadDigest(BinaryReader r)
        {
            string digest=ReadText(r);
            if(digest.Length!=64)throw new InvalidDataException("Invalid replay digest.");
            foreach(char c in digest)
                if(!(c>='0'&&c<='9')&&!(c>='A'&&c<='F'))throw new InvalidDataException("Invalid replay digest.");
            return digest;
        }
        private static bool ReadFlag(BinaryReader r)
        {
            byte flag=r.ReadByte();
            if(flag>1)throw new InvalidDataException("Invalid replay flag.");
            return flag!=0;
        }
        internal static ReplayTape Load(Stream source)
        {
            if(!source.CanSeek||source.Length-source.Position<40||source.Length-source.Position>MaxFileBytes)
                throw new InvalidDataException("Invalid replay file length.");
            using var input=new BinaryReader(source,System.Text.Encoding.UTF8,true);
            uint magic = input.ReadUInt32();
            bool filtered=magic==FilterMagic||magic==FilterWatchMagic;
            if(filtered)magic=magic==FilterWatchMagic?WatchMagic:RallyMagic;
            if(magic!=FileMagic&&magic!=PolicyMagic&&magic!=RallyMagic&&magic!=WatchMagic)throw new InvalidDataException("Unsupported replay format.");
            int size=input.ReadInt32();
            if(size<1||size>MaxFileBytes-40||source.Length-source.Position!=size+32)
                throw new InvalidDataException("Invalid replay payload length.");
            byte[] data=ReadExact(input,size),hash=ReadExact(input,32);
            using var sha=SHA256.Create();
            byte[] expected=sha.ComputeHash(data);
            for(int i=0;i<32;i++)if(expected[i]!=hash[i])throw new InvalidDataException("Replay checksum mismatch.");
            using var payload=new MemoryStream(data,false);
            using var r=new BinaryReader(payload);
            Vector2 Point()=>new Vector2(r.ReadSingle(),r.ReadSingle());
            int seed=r.ReadInt32(),selected=r.ReadInt32();
            bool bot=ReadFlag(r);
            int mix = magic == FileMagic ? 0 : r.ReadByte();
            bool watchBots=magic==WatchMagic&&ReadFlag(r);
            if (magic == PolicyMagic && mix == 0 || mix > OfflineSkirmish.MaxBotPreset)
                throw new InvalidDataException("Invalid bot policy mix.");
            if(!BattlePlan.Decode(r.ReadInt32(),out var plan))throw new InvalidDataException("Invalid match plan.");
            string fingerprint=ReadText(r);
            var slots=new int[10];for(int i=0;i<slots.Length;i++)slots[i]=r.ReadInt32();
            var tape=new ReplayTape(seed,selected,slots,fingerprint,bot,plan,mix);
            tape.HasWatch=magic==WatchMagic;tape.WatchBots=watchBots;
            int count=r.ReadInt32();
            if(count<1||count>MaxFrames)throw new InvalidDataException("Invalid replay frame count.");
            for(uint tick=0;tick<count;tick++)
            {
                var move=Point();var aim=Point();
                bool attack=ReadFlag(r),cast=ReadFlag(r),recall=ReadFlag(r);int skill=r.ReadInt32();
                Vector2? extra=ReadFlag(r)?Point():(Vector2?)null;
                var frame=new ReplayFrame(move,attack,cast,aim,skill,extra,recall,MapMatchWire.ReadTarget(r),MapMatchWire.ReadTarget(r),ReadFlag(r));
                if(!frame.Valid||!filtered&&frame.Target.Mode>AttackMode.Structure||frame.SkillTarget.Mode>AttackMode.Structure)throw new InvalidDataException("Invalid replay input.");
                tape.frames.Add(frame);
            }
            int actionCount=r.ReadInt32();uint previous=0;
            if(actionCount<0||actionCount>MaxActions||(bot&&actionCount!=0))throw new InvalidDataException("Invalid replay action count.");
            for(int i=0;i<actionCount;i++)
            {
                uint tick=r.ReadUInt32();var kind=(ReplayActionKind)r.ReadInt32();
                int actor=r.ReadInt32(),arg=r.ReadInt32(),value=r.ReadInt32();var point=Point();
                if(tick>=count||(i>0&&tick<previous)||actor<0||actor>=10||
                    !Enum.IsDefined(typeof(ReplayActionKind),kind)||!ReplayFrame.Finite(point)||
                    kind==ReplayActionKind.Watch&&(magic!=WatchMagic||arg< -1||arg>1||(uint)value>1||point!=Vector2.Zero)||
                    kind==ReplayActionKind.Rally&&(magic!=RallyMagic&&magic!=WatchMagic||arg<1||arg>(int)RallyAction.Siege||value<0))
                    throw new InvalidDataException("Invalid replay action.");
                tape.actions.Add(new ReplayAction(tick,kind,actor,arg,value,point));previous=tick;
            }
            int checkpointCount=r.ReadInt32();
            if(checkpointCount!=count/CheckpointInterval)throw new InvalidDataException("Invalid replay checkpoints.");
            for(int i=1;i<=checkpointCount;i++)
            {
                uint tick=r.ReadUInt32();
                if(tick!=i*CheckpointInterval)throw new InvalidDataException("Invalid replay checkpoint tick.");
                tape.checkpoints.Add(tick,ReadDigest(r));
            }
            tape.FinalDigest=ReadDigest(r);
            int markerCount=r.ReadInt32(),lastTick=0;
            if(markerCount<0||markerCount>count)throw new InvalidDataException("Invalid replay marker count.");
            for(int i=0;i<markerCount;i++)
            {
                int tick=r.ReadInt32();
                var events=(ReplayEvent)r.ReadByte();
                if(tick<=lastTick||tick>count||events==ReplayEvent.None||(events&~ReplayEvent.All)!=0||
                    ((events&ReplayEvent.Siege)!=0&&tick!=count))
                    throw new InvalidDataException("Invalid replay marker.");
                tape.markers.Add(new ReplayMarker(tick,events));
                lastTick=tick;
            }
            if(payload.Position!=payload.Length)throw new InvalidDataException("Trailing replay data.");
            return tape;
        }
        internal void AfterTick(OfflineSkirmish match)
        {
            if(Invalid)return;
            if(match.TickIndex!=frames.Count){Invalid=true;return;}
            var state=new ReplayMilestones(match);
            var events=state.Changes(previousState);
            if(events!=ReplayEvent.None)markers.Add(new ReplayMarker(frames.Count,events));
            previousState=state;
            if(match.TickIndex%CheckpointInterval==0)
                checkpoints[match.TickIndex]=match.ReplayDigest();
            if(match.Ended)FinalDigest=match.ReplayDigest();
        }
    }

    internal readonly struct ReplayFrame
    {
        internal readonly Vector2 Move,BoltAim;
        internal readonly Vector2? ExtraAim;
        internal readonly bool Attack,CastBolt,Recall,Pressed;
        internal readonly CombatTarget Target,SkillTarget;
        internal readonly int Skill;
        internal ReplayFrame(Vector2 move,bool attack,bool castBolt,Vector2 boltAim,int skill,Vector2? extraAim,bool recall,CombatTarget target=default,CombatTarget skillTarget=default,bool pressed=false)
        {Move=move;Attack=attack;CastBolt=castBolt;BoltAim=boltAim;Skill=skill;ExtraAim=extraAim;Recall=recall;Target=target;SkillTarget=skillTarget;Pressed=pressed;}
        internal static bool Finite(Vector2 v)=>!float.IsNaN(v.X)&&!float.IsNaN(v.Y)&&
            !float.IsInfinity(v.X)&&!float.IsInfinity(v.Y);
        internal bool Valid=>Target.Valid&&SkillTarget.Valid&&Finite(Move)&&Finite(BoltAim)&&(!ExtraAim.HasValue||Finite(ExtraAim.Value))&&Skill>=0&&Skill<=3;
        internal void Apply(OfflineSkirmish match)=>match.Advance(Move,Attack,CastBolt,BoltAim,Skill,ExtraAim,Recall,Target,SkillTarget,Pressed);
    }

    internal enum ReplayActionKind { Buy,Upgrade,Blessing,Signal,Retribution,Spell,Regenerate,Cloak,Rally,Watch }
    internal readonly struct ReplayAction
    {
        internal readonly uint Tick;
        internal readonly ReplayActionKind Kind;
        internal readonly int Actor,Arg,Value;
        internal readonly Vector2 Point;
        internal ReplayAction(uint tick,ReplayActionKind kind,int actor,int arg=0,int value=0,Vector2 point=default)
        {Tick=tick;Kind=kind;Actor=actor;Arg=arg;Value=value;Point=point;}
        internal bool Apply(OfflineSkirmish match)=>Kind switch
        {
            ReplayActionKind.Buy=>match.TryBuyItem(Actor,Arg),
            ReplayActionKind.Upgrade=>match.ChooseUpgrade(Actor,Arg,(SkillUpgradeState.Choice)Value),
            ReplayActionKind.Blessing=>match.ChooseBlessingRoute(Arg),
            ReplayActionKind.Signal=>match.TrySendTacticalSignal(Actor,(TacticalSignalKind)Arg,Point),
            ReplayActionKind.Retribution=>Arg>=0&&Arg<=(int)AttackMode.Structure&&
                match.TryBattleSpell(Actor,new CombatTarget((AttackMode)Arg,Value)),
            ReplayActionKind.Spell=>match.TryBattleSpell(Actor),
            ReplayActionKind.Regenerate=>match.TryRegenerate(Actor),
            ReplayActionKind.Cloak=>match.TryGroupVeil(Actor),
            ReplayActionKind.Rally=>match.ApplyRally(Actor,(RallyAction)Arg,Point,Value,false),
            ReplayActionKind.Watch=>match.ApplyWatchInput(Actor,Arg,Value==1),
            _=>false
        };
    }

    internal sealed class ReplayPlayer
    {
        private readonly ReplayTape tape;
        private readonly OfflineSkirmish match;
        private int frame,action,marker;
        private ReplayMilestones previousState;
        internal const int SeekTicksPerFrame=60;
        // The journal needs the verified ticks skipped by a seek too. It is
        // read-only and never becomes part of the recording or digest.
        internal event Action? VerifiedTick;
        private bool detached;
        internal bool TakeControl(int index)
        {
            if(detached || Diverged || Complete || tape.BotMatch || Seeking.HasValue ||
               !match.ReplayHeroAlive || index<0 || index>=tape.MarkerCount)return false;
            var target=tape.MarkerAt(index);
            if(!target.Has(ReplayEvent.Death) || frame!=target.PreviewFrame ||
               Preview?.Tick!=target.Tick || match.TickIndex!=(uint)frame)return false;
            detached=true;
            VerifiedTick=null;
            return true;
        }
        // The analytical ledger may nominate a control/rotation/shop clip
        // without a death marker, or the first alive frame after respawn.
        // Validate the synthetic stop independently of the IMGUI selection.
        private int episodeAnchor=-1,episodeEnd=-1,episodeMarker=-1;
        internal bool SeekEpisode(int anchor,int end,int deathMarker)
        {
            if(tape.BotMatch || end<=anchor || end>tape.FrameCount || anchor<Math.Max(0,end-5*MatchMotion.TickRate)
                || deathMarker< -1 || deathMarker>=tape.MarkerCount)return false;
            if(deathMarker>=0)
            {
                var m=tape.MarkerAt(deathMarker);
                if(!m.Has(ReplayEvent.Death) || m.Tick!=end)return false;
            }
            if(!SeekLoopStart(anchor))return false;
            episodeAnchor=anchor;
            episodeEnd=end;
            episodeMarker=deathMarker;
            return true;
        }

        internal bool TakeEpisode(int anchor,int end,int deathMarker)
        {
            if(detached || Diverged || Complete || tape.BotMatch || Seeking.HasValue ||
               !match.ReplayHeroAlive || episodeAnchor<0 || episodeAnchor!=anchor || episodeEnd!=end ||
               episodeMarker!=deathMarker || frame!=anchor || match.TickIndex!=(uint)anchor)return false;
            detached=true;
            VerifiedTick=null;
            return true;
        }

        // An arbitrary loop must be replayed from the beginning with exactly
        // the same checks as a marker. A synthetic stop never enters the tape.
        internal bool SeekLoopStart(int start)
        {
            if(detached || frame!=0 || Diverged || Complete || Seeking.HasValue ||
               start<0 || start>=tape.FrameCount)return false;
            Preview=null;
            episodeAnchor=-1;
            if(start>0)Seeking=new ReplayMarker(start+5*MatchMotion.TickRate,ReplayEvent.None);
            return true;
        }
        internal ReplayMarker? Seeking {get;private set;}
        internal ReplayMarker? Preview {get;private set;}
        internal int MarkerCount=>tape.MarkerCount;
        internal ReplayMarker MarkerAt(int index)=>tape.MarkerAt(index);
        internal ReplayMarker? Upcoming=>marker<tape.MarkerCount?tape.MarkerAt(marker):null;
        internal ReplayMarker? NextStop
        {
            get
            {
                if(detached||Complete||Diverged)return null;
                for(int i=marker;i<tape.MarkerCount;i++)
                    if(tape.MarkerAt(i).PreviewFrame>frame)return tape.MarkerAt(i);
                return null;
            }
        }
        internal bool BeginSeek()
        {
            if(Seeking.HasValue||NextStop is not {} target)return false;
            Preview=null;
            Seeking=target;
            return true;
        }
        // A selected result card always opens a fresh playback. AdvanceSeek
        // replays authenticated actions in the same bounded chunks as Next.
        internal bool SeekHighlight(int index)
        {
            if(detached || frame!=0 || Complete || Diverged || Seeking.HasValue || index<0 || index>=tape.MarkerCount)return false;
            var target=tape.MarkerAt(index);
            if(target.PreviewFrame==0)Preview=target;
            else Seeking=target;
            return true;
        }
        internal void CancelSeek()
        {
            if(Seeking.HasValue && frame!=episodeAnchor)episodeAnchor=-1;
            Seeking=null;
        }
        // Consume a bounded amount of work per rendered frame. Step remains
        // the sole reader of inputs, external actions and replay checkpoints.
        internal void AdvanceSeek()
        {
            if(Seeking is not {} target)return;
            int limit=Math.Min(target.PreviewFrame,frame+SeekTicksPerFrame);
            while(frame<limit&&Step()){}
            if(!Diverged&&frame==target.PreviewFrame&&target.Events!=ReplayEvent.None)Preview=target;
            if(frame>=target.PreviewFrame||Diverged||Complete)CancelSeek();
        }
        internal bool Diverged { get; private set; }
        internal int LastVerifiedCheckpoint { get; private set; }
        internal int FirstMismatch { get; private set; } = -1;
        internal void RejectHandoff()
        {
            if(FirstMismatch<0)FirstMismatch=frame;
            Diverged=true;
        }
        internal bool Complete { get; private set; }
        internal int Frame=>frame;
        internal int FrameCount=>tape.FrameCount;
        internal ReplayPlayer(ReplayTape tape,OfflineSkirmish match)
        {
            if(!tape.Complete||match.TickIndex!=0||match.BotScrimmage!=tape.BotMatch||match.BotMix!=tape.BotMix||match.IsRecordingReplay)
                throw new ArgumentException("Replay requires a completed tape and fresh compatible simulation.");
            if(tape.HasWatch!=(match.Watch!=null)||tape.HasWatch&&match.Watch!.Bots!=tape.WatchBots)
                throw new ArgumentException("Incompatible local watch profile.");
            if(tape.NeedsRallyProtocol&&!match.ConfigureLocalRallies(OfflineSkirmish.LocalRallyProtocol,OfflineSkirmish.RallyTapeVersion))
                throw new ArgumentException("Incompatible local rally profile.");
            this.tape=tape;this.match=match;
            previousState=new ReplayMilestones(match);
        }

        // Playback injects only recorded commands, preserves their accepted
        // ordering and stops rather than silently diverging.
        internal bool Step()
        {
            bool advanced=StepChecked();
            if(Diverged&&FirstMismatch<0)FirstMismatch=frame;
            if(Diverged&&tape.HasWatch)match.DisableWatch();
            return advanced;
        }
        private bool StepChecked()
        {
            if(detached||Diverged||Complete)return false;
            if(match.Ended||frame>=tape.FrameCount||match.TickIndex!=(uint)frame)
            {Diverged=true;return false;}
            while(action<tape.ActionCount&&tape.ActionAt(action).Tick==(uint)frame)
            {
                if(!tape.ActionAt(action++).Apply(match)){Diverged=true;return false;}
            }
            if(action<tape.ActionCount&&tape.ActionAt(action).Tick<(uint)frame)
            {Diverged=true;return false;}
            tape.FrameAt(frame++).Apply(match);
            if(Preview is {} focus&&focus.Tick<=frame)Preview=null;
            if(match.TickIndex!=(uint)frame){Diverged=true;return false;}
            var state=new ReplayMilestones(match);
            var expectedEvents=ReplayEvent.None;
            if(marker<tape.MarkerCount&&tape.MarkerAt(marker).Tick==frame)
                expectedEvents=tape.MarkerAt(marker++).Events;
            if(state.Changes(previousState)!=expectedEvents){Diverged=true;return false;}
            previousState=state;
            if(tape.TryCheckpoint(match.TickIndex,out var expected))
            {
                if(match.ReplayDigest()!=expected){Diverged=true;return false;}
                LastVerifiedCheckpoint=frame;
            }
            if(match.Ended||frame==tape.FrameCount)
            {
                Complete=match.Ended&&frame==tape.FrameCount&&action==tape.ActionCount&&
                    marker==tape.MarkerCount&&match.ReplayDigest()==tape.FinalDigest;
                Diverged=!Complete;
            }
            if(!Diverged)VerifiedTick?.Invoke();
            return !Diverged;
        }
    }

    public sealed partial class LaneCombat
    {
        public sealed partial class Creep
        {
            // Birth tick identifies one authored wave, not a time bucket.
            internal uint ReviewWave { get; set; }
        }
    }

    public sealed partial class OfflineSkirmish
    {
        // Emitted only for an explicitly attached local director. The raw
        // combat ledger may contain invisible attackers. Filter both ends
        // before passing identity, impact point or amount across this boundary.
        internal enum ReviewAction { Hit, Kill, Shield, Break, Control }
        internal event Action<int,int,Vector2,ReviewAction,float,bool>? ReviewContact;
        internal event Action<uint,int>? ReviewLostCreep;

        internal void ObserveReviewHit(int actor,int victim,float damage,bool fatal,float absorbed)
        {
            if(ReviewContact==null || !CanSeeHero(LocalTeam,actor) || !CanSeeHero(LocalTeam,victim))return;
            var point=motion.HeroAt(victim).Position;
            ReviewContact(actor,victim,point,fatal?ReviewAction.Kill:ReviewAction.Hit,damage,false);
            int defender=auditShieldOwner?[victim]??-1;
            if(absorbed<=0 || defender<0 || defender==victim || !CanSeeHero(LocalTeam,defender))return;
            ReviewContact(defender,victim,point,ReviewAction.Shield,absorbed,
                hp[victim]-(damage-absorbed)<=MaxHealth(victim)*.35f);
        }

        internal void ObserveReviewInterrupt(int actor,int target)
        {
            if(ReviewContact==null || !CanSeeHero(LocalTeam,actor) || !CanSeeHero(LocalTeam,target))return;
            ReviewContact(actor,target,motion.HeroAt(target).Position,ReviewAction.Break,0,false);
        }

        // A control contributes only when it extends the combined interval.
        // The presentation cue can be culled and must never count a second time.
        private uint ReviewControlUntil(int target)
        {
            if(ReviewContact==null)return 0;
            uint end=Math.Max(TickIndex,blockActionUntil[target]);
            if(target>=rosterKits.Length)return end;
            var state=rosterKits[target];
            end=Math.Max(end,state.Rooted);
            return KitTaunter(target,TickIndex)>=0?Math.Max(end,state.Taunted):end;
        }

        private void ObserveReviewControl(int actor,int target,uint before)
        {
            if(ReviewContact==null || actor<0 || hp[actor]<=0f || hp[target]<=0f ||
               ReviewControlUntil(target)<=before || !CanSeeHero(LocalTeam,actor) ||
               !CanSeeHero(LocalTeam,target))return;
            var caster=motion.HeroAt(actor);
            if(caster.Spec.Team!=LocalTeam && !CanSeePoint(LocalTeam,caster.Position))return;
            ReviewContact(actor,target,motion.HeroAt(target).Position,ReviewAction.Control,
                (ReviewControlUntil(target)-Math.Max(TickIndex,before))/(float)MatchMotion.TickRate,false);
        }

        // Called only inside the witnessed creep-death branch. The XP
        // radius comes directly from the active economy. Roamers and
        // junglers have no assigned wave and should not receive this tip.
        internal void ObserveMissedCreep(LaneCombat.Creep creep,int waveSize)
        {
            if(ReviewLostCreep==null || Economy==null || !Economy.MapRolesEnabled ||
               creep.Team==LocalTeam || creep.IsSummon || creep.IsLord || creep.LastHitHero==humanIndex ||
               hp[humanIndex]<=0 || PositionRole(humanIndex) is not ArenaRole role ||
               role==ArenaRole.Roam || role==ArenaRole.Jungle || ArenaRoles.Route(role)!=creep.Route)return;
            var position=motion.HeroAt(humanIndex).Position;
            if(Vector2.DistanceSquared(position,creep.Position)<=Economy.XpShareRadius*Economy.XpShareRadius)return;
            ReviewLostCreep(creep.ReviewWave,waveSize);
        }

        private ReplayTape? replayRecording;
        internal bool ReplayHeroAlive=>hp[humanIndex]>0f;
        internal bool IsRecordingReplay=>replayRecording!=null;
        internal void EnableReplayRecording(ReplayTape tape)
        {
            if(authorityInputs!=null||Training!=null||Expedition!=null||teamTrial!=TeamTrial.None||
                chasing.Length!=0||TickIndex!=0||tape.FrameCount!=0||tape.Invalid||tape.Complete||
                tape.BotMatch!=BotScrimmage||tape.BotMix!=BotMix||replayRecording!=null)
                throw new InvalidOperationException("Set up replay recording before the first tick.");
            tape.Begin(this);
            replayRecording=tape;
        }
        private void RecordLocalReplayAction(ReplayActionKind kind,int actor,int arg=0,int value=0,Vector2 point=default)
        {
            if(replayRecording==null||BotScrimmage||actor!=humanIndex)return;
            replayRecording.RecordAction(TickIndex,new ReplayAction(TickIndex,kind,actor,arg,value,point));
        }

        // Deterministic gameplay checkpoint. Not an exhaustive serialization
        // of every private timer, but verifies the observable authoritative
        // state, economy, targets and objectives, including neutral lifecycle.
        internal string ReplayDigest()
        {
            using var stream=new MemoryStream();
            using var w=new BinaryWriter(stream);
            void Point(Vector2 p){w.Write(p.X);w.Write(p.Y);}
            void Monster(NeutralObjectives.Monster m)
            {
                Point(m.Position);w.Write(m.Health);w.Write(m.Facing);w.Write((int)m.Phase);w.Write(m.RespawnAt);w.Write(m.ImpactAt);
            }
            w.Write(TickIndex);w.Write(Ended);w.Write(CoreDestroyed);w.Write(combatOrderSalt);w.Write(invertInitiative);w.Write(AlternateMapCombat);w.Write(AlternateMapCreepOrder);w.Write(WinningTeam??-1);w.Write(Score(0));w.Write(Score(1));
            w.Write(PlayerCount);
            for(int i=0;i<PlayerCount;i++)
            {
                var p=PlayerAt(i);var h=p.Hero;
                WritePlanState(w,i);
                w.Write(h.Spec.Id);w.Write(h.Spec.Team);Point(h.Position);w.Write(h.Facing);
                w.Write(p.Health);w.Write(p.Shield);w.Write(p.RespawnAt);
                if(Neutrals!=null){w.Write(Neutrals.PurpleUntil(i));w.Write(Neutrals.OrangeUntil(i));w.Write(Neutrals.OrangeSlowUntil(i));w.Write(Neutrals.TurtleBuffUntil(i));w.Write(Neutrals.TurtleQuietSince(i));w.Write(Neutrals.RetributionReadyAt(i));}w.Write(p.LastShot);w.Write(p.ShotTarget);
                var stats=ResultRow(i);w.Write(stats.Kills);w.Write(stats.Deaths);w.Write(stats.Assists);w.Write(stats.Damage);
                var recallState=RecallStatus(i);w.Write(recallState.End);w.Write(recallState.Ready);w.Write(recallState.Duration);
                w.Write((int)HeroVisibility(0,i));w.Write((int)HeroVisibility(1,i));
                for(int slot=1;slot<=3;slot++)w.Write(HeroSkillCue(i,slot));
                w.Write(blockHeldAttack[i]);w.Write(cooldown[i]);w.Write(blockActionUntil[i]);
                if(rosterKits.Length>i)
                {
                    var state=rosterKits[i];
                    foreach(uint ready in state.Ready)w.Write(ready);
                    w.Write(state.PassiveReady);w.Write(state.CastingUntil);w.Write(state.Landed);
                }
                if(invisibleThrough.Length>i)
                {
                    w.Write(invisibleThrough[i]);w.Write(forcedRevealThrough[i]);
                    w.Write(transitionThrough[i]);w.Write(revealedThrough[i]);
                }
                WriteProgressionState(w,i);
                if(Economy!=null)
                {
                    w.Write(Economy.Gold(i));w.Write(Economy.TotalGold(i));w.Write(Economy.JungleStacks(i));w.Write(Economy.Xp(i));w.Write(Economy.Level(i));
                    for(int slot=0;slot<Economy.SlotCount;slot++)w.Write(Economy.EquipmentAt(i,slot));
                }
            }
            w.Write(roamDamageReady!=null);
            if(roamDamageReady!=null)
                for(int source=0;source<PlayerCount;source++)for(int target=0;target<PlayerCount;target++)
                {w.Write(roamDamageReady[source,target]);w.Write(roamRevealReady![source,target]);w.Write(roamSawBefore![source,target]);}
            if(Lanes!=null)
            {
                w.Write(Lanes.Objectives.BuildingCount);
                for(int i=0;i<Lanes.Objectives.BuildingCount;i++)
                {
                    var b=Lanes.Objectives.BuildingAt(i);w.Write(b.Team);w.Write(b.Health);w.Write(Lanes.Objectives.ShieldAt(i,TickIndex));w.Write(Lanes.Objectives.GuardFraction(i,TickIndex));w.Write(Lanes.Objectives.BaseWardPending(i));w.Write(Lanes.Objectives.BaseWardPulseTick(i));w.Write(Lanes.DefenseHeroTarget(i));w.Write(Lanes.DefenseCreepTarget(i));
                    Lanes.WriteDefenseState(w,i);
                }
                w.Write(Lanes.Creeps.Count);
                foreach(var c in Lanes.Creeps){w.Write(c.Id);w.Write(c.Team);w.Write((int)c.Kind);Point(c.Position);w.Write(c.Health);w.Write(c.MaxHealth);w.Write(c.BodyRadius);w.Write(c.MoveSpeed);w.Write(c.Route);w.Write(c.NextAttack);w.Write(c.StunnedUntil);w.Write(c.AttackTick);w.Write(c.LordEvolved);w.Write(c.LordChargeUsed);w.Write(c.LordChargeTick);Point(c.AttackPoint);w.Write(c.AttackHero);w.Write(c.SummonOwner);w.Write(c.SummonExpiresAt);w.Write(c.SummonSight);}
            }
            if(Guardian!=null)
            {
                w.Write(Guardian.Health);w.Write(Guardian.MaxHealth);w.Write(Guardian.Facing);w.Write((int)Guardian.Phase);
                w.Write(Guardian.PhaseStart);w.Write(Guardian.PhaseEnd);w.Write(Guardian.NextSpawn);w.Write(Guardian.LastWinningTeam);
                for(int team=0;team<2;team++){var reward=Guardian.Reward(team);w.Write(reward.Route);w.Write(reward.Remaining);w.Write(reward.Deadline);}
            }
            if(Neutrals!=null)
            {
                w.Write(Neutrals.Monsters.Count);foreach(var m in Neutrals.Monsters)Monster(m);
                w.Write(Neutrals.Spirit!=null);if(Neutrals.Spirit is {} spirit)Monster(spirit);
                w.Write(Neutrals.CampKills);w.Write(Neutrals.TurtleNextSpawn);w.Write(Neutrals.LordForecastAt);w.Write(Neutrals.TurtleFinished);w.Write(Neutrals.SpiritKills(0));w.Write(Neutrals.SpiritKills(1));
            }
            w.Write(KitProjectileCount);
            for(int i=0;i<KitProjectileCount;i++){var p=KitProjectileAt(i);Point(p.Position);Point(p.Direction);w.Write(p.Life);}
            w.Write(KitFieldCount);
            for(int i=0;i<KitFieldCount;i++){var f=KitFieldAt(i);var z=kitZones[i];Point(f.Center);w.Write(f.Radius);w.Write(f.StartsAt);w.Write(f.EndsBefore);w.Write(z.Owner);w.Write(z.TrapExpiresAt);w.Write(z.TrapTriggered);w.Write(z.AlreadyControlled);}
            w.Write(MapBarrierCount);
            for(int i=0;i<MapBarrierCount;i++){var b=MapBarrierAt(i);Point(b.Position);w.Write(b.Radius);w.Write(b.ExpiresAt);}
            for(int team=0;team<2;team++)
            {
                var signals=TacticalSignals(team);w.Write(signals.Count);
                foreach(var signal in signals){w.Write(signal.Sender);w.Write((int)signal.Kind);Point(signal.Point);w.Write(signal.Tick);}
            }
            WriteTeamPlan(w);
            w.Write(boltCooldown);w.Write(chainCooldown);w.Write(fieldCooldown);
            foreach(double ready in granitCooldowns)w.Write(ready);
            WriteFieldState(w);
            WriteJungleState(w);
            Watch?.Write(w);
            w.Flush();stream.Position=0;
            using var sha=SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
        }
    }
}
