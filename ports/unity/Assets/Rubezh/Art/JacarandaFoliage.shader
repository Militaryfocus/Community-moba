Shader "Rubezh/JacarandaFoliage"
{
    Properties
    {
        _MainTex("Photographic albedo and alpha", 2D) = "white" {}
        _NormalMap("Surface normal", 2D) = "bump" {}
        _ORM("Roughness / metallic", 2D) = "white" {}
        _Cutoff("Alpha cutoff", Range(0,1)) = .44
        _Cull("Cull mode", Float) = 0
    }
    SubShader
    {
        Tags { "Queue" = "AlphaTest" "RenderType" = "TransparentCutout" }
        Cull [_Cull]
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow alphatest:_Cutoff
        #pragma target 3.0
        #pragma multi_compile __ RUBEZH_TERRAIN_LOW
        #pragma instancing_options forcemaxcount:16
        struct Input { float2 uv_MainTex; };
        sampler2D _MainTex, _NormalMap, _ORM;
        void surf(Input i, inout SurfaceOutputStandard o)
        {
            fixed4 c = tex2D(_MainTex, i.uv_MainTex);
            o.Albedo = c.rgb;
            #if defined(RUBEZH_TERRAIN_LOW)
            // Preserve the leaf alpha and original canopy silhouette.
            o.Normal = half3(0,0,1);
            o.Smoothness = .12;
            #else
            half3 n = UnpackNormal(tex2D(_NormalMap, i.uv_MainTex));
            o.Normal = normalize(half3(n.xy * .55, n.z));
            o.Smoothness = saturate(1 - tex2D(_ORM, i.uv_MainTex).g);
            #endif
            o.Metallic = 0;
            o.Alpha = c.a;
        }
        ENDCG
    }
    FallBack "Transparent/Cutout/Diffuse"
}
