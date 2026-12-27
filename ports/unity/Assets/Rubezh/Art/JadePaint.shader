Shader "Rubezh/JadePaint"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Cull Off
        CGPROGRAM
        #pragma target 3.0
        #pragma surface surf Lambert addshadow noforwardadd
        #pragma instancing_options forcemaxcount:32
        #include "UnityCG.cginc"
        struct Input { fixed4 color : COLOR; };
        void surf(Input i, inout SurfaceOutput o)
        {
            // Palette entries are authored in sRGB. Alpha is the amount of
            // diffuse light on the carving, never transparency.
            half3 rgb = i.color.rgb;
            #ifndef UNITY_COLORSPACE_GAMMA
                rgb = GammaToLinearSpace(rgb);
            #endif
            half diffuse = saturate(i.color.a);
            o.Albedo = rgb * diffuse * .42h;
            o.Emission = rgb * lerp(1.56h,.53h,diffuse);
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
