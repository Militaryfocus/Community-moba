using UnityEngine;
using Cut=Rubezh.Preview.ArenaSkillLight.Cut;
using School=Rubezh.Preview.ArenaSkillLight.School;
using Stage=Rubezh.Preview.ArenaSkillLight.Stage;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private bool CrowdedFight { get; set; }
        private int ornamentQuota=50;

        private void SetDensity(int actors,int visibleEffects)
        {
            CrowdedFight=ArenaSkillLight.Pressured(actors,visibleEffects) || fineLevels[2]==0 ||
                (fineLevels[2]==1 && (actors>=4 || visibleEffects>=5));
            ornamentQuota=ArenaSkillLight.OrnamentCap(RichLight,CrowdedFight,ArtParticles*FineDensity);
        }

        // Every motion is relative to the witnessed origin. Geometry is
        // evaluated in camera space or on the ground, never on a hidden
        // destination. No hit, stun or damage outcome is inferred here.
        private void CastSequence(Vector3 at,ArenaSkillLight art,string clip,Color shade,float age)
        {
            var stage=art.Phase(age);
            if(stage==Stage.Rest)return;
            float strength=art.Intensity(age);
            float t=age/art.Duration;
            float draw=Mathf.SmoothStep(0f,1f,t/art.GatherEnd);
            float throwOut=Mathf.SmoothStep(0f,1f,(t-art.GatherEnd)/(art.CrestStart-art.GatherEnd));
            float peak=Mathf.SmoothStep(0f,1f,(t-art.CrestStart)/(art.DriftStart-art.CrestStart));
            float fade=Mathf.Clamp01((t-art.DriftStart)/(1f-art.DriftStart));
            float angle=art.Tilt+(ArtMotion?art.Spin*t:0f);
            float size=art.Size*(.63f-.25f*draw+.75f*throwOut-.26f*peak-.42f*fade);
            var main=Inlay(art,shade,.71f);
            main.a=(CrowdedFight?.72f:.97f)*strength;
            float climb=.16f*throwOut+.22f*peak+.31f*fade;
            if(ArtMotion)
            {
                var path=ArenaSkillLight.Hand(clip);
                float slide=path.Offset(draw,throwOut,peak,fade)*art.Size;
                at+=Vector3.up*climb+rayRight*slide;
                angle+=path.Curl*(throwOut-peak-.35f*(draw-throwOut));
            }
            if(CrowdedFight)size*=.76f;
            // Small devices keep a single identifying silhouette through
            // all four phases. The central sign never tracks the target.
            Motif(at,stage==Stage.Drift?art.Edge:art.Main,main,size,angle);
            if(!RichLight || !ArtMotion || !MotifRoom || CrowdedFight)return;
            var edge=Inlay(art,shade,.37f);
            edge.a=.87f*strength;
            float spread=art.Size*(.93f-.69f*draw+.59f*throwOut+.26f*peak+.35f*fade);
            var axis=rayRight*Mathf.Cos(angle)+rayUp*Mathf.Sin(angle);
            var across=rayUp*Mathf.Cos(angle)-rayRight*Mathf.Sin(angle);
            if(stage==Stage.Gather || stage==Stage.Release)
            {
                // Inward, then two slivers carried by the release.
                for(int s=-1;s<=1;s+=2)
                {
                    var q=at+axis*(s*spread);
                    Motif(q,art.Edge,edge,art.Size*(.22f+.16f*draw+.07f*throwOut),
                        angle+s*(1.12f+.73f*draw));
                    if(stage==Stage.Release)
                        Filament(q-axis*(s*.41f*throwOut),q,edge,.008f,.061f);
                }
                return;
            }
            if(stage==Stage.Crest)
            {
                // School-specific punctuation at the crest. This runs for
                // self buffs and misses too, without a false contact bloom.
                Flourish(at,clip,art,edge,axis,across,angle,peak);
                return;
            }
            // The afterimage fractures into three fragments and falls away.
            for(int k=-1;k<=1 && MotifRoom;k++)
            {
                float side=k*(.43f+.41f*fade);
                var flake=at+axis*(side*art.Size)+across*((k==0?.58f:-.36f)*spread);
                flake-=Vector3.up*(fade*fade*(.51f+.13f*k));
                Motif(flake,art.Main,edge,art.Size*(.31f-.20f*fade),angle+k*fade);
            }
        }

        private void Flourish(Vector3 at,string clip,ArenaSkillLight art,Color tint,
            Vector3 axis,Vector3 across,float angle,float t)
        {
            float r=art.Size;
            float wide=.63f+.34f*t;
            // Small casts use a single point of focus. Paired blades,
            // opening fans and closing jaws have distinct pivots. A wide
            // silhouette appears only over the already witnessed hand.
            switch(clip)
            {
                case "sun_dart":
                    Motif(at-axis*(.35f*r),Cut.Corona,tint,.64f*r,angle);
                    Motif(at+axis*(r*wide),Cut.Ray,tint,r*.82f,angle+1.57f);
                    break;
                case "sidestep":
                    for(int i=1;i<=3;i++)
                        Motif(at-rayRight*(i*r*(.23f+.13f*t))+rayUp*((i-2)*.23f),
                            Cut.Plume,tint,r*(.74f-.12f*i),angle+.31f*i);
                    break;
                case "volley":
                    Motif(at,Cut.Corona,tint,r*(1.21f-.28f*t),angle*.49f);
                    for(int s=-1;s<=1;s+=2)
                        Motif(at+axis*(r*s*wide),Cut.Ray,tint,r*.45f,angle+1.57f);
                    break;
                case "rush":
                    for(int s=-1;s<=1;s+=2)
                        Motif(at+across*(r*s*.32f),Cut.Sabre,tint,r*.82f,angle+1.56f-s*.18f*t);
                    break;
                case "cross_cut":
                    for(int s=-1;s<=1;s+=2)
                        Motif(at+axis*(s*r*(.26f-.35f*t)),Cut.Mirror,tint,r*.96f,s*.79f);
                    break;
                case "last_edge":
                    for(int s=-1;s<=1;s+=2)
                        Motif(at+axis*(r*s*(wide-.19f)),Cut.Mirror,tint,r*.78f,angle+.8f*s);
                    break;
                case "star":
                case "weave":
                case "black_hole":
                {
                    bool weave=clip=="weave";
                    float orbit=clip=="black_hole"?1f-.62f*t:wide;
                    int count=weave?4:5;
                    for(int i=0;i<count && MotifRoom;i++)
                    {
                        float a=angle+i*(6.283185f/count)+t*.94f;
                        var p=at+(axis*Mathf.Cos(a)+across*((weave?.86f:.48f)*Mathf.Sin(a)))*r*orbit;
                        Motif(p,weave?Cut.Ray:Cut.Nova,tint,r*(i==0?.38f:.23f),a*.42f);
                    }
                    break;
                }
                case "bolt":
                    for(int s=-1;s<=1;s+=2)
                        Motif(at+axis*(r*.39f*s),Cut.Ray,tint,r*.57f,angle+.41f*s);
                    break;
                case "chain":
                case "field":
                {
                    int count=clip=="chain"?2:3;
                    for(int i=0;i<count && MotifRoom;i++)
                    {
                        float a=angle+i*(6.283185f/count);
                        var end=at+(rayUp*Mathf.Sin(a)+rayRight*Mathf.Cos(a))*wide*r;
                        var joint=Vector3.Lerp(at,end,.5f)+across*(.17f*Mathf.Sin(i+t*8f));
                        Filament(at,joint,tint,.061f,.023f);
                        Filament(joint,end,tint,.019f,.04f);
                        Motif(end,count==2?Cut.Nova:Cut.Bolt,tint,.32f*r,a);
                    }
                    break;
                }
                case "ram":
                    for(int s=-1;s<=1;s+=2)
                        Motif(at+rayRight*(r*.47f*s)+rayUp*.15f,Cut.Claw,tint,r*.85f,s*(1.18f+.6f*t));
                    break;
                case "stone_skin":
                    Motif(at,Cut.Seal,tint,1.08f*r,-angle);
                    for(int s=-1;s<=1;s+=2)
                        Motif(at+rayRight*(s*r*(.82f-.39f*t)),Cut.Obelisk,tint,r*.74f,s*.14f);
                    break;
                case "quake":
                    for(int k=-1;k<=1;k++)
                    {
                        var p=at+rayRight*(k*r*wide)-Vector3.up*(k==0?.04f:.25f);
                        Motif(p,Cut.Obelisk,tint,r*(k==0?.64f:.49f),-.56f*k*t);
                    }
                    break;
                case "wolf_leap":
                    for(int s=-1;s<=1;s+=2)
                        Motif(at+rayRight*(s*.38f)+rayUp*(s*.13f),Cut.Claw,tint,r*.82f,angle+.16f*s);
                    break;
                case "bite":
                    for(int s=-1;s<=1;s+=2)
                        Motif(at+rayRight*(s*r*(.72f-.55f*t)),Cut.Mirror,tint,r*.71f,s*.32f);
                    break;
                case "pack_howl":
                    Motif(at+rayUp*(.18f+.22f*t),Cut.Wolf,tint,r*1.22f,.1f-.16f*t);
                    break;
                case "piercing_arrow":
                    Motif(at-axis*(r*.41f),Cut.Fan,tint,.78f*r,angle+3.14f);
                    Motif(at+axis*(r*wide),Cut.Mirror,tint,r*.53f,angle+1.57f);
                    break;
                case "roll":
                    for(int i=0;i<3;i++)
                    {
                        float a=angle+i*2.094395f;
                        Motif(at+(axis*Mathf.Cos(a)+across*Mathf.Sin(a))*r*.77f,Cut.Plume,tint,r*.58f,a);
                    }
                    break;
                case "tailwind":
                    for(int i=-1;i<=1;i++)
                        Motif(at+rayUp*(i*.36f)+rayRight*(r*t*(.5f-i*i)),Cut.Wisp,tint,r*.87f,-.2f*i);
                    break;
                case "shadow_throw":
                    Motif(at+axis*(r*wide),Cut.Sabre,tint,r*.93f,angle+1.57f);
                    break;
                case "mist_strike":
                    for(int s=-1;s<=1;s+=2)
                        Motif(at+axis*(r*s*wide)+rayUp*(s*.22f),Cut.Wisp,tint,r*.61f,angle*.39f*s);
                    break;
                case "dissolve":
                    for(int i=-1;i<=1;i++)
                        Motif(at+rayRight*(i*r*wide)+rayUp*(.23f*i*i),Cut.Wisp,tint,r*(.87f-.22f*t),i*.46f);
                    break;
                case "prayer":
                    for(int i=0;i<3;i++)
                        Motif(at+rayUp*((i-1)*r*wide),Cut.Seal,tint,r*(.27f+.13f*i),angle+.27f*i);
                    break;
                case "ward":
                    for(int s=-1;s<=1;s+=2)
                        Motif(at+rayRight*(s*r*.6f),Cut.Flint,tint,r*.81f,s*(.42f-.38f*t));
                    break;
                case "gentle_word":
                    Motif(at+rayUp*(.17f+.45f*t),Cut.Corona,tint,r*.86f,angle);
                    for(int s=-1;s<=1;s+=2)
                        Motif(at+rayRight*(s*r*.71f),Cut.Plume,tint,r*.62f,s*.92f);
                    break;
                case "poison_thorn":
                    Motif(at+axis*(.64f*r),Cut.Mirror,tint,r*.72f,angle+1.57f);
                    Motif(at-axis*(.42f*r),Cut.Petal,tint,r*.55f,angle);
                    break;
                case "binds":
                    for(int s=-1;s<=1;s+=2)
                        Motif(at+rayRight*(s*r*(.74f-.56f*t)),Cut.Vine,tint,r*.82f,s*angle);
                    break;
                case "mire":
                    for(int i=0;i<5 && MotifRoom;i++)
                    {
                        float a=angle+i*1.256637f;
                        var p=at+(rayUp*Mathf.Cos(a)-rayRight*Mathf.Sin(a))*(r*wide*.62f);
                        Motif(p,Cut.Petal,tint,r*.51f,a);
                    }
                    break;
                case "hammer":
                    Motif(at+rayUp*.27f,Cut.Flint,tint,r*.86f,1.57f-.28f*t);
                    Motif(at-rayUp*.23f,Cut.Mirror,tint,.71f*r,-.28f*t);
                    break;
                case "forge_heat":
                    for(int i=-1;i<=1;i++)
                        Motif(at+rayRight*(i*r*wide*.7f)+rayUp*r*(.37f-.19f*i*i),
                            Cut.Flame,tint,r*(i==0?.71f:.47f),i*(.18f+.3f*t));
                    break;
                case "anvil":
                    for(int s=-1;s<=1;s+=2)
                    {
                        Motif(at+rayRight*(s*r*wide),Cut.Flame,tint,r*.67f,-s*.59f);
                        Motif(at+rayRight*(s*r*.36f)+rayUp*.41f,Cut.Nova,tint,r*.32f,angle);
                    }
                    break;
                case "spear_throw":
                    Motif(at+axis*(r*.68f),Cut.Mirror,tint,.84f*r,angle+1.57f);
                    Motif(at-axis*(r*.38f),Cut.Flame,tint,.51f*r,angle-1.57f);
                    break;
                case "shield_dash":
                    Motif(at,Cut.Seal,tint,.94f*r,angle);
                    for(int s=-1;s<=1;s+=2)
                        Motif(at+rayRight*(s*r*wide),Cut.Ray,tint,.72f*r,s*.47f);
                    break;
                case "warcry":
                    for(int s=-1;s<=1;s+=2)
                        Motif(at+rayRight*(s*r*.78f),Cut.Fan,tint,r*.83f,s>0?.27f:2.87f);
                    break;
            }
        }

        // The motif is bound to the recalling hero's public first clip.
        // No cache: interruption, death or a redacted snapshot clears all
        // personal geometry immediately. Durations use the real recall.
        private void Homeward(Vector3 at,float phase,string clip,float radius)
        {
            if(!(phase>=0f && phase<=1f) || !MotifRoom)return;
            var school=ArenaSkillLight.SchoolOf(clip);
            if(school==School.Unknown)return;
            var recipe=ArenaSkillLight.For(clip);
            float open=Mathf.SmoothStep(0f,1f,phase*4f);
            float shut=Mathf.SmoothStep(0f,1f,(phase-.71f)/.29f);
            float wave=phase*6.283185f;
            float span=radius*(.54f+.54f*open-.46f*shut);
            var center=at+Vector3.up*(.83f+.88f*shut);
            var ink=Inlay(recipe,Color.white,.93f);
            ink.a=.74f*open*(1f-.33f*shut);
            var hot=Color.Lerp(ink,Color.white,.39f);hot.a=ink.a;
            if(!RichLight || !ArtMotion || CrowdedFight)
            {
                Motif(center+rayUp*.61f,recipe.Main,ink,.42f+.18f*open,recipe.Tilt);
                return;
            }
            switch(school)
            {
                case School.Bastion:
                    // Four shutters form an enclosing stone reliquary.
                    for(int i=0;i<4;i++)
                    {
                        var dir=Heading17(1.570796f*i+.78f);
                        var p=at+dir*span+Vector3.up*((.57f+.13f*(i%2))*open+.39f*shut);
                        Motif(p,Cut.Obelisk,ink,.91f*open,.13f*Mathf.Sin(i+wave));
                        Motif(p+Vector3.up*.71f,Cut.Flint,hot,.29f,1.57f);
                    }
                    break;
                case School.Eagle:
                    Motif(center+rayUp*.26f,Cut.Corona,ink,1.26f*open,wave*.32f);
                    for(int s=-1;s<=1;s+=2)
                        Motif(center+rayRight*(s*span),Cut.Fan,hot,.96f*open,s>0?.23f:2.91f);
                    Motif(center,Cut.Seal,hot,.72f*open,0f);
                    break;
                case School.Mist:
                    for(int i=0;i<7;i++)
                    {
                        float u=Mathf.Repeat(phase*1.75f+i*.381966f,1f);
                        var wing=ink;wing.a*=4f*u*(1f-u);
                        var p=at+Heading17(i*2.39f+wave)*(span*(.88f+.44f*u))+Vector3.up*(u*2.3f);
                        Motif(p,Cut.Wisp,wing,.49f+.15f*u,.48f*Mathf.Sin(i+u*5f));
                    }
                    break;
                case School.Star:
                {
                    var prev=center;
                    for(int i=0;i<6;i++)
                    {
                        float a=i*2.513274f+wave*.44f;
                        var next=center+(rayRight*Mathf.Cos(a)+rayUp*Mathf.Sin(a))*(span*1.17f);
                        if(i>0)Filament(prev,next,ink,.014f,.018f);
                        if(i<5)Motif(next,Cut.Nova,hot,.24f+.16f*shut,a*.25f);
                        prev=next;
                    }
                    break;
                }
                case School.Storm:
                    for(int i=-1;i<=1;i++)
                    {
                        var high=at+Vector3.up*3.48f+rayRight*(i*span);
                        var middle=at+Vector3.up*1.68f+rayRight*(i*span*.76f+.24f*Mathf.Sin(i+wave*4f));
                        var low=at+rayRight*(i*span*.41f);
                        Filament(high,middle,ink,.027f,.095f);
                        Filament(middle,low,hot,.07f,.022f);
                        Motif(middle,Cut.Bolt,hot,.57f,0f);
                    }
                    break;
                case School.Pack:
                    Motif(center+rayUp*(.36f+.15f*Mathf.Sin(wave)),Cut.Wolf,ink,1.37f*open,0);
                    for(int i=-1;i<=1;i++)
                        Motif(center-rayUp*.46f+rayRight*(i*.34f),Cut.Claw,hot,.32f,.39f);
                    break;
                case School.Wind:
                    for(int i=0;i<8;i++)
                    {
                        float u=Mathf.Repeat(phase*2f+.125f*i,1);
                        var feather=ink;feather.a*=4f*u*(1f-u);
                        var p=at+Heading17(wave*2f+i*1.57f)*(span*(1f-.41f*u))+Vector3.up*(2.32f*u);
                        Motif(p,Cut.Plume,feather,.35f+.24f*u,-.47f+.82f*u);
                    }
                    break;
                case School.Sun:
                    for(int i=0;i<6;i++)
                    {
                        var p=at+Heading17(wave*2+i*1.0472f)*span;
                        Motif(p+Vector3.up*(.27f+.27f*i),Cut.Petal,ink,.36f,i+wave);
                        if((i&1)==0)Motif(p+Vector3.up,Cut.Sabre,hot,.49f,wave+.36f*i);
                    }
                    break;
                case School.Bloom:
                    for(int i=0;i<7;i++)
                    {
                        float a=i*.897598f+wave*.19f;
                        var petal=at+Heading17(a)*(span*.78f)+Vector3.up*(.39f+.32f*shut);
                        Motif(petal,Cut.Petal,ink,.85f*open,Mathf.Cos(a)*(.92f-.69f*shut));
                    }
                    Motif(center,Cut.Vine,hot,.69f*open,.21f);
                    break;
                case School.Forge:
                    GroundLight(at,ink,span*1.31f,.71f,Accent.Fault,wave*.25f);
                    for(int i=0;i<6;i++)
                    {
                        float a=1.047197f*i;
                        float h=.41f+shut*.82f+.15f*Mathf.Sin(a+wave*3f);
                        Motif(at+Heading17(a)*span+Vector3.up*h,Cut.Flame,ink,h+.12f,.09f*Mathf.Sin(wave+i));
                    }
                    break;
                case School.Prayer:
                    for(int i=0;i<6;i++)
                    {
                        float u=Mathf.Repeat(phase*1.8f+.166667f*i,1);
                        var p=at+Vector3.up*(u*1.75f)+Vector3.forward*((u-.34f)*.96f);
                        float reach=.78f-.46f*u;
                        var step=ink;step.a*=4f*u*(1f-u);
                        Filament(p-rayRight*reach,p+rayRight*reach,step,.082f,.082f);
                        Motif(p,Cut.Seal,step,.27f,.78f);
                    }
                    break;
                case School.Steel:
                    for(int i=-2;i<=2;i++)
                    {
                        float a=i*(.18f+.09f*Mathf.Sin(wave));
                        var p=center+rayRight*(i*span*.56f)+rayUp*(.13f*(2-Mathf.Abs(i)));
                        Motif(p,Cut.Mirror,(i&1)==0?hot:ink,.95f*open,-a);
                    }
                    break;
            }
        }
    }
}
