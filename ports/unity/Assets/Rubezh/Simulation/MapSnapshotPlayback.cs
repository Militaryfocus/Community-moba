#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    // Client-owned playback state contains only filtered packets.
    // The latest snapshot is the visibility authority; never fade a vanished
    // hostile object or extrapolate it into a hidden region.
    public sealed class MapSnapshotPlayback
    {
        private MapSnapshot? previous,current;
        private readonly HashSet<(uint Tick,byte Ordinal)> played=new HashSet<(uint,byte)>();
        private readonly List<MapSkillEffect> newEffects=new List<MapSkillEffect>(96);
        public IReadOnlyList<MapSkillEffect> NewEffects=>newEffects;
        public MapSnapshot? Current=>current;
        public bool Accept(byte[] wire)=>Accept(wire,false);
        public bool Accept(byte[] wire,bool rallies)
        {
            MapSnapshot frame;
            try{frame=MapMatchWire.DecodeSnapshot(wire,rallies);}
            catch(System.IO.IOException){return false;}
            catch(System.IO.InvalidDataException){return false;}
            if(current!=null&&(frame.RallyProfile!=current.RallyProfile||frame.Team!=current.Team||frame.Seat!=current.Seat||
                frame.Tick<current.Tick||frame.AcknowledgedSequence<current.AcknowledgedSequence))return false;
            if(current!=null&&frame.Tick==current.Tick)return false;
            bool first=current==null;previous=current;current=frame;
            played.RemoveWhere(e=>frame.Tick-e.Tick>6);
            newEffects.Clear();
            foreach(var e in frame.Effects)
                if(played.Add((e.Tick,e.Ordinal))&&!first)newEffects.Add(e);
            return true;
        }
        // Reconnect is a complete reset: no pre-disconnect positions, effects,
        // known hidden identities or stale interpolation are retained.
        public void Reset(){previous=null;current=null;played.Clear();newEffects.Clear();}
        public bool TryPosition(MapEntityKind kind,int id,float fraction,out Vector2 position)
        {
            position=default;if(current==null)return false;
            foreach(var e in current.Entities)
            {
                if(e.Kind!=kind||e.Id!=id)continue;
                position=e.Position;
                if(previous==null||current.Tick-previous.Tick>6||
                    kind is not(MapEntityKind.Hero or MapEntityKind.Minion))return true;
                // Do not interpolate a respawn, teleport or dash through a wall.
                if(e.Kind==MapEntityKind.Hero&&(e.Flags&1)==0)return true;
                foreach(var prior in previous.Entities)
                    if(prior.Kind==kind&&prior.Id==id&&prior.Team==e.Team&&
                        (kind!=MapEntityKind.Hero||(prior.Flags&1)!=0)&&
                        Vector2.DistanceSquared(prior.Position,e.Position)<=1f)
                    {
                        position=Vector2.Lerp(prior.Position,e.Position,Math.Clamp(fraction,0f,1f));
                        break;
                    }
                return true;
            }
            return false;
        }
    }
}
