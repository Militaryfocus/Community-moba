using Rubezh.Preview;
using Shape=Rubezh.Preview.LegendCycle.Engraving;
internal static class LegendCycleChecks
{
    internal static void Run(Action<bool,string> check)
    {
        float prior=0;
        for(uint i=0;i<=1200;i++)
        {
            float h=LegendCycle.Hour(i*30,30);
            check(h>=prior && h-prior<.063f && h<=4,"Clock is smooth and bounded");
            check(h==LegendCycle.Hour(i*120,120),"Palette has no framerate dependence");
            prior=h;
        }
        check(LegendCycle.Hour(0,30)==0 && LegendCycle.Hour(260*30,30)==1 &&
            LegendCycle.Hour(550*30,30)==2 && LegendCycle.Hour(900*30,30)==3 && prior==4,
            "Five distinct daylight anchors");
        check(LegendCycle.Hour(0,0)==0 && LegendCycle.Hour(uint.MaxValue,30)==4,"Invalid and long clock");
        for(int i=0;i<16;i++)
            check(LegendCycle.Rubble((i&1)!=0,(i&2)!=0,(i&4)!=0,(i&8)!=0)==
                (i==1||i==2||i==3||i==10||i==11),"No rubble leaking unseen or future destruction");
        var pool=new LegendCycle.Scar[4];
        LegendCycle.Record(pool,Shape.Cinder,0,1,.2f,30);
        LegendCycle.Record(pool,Shape.Cinder,.5f,1,7,30);
        check(pool.Count(s=>s.Kind!=Shape.None)==1 && pool.Single(s=>s.Kind!=Shape.None).Radius==2.2f,
            "Only one area imprint per multi-hit");
        var scar=pool.Single(s=>s.Kind!=Shape.None);
        check(scar.Fade(29,30)==0 && scar.Fade(49,30)>0 && scar.Fade(150,30)==0,"Rewind and expiry");
        for(uint i=0;i<20;i++)LegendCycle.Record(pool,Shape.Fissure,i,0,1,90+i);
        check(pool.All(s=>s.Tick>=106 && s.Kind==Shape.Fissure),"Old traces removed first");
        check(LegendCycle.Trace("anvil")==Shape.Cinder && LegendCycle.Trace("quake")==Shape.Fissure &&
            LegendCycle.Trace("weave")==Shape.Seal && LegendCycle.Trace("")==Shape.None,"Spell materials");
    }
}
