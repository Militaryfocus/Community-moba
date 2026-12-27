using System;

namespace Rubezh.Preview
{
    // Unity mobile targetFrameRate is paced against native refresh. Don't
    // advertise 90/120 when the currently reported display mode can't
    // provide it; default 60 is a request, never a measured performance claim.
    internal static class MobileFrameRatePolicy
    {
        internal static int Requested(int value)=>value is 30 or 60 or 90 or 120?value:60;
        internal static int NominalRefresh(double hz)
        {
            if(double.IsNaN(hz)||double.IsInfinity(hz)||hz<20||hz>1000)return 60;
            return (int)Math.Round(hz,MidpointRounding.AwayFromZero);
        }

        internal static int CompatibleTarget(double hz,int request) =>
            PaceForCap(hz,Requested(request));

        // A stress run may deliberately use a fixed intermediate cap (e.g. 45).
        // Do not turn that cap back into a new lobby request.
        private static int PaceForCap(double hz,int cap)
        {
            int refresh=NominalRefresh(hz),wanted=Math.Max(1,Math.Min(120,cap));
            int divisor=Math.Max(1,(refresh+wanted-1)/wanted);
            return Math.Max(1,(int)Math.Round(refresh/(double)divisor,MidpointRounding.AwayFromZero));
        }

        // Android can move between 120 and 90 Hz in the same match.
        // Follow a lower cadence immediately; require two readings before
        // raising the threshold. This affects the quality budget only.
        internal sealed class DisplayPace
        {
            private int cap,candidate;
            internal int Target { get; private set; }

            internal int Sample(double hz,int appliedCap)
            {
                int limit=appliedCap>0?Math.Min(appliedCap,120):60;
                if(cap!=limit){cap=limit;Target=0;candidate=0;}
                if(!(hz>=20 && hz<=1000))
                {
                    candidate=0;
                    return Target==0?cap:Target;
                }
                int next=PaceForCap(hz,cap);
                if(Target==0 || next<=Target || next==candidate)
                {
                    Target=next;
                    candidate=0;
                }
                else candidate=next;
                return Target;
            }
        }

        internal static bool SupportsHigh(double hz,int target) =>
            (target==90||target==120)&&!double.IsNaN(hz)&&!double.IsInfinity(hz)&&
            hz>=target-.5&&NominalRefresh(hz)%target==0&&CompatibleTarget(hz,target)==target;

        internal static int AvailableRequest(double hz,int request)
        {
            int wanted=Requested(request);
            return wanted>=90&&!SupportsHigh(hz,wanted)?60:wanted;
        }

        internal static int Next(double hz,int request)
        {
            int current=AvailableRequest(hz,request);
            if(current==30)return 60;
            if(current==60)
            {
                if(SupportsHigh(hz,90))return 90;
                if(SupportsHigh(hz,120))return 120;
            }
            if(current==90&&SupportsHigh(hz,120))return 120;
            return 30;
        }
    }
}
