using System;

namespace Rubezh.Preview
{
    // One recipe per animation clip. Timing here controls the ornament on the
    // caster's hands. It never schedules a hit, a projectile or a field pulse.
    internal readonly struct ArenaSkillLight
    {
        internal enum Cut { None=0, Ray=14, Claw, Nova, Bolt, Flint, Plume, Eclipse, Seal, Vine, Flame, Sabre }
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
