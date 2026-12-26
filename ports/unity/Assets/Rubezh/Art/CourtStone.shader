Shader "Rubezh/CourtStone"
{
    Properties
    {
        _MainTex ("Original color", 2D) = "white" {}
        _ORM ("Original occlusion / roughness / metallic", 2D) = "white" {}
        _EmissionMap ("Original rune emission", 2D) = "black" {}
        _UsePalette ("Textured primitive", Float) = 0
        _PaletteTint ("Original map art tint", Color) = (1, 1, 1, 1)
        _PaletteEmission ("Palette emission strength", Range(0,1)) = .45
        _PlainColor ("Flat material color", Vector) = (.48, .50, .53, 1)
        _PlainEmissive ("Flat material emission", Vector) = (0, 0, 0, 0)
        _PlainSmoothness ("Flat material smoothness", Range(0,1)) = .16
        _PlainMetallic ("Flat material metallic", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        Cull Off
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow
        #pragma target 3.0
        // Surface shaders already generate instancing variants. Bound their matrix
        // arrays so GLES3 links them on devices exposing only 256 vertex uniforms.
        #pragma instancing_options forcemaxcount:16
        struct Input { float2 uv_MainTex; };
        sampler2D _MainTex, _ORM, _EmissionMap;
        half _UsePalette, _PlainSmoothness, _PlainMetallic;
        half4 _PlainEmissive;
        fixed4 _PlainColor, _PaletteTint;
        half _PaletteEmission;
        void surf(Input i, inout SurfaceOutputStandard o)
        {
            fixed3 color = tex2D(_MainTex, i.uv_MainTex).rgb;
            fixed3 orm = tex2D(_ORM, i.uv_MainTex).rgb;
            o.Albedo = lerp(_PlainColor.rgb, color * _PaletteTint.rgb, _UsePalette);
            o.Occlusion = lerp(1, orm.r, _UsePalette);
            o.Smoothness = lerp(_PlainSmoothness, 1 - orm.g, _UsePalette);
            o.Metallic = _PlainMetallic * (1 - _UsePalette);
            // Keep the original mask, but keep non-gameplay light below combat indicators.
            o.Emission = lerp(_PlainEmissive.rgb, tex2D(_EmissionMap, i.uv_MainTex).rgb * _PaletteEmission, _UsePalette);
            o.Alpha = 1;
        }
        ENDCG
    }
}
