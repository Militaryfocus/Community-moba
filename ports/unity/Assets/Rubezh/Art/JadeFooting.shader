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
            };
            Varyings vert(Input v)
            {
                Varyings o;
                o.pos=UnityObjectToClipPos(v.vertex);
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
                    float2 cast=(p-float2(0,.09))*float2(1.06,1.11);
                    float soft=saturate(1.0-dot(cast,cast));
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
