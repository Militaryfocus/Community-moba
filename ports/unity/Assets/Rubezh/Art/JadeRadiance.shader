Shader "Rubezh/JadeRadiance"
{
    SubShader
    {
        Tags { "Queue"="Transparent+15" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            Cull Off ZWrite Off ZTest LEqual
            // Preserve additive glints (zero coverage), let solid facets shade bright ground.
            Blend One OneMinusSrcAlpha
            ColorMask RGB
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            struct App
            {
                float4 vertex : POSITION;
                half4 color : COLOR;
                float3 uv : TEXCOORD0;
            };
            struct Data
            {
                float4 position : SV_POSITION;
                half4 tint : COLOR;
                half3 uv : TEXCOORD0;
            };
            Data vert(App i)
            {
                Data o;
                o.position=UnityObjectToClipPos(i.vertex);
                o.tint=i.color;
                o.uv=i.uv;
                return o;
            }
            half4 frag(Data i) : SV_Target
            {
                half2 p=abs(i.uv.xy);
                half falloff=saturate(1.0h-dot(p,p));
                half light;
                half cover=0.0h;
                if(i.uv.z<.5h)
                {
                    half hot=falloff*falloff;
                    half star=saturate(1.0h-24.0h*p.x*p.y)*falloff;
                    light=.34h*hot+.72h*hot*hot*hot+.48h*star*star;
                }
                else if(i.uv.z<1.5h)
                {
                    // Ribbon UVs run from 0 to 1 along a curved blade path.
                    half body=saturate(1.0h-p.y);
                    half edge=saturate(1.0h-abs(i.uv.y-.18h)*4.0h);
                    half gate=saturate(min(p.x,1.0h-p.x)*8.0h);
                    light=gate*(body*body+.32h*edge*edge);
                    cover=.23h*gate*saturate(1.0h-abs(p.y-.59h)*2.6h);
                }
                else if(i.uv.z<2.5h)
                {
                    // A soft shaft between the tree canopy and the ground.
                    half band=saturate(1.0h-p.x*p.x);
                    light=band*band*saturate(1.0h-p.y*p.y);
                }
                else if(i.uv.z<3.5h)
                {
                    half d=abs(dot(p,p)-.51h);
                    half edge=saturate(1.0h-14.0h*d);
                    half glow=saturate(1.0h-3.0h*d);
                    light=.78h*edge*edge+.24h*glow*glow;
                }
                else if(i.uv.z<4.5h)
                {
                    // Tapered shard: keep the longitudinal ridge hot and
                    // the outer facets quiet at oblique camera angles.
                    half ridge=saturate(1.0h-p.x-p.y);
                    half facet=saturate(ridge*5.0h);
                    light=facet*(.33h+.42h*step(0.0h,i.uv.y))+.64h*ridge*ridge;
                }
                else if(i.uv.z>13.5h)
                {
                    // UV.z = ArenaSkillLight.Cut. Work in signed card
                    // coordinates for curved edges and the bevel on one side.
                    half x=i.uv.x;
                    half y=i.uv.y;
                    half shape=i.uv.z;
                    half wick=1.0h-p.y;
                    half halo=falloff*falloff;
                    if(shape<14.5h)
                    {
                        // Ray. Split spear with two shorter satellite tines.
                        half spur=abs(p.x-.28h+.24h*y);
                        half ridge=saturate(1.0h-6.0h*p.x-.72h*p.y);
                        half tine=saturate(1.0h-10.0h*spur-1.42h*p.y);
                        light=1.86h*ridge+.95h*tine+.47h*halo;
                        cover=.68h*saturate(1.0h-4.1h*p.x)*wick;
                    }
                    else if(shape<15.5h)
                    {
                        // Claw. Stagger the roots of three curved incisions.
                        half cut=x-.44h*y*y+.13h;
                        half middle=abs(cut);
                        half scratch=min(middle,abs(middle-.36h)+.026h);
                        half edge=saturate(1.0h-6.9h*scratch-.94h*p.y);
                        light=1.47h*edge+.37h*halo;
                        cover=.91h*saturate(1.0h-4.1h*scratch)*wick;
                    }
                    else if(shape<16.5h)
                    {
                        // Nova. A faceted centre and four diffraction spikes.
                        half crossRay=saturate(1.0h-25.0h*p.x*p.y)*falloff;
                        half diagonal=saturate(1.0h-9.0h*abs(p.x-p.y))*halo;
                        half gem=saturate(2.6h-5.0h*(p.x+p.y));
                        light=1.21h*crossRay+.82h*diagonal+.89h*gem;
                        cover=.84h*gem;
                    }
                    else if(shape<17.5h)
                    {
                        // Bolt. Asymmetric, angular fork with a hot elbow.
                        half elbow=abs(y+.16h);
                        half spine=abs(x+.52h*y-.84h*elbow+.77h*abs(y-.29h)-.10h);
                        half fork=abs(x-.18h+.58h*abs(y+.57h))+.58h*max(.0h,y+.07h);
                        half bolt=min(spine,fork+.036h);
                        light=1.81h*saturate(1.0h-7.7h*bolt)+.42h*halo;
                        cover=.79h*saturate(1.0h-4.2h*bolt);
                    }
                    else if(shape<18.5h)
                    {
                        // Flint. Chipped hexagon with a deep central fault.
                        half distanceToRim=min(.68h-p.x+.12h*y,.82h-p.y-.51h*p.x);
                        half jewel=saturate(13.0h*distanceToRim);
                        half fault=x+.38h*abs(y-.14h)-.19h;
                        half vein=saturate(1.0h-11.0h*abs(fault));
                        half bevel=saturate(1.0h-6.8h*distanceToRim);
                        light=jewel*(.21h+.32h*step(.0h,fault)+.91h*vein+.69h*bevel);
                        cover=.91h*jewel;
                    }
                    else if(shape<19.5h)
                    {
                        // Plume. Curved shaft and hand-cut vanes.
                        half shaft=abs(x-.32h*y*y+.09h);
                        half notch=abs(abs(y-.61h*shaft+.22h)-.28h);
                        half vane=saturate(1.0h-12.0h*notch);
                        half leaf=saturate(3.0h-5.4h*shaft-2.7h*p.y);
                        light=leaf*(.37h+.57h*vane+1.04h*saturate(1.0h-9.4h*shaft));
                        cover=leaf*.74h;
                    }
                    else if(shape<20.5h)
                    {
                        // Eclipse. A brilliant inner crescent shades a dark disc.
                        half hollow=.57h-dot(p,p);
                        half crescent=min(hollow,.26h+.81h*x-hollow);
                        half moon=saturate(9.0h*crescent);
                        half penumbra=saturate(1.0h-8.8h*abs(hollow));
                        light=moon*(1.37h-1.71h*crescent)+.64h*penumbra;
                        cover=.88h*saturate(10.0h*hollow);
                    }
                    else if(shape<21.5h)
                    {
                        // Seal. A double lozenge with four detached corners.
                        half diamond=p.x+p.y*.86h;
                        half trim=abs(diamond-.63h);
                        half inset=abs(diamond-.41h);
                        half band=saturate(1.0h-9.3h*min(trim,inset+.04h));
                        half core=saturate(1.0h-3.1h*diamond);
                        light=1.29h*band+1.47h*core+.17h*halo;
                        cover=.66h*saturate(4.0h-5.9h*diamond);
                    }
                    else if(shape<22.5h)
                    {
                        // Vine. Two thorn pairs branch from a winding stem.
                        half offset=x-.85h*y*(.66h-y*y);
                        half bend=abs(offset);
                        half spine=saturate(1.0h-8.2h*bend);
                        half thorn=saturate(1.0h-6.8h*abs(abs(y-.91h*bend+.18h)-.29h)-1.12h*bend);
                        light=1.24h*max(spine,thorn)+.32h*halo;
                        cover=.76h*saturate(2.1h*max(spine,thorn));
                    }
                    else if(shape<23.5h)
                    {
                        // Flame. Three tongues with a pale root and bent tip.
                        half coil=x+.41h*y-.65h*y*y+.08h;
                        half centre=saturate(1.28h-3.1h*abs(coil)-.95h*y-.84h*y*y);
                        half fringe=saturate(1.0h-6.7h*abs(abs(coil)-.48h)-1.23h*p.y);
                        light=1.53h*centre*centre+.87h*fringe+.22h*halo;
                        cover=.75h*max(centre,fringe);
                    }
                    else if(shape<24.5h)
                    {
                        // Sabre. A hollow backswept arc, a split polished
                        // edge and a fading hairline behind the blade.
                        half arc=x+.79h*y*y-.31h;
                        half steel=saturate(1.0h-4.1h*abs(arc)-.89h*y*y);
                        half ridge=saturate(1.0h-12.6h*abs(arc-.052h)-.48h*p.y);
                        half echo=saturate(1.0h-13.4h*abs(arc+.42h)-1.21h*p.y);
                        light=steel*.79h+ridge*1.12h+echo*.84h;
                        cover=.84h*saturate(steel*1.51h+echo);
                    }
                    else if(shape<25.5h)
                    {
                        // Lupine mask. Keep dark cheeks, a V-shaped brow,
                        // raised ears and separate luminous eye slits.
                        half ear=min(.29h-abs(p.x-.413h-.31h*y)-.27h*y,y-.14h);
                        half crown=min(.61h+.51h*y-p.x,.58h-.43h*p.x-y);
                        half chin=min(y+.78h,.48h+y*.42h-p.x);
                        half head=max(min(crown,chin),ear);
                        half brow=abs(y+.12h-.47h*p.x);
                        half eye=saturate(1.71h-17.2h*brow-5.0h*abs(.24h-p.x));
                        half ivory=saturate(1.0h-16.0h*abs(head-.032h));
                        half muzzle=saturate(1.0h-14.0h*abs(p.x+y*.25h)-2.5h*abs(y+.41h));
                        cover=.88h*saturate(head*20.0h);
                        light=ivory+1.6h*eye+.84h*muzzle+cover*(.18h+.46h*y*y)+.12h*halo;
                    }
                    else if(shape<26.5h)
                    {
                        // Open fan. Three split pinions meet at the joint.
                        half along=x+.38h;
                        half vane=y-.23h*x;
                        half feather0=abs(vane-.54h*along);
                        half feather1=abs(vane-.23h*along+.07h);
                        half feather2=abs(vane+.12h*along+.14h);
                        half d=min(feather0,min(feather1,feather2));
                        half quill=saturate(1.2h-4.8h*abs(vane+.08h)-2.4h*abs(along));
                        half pen=saturate(1.65h-12.0h*d-.77h*abs(x))*saturate(along*6.8h);
                        light=.91h*pen+quill+.59h*saturate(pen*3.1h-.5h)*saturate(1.0h-d*21.0h);
                        cover=.85h*max(pen,quill);
                    }
                    else if(shape<27.5h)
                    {
                        // Interlocking stone leaves with a lit inner edge.
                        half slab=min(.42h-p.x,.91h-.65h*p.x-p.y);
                        half core=saturate(slab*19.0h);
                        half lip=saturate(1.0h-18.0h*abs(slab-.046h));
                        half chisel=saturate(1.0h-12.0h*abs(p.x+.70h*p.y-.31h));
                        half side=saturate(.49h+.78h*x+.27h*y);
                        light=core*(.14h+.46h*side+.79h*lip+chisel*.78h);
                        cover=core*.94h;
                    }
                    else if(shape<28.5h)
                    {
                        // A single curved lotus petal. Broad lower half,
                        // crisp central vein, and a contrasting outer edge.
                        half u=x-.21h*(1.0h-p.y*p.y);
                        half leaf=.41h-.47h*y*y-.13h*y-abs(u);
                        half face=saturate(15.0h*leaf);
                        half curl=saturate(1.0h-15.0h*abs(leaf-.05h));
                        half vein=saturate(1.0h-13.0h*abs(u));
                        light=face*(.39h+.64h*vein+.53h*curl+.33h*y+.26h*step(0.0h,u));
                        cover=.81h*face;
                    }
                    else if(shape<29.5h)
                    {
                        // Winged shade with negative space beneath the tips.
                        half sweep=.56h*p.x-.33h*p.x*p.x;
                        half wing=y-sweep-.35h*p.x*p.x;
                        half split=.36h*abs(p.x-.42h);
                        half cloak=min(.86h-p.x,min(.20h-wing,.25h+wing-.65h*split));
                        half body=saturate(6.0h*cloak);
                        half claw=saturate(1.0h-15.0h*abs(wing-.13h));
                        light=body*(.19h+.98h*claw+.45h*saturate(1.0h-7.5h*p.x));
                        cover=.93h*body;
                    }
                    else if(shape<30.5h)
                    {
                        // Eight-pointed corona built without angular functions.
                        half ray=min(min(p.x,p.y),.707h*abs(p.x-p.y));
                        half angle=min(abs(.924h*p.x-.383h*p.y),abs(.383h*p.x-.924h*p.y));
                        half body=saturate(13.0h*(.21h-dot(p,p)));
                        half ring=saturate(1.0h-17.0h*abs(.15h-dot(p,p)));
                        half spike=saturate(1.0h-12.0h*ray-1.11h*dot(p,p));
                        light=.19h*body+1.26h*ring+1.55h*spike+.68h*saturate(1.0h-17.0h*angle-1.82h*dot(p,p));
                        cover=.73h*body;
                    }
                    else
                    {
                        // Split blade reflection. Wide facets survive scale-down.
                        half blade=min(.31h-p.x,.80h-p.y-1.43h*p.x);
                        half bevel=saturate(1.0h-20.0h*abs(blade-.038h));
                        half pane=saturate(21.0h*blade);
                        half rim=saturate(1.0h-18.0h*abs(p.x-.038h));
                        light=pane*(.29h+.87h*bevel+.55h*step(0.0h,x)+.63h*rim);
                        cover=.91h*pane;
                    }
                    half feather=saturate(6.7h*falloff);
                    light*=feather;
                    cover*=feather;
                }
                else if(i.uv.z>8.5h)
                {
                    // Analytic light and debris, in the same transparent pass.
                    // See SkirmishView.Accent for the matching UV.z values.
                    half x=i.uv.x;
                    half y=i.uv.y;
                    if(i.uv.z<9.5h)
                    {
                        // Diffuse ground bounce. No edge that resembles a
                        // cast radius, and no screen-space blur or sampling.
                        half pool=falloff*falloff;
                        light=pool*(.48h+.52h*pool);
                    }
                    else if(i.uv.z<10.5h)
                    {
                        // World-space column. X measures height, Y the width.
                        // A broad scattering lobe and three narrow light veins.
                        half haze=saturate(1.0h-y*y);
                        half crown=saturate(1.0h-x*x);
                        half core=saturate(1.0h-p.y*4.7h);
                        half vein=saturate(1.0h-abs(p.y-.52h-.13h*y)*9.0h);
                        half baseFade=saturate(x*13.0h);
                        light=baseFade*crown*crown*(.35h*haze*haze+.54h*core*core+.33h*vein*vein);
                    }
                    else if(i.uv.z<11.5h)
                    {
                        // Billowing dust with a warm backlit crest, dark feet
                        // and partial coverage even against a pale riverbed.
                        half left=.77h-2.8h*(y+.29h)*(y+.29h);
                        half right=.59h-2.3h*(y-.41h)*(y-.41h);
                        half depth=max(left,right)-x;
                        half mass=saturate(depth*4.0h)*saturate(x*14.0h)*saturate(1.0h-y*y);
                        half rim=saturate(1.0h-depth*4.7h);
                        cover=.83h*mass;
                        light=mass*(.27h+.46h*x+.85h*rim);
                    }
                    else if(i.uv.z<12.5h)
                    {
                        // A lens with two curling arms. The mesh rotates,
                        // so the falloff needs no trigonometry per pixel.
                        half r=dot(p,p);
                        half bend=r*2.7h-.77h;
                        half arm=abs(x*(1.0h-bend*bend)-2.0h*y*bend);
                        half bank=saturate(1.0h-arm*4.6h);
                        half rim=saturate(1.0h-abs(r-.085h)*18.0h);
                        half disk=falloff*falloff;
                        half eye=saturate((r-.032h)*24.0h);
                        cover=disk*(.85h-.58h*eye);
                        light=disk*eye*(.21h+.93h*bank*bank+1.23h*rim);
                    }
                    else
                    {
                        // Radiating fissures, a dark bevel around each seam
                        // and a softer, hot centre. Fade before the quad edge.
                        half kink=.21h*abs(x+.19h)-.43h*abs(x-.24h)+.08h;
                        half2 chip=abs(abs(p-.30h)-.15h)-.15h;
                        half seam=abs(y-kink+.53h*chip.x);
                        half split=abs(x+.41h*y-.27h*abs(y+.14h)+.77h*chip.y);
                        half fork=abs(y-.81h*x+.24h*abs(x-.33h)-.48h*chip.x);
                        half gap=abs(y+.60h*x-.38h-.40h*chip.y)+saturate(.22h-y);
                        half d=min(min(seam,gap),min(split,fork));
                        half rock=saturate(1.0h-6.0h*d);
                        half heat=saturate(1.0h-17.0h*d);
                        half core=falloff*falloff;
                        cover=.85h*rock*falloff;
                        light=falloff*(1.38h*heat*heat+.29h*core*core+.08h*rock);
                    }
                }
                else
                {
                    // Single-quad calligraphy. X runs from root to tip, Y is
                    // mirrored by the mesh for left and right strokes.
                    half x=i.uv.x;
                    half y=i.uv.y;
                    half arch=saturate(1.0h-x*x);
                    half mask;
                    half shine;
                    if(i.uv.z<5.5h)
                    {
                        // Pointed leaf, a bent spine and two unequal vanes.
                        half rib=y-.29h*arch;
                        half width=arch*(.53h-.19h*x);
                        mask=saturate((width-abs(rib))*8.0h);
                        shine=.28h+.33h*step(0.0h,rib)+.85h*saturate(1.0h-abs(rib)*9.0h);
                    }
                    else if(i.uv.z<6.5h)
                    {
                        // Split basalt with an asymmetric bevel.
                        half rib=y+.25h*x;
                        half edge=min(.85h-p.y,1.04h-p.x-.44h*abs(rib));
                        mask=saturate(edge*10.0h);
                        shine=.24h+.35h*step(0.0h,rib)+.56h*saturate(1.0h-abs(rib)*6.0h)
                            +.46h*saturate(1.0h-edge*5.0h);
                    }
                    else if(i.uv.z<7.5h)
                    {
                        // Crescent with a white cutting edge.
                        half curve=y+.38h-arch;
                        half edge=arch*.35h-curve;
                        mask=saturate(9.0h*min(edge,curve+arch*.63h));
                        shine=.26h+.99h*saturate(1.0h-edge*2.15h);
                    }
                    else
                    {
                        // Forked, forward-pointing lance.
                        half notch=min(x+.46h+p.y,.96h-x-1.6h*p.y);
                        mask=saturate(notch*9.0h);
                        shine=.41h+.27h*step(0.0h,y)+.73h*saturate(1.0h-p.y*8.0h);
                    }
                    cover=mask*.80h;
                    light=mask*shine;
                }
                half3 rgb=lerp(i.tint.rgb,half3(1,.988h,.925h),saturate(light-0.77h)*.59h);
                return half4(rgb*(light*i.tint.a),cover*i.tint.a);
            }
            ENDCG
        }
    }
}
