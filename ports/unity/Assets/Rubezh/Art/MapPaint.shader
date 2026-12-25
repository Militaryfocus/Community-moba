Shader "Rubezh/MapPaint"
{
    Properties
    {
        _MainTex("Original color texture", 2D) = "white" {}
        _Smoothness("Smoothness", Range(0, 1)) = 0.18
        _Cull("Cull mode", Float) = 2
        _Wind("Wind amplitude", Float) = 0
        _BendTop("Canopy height", Float) = 2.8
        _Flow("River UV drift", Float) = 0
        _Glow("Detail glow", Float) = 0
        _BarkDetail("Bark detail", Range(0,1)) = 0
        _StoneDetail("Masonry microtexture", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        Cull [_Cull]
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow vertex:deform
        #pragma target 3.0
        // Surface shaders already generate instancing variants. Bound their matrix
        // arrays so GLES3 links them on devices exposing only 256 vertex uniforms.
        #pragma instancing_options forcemaxcount:16
        struct Input
        {
            fixed4 color : COLOR;
            float2 uv_MainTex;
            float3 localPosition;
        };
        sampler2D _MainTex;
        half _Smoothness;
        float _Wind, _BendTop, _Flow, _Glow, _BarkDetail, _StoneDetail;
        void deform(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.localPosition = v.vertex.xyz;
            if (_Wind > 0)
            {
                float3 pos = mul(unity_ObjectToWorld, v.vertex).xyz;
                float bend = smoothstep(0.10, _BendTop, v.vertex.y);
                float gust = sin(_Time.y * 1.63 + pos.x * .38 - pos.z * .25);
                float crosswind = sin(_Time.y * 2.89 - pos.z * .29);
                v.vertex.x += (gust + crosswind * .18) * bend * _Wind;
                v.vertex.z += cos(_Time.y * 1.96 - pos.z * .36) * bend * _Wind * .44;
            }
        }
        void surf(Input i, inout SurfaceOutputStandard o)
        {
            float3 p = i.localPosition;
            #if defined(SHADER_API_MOBILE)
            // MapPaint is opaque; keep original texture and vertex colors,
            // but avoid evaluating multiple per-fragment trigonometric waves
            // for distant foliage/stone on mobile GPUs.
            half grain = frac(dot(p, float3(13.13, 29.97, 7.17))) * 2 - 1;
            half tone = 1 + .035 * grain * saturate(_Wind * 16 + _BarkDetail + _StoneDetail);
            #else
            float grain = sin(p.x * 34 + p.y * 22) * cos(p.z * 27 + p.y * 19);
            // Secondary surface grain and leaf ribs strengthen forms without
            // an extra texture sample or transparency.
            float ribs = sin(p.x*19 + p.z*22 + sin(p.y*8)*1.6);
            float tone = _Wind > 0 ? .94 + .075*grain + .035*ribs : 1;
            float bark = sin(p.x*29 + p.z*31 + sin(p.y*3.1)*1.2);
            tone *= lerp(1, .95 + .10*bark, _BarkDetail);
            float stone = .97 + .08*grain + .035*sin(p.y*18 + sin(p.x*11+p.z*10)*1.8);
            tone *= lerp(1, stone, _StoneDetail);
            #endif
            float2 uv = i.uv_MainTex;
            float3 mapColor;
            if (_Flow != 0)
            {
                float2 first = uv + float2(sin(uv.y * 1.7 + _Time.y * .55) * .026, _Time.y * _Flow);
                float2 second = uv * 1.7 + float2(_Time.y * _Flow * .53, -_Time.y * _Flow * .71);
                mapColor = lerp(tex2D(_MainTex, first).rgb, tex2D(_MainTex, second).rgb, .28);
            }
            else mapColor = tex2D(_MainTex, uv).rgb;
            o.Albedo = i.color.rgb * mapColor * tone;
            o.Emission = o.Albedo * _Glow;
            o.Metallic = 0;
            o.Smoothness = _Smoothness;
            o.Alpha = 1;
        }
        ENDCG
    }
}
