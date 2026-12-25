Shader "Rubezh/MapTerrainPbr"
{
    Properties
    {
        _MainTex("Original color texture", 2D) = "white" {}
        _DetailAlbedo("CC0 surface color", 2D) = "white" {}
        _NormalMap("Surface normal", 2D) = "bump" {}
        _ORM("Occlusion / roughness / metallic (linear)", 2D) = "white" {}
        _DetailBlend("Surface color blend", Range(0,1)) = .65
        _VertexBlend("Use painted material blend", Range(0,1)) = 0
        _NormalStrength("Normal strength", Range(0,1)) = .5
        _AOStrength("Occlusion strength", Range(0,1)) = .45
        _Smoothness("Original smoothness", Range(0,1)) = .09
        _Cull("Cull mode", Float) = 2
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        Cull [_Cull]
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow
        #pragma target 3.0
        #pragma multi_compile __ RUBEZH_TERRAIN_LOW
        #pragma instancing_options forcemaxcount:16
        struct Input
        {
            fixed4 color : COLOR;
            float2 uv_MainTex;
            float3 worldPos;
        };
        sampler2D _MainTex, _DetailAlbedo, _NormalMap, _ORM;
        half _DetailBlend, _VertexBlend, _NormalStrength, _AOStrength, _Smoothness;
        void surf(Input i, inout SurfaceOutputStandard o)
        {
            float2 uv = i.uv_MainTex;
            half3 original = tex2D(_MainTex, uv).rgb;
            half3 detail = tex2D(_DetailAlbedo, uv).rgb;
            #if !defined(RUBEZH_TERRAIN_LOW)
            half3 orm = tex2D(_ORM, uv).rgb;
            half3 n = UnpackNormal(tex2D(_NormalMap, uv));
            #endif
            // Preserve authored vertex paint, faction markings and readable path silhouettes.
            // Slow relief color variation keeps paths legible, with
            // no extra textures or triplanar projections.
            half variation = .97 + .05*sin(i.worldPos.x*.72 + i.worldPos.z*.31)
                * cos(i.worldPos.z*.84 - i.worldPos.x*.19);
            half blend = lerp(_DetailBlend, saturate(i.color.a), _VertexBlend);
            o.Albedo = i.color.rgb * lerp(original, detail, blend) * variation;
            #if defined(RUBEZH_TERRAIN_LOW)
            // Preserve authored vertex paint and both albedo maps. Only the
            // expensive normal and ORM fetches are dropped on the low tier.
            o.Normal = half3(0,0,1);
            o.Occlusion = 1;
            o.Smoothness = _Smoothness;
            #else
            o.Normal = normalize(half3(n.xy * _NormalStrength, n.z));
            o.Occlusion = lerp(1, orm.r, _AOStrength);
            o.Smoothness = lerp(_Smoothness, 1 - orm.g, blend);
            #endif
            // The five surfaces are terrain rather than metallic objects.
            o.Metallic = 0;
            o.Emission = 0;
            o.Alpha = 1;
        }
        ENDCG
    }
}
