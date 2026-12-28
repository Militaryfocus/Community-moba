Shader "Rubezh/JadeFauna"
{
    Properties { _MainTex ("Pool coverage", 2D) = "black" {} }
    SubShader
    {
        Tags { "Queue"="Transparent-34" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            Cull Off ZWrite Off ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex WildVertex
            #pragma fragment WildFragment
            #include "UnityCG.cginc"
            sampler2D _MainTex, _JadeVisibility;
            float4 _JadeSightUV;

            struct Input
            {
                float4 vertex : POSITION;
                half4 color : COLOR0;
                half2 mask : TEXCOORD0;
            };
            struct Data
            {
                float4 pos : SV_POSITION;
                float4 uv : TEXCOORD0;
                half4 color : COLOR0;
                half wet : TEXCOORD1;
            };
            Data WildVertex(Input v)
            {
                Data o;
                // The transient mesh is submitted in world space.
                o.pos = UnityObjectToClipPos(v.vertex);
                float2 p = v.vertex.xz;
                o.uv = float4(p/80.0+.5,p*_JadeSightUV.z+_JadeSightUV.xy);
                o.color = v.color;
                #ifndef UNITY_COLORSPACE_GAMMA
                    o.color.rgb = GammaToLinearSpace(o.color.rgb);
                #endif
                o.wet = v.mask.x;
                return o;
            }
            half4 WildFragment(Data i) : SV_Target
            {
                half water = smoothstep(.49h,.70h,tex2D(_MainTex,i.uv.xy).a);
                half sight = tex2D(_JadeVisibility,i.uv.zw).r;
                i.color.a *= lerp(1.0h,water,i.wet) *
                    lerp(1.0h,smoothstep(.35h,.89h,sight),saturate(_JadeSightUV.w));
                return i.color;
            }
            ENDCG
        }
    }
    FallBack Off
}
