Shader "Rubezh/JadeFooting"
{
    SubShader
    {
        Tags { "Queue"="Transparent-20" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            Cull Off ZWrite Off ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            sampler2D _JadeVisibility;
            float4 _JadeSightUV;
            struct Input
            {
                float4 vertex : POSITION;
                half4 color : COLOR;
                float3 data : TEXCOORD0;
            };
            struct Varyings
            {
                float4 pos : SV_POSITION;
                half4 color : COLOR;
                float3 data : TEXCOORD0;
                float2 sight : TEXCOORD1;
            };
            Varyings vert(Input v)
            {
                Varyings o;
                o.pos=UnityObjectToClipPos(v.vertex);
                o.sight=v.vertex.xz*_JadeSightUV.z+_JadeSightUV.xy;
                o.color=v.color;
                o.data=v.data;
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                float2 p=i.data.xy;
                float rr=dot(p,p);
                half4 tint=i.color;
                if(i.data.z<0.5)
                {
                    float2 heel=(p+float2(0,.24))*float2(1.43,1.66);
                    float contact=saturate(1.0-dot(heel,heel));
                    float2 penumbra=(p-float2(0,.09))*float2(1.06,1.11);
                    float soft=saturate(1.0-dot(penumbra,penumbra));
                    tint.a*=.88*contact*contact+.58*soft*soft;
                    tint.rgb+=float3(.025,.069,.089)*(1.0-contact);
                    return tint;
                }
                if(i.data.z<1.5)
                {
                    // A hollow bow on the leading side (+Y). Bend its
                    // centre forward and taper both ends before the heel.
                    float tip=saturate(1.0-4.0*abs(p.x));
                    float offset=rr-.322-.116*tip*tip;
                    float width=.044+.055*tip;
                    float rim=1.0-smoothstep(.012,width,abs(offset));
                    float haze=1.0-smoothstep(.015,.153,abs(offset+.026));
                    float sweep=smoothstep(-.21,.34,p.y);
                    tint.a*=sweep*(.24*rim+.072*haze+.09*tip*haze);
                    tint.rgb*=lerp(float3(.40,.73,1.14),float3(.60,.87,1.18),rim);
                }
                else if(i.data.z>2.5)
                {
                    // Clip at the current vision boundary even when only
                    // the outer edge of the footprint extends beyond it.
                    half sight=tex2D(_JadeVisibility,i.sight).r;
                    float r=sqrt(rr);
                    float heat=tint.r*tint.r;
                    float cut=abs(frac(p.y*3.6+.27)*2-1);
                    float chip=abs(frac(p.x*3.4+cut*.33)*2-1);
                    float shape=1-smoothstep(.35,.91,r-.112*cut+.08*chip);
                    float2 q=abs(p+float2(.072*cut-.026,.055*chip-.04));
                    float fork=min(abs(q.x-.41*q.y),abs(q.y-.52*q.x));
                    float slash=1-smoothstep(.005,.05,fork);
                    tint.a*=shape*lerp(1,smoothstep(.61,.96,sight),saturate(_JadeSightUV.w));
                    if(i.data.z<3.5)
                    {
                        float2 coal=p*float2(6.7,5.3)+float2(cut,chip)*.46;
                        float2 tile=floor(coal);
                        float grit=frac(dot(tile*tile,float2(.47,.13))+tile.y*tile.x*.29);
                        float2 seed=frac(coal)-.5;
                        float ember=saturate(1.0-dot(seed,seed)*(10.0+grit*21.0))*grit;
                        float charred=smoothstep(.45,.84,chip*cut+.32*slash);
                        tint.rgb=lerp(half3(.116,.055,.063),half3(1,.37,.075),
                            heat*saturate(ember*1.9+charred*.49));
                        tint.a*=.73+.26*grit;
                    }
                    else if(i.data.z<4.5)
                    {
                        // Bifurcating fault with one light-facing stone lip.
                        float bevel=smoothstep(.03,.052,fork)*(1-smoothstep(.05,.088,fork));
                        tint.rgb=lerp(half3(.084,.063,.078),half3(.88,.71,.46),bevel);
                        tint.a*=.14+.93*slash+.62*bevel;
                    }
                    else if(i.data.z<5.5)
                    {
                        float2 ice=abs(p);
                        float stem=min(ice.x,abs(.5*ice.x-.866*ice.y));
                        float vein=abs(stem-abs(frac(r*4.6)-.42)*.29);
                        float flake=min(stem,vein+stem*.23);
                        float crystal=1.0-smoothstep(.012,.046,flake);
                        tint.rgb=lerp(half3(.096,.427,.684),half3(.72,1,1),heat*crystal);
                        tint.a*=.22+.73*crystal+.14*chip;
                    }
                    else if(i.data.z<6.5)
                    {
                        float ink=abs(q.x+q.y-.53);
                        float seal=max(1-smoothstep(.017,.065,ink),slash*(1-smoothstep(.15,.43,r)));
                        tint.rgb=lerp(half3(.192,.135,.21),half3(.97,.73,1),heat*seal);
                        tint.a*=.12+.85*seal;
                    }
                    else
                    {
                        float thatch=abs(frac(p.x*7.0+p.y*p.y*3.0+.29*cut)*2-1);
                        float blade=thatch*smoothstep(.24,.83,cut+.47*chip);
                        tint.rgb=lerp(half3(.12,.22,.11),half3(.66,.67,.29),blade);
                        tint.a*=.31+.56*blade;
                    }
                }
                else
                {
                    float r=sqrt(rr);
                    float wave=saturate(1.0-abs(r-.72)*7.0);
                    float rays=saturate(1.0-abs(p.x*p.y)*12.0)*saturate(1.0-r);
                    float sparks=saturate(1.0-abs(p.x*p.x-p.y*p.y)*8.0)*saturate(1.0-r);
                    tint.rgb+=.48*wave;
                    tint.a*=saturate(wave*wave+.8*rays+.6*sparks);
                }
                return tint;
            }
            ENDCG
        }
    }
}
