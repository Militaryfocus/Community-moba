#nullable enable
using System;
using System.IO;
using System.Collections.Generic;

namespace Rubezh.Preview
{
    // A guide to the player's own movement, deliberately not a source of inputs.
    // 30 samples/s, seven bytes per tick on disk and no opponent data.
    internal sealed class ShadowTrail
    {
        private const int Magic=0x31524853;
        internal const int MaxTicks=30*180;
        internal const int MaxBytes=40000;
        internal readonly struct Pose
        {
            internal readonly short X,Y,Facing;
            internal readonly byte Action;
            internal Pose(short x,short y,short facing,byte action)
            { X=x;Y=y;Facing=facing;Action=action; }
            internal float East=>X*.01f;
            internal float North=>Y*.01f;
            internal float Yaw=>Facing*.01f;
        }
        private readonly List<Pose> frames=new List<Pose>(256);
        private readonly List<int> splits=new List<int>(8);
        internal readonly string Context;
        internal ShadowTrail(string context){Context=context;}
        internal int Ticks=>frames.Count;
        internal int Steps=>splits.Count;
        internal int Split(int index)=>index>=0&&index<splits.Count?splits[index]:0;
        internal Pose At(int tick)=>frames[Math.Max(0,Math.Min(tick-1,Ticks-1))];
        internal bool Push(int tick,float x,float y,float facing,int action,int completed)
        {
            if(tick!=Ticks+1||tick>MaxTicks||!(Math.Abs(x)<=128&&Math.Abs(y)<=128&&Math.Abs(facing)<=180)||
                (uint)action>5||completed<splits.Count||completed>8)return false;
            while(splits.Count<completed)splits.Add(tick);
            frames.Add(new Pose((short)Math.Round(x*100),(short)Math.Round(y*100),
                (short)Math.Round(facing*100),(byte)action));
            return true;
        }

        internal bool FasterThan(ShadowTrail? previous,int expectedSteps)=>
            Ticks>0&&Steps==expectedSteps&&Steps>0&&Split(Steps-1)==Ticks&&
            (previous==null||previous.Context!=Context||previous.Steps!=Steps||Ticks<previous.Ticks);

        internal byte[] Encode()
        {
            using var stream=new MemoryStream();
            using var w=new BinaryWriter(stream);
            if(!FasterThan(null,Steps)||Context.Length==0||Context.Length>180)
                throw new InvalidOperationException("Incomplete personal route");
            w.Write(Magic);w.Write(Context);w.Write((ushort)Ticks);w.Write((byte)Steps);
            foreach(int split in splits)w.Write((ushort)split);
            foreach(var p in frames){w.Write(p.X);w.Write(p.Y);w.Write(p.Facing);w.Write(p.Action);}
            w.Flush();
            return stream.ToArray();
        }
        internal static ShadowTrail? Decode(byte[]? raw,string context,int expectedSteps)
        {
            if(raw==null||raw.Length>MaxBytes||expectedSteps<=0||expectedSteps>8||string.IsNullOrEmpty(context))return null;
            try
            {
                using var stream=new MemoryStream(raw,false);
                using var r=new BinaryReader(stream);
                if(r.ReadInt32()!=Magic||r.ReadString()!=context)return null;
                int count=r.ReadUInt16(),steps=r.ReadByte();
                if(count<1||count>MaxTicks||steps!=expectedSteps||
                    stream.Length-stream.Position!=steps*2+count*7)return null;
                var result=new ShadowTrail(context);
                int prior=0;
                for(int i=0;i<steps;i++)
                {
                    int split=r.ReadUInt16();
                    if(split==0||split<prior||split>count)return null;
                    result.splits.Add(split);prior=split;
                }
                if(prior!=count)return null;
                for(int i=0;i<count;i++)
                {
                    var p=new Pose(r.ReadInt16(),r.ReadInt16(),r.ReadInt16(),r.ReadByte());
                    if(Math.Abs((int)p.X)>12800||Math.Abs((int)p.Y)>12800||
                       Math.Abs((int)p.Facing)>18000||p.Action>5)return null;
                    result.frames.Add(p);
                }
                return result;
            }
            catch(Exception e) when(e is IOException or ArgumentException or FormatException){return null;}
        }
    }
}
