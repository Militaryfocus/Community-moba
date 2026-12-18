Shader "Rubezh/CourtStone"
{
    Properties
    {
        _MainTex ("Original color", 2D) = "white" {}
        _ORM ("Original occlusion / roughness / metallic", 2D) = "white" {}
        _EmissionMap ("Original rune emission", 2D) = "black" {}
        _UsePalette ("Textured primitive", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        Cull Off
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow
        #pragma target 3.0
        struct Input { float2 uv_MainTex; };
        sampler2D _MainTex, _ORM, _EmissionMap;
        half _UsePalette;
        void surf(Input i, inout SurfaceOutputStandard o)
        {
            fixed3 color = tex2D(_MainTex, i.uv_MainTex).rgb;
            fixed3 orm = tex2D(_ORM, i.uv_MainTex).rgb;
            o.Albedo = lerp(fixed3(.48, .50, .53), color, _UsePalette);
            o.Occlusion = lerp(1, orm.r, _UsePalette);
            o.Smoothness = lerp(.16, 1 - orm.g, _UsePalette);
            o.Metallic = 0;
            // Keep the original mask, but keep non-gameplay light below combat indicators.
            o.Emission = tex2D(_EmissionMap, i.uv_MainTex).rgb * (.45 * _UsePalette);
            o.Alpha = 1;
        }
        ENDCG
    }
}
