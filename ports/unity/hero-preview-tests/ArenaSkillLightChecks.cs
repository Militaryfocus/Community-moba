using Rubezh.Preview;

internal static class ArenaSkillLightChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var clips=new[]{
            "sun_dart","sidestep","volley","rush","cross_cut","last_edge",
            "star","weave","black_hole","bolt","chain","field",
            "ram","stone_skin","quake","wolf_leap","bite","pack_howl",
            "piercing_arrow","roll","tailwind","shadow_throw","mist_strike","dissolve",
            "prayer","ward","gentle_word","poison_thorn","binds","mire",
            "hammer","forge_heat","anvil","spear_throw","shield_dash","warcry"
        };
        var used=new HashSet<(ArenaSkillLight.Cut,ArenaSkillLight.Cut)>();
        foreach(var clip in clips)
        {
            var profile=ArenaSkillLight.For(clip);
            check(profile.Valid && used.Add((profile.Main,profile.Edge)),clip+" needs its own pair of silhouettes");
            check(profile.Force is >=0 and <=1 && profile.Size is >0 and <=1,clip+" impulse bounds");
            var end=profile.Duration;
            check(end is >0 and <15 && profile.Intensity(-1)==0 && profile.Intensity(end)==0 &&
                profile.Intensity(float.NaN)==0,clip+" duration");
            check(profile.Intensity(0)>0 && profile.Intensity(.28f*end)>.999f &&
                profile.Intensity(end*.52f)>profile.Intensity(end*.87f),clip+" envelope");
        }
        check(!ArenaSkillLight.For("").Valid && !ArenaSkillLight.For("unknown").Valid,"Unknown casts stay generic");
        check(used.Count==36,"All 36 active skills have unique signatures");
    }
}
