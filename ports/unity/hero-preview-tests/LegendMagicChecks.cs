using Rubezh.Preview;
using Magic = Rubezh.Preview.ArenaSkillLight;

internal static class LegendMagicChecks
{
    internal static void Run(Action<bool,string> check)
    {
        string[][] scripts={
            new[]{"veya","sun_dart","sidestep","volley"},
            new[]{"klin","rush","cross_cut","last_edge"},
            new[]{"asteria","star","weave","black_hole"},
            new[]{"iskra","bolt","chain","field"},
            new[]{"granit","ram","stone_skin","quake"},
            new[]{"lada","wolf_leap","bite","pack_howl"},
            new[]{"strizh","piercing_arrow","roll","tailwind"},
            new[]{"mgla","shadow_throw","mist_strike","dissolve"},
            new[]{"tikhon","prayer","ward","gentle_word"},
            new[]{"omela","poison_thorn","binds","mire"},
            new[]{"gorn","hammer","forge_heat","anvil"},
            new[]{"ratibor","spear_throw","shield_dash","warcry"}
        };
        var families=new HashSet<Magic.School>();
        var tiles=new HashSet<int>();
        var paths=new HashSet<(float,float,float,float,float)>();
        int[] counts=new int[3];
        foreach(var group in scripts)
        {
            var family=Magic.SchoolOf(group[1]);
            check(family!=Magic.School.Unknown && families.Add(family),"Distinct recall for "+group[0]);
            for(int i=1;i<=3;i++)
            {
                string clip=group[i];
                var art=Magic.For(clip);
                var path=Magic.Hand(clip);
                check(paths.Add((path.Start,path.Windup,path.Open,path.Settle,path.Curl)) && path.Curl!=0f,
                    "Individual hand motion "+clip);
                check(path.Offset(0,0,0,0)==path.Start && path.Offset(1,0,0,0)==path.Windup &&
                    path.Offset(1,1,0,0)==path.Open && path.Offset(1,1,1,0)==path.Settle &&
                    path.Offset(1,1,1,1)==0f,"Gesture continuous at key poses "+clip);
                int tile=ArenaPresentation.SkillIcon(group[0],i);
                check(tile>=0 && tile<=40 && tiles.Add(tile),"Glyph slot "+clip);
                counts[tile/16]++;
                check(art.Valid && Magic.SchoolOf(clip)==family,"School "+clip);
                check(art.Phase(-.01f)==Magic.Stage.Rest && art.Phase(float.NaN)==Magic.Stage.Rest &&
                    art.Phase(art.Duration)==Magic.Stage.Rest,"Bounds "+clip);
                // Even at 30 Hz each phase should have a real presentation
                // frame. Subframes must not reorder or skip the four phases.
                foreach(int hz in new[]{30,60,90,120})
                {
                    int prior=0;
                    for(int t=0;t*30<art.Duration*hz;t++)
                    {
                        float age=t*30f/hz;
                        int stage=(int)art.Phase(age);
                        check(stage>=prior && stage<=prior+1 && art.Intensity(age)>0f,"Stage order "+clip);
                        prior=stage;
                    }
                    check(prior==(int)Magic.Stage.Drift,"Four phases "+clip);
                }
            }
        }
        check(families.Count==12 && tiles.Count==36 && counts.SequenceEqual(new[]{12,15,9}),"Atlas counts");
        check(Magic.SchoolOf("")==Magic.School.Unknown && Magic.For("").Phase(0)==Magic.Stage.Rest,"Anonymous quiet");
        for(int mask=0;mask<32;mask++)
        {
            bool hostile=(mask&1)>0,own=(mask&2)>0,target=(mask&4)>0,control=(mask&8)>0,hidden=(mask&16)>0;
            int order=Magic.Importance(hostile,own,target,control,hidden);
            check(order>=0 && order<=4 && (!hidden || order==0) && (!target || order==0) &&
                (!hostile || order<=1),"Hazard order "+mask);
        }
        check(!Magic.Pressured(5,11) && Magic.Pressured(6,0) && Magic.Pressured(0,12),"Visible battle load");
        for(int tier=0;tier<=3;tier++)
        {
            int ordinary=Magic.OrnamentCap(tier>0,false,ArenaArtPolicy.Particles(tier));
            int crowded=Magic.OrnamentCap(tier>0,true,ArenaArtPolicy.Particles(tier));
            check(crowded>=1 && crowded<ordinary && ordinary<=50,"Reserve space for hazards");
        }
    }
}
