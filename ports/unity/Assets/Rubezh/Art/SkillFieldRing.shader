Shader "Rubezh/SkillFieldRing"
{
    Properties
    {
        _Color ("Field tint", Color) = (0.25, 0.7, 1, 0.65)
    }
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
            #pragma target 2.0
            #include "UnityCG.cginc"
            fixed4 _Color;
            struct AppData { float4 vertex : POSITION; };
            struct Interpolators { float4 clip : SV_POSITION; };
            Interpolators vert(AppData v)
            {
                Interpolators o;
                o.clip = UnityObjectToClipPos(v.vertex);
                return o;
            }
            fixed4 frag(Interpolators i) : SV_Target
            {
                // No emission or lighting. The mesh contains only an annulus,
                // so the interior is never drawn, regardless of driver state.
                return _Color;
            }
            ENDCG
        }
    }
}
