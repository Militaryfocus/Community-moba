Shader "Rubezh/Sky Court"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            CGPROGRAM
            #pragma target 3.0
            #pragma multi_compile __ RUBEZH_TERRAIN_LOW
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fwdbase nolightmap nodirlightmap nodynlightmap novertexlight
            #include "UnityCG.cginc"
            #include "AutoLight.cginc"
            #include "../Art/RiftLight.cginc"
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
                half3 hue=i.color*(.49+.51*contact)*light*lerp(_RiftSkyTint.rgb*1.41h,_RiftSunTint.rgb,.58h);
                half3 glint=half3(.22,.56,.72)*saturate(.5+.55*i.local.z)*smoothstep(.6,1.68,radius);
                // Amber skylight across the brushed metal. Only the raised
                // rings catch a moving highlight, leaving the feet grounded.
                half band=smoothstep(.88,1.3,radius)*(1-smoothstep(1.59,1.66,radius));
                float3 world=mul(unity_ObjectToWorld,float4(i.local,1)).xyz;
                half3 eye=normalize(UnityWorldSpaceViewDir(world));
                half crown=saturate(dot(i.local.xz,_RiftKey.xz)+.39h);
                half sweep=dot(i.local.xz,half2(_RiftKey.z,-_RiftKey.x));
                half gleam=saturate(1-abs(sweep-eye.x*.46h)*4);
                half ripple=sin(radius*138+5*sweep);
                half3 veil=_RiftSkyTint.rgb;
                #ifndef RUBEZH_TERRAIN_LOW
                    float2 uv=.5+float2(-eye.x*.34+i.local.x*.15,eye.y*.4+i.local.z*.16);
                    veil=tex2D(_RiftLightMap,saturate(uv)).rgb;
                    #ifndef UNITY_COLORSPACE_GAMMA
                        veil=LinearToGammaSpace(veil);
                    #endif
                #endif
                hue+=glint*_RiftSkyTint.rgb*.36 + _RiftSunTint.rgb*half3(.30,.206,.118)
                    *band*(crown+.53*gleam*gleam)*light;
                hue+=veil*(.096h+.13h*band+.017h*ripple)*contact*light;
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
