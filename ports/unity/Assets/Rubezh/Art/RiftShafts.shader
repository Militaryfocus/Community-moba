Shader "Rubezh/RiftShafts"
{
    SubShader
    {
        Tags { "Queue"="Transparent-40" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            Cull Off ZWrite Off ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            #include "RiftLight.cginc"
            sampler2D _JadeVisibility;
            float4 _JadeSightUV;
            struct Input { float4 vertex:POSITION; fixed4 tint:COLOR; };
            struct Output
            {
                float4 pos:SV_POSITION;
                float4 uv:TEXCOORD0;
                half4 layers:TEXCOORD1;
                half2 density:TEXCOORD2;
            };
            Output vert(Input v)
            {
                Output o;
                float3 p=mul(unity_ObjectToWorld,v.vertex).xyz;
                o.pos=UnityWorldToClipPos(p);
                o.uv=float4(RiftProjection(p),p.xz*_JadeSightUV.z+_JadeSightUV.xy);
                o.layers=RiftLayers(p.y);
                // The sun side carries suspended pollen. The lowest layer
                // holds cool shade. Vary density in light space, not screen space.
                float drift=dot(o.uv.xy,float2(173.0,137.0))+.39*_Time.y;
                o.density=half2(v.tint.r*(.88+.12*sin(drift)),v.tint.g);
                return o;
            }
            half4 frag(Output i):SV_Target
            {
                half coverage=dot(tex2D(_RiftLightMap,i.uv.xy),i.layers);
                half sight=tex2D(_JadeVisibility,i.uv.zw).r;
                half visible=1.0h-saturate(_JadeSightUV.w)*(1.0h-sight);
                half shade=smoothstep(.22h,.91h,coverage);
                half3 ink=lerp(_RiftSunTint.rgb*half3(1,.97,.82),_RiftSkyTint.rgb*half3(.24,.32,.44),shade);
                half beam=(.029h+.031h*i.density.y)*(1.0h-coverage);
                half cool=(.042h-.024h*i.density.y)*shade;
                return half4(ink,(beam+cool)*visible*i.density.x*_RiftKey.w);
            }
            ENDCG
        }
    }
}
