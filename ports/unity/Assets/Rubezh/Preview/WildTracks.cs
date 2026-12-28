using System;

namespace Rubezh.Preview
{
    // Presentation ticks only. A discontinuity must not join two positions
    // through fog, a teleport or a seek in a recording.
    internal static class WildTracks
    {
        internal const int Seats=10, Groves=20;
        internal static int TriangleBudget(int tier)=>tier switch
        {
            1=>128,2=>320,3=>512,_=>0
        };

        internal struct Step
        {
            internal bool Valid,Wake,Dash;
            internal float X,Z,StartX,StartZ,Speed;
            internal uint Tick,Stamp;
            private float stride;

            internal void Observe(uint now,float x,float z)
            {
                if(Valid && now==Tick)return;
                float dx=x-X,dz=z-Z;
                uint delta=unchecked(now-Tick);
                float distance=MathF.Sqrt(dx*dx+dz*dz);
                if(!Valid || delta>5 || distance>2.65f)
                {
                    this=new Step { Valid=true, X=x,Z=z,Tick=now };
                    return;
                }
                X=x;Z=z;Tick=now;
                float perTick=distance/delta;
                Speed=Math.Max(Speed*Math.Max(0,1-.23f*delta),Math.Min(1,perTick*6));
                stride+=distance;
                bool dash=perTick>.31f;
                uint age=now-Stamp;
                if((stride>.51f || dash) && (!Wake || age>=4 || (dash && !Dash)))
                {
                    Wake=true; Dash=dash; Stamp=now;
                    StartX=x;StartZ=z;
                    stride=0;
                }
                else if(age>=13)Wake=Dash=false;
            }
        }

        // Perches are fixed scenery. Flight responds only to the current
        // visible camera subject, never to an opponent outside the view.
        internal struct Perch
        {
            private bool departed;
            private uint takeoff;
            internal float Flight(uint tick,bool observed,float distanceSquared)
            {
                if(!observed || takeoff>tick){this=default;return -1;}
                if(!departed && distanceSquared<8.41f){departed=true;takeoff=tick;}
                if(!departed)return -1;
                float age=(tick-takeoff)/48f;
                if(age>1 && distanceSquared>24f)this=default;
                return Math.Min(age,1);
            }
        }
    }
}
