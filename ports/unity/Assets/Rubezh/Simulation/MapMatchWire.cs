#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

namespace Rubezh.Simulation
{
    // Deliberately separate wire DTOs: never serialize OfflineSkirmish, replay,
    // bot memory, collision state, raw source/target references or world seed.
    public enum MapCommandAction : byte { None, Buy, Upgrade, Blessing, Signal, BattleSpell, Regenerate, Cloak, Rally }
    public readonly struct MapInputCommand
    {
        public readonly uint Sequence, ObservedTick;
        public readonly Vector2 Move,Aim,Point;
        public readonly bool Attack,Recall,HasAim,Pressed;
        public readonly byte Skill;
        public readonly CombatTarget Target,SkillTarget;
        public readonly MapCommandAction Action;
        public readonly int Arg,Value;
        public MapInputCommand(uint sequence,uint observedTick,Vector2 move,bool attack=false,byte skill=0,Vector2? aim=null,
            bool recall=false,MapCommandAction action=MapCommandAction.None,int arg=0,int value=0,Vector2 point=default,CombatTarget target=default,CombatTarget skillTarget=default,bool pressed=false)
        {Sequence=sequence;ObservedTick=observedTick;Move=move;Attack=attack;Skill=skill;Aim=aim??Vector2.Zero;HasAim=aim.HasValue;
            Recall=recall;Action=action;Arg=arg;Value=value;Point=point;Target=target;SkillTarget=skillTarget;Pressed=pressed;}
        internal bool Valid=>Sequence>0&&Skill<=3&&Action<=MapCommandAction.Rally&&
            (!Pressed||Attack)&&Target.Valid&&SkillTarget.Valid&&SkillTarget.Mode<=AttackMode.Structure&&
            (!SkillTarget.Active||Skill!=0||Action==MapCommandAction.BattleSpell)&&
            ReplayFrame.Finite(Move)&&ReplayFrame.Finite(Aim)&&ReplayFrame.Finite(Point)&&
            Move.LengthSquared()<=1.0001f&&Aim.LengthSquared()<=1.0001f&&
            (!HasAim?Aim==Vector2.Zero:true)&&
            (Action switch {
                MapCommandAction.None=>Arg==0&&Value==0&&Point==Vector2.Zero,
                // SkillTarget may request a specific jungle spell recipient.
                // The server checks the equipped spell, vision and range.
                MapCommandAction.BattleSpell or MapCommandAction.Regenerate or MapCommandAction.Cloak=>
                    Arg==0&&Value==0&&Point==Vector2.Zero&&Skill==0&&!HasAim&&!Recall,
                MapCommandAction.Buy=>Arg>0&&Value==0&&Point==Vector2.Zero,
                MapCommandAction.Upgrade=>Arg>0&&Value is 1 or 2&&Point==Vector2.Zero,
                MapCommandAction.Blessing=>Arg>=0&&Arg<3&&Value==0&&Point==Vector2.Zero,
                MapCommandAction.Signal=>Arg>=1&&Arg<=3&&Value==0,
                // The siege vote is a local experiment. Network replies only
                // acknowledge one specific proposal and never carry a new point.
                MapCommandAction.Rally=>Skill==0&&!HasAim&&!Recall&&
                    (Arg>=(int)RallyAction.Defend&&Arg<=(int)RallyAction.Wave&&Value==0||
                     Arg>=(int)RallyAction.Join&&Arg<=(int)RallyAction.Cancel&&Value>0&&Point==Vector2.Zero),
                _=>false});
    }

    public enum MapHeroKind : byte { Unknown,Granit,Strizh,Ratibor,Tikhon,Lada,Iskra,Gorn,Omela,Mgla,Veya,Klin,Asteria }
    public enum MapEntityKind : byte { Hero=1,Minion,Building,Camp,Turtle,Lord,Barrier,Projectile,Zone }
    public readonly struct MapEntityView
    {
        public readonly MapEntityKind Kind;
        public readonly int Id,Team,Variant,Flags;
        public readonly Vector2 Position;
        public readonly float Facing,Health,MaxHealth,Radius,Shield;
        public readonly uint AttackAt;
        public MapEntityView(MapEntityKind kind,int id,int team,int variant,int flags,Vector2 position,float facing,
            float health,float maxHealth,float radius=0,float shield=0,uint attackAt=0)
        {Kind=kind;Id=id;Team=team;Variant=variant;Flags=flags;Position=position;Facing=facing;Health=health;MaxHealth=maxHealth;Radius=radius;Shield=shield;AttackAt=attackAt;}
        internal bool Valid=>Kind>=MapEntityKind.Hero&&Kind<=MapEntityKind.Zone&&Id>=0&&Team>=-1&&Team<=1&&
            ReplayFrame.Finite(Position)&&Finite(Facing)&&Finite(Health)&&Finite(MaxHealth)&&Finite(Radius)&&Finite(Shield)&&Radius>=0&&Shield>=0;
        private static bool Finite(float v)=>!float.IsNaN(v)&&!float.IsInfinity(v);
    }

    public readonly struct MapSkillEffect
    {
        public readonly uint Tick;
        public readonly byte Ordinal;
        public readonly OfflineSkirmish.SkillVisualCue Cue;
        public MapSkillEffect(uint tick,byte ordinal,OfflineSkirmish.SkillVisualCue cue){Tick=tick;Ordinal=ordinal;Cue=cue;}
    }
    public sealed class MapSnapshot
    {
        public readonly uint Tick,AcknowledgedSequence;
        public readonly int Team,Seat,BlueScore,RedScore,Winner,Gold,Level;
        public readonly bool Ended,CoreDestroyed,CanShop;
        public readonly int Role,AimMask,UpgradeLevel,UpgradeSlot,BlessingRoute,BlessingWaves;
        public readonly uint RespawnAt,RecallEnd,RecallReady,RecallDuration,UpgradeUntil,BlessingUntil;
        public readonly int BattleSpell;
        public readonly uint SpellReady,RegenReady,VeilReady;
        public readonly float[] SkillCooldowns;
        public readonly SkillPool Pool;
        public readonly float Reserve,Capacity;
        public readonly byte Funded;
        public bool CanFund(int button)=>button>=1&&button<=3&&(Funded&(1<<(button-1)))!=0;
        public readonly byte[] SkillUnlockLevels;
        public bool SkillUnlocked(int button) => button >= 1 && button <= 3 && Level >= SkillUnlockLevels[button-1];
        public readonly int VeilTicks,LastHitAlias,BuildingId;
        public readonly float AttackReach;
        public readonly int[] Items;
        public readonly MapEntityView[] Entities;
        public readonly TacticalSignal[] Signals;
        public readonly bool RallyProfile;
        public readonly uint RallyReadyAt;
        public readonly TeamRally? Rally;
        public readonly MapSkillEffect[] Effects;
        public readonly OfflineSkirmish.FinalPlayer[] FinalPlayers;
        internal MapSnapshot(uint tick,uint ack,int team,int seat,int blue,int red,int winner,bool ended,bool coreDestroyed,
            int gold,int level,uint respawn,float[] cooldowns,byte[] unlocks,int[] items,MapEntityView[] entities,TacticalSignal[] signals,
            MapSkillEffect[] effects,bool canShop,int role,int aimMask,uint recallEnd,uint recallReady,uint recallDuration,
            int battleSpell,uint spellReady,uint regenReady,uint veilReady,int upgradeLevel,int upgradeSlot,uint upgradeUntil,int blessingRoute,int blessingWaves,uint blessingUntil,
            OfflineSkirmish.FinalPlayer[] finalPlayers,int veilTicks=0,float attackReach=0,int lastHit=-1,int building=-1,
            SkillPool pool=SkillPool.None,float reserve=0,float capacity=0,byte funded=7,
            bool rallyProfile=false,uint rallyReadyAt=0,TeamRally? rally=null)
        {Tick=tick;AcknowledgedSequence=ack;Team=team;Seat=seat;BlueScore=blue;RedScore=red;Winner=winner;Ended=ended;
            CoreDestroyed=coreDestroyed;Gold=gold;Level=level;RespawnAt=respawn;SkillCooldowns=cooldowns;SkillUnlockLevels=unlocks;Items=items;Entities=entities;Signals=signals;Effects=effects;
            CanShop=canShop;Role=role;AimMask=aimMask;RecallEnd=recallEnd;RecallReady=recallReady;RecallDuration=recallDuration;
            BattleSpell=battleSpell;SpellReady=spellReady;RegenReady=regenReady;VeilReady=veilReady;
            UpgradeLevel=upgradeLevel;UpgradeSlot=upgradeSlot;UpgradeUntil=upgradeUntil;
            BlessingRoute=blessingRoute;BlessingWaves=blessingWaves;BlessingUntil=blessingUntil;FinalPlayers=finalPlayers;VeilTicks=veilTicks;AttackReach=attackReach;LastHitAlias=lastHit;BuildingId=building;
            Pool=pool;Reserve=reserve;Capacity=capacity;Funded=funded;
            RallyProfile=rallyProfile;RallyReadyAt=rallyReadyAt;Rally=rally;}
    }

    public static class MapMatchWire
    {
        public const int MaxFrameBytes=128*1024;
        public const byte RallyVersion=6, RallyReplayVersion=OfflineSkirmish.RallyTapeVersion;
        internal static bool SupportsRallies(byte protocol,byte replay)=>
            protocol==RallyVersion&&replay==RallyReplayVersion;
        private const byte Version=4,ClassFilterVersion=5,InputTag=1,SnapshotTag=2;
        public static MapHeroKind HeroKind(string? id)=>id switch
        {
            "granit"=>MapHeroKind.Granit,"strizh"=>MapHeroKind.Strizh,"ratibor"=>MapHeroKind.Ratibor,
            "tikhon"=>MapHeroKind.Tikhon,"lada"=>MapHeroKind.Lada,"iskra"=>MapHeroKind.Iskra,
            "gorn"=>MapHeroKind.Gorn,"omela"=>MapHeroKind.Omela,"mgla"=>MapHeroKind.Mgla,
            "veya"=>MapHeroKind.Veya,"klin"=>MapHeroKind.Klin,"asteria"=>MapHeroKind.Asteria,_=>MapHeroKind.Unknown
        };
        public static string HeroId(MapHeroKind kind)=>kind switch
        {
            MapHeroKind.Granit=>"granit",MapHeroKind.Strizh=>"strizh",MapHeroKind.Ratibor=>"ratibor",
            MapHeroKind.Tikhon=>"tikhon",MapHeroKind.Lada=>"lada",MapHeroKind.Iskra=>"iskra",
            MapHeroKind.Gorn=>"gorn",MapHeroKind.Omela=>"omela",MapHeroKind.Mgla=>"mgla",
            MapHeroKind.Veya=>"veya",MapHeroKind.Klin=>"klin",MapHeroKind.Asteria=>"asteria",_=>""
        };
        private const int MaxEntities=2048,MaxEffects=96,MaxSignals=8,MaxItems=16;
        private static void V(BinaryWriter w,Vector2 v){w.Write(v.X);w.Write(v.Y);}
        private static Vector2 V(BinaryReader r)=>new Vector2(r.ReadSingle(),r.ReadSingle());
        private static bool Bool(BinaryReader r)=>r.ReadByte() switch {0=>false,1=>true,_=>throw new InvalidDataException("Boolean")};
        private static void Header(BinaryReader r,byte tag,bool rallies)
        {if(r.ReadByte()!=(rallies?RallyVersion:Version)||r.ReadByte()!=tag)throw new InvalidDataException("Protocol version or message tag");}
        private static void End(BinaryReader r)
        {if(r.BaseStream.Position!=r.BaseStream.Length)throw new InvalidDataException("Trailing data");}
        private static BinaryReader Reader(byte[] bytes)
        {
            if(bytes==null||bytes.Length<2||bytes.Length>MaxFrameBytes)throw new InvalidDataException("Packet length");
            return new BinaryReader(new MemoryStream(bytes,false));
        }
        private static int Count(BinaryReader r,int max)
        {int count=r.ReadUInt16();if(count>max)throw new InvalidDataException("Collection limit");return count;}
        internal static void WriteTarget(BinaryWriter writer,CombatTarget target)
        {writer.Write((byte)target.Mode);writer.Write(target.Id);}
        internal static CombatTarget ReadTarget(BinaryReader reader)=>
            new CombatTarget((AttackMode)reader.ReadByte(),reader.ReadInt32());
        public static byte[] EncodeInput(MapInputCommand c)=>EncodeInput(c,false);
        public static byte[] EncodeInput(MapInputCommand c,bool rallies)
        {
            if(!c.Valid||c.Action==MapCommandAction.Rally&&!rallies)throw new ArgumentException("Invalid input or profile");
            using var stream=new MemoryStream();using var w=new BinaryWriter(stream);
            w.Write(c.Action==MapCommandAction.Rally?RallyVersion:c.Target.Mode>AttackMode.Structure?ClassFilterVersion:Version);
            w.Write(InputTag);w.Write(c.Sequence);w.Write(c.ObservedTick);V(w,c.Move);w.Write(c.Attack);w.Write(c.Skill);
            w.Write(c.HasAim);V(w,c.Aim);w.Write(c.Recall);w.Write((byte)c.Action);w.Write(c.Arg);w.Write(c.Value);V(w,c.Point);
            WriteTarget(w,c.Target);WriteTarget(w,c.SkillTarget);w.Write(c.Pressed);
            return stream.ToArray();
        }
        public static bool TryDecodeInput(byte[] bytes,out MapInputCommand c)=>TryDecodeInput(bytes,out c,false);
        public static bool TryDecodeInput(byte[] bytes,out MapInputCommand c,bool rallies)
        {
            c=default;
            try
            {
                using var r=Reader(bytes);
                byte version=r.ReadByte();
                if((version!=Version&&version!=ClassFilterVersion&&!(rallies&&version==RallyVersion))||
                    r.ReadByte()!=InputTag)return false;
                uint seq=r.ReadUInt32(),tick=r.ReadUInt32();var move=V(r);bool attack=Bool(r);byte skill=r.ReadByte();
                bool hasAim=Bool(r);var aim=V(r);bool recall=Bool(r);var action=(MapCommandAction)r.ReadByte();
                int arg=r.ReadInt32(),value=r.ReadInt32();var point=V(r);var target=ReadTarget(r);var skillTarget=ReadTarget(r);bool pressed=Bool(r);End(r);
                if(!hasAim&&aim!=Vector2.Zero||(version==RallyVersion)!=(action==MapCommandAction.Rally)||
                    version!=RallyVersion&&(version==ClassFilterVersion)!=(target.Mode>AttackMode.Structure))return false;
                c=new MapInputCommand(seq,tick,move,attack,skill,hasAim?aim:(Vector2?)null,recall,action,arg,value,point,target,skillTarget,pressed);
                return c.Valid;
            }
            catch(IOException){return false;}
            catch(InvalidDataException){return false;}
        }
        internal static byte[] EncodeSnapshot(MapSnapshot s)
        {
            if(s.Entities.Length>MaxEntities||s.Signals.Length>MaxSignals||s.Effects.Length>MaxEffects||s.Items.Length>MaxItems)
                throw new InvalidDataException("Snapshot limit");
            using var stream=new MemoryStream();using var w=new BinaryWriter(stream);
            w.Write(s.RallyProfile?RallyVersion:Version);w.Write(SnapshotTag);w.Write(s.Tick);w.Write(s.AcknowledgedSequence);w.Write(s.Team);w.Write(s.Seat);
            w.Write(s.BlueScore);w.Write(s.RedScore);w.Write(s.Winner);w.Write(s.Ended);w.Write(s.CoreDestroyed);w.Write(s.Gold);w.Write(s.Level);w.Write(s.RespawnAt);
            w.Write(s.CanShop);w.Write(s.Role);w.Write(s.AimMask);w.Write(s.RecallEnd);w.Write(s.RecallReady);w.Write(s.RecallDuration);
            w.Write(s.BattleSpell);w.Write(s.SpellReady);w.Write(s.RegenReady);w.Write(s.VeilReady);
            w.Write(s.UpgradeLevel);w.Write(s.UpgradeSlot);w.Write(s.UpgradeUntil);
            w.Write(s.BlessingRoute);w.Write(s.BlessingWaves);w.Write(s.BlessingUntil);
            w.Write(s.VeilTicks);w.Write(s.AttackReach);w.Write(s.LastHitAlias);w.Write(s.BuildingId);
            foreach(float cd in s.SkillCooldowns)w.Write(cd);
            w.Write(s.SkillUnlockLevels);
            w.Write((ushort)s.Items.Length);foreach(int i in s.Items)w.Write(i);
            w.Write((ushort)s.Entities.Length);
            foreach(var e in s.Entities)
            {
                if(!e.Valid)throw new InvalidDataException("Invalid entity");
                w.Write((byte)e.Kind);w.Write(e.Id);w.Write(e.Team);w.Write(e.Variant);w.Write(e.Flags);V(w,e.Position);
                w.Write(e.Facing);w.Write(e.Health);w.Write(e.MaxHealth);w.Write(e.Radius);w.Write(e.Shield);w.Write(e.AttackAt);
            }
            w.Write((ushort)s.Signals.Length);
            foreach(var signal in s.Signals){w.Write(signal.Sender);w.Write((byte)signal.Kind);V(w,signal.Point);w.Write(signal.Tick);}
            w.Write((ushort)s.Effects.Length);
            foreach(var row in s.Effects)
            {var e=row.Cue;w.Write(row.Tick);w.Write(row.Ordinal);w.Write((byte)e.Kind);w.Write(e.Owner);w.Write(e.Slot);w.Write(e.Target);V(w,e.Origin);V(w,e.Point);w.Write(e.Radius);w.Write(e.Amount);w.Write(e.HasOrigin);}
            w.Write((ushort)s.FinalPlayers.Length);
            foreach(var e in s.FinalPlayers)
            {w.Write(e.Id);w.Write(e.Team);w.Write(e.Kills);w.Write(e.Deaths);w.Write(e.Assists);w.Write(e.Damage);w.Write(e.Gold);w.Write(e.Level);}
            w.Write((byte)s.Pool);w.Write(s.Reserve);w.Write(s.Capacity);w.Write(s.Funded);
            if(s.RallyProfile)
            {
                w.Write(RallyReplayVersion);
                w.Write(s.RallyReadyAt);
                w.Write(s.Rally.HasValue);
                if(s.Rally is {} call)
                {
                    w.Write((byte)call.Author);w.Write(call.Sequence);w.Write((byte)call.Intent);
                    w.Write(call.Opened);w.Write(call.Expires);
                    V(w,call.Original);V(w,call.Point);
                    w.Write((ushort)call.Accepted);w.Write((ushort)call.Busy);
                }
            }
            if(stream.Length>MaxFrameBytes)throw new InvalidDataException("Snapshot bytes limit");
            return stream.ToArray();
        }
        public static MapSnapshot DecodeSnapshot(byte[] bytes)=>DecodeSnapshot(bytes,false);
        public static MapSnapshot DecodeSnapshot(byte[] bytes,bool rallies)
        {
            using var r=Reader(bytes);Header(r,SnapshotTag,rallies);
            uint tick=r.ReadUInt32(),ack=r.ReadUInt32();int team=r.ReadInt32(),seat=r.ReadInt32(),blue=r.ReadInt32(),red=r.ReadInt32(),winner=r.ReadInt32();
            bool ended=Bool(r),core=Bool(r);int gold=r.ReadInt32(),level=r.ReadInt32();uint respawn=r.ReadUInt32();
            if(team<0||team>1||seat<0||seat>=10||winner< -1||winner>1||gold<0||level<1||level>MatchEconomy.LevelCap||blue<0||red<0)
                throw new InvalidDataException("Snapshot identity");
            bool canShop=Bool(r);int role=r.ReadInt32(),aimMask=r.ReadInt32();uint recallEnd=r.ReadUInt32(),recallReady=r.ReadUInt32(),recallDuration=r.ReadUInt32();
            int battleSpell=r.ReadInt32();
            uint spellReady=r.ReadUInt32(),regenReady=r.ReadUInt32(),veilReady=r.ReadUInt32();
            // The profile caps all spell, recovery and cloak timers at ten
            // minutes. Only the optional utilities use the disabled sentinel.
            bool Deadline(uint ready) => ready <= tick || ready - tick <= 600u * MatchMotion.TickRate;
            if (battleSpell < -1 || battleSpell >= BattlePlan.Choices(1) ||
                (battleSpell == -1 && spellReady != 0) || !Deadline(spellReady) ||
                (battleSpell == 0 && role != (int)ArenaRole.Jungle) ||
                (battleSpell > 0 && (role < 0 || role == (int)ArenaRole.Jungle || regenReady == uint.MaxValue)) ||
                (regenReady != uint.MaxValue && (role < 0 || !Deadline(regenReady))) ||
                (veilReady != uint.MaxValue && (role != (int)ArenaRole.Roam || battleSpell < 1 || !Deadline(veilReady))))
                throw new InvalidDataException("Local spell or utility");
            int upgradeLevel=r.ReadInt32(),upgradeSlot=r.ReadInt32();uint upgradeUntil=r.ReadUInt32();
            int blessingRoute=r.ReadInt32(),blessingWaves=r.ReadInt32();uint blessingUntil=r.ReadUInt32();
            if(role< -1||role>4||aimMask<0||aimMask>7||upgradeLevel<0||upgradeSlot<0||upgradeSlot>3||blessingRoute< -1||blessingRoute>2||blessingWaves<0)
                throw new InvalidDataException("Local state");
            int veil=r.ReadInt32();float reach=r.ReadSingle();
            int lastHit=r.ReadInt32(),building=r.ReadInt32();
            if(lastHit< -1||building< -1||building>=2048)throw new InvalidDataException("Attack hint");
            if(veil< -3||veil>13600||!(reach>=0f)||float.IsInfinity(reach))throw new InvalidDataException("Local attack");
            var cooldowns=new float[3];for(int i=0;i<3;i++){cooldowns[i]=r.ReadSingle();if(!(cooldowns[i]>=0)||float.IsInfinity(cooldowns[i]))throw new InvalidDataException("Cooldown");}
            var unlocks = new byte[3];
            for (int i=0; i<unlocks.Length; i++)
            {
                unlocks[i] = r.ReadByte();
                if (unlocks[i] < 1 || unlocks[i] > MatchEconomy.LevelCap ||
                    (i == 0 ? unlocks[i] != 1 : unlocks[i] < unlocks[i-1]) ||
                    (unlocks[i] > level && ((aimMask & (1 << i)) != 0 || cooldowns[i] != 0f)))
                    throw new InvalidDataException("Local skill unlock");
            }
            var items=new int[Count(r,MaxItems)];for(int i=0;i<items.Length;i++){items[i]=r.ReadInt32();if(items[i]<0)throw new InvalidDataException("Item");}
            var entities=new MapEntityView[Count(r,MaxEntities)];
            for(int i=0;i<entities.Length;i++)
            {
                var e=new MapEntityView((MapEntityKind)r.ReadByte(),r.ReadInt32(),r.ReadInt32(),r.ReadInt32(),r.ReadInt32(),V(r),
                    r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadUInt32());
                if(!e.Valid||e.AttackAt>tick)throw new InvalidDataException("Entity");entities[i]=e;
            }
            var signals=new TacticalSignal[Count(r,MaxSignals)];
            for(int i=0;i<signals.Length;i++)
            {
                int sender=r.ReadInt32();var kind=(TacticalSignalKind)r.ReadByte();var point=V(r);uint sent=r.ReadUInt32();
                if(sender<0||sender>=10||kind<TacticalSignalKind.Attention||kind>TacticalSignalKind.Retreat||!ReplayFrame.Finite(point)||sent>tick)throw new InvalidDataException("Signal");
                signals[i]=new TacticalSignal(sender,kind,point,sent);
            }
            var effects=new MapSkillEffect[Count(r,MaxEffects)];
            for(int i=0;i<effects.Length;i++)
            {
                uint effectTick=r.ReadUInt32();byte ordinal=r.ReadByte();
                if(effectTick>tick||ordinal>=96)throw new InvalidDataException("Effect sequence");
                var kind=(OfflineSkirmish.SkillVisualKind)r.ReadByte();int owner=r.ReadInt32(),slot=r.ReadInt32(),target=r.ReadInt32();
                var origin=V(r);var point=V(r);float radius=r.ReadSingle(),amount=r.ReadSingle();bool hasOrigin=Bool(r);
                if(kind>OfflineSkirmish.SkillVisualKind.Control||owner< -1||owner>=10||target< -1||target>=10||slot<0||slot>3||
                    !ReplayFrame.Finite(origin)||!ReplayFrame.Finite(point)||!(radius>=0)||float.IsInfinity(radius)||
                    float.IsNaN(amount)||float.IsInfinity(amount)||(!hasOrigin&&(owner!=-1||slot!=0||origin!=point)))
                    throw new InvalidDataException("Effect");
                effects[i]=new MapSkillEffect(effectTick,ordinal,new OfflineSkirmish.SkillVisualCue(kind,owner,slot,target,origin,point,radius,amount,hasOrigin));
            }
            var final=new OfflineSkirmish.FinalPlayer[Count(r,10)];
            if(!ended&&final.Length!=0)throw new InvalidDataException("Premature final results");
            for(int i=0;i<final.Length;i++)
            {
                int id=r.ReadInt32(),side=r.ReadInt32(),kills=r.ReadInt32(),deaths=r.ReadInt32(),assists=r.ReadInt32();
                long damage=r.ReadInt64();int earned=r.ReadInt32(),rank=r.ReadInt32();
                if(id<=0||side<0||side>1||kills<0||deaths<0||assists<0||damage<0||earned<0||rank<1||rank>MatchEconomy.LevelCap)throw new InvalidDataException("Final row");
                final[i]=new OfflineSkirmish.FinalPlayer(id,side,(kills,deaths,assists,damage),earned,rank);
            }
            var pool=(SkillPool)r.ReadByte();
            float reserve=r.ReadSingle(),capacity=r.ReadSingle();
            byte funded=r.ReadByte();
            if(pool>SkillPool.Charge||!(reserve>=0&&reserve<=capacity&&capacity<=10000)||funded>7||
                (pool==SkillPool.None)!=(capacity==0)||
                ((pool==SkillPool.None||pool==SkillPool.Charge)&&funded!=7))
                throw new InvalidDataException("Invalid local skill reserve");
            TeamRally? rally=null;
            uint rallyReady=0;
            if(rallies)
            {
                if(r.ReadByte()!=RallyReplayVersion)throw new InvalidDataException("Incompatible rally replay version");
                rallyReady=r.ReadUInt32();
                if(!Deadline(rallyReady))throw new InvalidDataException("Rally cooldown");
                if(Bool(r))
                {
                    var call=new TeamRally
                    {
                        Team=team,Author=r.ReadByte(),Sequence=r.ReadInt32(),Intent=(RallyAction)r.ReadByte(),
                        Opened=r.ReadUInt32(),Expires=r.ReadUInt32(),Original=V(r),Point=V(r),
                        Accepted=r.ReadUInt16(),Busy=r.ReadUInt16(),Structure=-1,Alternative=-1
                    };
                    int allies=0,living=0;
                    foreach(var hero in entities)
                    {
                        if(hero.Kind!=MapEntityKind.Hero||hero.Team!=team)continue;
                        if((uint)hero.Id>=10)throw new InvalidDataException("Invalid rally seat");
                        allies|=1<<hero.Id;
                        if((hero.Flags&1)!=0)living|=1<<hero.Id;
                    }
                    if(ended||call.Author>=10||(allies&(1<<call.Author))==0||rallyReady>tick||
                        call.Sequence<=0||call.Sequence>(int.MaxValue-9)/10||
                        call.Intent is < RallyAction.Defend or > RallyAction.Wave||call.Opened>tick||
                        call.Expires<=tick||!Deadline(call.Expires)||!ReplayFrame.Finite(call.Original)||
                        !ReplayFrame.Finite(call.Point)||(call.Accepted&call.Busy)!=0||
                        ((call.Accepted|call.Busy)&~living)!=0)
                        throw new InvalidDataException("Invalid team rally");
                    rally=call;
                }
            }
            End(r);
            return new MapSnapshot(tick,ack,team,seat,blue,red,winner,ended,core,gold,level,respawn,cooldowns,unlocks,items,entities,signals,effects,
                canShop,role,aimMask,recallEnd,recallReady,recallDuration,battleSpell,spellReady,regenReady,veilReady,upgradeLevel,upgradeSlot,upgradeUntil,
                blessingRoute,blessingWaves,blessingUntil,final,veil,reach,lastHit,building,pool,reserve,capacity,funded,rallies,rallyReady,rally);
        }
    }
}
