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
            internal readonly int Tick, Kills, Assists, Gold, Spent, Overlaps;
            internal readonly long Dealt;
            internal readonly double Taken, Neutral;
            internal readonly float Health, Shield;
            internal readonly Vector2 Position;
            internal readonly Vector3 Cooldowns;
            internal readonly bool Dash;
            internal Sample(int tick, Vector2 position, float health, long dealt, double taken,
                            int kills, int assists, bool dash, int gold=0, int spent=0,
                            int overlaps=0, double neutral=0, float shield=0, Vector3 cooldowns=default)
            {
                Tick=tick; Position=position; Health=health; Dealt=dealt; Taken=taken;
                Kills=kills; Assists=assists; Dash=dash; Gold=gold; Spent=spent; Overlaps=overlaps;
                Neutral=neutral; Shield=shield; Cooldowns=cooldowns;
            }
            internal bool Matches(Sample other) => Tick==other.Tick && Position==other.Position &&
                Health==other.Health && Dealt==other.Dealt && Taken==other.Taken &&
                Kills==other.Kills && Assists==other.Assists && Dash==other.Dash && Gold==other.Gold &&
                Spent==other.Spent && Overlaps==other.Overlaps && Shield==other.Shield &&
                Neutral==other.Neutral && Cooldowns==other.Cooldowns;
        }

        internal readonly struct Clip
        {
            internal readonly Sample Anchor, End;
            internal readonly bool Death, DashBeforeDeath, Overlap, Neutral, Fight;
            internal readonly int Marker;
            internal Clip(Sample anchor, Sample end, bool death, bool dash, int marker,
                          bool overlap, bool neutral, bool fight)
            {
                Anchor=anchor; End=end; Death=death; DashBeforeDeath=dash; Marker=marker;
                Overlap=overlap; Neutral=neutral; Fight=fight;
            }
            internal bool CanRetry => Death && Marker>=0 && Anchor.Health>0 && Anchor.Tick<End.Tick;
        }

        private readonly Sample[] ring;
        private readonly int rate;
        private Sample last;
        private int shopRun, lastNeutral=-1;
        private readonly List<byte> laneBySecond=new List<byte>(1024);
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

        internal void LanesUntil(int cursor, int[] result)
        {
            Array.Clear(result,0,result.Length);
            int seconds=Math.Min(laneBySecond.Count,cursor/rate);
            for(int i=0;i<seconds;i++)
                if(laneBySecond[i]<result.Length)result[laneBySecond[i]]++;
        }

        // Repeated taps navigate only the moments matching that recommendation.
        internal int NextAdvice(int from, bool dash)
        {
            for(int step=1;step<=Events.Count;step++)
            {
                int i=(from+step)%Events.Count;
                if(dash?Events[i].DashBeforeDeath:Events[i].Overlap)return i;
            }
            return -1;
        }

        internal void Push(Sample sample, int deathMarker, int lane, bool shopReady)
        {
            // Once a gap occurs no following window can drive a retry.
            int tick=sample.Tick;
            if(tick!=last.Tick+1)return;
            bool fallen=last.Health>0 && sample.Health<=0;
            bool fight=sample.Kills>last.Kills || sample.Assists>last.Assists;
            bool overlap=sample.Overlaps>last.Overlaps;
            // Group sustained strikes on a camp into one visit. Only the
            // observer's own damage counter and position are used here.
            bool neutral=sample.Neutral>last.Neutral && (lastNeutral<0 || tick-lastNeutral>rate*5);
            if(sample.Neutral>last.Neutral)lastNeutral=tick;
            if(fallen || fight || overlap || neutral)
            {
                if(fallen)
                {
                    LastDeath=Events.Count;
                    if(last.Dash)DeathsWithDash++;
                }
                var start=ring[AnchorTick(tick)%ring.Length];
                Events.Add(new Clip(start,sample,fallen,fallen && last.Dash,fallen?deathMarker:-1,overlap,neutral,fight));
            }
            if(tick%Math.Max(1,rate/2)==0 || fallen || (last.Health<=0 && sample.Health>0))Trail.Add(sample);
            // Spending between samples ends a window, even if the remaining
            // balance could still cover another item at the next second.
            if(sample.Health<=0 || sample.Spent!=last.Spent)shopRun=0;
            if(tick%rate==0)
            {
                byte area=sample.Health<=0?byte.MaxValue:(byte)(lane>=0 && lane<3?lane:3);
                laneBySecond.Add(area);
                if(area<Lanes.Length)Lanes[area]++;
                shopRun=shopReady && sample.Health>0?shopRun+1:0;
                if(shopRun>ShopRun){ShopRun=shopRun;ShopAt=tick;}
            }
            last=ring[tick%ring.Length]=sample;
        }
    }
}
