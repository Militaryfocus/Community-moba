#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Preview
{
    // One observer's ledger. No opponent positions, ownership, or targets.
    // Keep a rolling five seconds at simulation resolution, the longer trail
    // needs just two positions per second. Reconstruct it on replay as well.
    internal sealed class ReplayReview
    {
        internal readonly struct Sample
        {
            internal readonly int Tick, Kills, Assists;
            internal readonly long Dealt;
            internal readonly double Taken;
            internal readonly float Health;
            internal readonly Vector2 Position;
            internal readonly bool Dash;
            internal Sample(int tick, Vector2 position, float health, long dealt, double taken,
                            int kills, int assists, bool dash)
            {
                Tick=tick; Position=position; Health=health; Dealt=dealt; Taken=taken;
                Kills=kills; Assists=assists; Dash=dash;
            }
            internal bool Matches(Sample other) => Tick==other.Tick && Position==other.Position &&
                Health==other.Health && Dealt==other.Dealt && Taken==other.Taken &&
                Kills==other.Kills && Assists==other.Assists;
        }

        internal readonly struct Clip
        {
            internal readonly Sample Anchor, End;
            internal readonly bool Death, DashBeforeDeath;
            internal readonly int Marker;
            internal Clip(Sample anchor, Sample end, bool death, bool dash, int marker)
            { Anchor=anchor; End=end; Death=death; DashBeforeDeath=dash; Marker=marker; }
            internal bool CanRetry => Death && Marker>=0 && Anchor.Health>0 && Anchor.Tick<End.Tick;
        }

        private readonly Sample[] ring;
        private readonly int rate;
        private Sample last;
        private int shopRun;
        internal readonly List<Sample> Trail=new List<Sample>(1024);
        internal readonly List<Clip> Events=new List<Clip>(64);
        internal readonly int[] Lanes=new int[4]; // EXP, mid, gold, outside
        internal int DeathsWithDash { get; private set; }
        internal int ShopRun { get; private set; }
        internal int ShopAt { get; private set; }
        internal int LastDeath { get; private set; }=-1;
        internal int LastTick=>last.Tick;
        internal ReplayReview(int rate,Sample initial)
        {
            if(rate<=0 || initial.Tick!=0)throw new ArgumentException();
            this.rate=rate;
            ring=new Sample[5*rate+1];
            last=ring[0]=initial;
            Trail.Add(last);
        }

        internal int AnchorTick(int tick)=>Math.Max(0,tick-(ring.Length-1));

        internal void Push(Sample sample, int deathMarker, int lane, bool shopReady)
        {
            // Once a gap occurs no following window can drive a retry.
            int tick=sample.Tick;
            if(tick!=last.Tick+1)return;
            bool fallen=last.Health>0 && sample.Health<=0;
            if(fallen || sample.Kills>last.Kills || sample.Assists>last.Assists)
            {
                if(fallen)
                {
                    LastDeath=Events.Count;
                    if(last.Dash)DeathsWithDash++;
                }
                var start=ring[AnchorTick(tick)%ring.Length];
                Events.Add(new Clip(start,sample,fallen,fallen && last.Dash,fallen?deathMarker:-1));
            }
            if(tick%Math.Max(1,rate/2)==0 || fallen || (last.Health<=0 && sample.Health>0))Trail.Add(sample);
            if(tick%rate==0)
            {
                if(sample.Health>0)Lanes[lane>=0 && lane<3?lane:3]++;
                shopRun=shopReady && sample.Health>0?shopRun+1:0;
                if(shopRun>ShopRun){ShopRun=shopRun;ShopAt=tick;}
            }
            if(sample.Health<=0)shopRun=0;
            last=ring[tick%ring.Length]=sample;
        }
    }
}
