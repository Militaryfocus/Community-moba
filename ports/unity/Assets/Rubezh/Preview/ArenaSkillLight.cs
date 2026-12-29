using System;

namespace Rubezh.Preview
{
    // One recipe per animation clip. Timing here controls the ornament on the
    // caster's hands. It never schedules a hit, a projectile or a field pulse.
    internal readonly struct ArenaSkillLight
    {
        internal enum Cut { None=0, Ray=14, Claw, Nova, Bolt, Flint, Plume, Eclipse, Seal, Vine, Flame, Sabre, Wolf, Fan, Obelisk, Petal, Wisp, Corona, Mirror }
        internal enum Stage { Rest, Gather, Release, Crest, Drift }
        internal enum School { Unknown, Sun, Steel, Star, Storm, Bastion, Pack, Wind, Mist, Prayer, Bloom, Forge, Eagle }
        internal readonly Cut Main, Edge;
        internal readonly int Dye;
        internal readonly float Size, Tilt, Spin, Force;
        internal readonly int Duration;
        internal bool Valid=>Main!=Cut.None;
        private ArenaSkillLight(Cut main,Cut edge,int dye,float size,float tilt,float spin,int duration,float force=0)
        {
            Main=main; Edge=edge; Dye=dye;
            Size=size; Tilt=tilt; Spin=spin; Duration=duration; Force=force;
        }

        // Tilt and spin are in radians. A zero force never drives the camera.
        internal static ArenaSkillLight For(string clip)=>clip switch
        {
            "sun_dart"       => new(Cut.Ray,    Cut.Plume,  0xffc054,.57f, .22f,  .43f, 7,.25f),
            "sidestep"       => new(Cut.Plume,  Cut.Ray,    0xffdf8f,.55f,-.41f,-1.15f, 8),
            "volley"         => new(Cut.Ray,    Cut.Nova,   0xffa843,.76f,1.57f, -.34f,11,.33f),

            "rush"           => new(Cut.Claw,   Cut.Ray,    0xb8edff,.65f,-.55f, .93f, 7,.32f),
            "cross_cut"      => new(Cut.Claw,   Cut.Sabre,  0x93d9ff,.74f, .62f,-1.10f, 8,.42f),
            "last_edge"      => new(Cut.Sabre,  Cut.Claw,   0xf2fbff,.85f,-.78f,1.66f,10,.73f),

            "star"           => new(Cut.Nova,   Cut.Ray,    0xacc7ff,.63f, .15f,1.41f, 8,.21f),
            "weave"          => new(Cut.Seal,   Cut.Nova,   0xc495ff,.72f,-.35f,-.93f,12,.31f),
            "black_hole"     => new(Cut.Eclipse,Cut.Nova,   0xa57dff,.90f, .44f,2.77f,14,.62f),

            "bolt"           => new(Cut.Bolt,   Cut.Nova,   0x72dfff,.66f,-.55f, .58f, 7,.29f),
            "chain"          => new(Cut.Bolt,   Cut.Bolt,   0x5caaff,.76f,-.22f,-.63f, 8,.34f),
            "field"          => new(Cut.Nova,   Cut.Bolt,   0x75eeff,.83f, .14f,1.18f,13,.66f),

            "ram"            => new(Cut.Flint,  Cut.Claw,   0xb6d5e0,.70f, .43f,-.81f, 9,.65f),
            "stone_skin"     => new(Cut.Flint,  Cut.Seal,   0xc3b292,.78f, .12f, .55f,13,.72f),
            "quake"          => new(Cut.Flint,  Cut.Bolt,   0xffb05f,.90f,1.57f,-.84f,14,.92f),

            "wolf_leap"      => new(Cut.Claw,   Cut.Vine,   0x82f299,.71f, .63f, .57f, 8,.44f),
            "bite"           => new(Cut.Claw,   Cut.Claw,   0xafffa1,.64f,1.31f,-.48f, 7,.39f),
            "pack_howl"      => new(Cut.Plume,  Cut.Vine,   0x9bfd83,.80f,1.55f, .69f,12),

            "piercing_arrow" => new(Cut.Ray,    Cut.Claw,   0x98f6df,.63f, .16f,-.51f, 7,.34f),
            "roll"           => new(Cut.Plume,  Cut.Sabre,  0x76ebc3,.58f, .61f,2.46f, 8),
            "tailwind"       => new(Cut.Plume,  Cut.Plume,  0xb2ffe0,.82f,-.31f,1.17f,13),

            "shadow_throw"   => new(Cut.Eclipse,Cut.Ray,    0xa570fa,.68f,-.43f,1.23f, 7,.24f),
            "mist_strike"    => new(Cut.Claw,   Cut.Plume,  0xce9bff,.76f, .51f,-1.28f, 9,.61f),
            "dissolve"       => new(Cut.Eclipse,Cut.Plume,  0x9971d8,.83f, .18f,-2.61f,12),

            "prayer"         => new(Cut.Seal,   Cut.Plume,  0xffe890,.56f, .21f, .53f,10),
            "ward"           => new(Cut.Seal,   Cut.Flint,  0x69daff,.69f,-.11f,-.43f,12),
            "gentle_word"    => new(Cut.Seal,   Cut.Ray,    0xffd77e,.72f, .78f,1.31f,11,.32f),

            "poison_thorn"   => new(Cut.Vine,   Cut.Ray,    0xa5f156,.61f,-.35f, .42f, 7,.21f),
            "binds"          => new(Cut.Vine,   Cut.Claw,   0x52ee9d,.67f, .80f,-.87f,11,.31f),
            "mire"           => new(Cut.Vine,   Cut.Eclipse,0x5ece83,.83f, .33f,1.68f,13,.27f),

            "hammer"         => new(Cut.Flame,  Cut.Flint,  0xff7930,.68f, .48f,-.66f, 8,.68f),
            "forge_heat"     => new(Cut.Flame,  Cut.Seal,   0xffae3e,.76f, .04f, .68f,11),
            "anvil"          => new(Cut.Flint,  Cut.Flame,  0xff6233,.88f,1.52f,-.59f,12,.86f),

            "spear_throw"    => new(Cut.Ray,    Cut.Flame,  0xffd474,.65f, .34f, .39f, 7,.42f),
            "shield_dash"    => new(Cut.Flint,  Cut.Ray,    0xffcc66,.73f,-.28f, .62f, 9,.69f),
            "warcry"         => new(Cut.Plume,  Cut.Flame,  0xffbc4d,.91f, .37f,-.86f,13),
            _=>default
        };

        // A cast can miss or be interrupted. Crest is the peak of its
        // origin ornament and never a predicted landing or damage event.
        // Confirmed contact triggers an independent effect at the victim.
        internal float GatherEnd=>Main switch
        {
            Cut.Flint or Cut.Seal => .235f,
            Cut.Bolt or Cut.Claw or Cut.Sabre => .142f,
            _ => .196f
        };
        internal float CrestStart=>.415f+.04f*Force;
        internal float DriftStart=>.68f+.018f*((int)Edge%4);
        internal Stage Phase(float ticks)
        {
            if(!Valid || !(ticks>=0 && ticks<Duration))return Stage.Rest;
            float t=ticks/Duration;
            return t<GatherEnd?Stage.Gather:t<CrestStart?Stage.Release:t<DriftStart?Stage.Crest:Stage.Drift;
        }

        // Lateral poses are expressed in glyph radii, in the camera plane.
        // Curl is the additional torsion at release (radians). Four smooth
        // segments let an axe recoil, an arrow snap and a prayer rise on
        // different paths without manufacturing a projectile direction.
        internal readonly struct Gesture
        {
            internal readonly float Start,Windup,Open,Settle,Curl;
            internal Gesture(float start,float windup,float open,float settle,float curl)
            { Start=start;Windup=windup;Open=open;Settle=settle;Curl=curl; }

            internal float Offset(float draw,float release,float peak,float drift)=>
                Start*(1f-draw)+Windup*(draw-release)+Open*(release-peak)+Settle*(peak-drift);
        }
        internal static Gesture Hand(string clip)=>clip switch
        {
            "sun_dart"       => new(-.07f,-.21f, .32f, .08f, .06f),
            "sidestep"       => new( .21f, .34f,-.42f,-.33f,-.19f),
            "volley"         => new(-.33f,-.08f, .17f,-.14f, .31f),

            "rush"           => new( .03f,-.26f, .43f, .28f, .27f),
            "cross_cut"      => new(-.41f, .27f,-.32f, .22f,-.78f),
            "last_edge"      => new( .45f, .23f,-.52f,-.11f, .97f),

            "star"           => new(-.22f, .04f, .28f,-.21f, .38f),
            "weave"          => new( .22f,-.35f, .37f,-.28f,-.43f),
            "black_hole"     => new(-.42f, .14f,-.11f, .03f, .71f),

            "bolt"           => new(-.11f, .24f,-.25f, .12f,-.33f),
            "chain"          => new( .40f,-.43f, .26f,-.17f, .49f),
            "field"          => new( .27f,-.28f, .12f,-.07f,-.21f),

            "ram"            => new( .00f,-.38f, .49f, .16f, .12f),
            "stone_skin"     => new( .25f, .12f, .02f, .00f,-.08f),
            "quake"          => new( .05f,-.16f, .19f,-.06f, .17f),

            "wolf_leap"      => new( .13f,-.28f, .38f, .17f,-.30f),
            "bite"           => new(-.36f, .32f,-.07f, .04f, .46f),
            "pack_howl"      => new(-.09f, .13f,-.02f, .00f,-.16f),

            "piercing_arrow" => new( .18f,-.39f, .40f, .29f, .04f),
            "roll"           => new( .38f, .22f,-.26f,-.42f,1.04f),
            "tailwind"       => new(-.49f,-.29f, .08f, .41f,-.46f),

            "shadow_throw"   => new( .16f, .29f,-.36f,-.15f,-.44f),
            "mist_strike"    => new(-.53f, .30f,-.44f, .31f, .60f),
            "dissolve"       => new( .17f,-.15f, .17f,-.39f,-.49f),

            "prayer"         => new(-.23f,-.08f, .03f, .00f, .09f),
            "ward"           => new( .31f,-.12f, .09f, .01f,-.12f),
            "gentle_word"    => new(-.16f, .13f,-.11f, .14f, .21f),

            "poison_thorn"   => new(-.17f,-.33f, .33f, .23f, .39f),
            "binds"          => new( .33f,-.24f, .17f,-.11f,-.55f),
            "mire"           => new(-.20f, .10f,-.24f, .08f, .67f),

            "hammer"         => new( .06f,-.35f, .43f, .07f,-.68f),
            "forge_heat"     => new( .10f,-.08f, .13f,-.09f, .28f),
            "anvil"          => new(-.11f, .32f,-.21f, .01f,-.53f),

            "spear_throw"    => new( .11f,-.48f, .51f, .22f, .10f),
            "shield_dash"    => new(-.09f,-.26f, .36f, .23f,-.22f),
            "warcry"         => new( .24f,-.05f, .04f,-.01f, .16f),
            _=>default
        };

        // Every hero has one stable school. A concealed cast has no clip
        // and must never acquire a symbolic colour or a named silhouette.
        internal static School SchoolOf(string clip)=>clip switch
        {
            "sun_dart" or "sidestep" or "volley" => School.Sun,
            "rush" or "cross_cut" or "last_edge" => School.Steel,
            "star" or "weave" or "black_hole" => School.Star,
            "bolt" or "chain" or "field" => School.Storm,
            "ram" or "stone_skin" or "quake" => School.Bastion,
            "wolf_leap" or "bite" or "pack_howl" => School.Pack,
            "piercing_arrow" or "roll" or "tailwind" => School.Wind,
            "shadow_throw" or "mist_strike" or "dissolve" => School.Mist,
            "prayer" or "ward" or "gentle_word" => School.Prayer,
            "poison_thorn" or "binds" or "mire" => School.Bloom,
            "hammer" or "forge_heat" or "anvil" => School.Forge,
            "spear_throw" or "shield_dash" or "warcry" => School.Eagle,
            _=>School.Unknown
        };

        // Ranking is computed only on a visibility-filtered event. Hard
        // hazards touching this seat and unknown incoming effects go first.
        internal static int Importance(bool hostile,bool local,bool target,bool control,bool hidden)=>
            target || hidden || (hostile && control)?0:hostile?1:local?2:control?3:4;

        internal static bool Pressured(int heroes,int effects)=>heroes>=6 || effects>=12;
        internal static int OrnamentCap(bool detailed,bool crowded,float tier)=>
            !detailed?(crowded?4:5):Math.Max(1,(int)Math.Ceiling((crowded?28f:50f)*tier));

        // A short inward gather, an accent at release, and a longer trail.
        // Tied to simulation age, so pauses and replay speeds retain the pose.
        internal float Intensity(float ticks)
        {
            if(!Valid || !(ticks>=0 && ticks<Duration))return 0;
            float u=ticks/Duration;
            float t=Math.Min(1f,(1f-u)/.72f);
            return (.41f+.59f*Math.Min(1f,u/.28f))*t*t*(3f-2f*t);
        }
    }
}
