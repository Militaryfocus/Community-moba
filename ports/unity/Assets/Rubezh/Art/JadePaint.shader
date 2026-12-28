Shader "Rubezh/JadePaint"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Cull Off
        CGPROGRAM
        #pragma target 3.0
        #pragma surface surf Lambert addshadow noforwardadd vertex:Wind
        #pragma multi_compile __ RUBEZH_TERRAIN_LOW
        #pragma instancing_options forcemaxcount:32
        #include "UnityCG.cginc"
        // The UV tag is written only on folded crown leaves. Keep the
        // motion inside the baked silhouette, even over a narrow path.
        void Wind(inout appdata_full v)
        {
            #ifndef RUBEZH_TERRAIN_LOW
                if (v.texcoord.x > 127.0)
                {
                    float t = dot(v.vertex.xz,float2(.67,-.43)) + 1.76*_Time.y;
                    half breeze = .5h+.5h*sin(t);
                    v.vertex.y -= .044*v.texcoord.y*breeze;
                    v.color.rgb += half3(.062h,.048h,.016h)*v.texcoord.y*breeze;
                }
            #endif
        }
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
