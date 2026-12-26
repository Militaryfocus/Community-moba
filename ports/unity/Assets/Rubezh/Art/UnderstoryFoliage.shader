Shader "Rubezh/UnderstoryFoliage"
{
    Properties
    {
        _MainTex("Natural foliage albedo and alpha", 2D) = "white" {}
        _NormalMap("Surface normal", 2D) = "bump" {}
        _ORM("Occlusion and roughness", 2D) = "white" {}
        _Tint("Tint", Color) = (1,1,1,1)
        _Cutoff("Alpha cutoff", Range(0,1)) = .44
        _Cull("Cull mode", Float) = 0
        _Wind("Wind amplitude", Float) = .018
        _CoverReveal("Local subject canopy transparency", Range(0,1)) = 1
    }
    SubShader
    {
        Tags { "Queue" = "AlphaTest" "RenderType" = "TransparentCutout" }
        Cull [_Cull]
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow alphatest:_Cutoff vertex:deform
        #pragma target 3.0
        #pragma multi_compile __ RUBEZH_TERRAIN_LOW
        #pragma instancing_options forcemaxcount:16
        struct Input { float2 uv_MainTex; float4 screenPos; };
        sampler2D _MainTex, _NormalMap, _ORM;
        fixed4 _Tint;
        float _Wind, _CoverReveal;
        void deform(inout appdata_full v)
        {
            float phase=dot(unity_ObjectToWorld._m03_m13_m23, float3(.19,0,.24));
            float height=saturate(v.vertex.y);
            v.vertex.x += sin(_Time.y*1.7+phase)*_Wind*height;
            v.vertex.z += cos(_Time.y*1.31+phase)*_Wind*.63*height;
        }
        void surf(Input i, inout SurfaceOutputStandard o)
        {
            fixed4 c=tex2D(_MainTex,i.uv_MainTex);
            if(_CoverReveal<.999)
            {
                float2 pixel=floor(i.screenPos.xy/max(i.screenPos.w,.0001)*_ScreenParams.xy);
                float dither=frac(52.9829189*frac(dot(pixel,float2(.06711056,.00583715))));
                clip(_CoverReveal-dither);
            }
            o.Albedo=c.rgb*_Tint.rgb;
            #if defined(RUBEZH_TERRAIN_LOW)
            // Preserve silhouette, wind and concealment treatment on low Android tier.
            o.Normal=half3(0,0,1);
            o.Occlusion=1;
            o.Smoothness=.12;
            #else
            half3 n=UnpackNormal(tex2D(_NormalMap,i.uv_MainTex));
            o.Normal=normalize(half3(n.xy*.55,n.z));
            half3 orm=tex2D(_ORM,i.uv_MainTex).rgb;
            o.Occlusion=orm.r;
            o.Smoothness=saturate(1-orm.g);
            #endif
            o.Metallic=0;
            o.Alpha=c.a;
        }
        ENDCG
    }
    FallBack "Transparent/Cutout/Diffuse"
}
