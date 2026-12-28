Shader "Rubezh/Sky Court"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fwdbase nolightmap nodirlightmap nodynlightmap novertexlight
            #include "UnityCG.cginc"
            #include "AutoLight.cginc"
            struct Input { float4 vertex:POSITION; float4 color:COLOR; };
            struct Outputs {
                float4 pos:SV_POSITION;
                half3 color:COLOR0;
                float3 local:TEXCOORD0;
                SHADOW_COORDS(1)
            };
            Outputs vert(Input v)
            {
                Outputs o;
                o.pos=UnityObjectToClipPos(v.vertex);
                o.color=v.color.rgb;
                o.local=v.vertex.xyz;
                TRANSFER_SHADOW(o)
                return o;
            }
            fixed4 frag(Outputs i):SV_Target
            {
                half radius=length(i.local.xz);
                half shadow=SHADOW_ATTENUATION(i);
                half contact=smoothstep(.1,.76,radius);
                half light=.42+.58*shadow;
                half3 hue=i.color*(.49+.51*contact)*light;
                half3 glint=half3(.22,.56,.72)*saturate(.5+.55*i.local.z)*smoothstep(.6,1.68,radius);
                // Amber skylight across the brushed metal. Only the raised
                // rings catch a moving highlight, leaving the feet grounded.
                half band=smoothstep(.88,1.3,radius)*(1-smoothstep(1.59,1.66,radius));
                half crown=saturate(dot(i.local.xz,half2(-.42,.51))+.39);
                half gleam=saturate(1-abs(i.local.x+.43*i.local.z-1.6*sin(_Time.y*.52))*3);
                hue+=glint*.29 + half3(.28,.164,.061)*band*(crown+.53*gleam*gleam)*light;
                hue+=half3(.055,.033,.016)*smoothstep(.52,1.15,radius)*crown;
                hue*=.38+.62*smoothstep(-.62,.09,i.local.y);
                #ifndef UNITY_COLORSPACE_GAMMA
                    hue=GammaToLinearSpace(hue);
                #endif
                return fixed4(hue,1);
            }
            ENDCG
        }
    }
}
