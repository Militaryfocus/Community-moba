Shader "Rubezh/MapPaint"
{
    Properties
    {
        _Smoothness("Smoothness", Range(0, 1)) = 0.18
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow
        #pragma target 3.0
        struct Input
        {
            fixed4 color : COLOR;
        };
        half _Smoothness;
        void surf(Input i, inout SurfaceOutputStandard o)
        {
            o.Albedo = i.color.rgb;
            o.Metallic = 0;
            o.Smoothness = _Smoothness;
            o.Alpha = 1;
        }
        ENDCG
    }
}
