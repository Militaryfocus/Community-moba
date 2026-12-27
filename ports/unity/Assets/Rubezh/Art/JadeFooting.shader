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
                    float t=saturate(1.0-rr);
                    tint.a*=t*t*(1.0+0.38*saturate(1.0-rr*6.0));
                    return tint;
                }
                if(i.data.z<1.5)
                {
                    // Soft contact light under the feet. Only the leading
                    // facets carry a direction cue (+Y follows the actor).
                    float x=abs(p.x);
                    float d=1.14*x+abs(p.y);
                    float contact=saturate(1.0-d*1.05);
                    float facet=(1.0-smoothstep(.57,.66,d))*(.12+.05*saturate(.5+p.y));
                    float tip=(1.0-smoothstep(.035,.095,abs(p.y+1.14*x-.63)))*
                              (1.0-smoothstep(.11,.29,x));
                    tint.a*=facet+.10*contact*contact+.24*tip;
                    tint.rgb*=lerp(float3(.64,.86,1.0),float3(1,1,1),tip);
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
