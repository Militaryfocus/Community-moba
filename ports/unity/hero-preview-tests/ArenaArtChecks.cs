using Rubezh.Preview;

internal static class ArenaArtChecks
{
    internal static void Run(Action<bool,string> check)
    {
        foreach(int pref in new[]{int.MinValue,-1,0,1,2,3,7})
        foreach(int memory in new[]{0,2048,3000,4096,5500,12000})
        foreach(int shader in new[]{20,30,35,45})
        foreach(int size in new[]{540,600,720,864,900,1080,1440})
        {
            int tier=ArenaArtPolicy.Resolve(pref,memory,shader,false);
            check(tier>=0 && tier<=3 && (pref<0 || tier<=pref),"Respect requested art ceiling");
            check(ArenaArtPolicy.Resolve(pref,memory,shader,true)==0,"Pressure trumps preset");
            check(ArenaArtPolicy.Edge(tier,size)<=size,"Avoid supersampling");
            check(tier<2 || memory>=3000 && shader>=35,"Shadow capability");
            check(tier<3 || memory>=5500 && pref==3,"Ultra requires explicit choice");
        }
        check(ArenaArtPolicy.Saved(7)==-1 && ArenaArtPolicy.Saved(-3)==-1,"Invalid setting returns to automatic");
        for(int i=0;i<4;i++)
        {
            check(ArenaArtPolicy.Samples(i)==new[]{0,0,2,4}[i],"Sample budget");
            check(ArenaArtPolicy.Particles(i)==new[]{.30f,.60f,.85f,1f}[i],"Effects budget");
            check(ArenaArtPolicy.Mip(i)==new[]{2,1,0,0}[i],"Mip budget");
            check(ArenaArtPolicy.Edge(i,1440)==new[]{600,720,900,1080}[i],"Default edge by preset");
        }
        for(int i=0;i<64;i++)
            check(ArenaArtPolicy.AllowCamera((i&1)>0,(i&2)>0,(i&4)>0,(i&8)>0,(i&16)>0,(i&32)>0)==(i==3),
                "No camera kick on input, aim, observation, locks or pause");
    }
}
