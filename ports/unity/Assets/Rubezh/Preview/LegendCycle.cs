using System;

namespace Rubezh.Preview
{
    // Match time only. Neither framerate nor replay scrubbing changes the
    // palette, lifetime of traces or the condition of a known pedestal.
    internal static class LegendCycle
    {
        private static float Rise(double seconds,int midpoint)
        {
            float t=(float)Math.Min(1,Math.Max(0,(seconds-midpoint+12)/24.0));
            return t*t*(3-2*t);
        }

        internal static float Hour(uint tick,int rate)
        {
            if(rate<=0)return 0;
            double seconds=(double)tick/rate;
            return Rise(seconds,180)+Rise(seconds,420)+Rise(seconds,720)+Rise(seconds,1080);
        }

        internal static bool Rubble(bool remembered,bool known,bool standing,bool discontinuity)
            =>!standing && (known || (remembered && !discontinuity));

        internal enum Engraving : byte { None=0, Cinder=3, Fissure, Frost, Seal, Meadow }

        internal static Engraving Trace(string clip)=>clip switch
        {
            "hammer" or "forge_heat" or "anvil" or "sun_dart" or "volley"=>Engraving.Cinder,
            "quake" or "ram" or "stone_skin" or "wolf_leap" or "last_edge" or
            "cross_cut" or "shield_dash" or "spear_throw"=>Engraving.Fissure,
            "chain" or "field" or "bolt" or "piercing_arrow"=>Engraving.Frost,
            "shadow_throw" or "black_hole" or "star" or "weave" or "mist_strike" or
            "dissolve" or "prayer" or "ward" or "gentle_word" or "warcry"=>Engraving.Seal,
            "pack_howl" or "tailwind" or "mire" or "binds" or "poison_thorn" or
            "roll" or "bite" or "rush" or "sidestep"=>Engraving.Meadow,
            _=>Engraving.None
        };

        // Fixed pool of environmental decals. A multi-target hit may emit
        // several contacts at the same tick; merge nearby imprints before
        // evicting any older rune. Suppress stale events on time reversal.
        internal struct Scar
        {
            internal float X,Z,Radius;
            internal uint Tick;
            internal Engraving Kind;
            internal readonly int Duration=>Kind==Engraving.Meadow?2:
                Kind==Engraving.Seal?3:Kind==Engraving.Fissure?5:4;
            internal readonly float Fade(uint now,int rate)
            {
                if(Kind==Engraving.None || Tick>now || rate<=0)return 0;
                float age=(now-Tick)/((float)rate*Duration);
                if(age>=1)return 0;
                float t=1-age*age;
                return Math.Min(1,age*16f)*t*t;
            }
        }

        internal static void Record(Scar[] pool,Engraving kind,float x,float z,float radius,uint tick)
        {
            if(kind==Engraving.None || pool.Length==0 || !(radius>0) || float.IsInfinity(radius) ||
                !(Math.Abs(x)<100 && Math.Abs(z)<100))return;
            int slot=0;
            for(int i=0;i<pool.Length;i++)
            {
                var old=pool[i];
                float dx=x-old.X,dz=z-old.Z;
                float merge=Math.Max(.85f,old.Radius*.86f);
                if(old.Kind==kind && tick>=old.Tick && tick-old.Tick<=6 && dx*dx+dz*dz<merge*merge)
                {
                    pool[i].Radius=Math.Max(old.Radius,Math.Min(2.2f,radius));
                    return;
                }
                if(old.Kind==Engraving.None || old.Tick>tick ||
                    (pool[slot].Kind!=Engraving.None && old.Tick<pool[slot].Tick))slot=i;
            }
            pool[slot]=new Scar{X=x,Z=z,Radius=Math.Max(.56f,Math.Min(2.2f,radius)),Kind=kind,Tick=tick};
        }
    }
}
