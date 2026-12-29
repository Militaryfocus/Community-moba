using System;

namespace Rubezh.Preview
{
    // Pure presentation policies, independent of Unity and simulation input.
    internal static class LegendRules
    {
        internal struct Sighting
        {
            private bool known;
            private uint when;
            internal float X,Y;
            internal void Witness(float x,float y,uint tick){X=x;Y=y;when=tick;known=true;}
            internal float Alpha(uint now,int rate)=>known?LastSight(when,now,rate):0;
        }
        internal const int RecentSeconds=8;
        internal const int FocusLife=3;
        internal static float LastSight(uint seen,uint now,int rate)
        {
            if(rate<=0 || now<seen || now-seen>=(uint)(FocusLife*rate))return 0;
            return 1f-(now-seen)/(float)(FocusLife*rate);
        }
        internal static double Share(double value,double total)=>total>0?Math.Min(1,Math.Max(0,value/total)):0;
        internal static double Merit(int kills,int assists,int deaths,double pressure,double protection,double objectives)
        {
            return (kills+assists*.73)/(1+deaths*.18)+5.0*pressure+4.0*protection+4.0*objectives;
        }

        // Pick the highest-impact items first, then sort by time for playback.
        // Never show a second card for overlapping pre-rolls.
        internal static int Pick(int[] ticks,int[] values,int count,int rate,int[] indices)
        {
            int kept=0;
            while(kept<indices.Length && kept<count)
            {
                int best=-1;
                for(int i=0;i<count;i++)
                {
                    bool unique=true;
                    for(int j=0;j<kept;j++)
                        if(Math.Abs((long)ticks[indices[j]]-ticks[i])<6L*rate){unique=false;break;}
                    if(unique && (best<0 || values[best]<=values[i]))best=i;
                }
                if(best<0)break;
                int at=kept++;
                while(at>0 && ticks[indices[at-1]]>ticks[best]){indices[at]=indices[at-1];at--;}
                indices[at]=best;
            }
            return kept;
        }

        internal static bool Near(uint earlier,uint now,int rate)=>
            now>=earlier && now-earlier<(uint)(RecentSeconds*rate);
        internal static bool CanPulse(bool enabled,bool foreground,bool live,bool paused,float now,float next)=>
            enabled && foreground && live && !paused && now>=next;
    }
}
