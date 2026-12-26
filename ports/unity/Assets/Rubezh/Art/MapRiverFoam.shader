Shader "Rubezh/MapRiverFoam"
{
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" }
        Pass
        {
            ZWrite Off
            ZTest LEqual
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            struct AppData { float4 vertex : POSITION; float2 uv : TEXCOORD0; };
            struct Interpolators { float4 clip : SV_POSITION; float2 uv : TEXCOORD0; };
            Interpolators vert(AppData v)
            {
                Interpolators o;
                o.clip = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }
            fixed4 frag(Interpolators i) : SV_Target
            {
                // Same strip UV and original foam.gdshader motion. The pass is
                // unlit, has no depth writes, and casts no additional shadow.
                float u = i.uv.x * .29 - _Time.y * .50;
                float v = i.uv.y;
                float a = sin(6.28318 * (u + .28 * sin(v * 6.3 + u * .71)));
                float b = sin(6.28318 * (u * 1.63 - v * .85 + _Time.y * .091));
                half waves = smoothstep(.44, .94, a) * (.50 + .50 * smoothstep(-.2, .76, b));
                half broken = .34 + .66 * smoothstep(-.34, .88, sin(u * 17.4 + v * 4.1));
                half edge = smoothstep(0, .27, v) * smoothstep(0, .40, 1 - v);
                half3 col = lerp(half3(.52, .81, .80), half3(.78, .96, .90), waves);
                return fixed4(col, waves * broken * edge * .49);
            }
            ENDCG
        }
    }
}
