using Rubezh.Preview;

internal static class LegendChecks
{
    internal static void Run(Action<bool,string> check)
    {
        const int rate=30;
        var seen=new LegendRules.Sighting();
        check(seen.Alpha(0,rate)==0,"No phantom at the origin");
        seen.Witness(-13,24,64);
        check(seen.Alpha(63,rate)==0 && seen.Alpha(64,rate)==1,"No future sighting");
        for(uint k=65;k<154;k++)
        {
            check(seen.X==-13 && seen.Y==24 && seen.Alpha(k,rate)<seen.Alpha(k-1,rate),"Fading frozen location");
        }
        check(seen.Alpha(154,rate)==0 && seen.Alpha(1000,rate)==0,"Memory expires after three seconds");
        check(!LegendRules.Near(10,250,rate) && LegendRules.Near(11,250,rate) &&
            !LegendRules.Near(251,250,rate),"Eight-second damage history");
        var selected=new int[3];
        int[] ticks={10,179,340,380,800,1020,1021};
        int[] scores={3,8,2,7,10,1,1};
        check(LegendRules.Pick(ticks,scores,ticks.Length,rate,selected)==3 &&
            selected.SequenceEqual(new[]{1,3,4}),"Chronological high-impact moments without overlapping lead-ins");
        check(LegendRules.Pick(ticks,scores,0,rate,selected)==0,"No fabricated replay markers");
        check(LegendRules.Pick(new[]{0,179},new[]{2,3},2,rate,selected)==1 && selected[0]==1,"Prefer decisive marker");
        check(LegendRules.Pick(new[]{0,180},new[]{2,3},2,rate,selected)==2,"Six-second separation");
        check(LegendRules.Share(5,0)==0 && LegendRules.Share(8,16)==.5 &&
            LegendRules.Share(13,10)==1,"Empty and bounded team contributions");
        check(LegendRules.Merit(1,11,1,.1,.9,.2)>LegendRules.Merit(4,0,1,.3,0,.2),"Team protection and assists count");
        for(int i=0;i<32;i++)
            check(LegendRules.CanPulse((i&1)!=0,(i&2)!=0,(i&4)!=0,(i&8)!=0,(i&16)==0?1:0,1)==(i==7),
                "Haptic preference, focus, replay, pause and cooldown");
        int samples=0;
        var patterns=new HashSet<long>();
        for(int k=0;k<LegendSound.Count;k++)
        {
            float[] a=LegendSound.Make(k);
            check(a.Length>0 && a.Length<LegendSound.Rate/3 && a[0]==0 && a[^1]==0,"Bounded click-free Foley");
            check(a.All(x=>float.IsFinite(x) && Math.Abs(x)<1) && a.SequenceEqual(LegendSound.Make(k)),"Deterministic finite PCM");
            double power=0;
            foreach(float x in a)power+=x*x;
            check(power>.01 && patterns.Add((long)(power*1000000)),"Distinct accent");
            samples+=a.Length;
        }
        check(samples*4<1024*1024,"Less than 1 MiB of raw accents");
    }
}
