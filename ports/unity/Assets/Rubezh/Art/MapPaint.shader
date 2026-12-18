Shader "Rubezh/MapPaint"
{
    Properties
    {
        _MainTex("Original color texture", 2D) = "white" {}
        _Smoothness("Smoothness", Range(0, 1)) = 0.18
        _Cull("Cull mode", Float) = 2
        _Wind("Wind amplitude", Float) = 0
        _BendTop("Canopy height", Float) = 2.8
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        Cull [_Cull]
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow vertex:deform
        #pragma target 3.0
        #pragma multi_compile_instancing
        struct Input
        {
            fixed4 color : COLOR;
            float2 uv_MainTex;
            float3 localPosition;
        };
        sampler2D _MainTex;
        half _Smoothness;
        float _Wind, _BendTop;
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
            float grain = sin(p.x * 34 + p.y * 22) * cos(p.z * 27 + p.y * 19);
            float tone = _Wind > 0 ? .97 + .055 * grain : 1;
            o.Albedo = i.color.rgb * tex2D(_MainTex, i.uv_MainTex).rgb * tone;
            o.Metallic = 0;
            o.Smoothness = _Smoothness;
            o.Alpha = 1;
        }
        ENDCG
    }
}
