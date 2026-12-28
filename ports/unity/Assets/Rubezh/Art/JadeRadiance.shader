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
