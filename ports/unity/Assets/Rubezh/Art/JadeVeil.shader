Shader "Rubezh/JadeVeil"
{
    SubShader
    {
        // Composite over the existing foliage and ground cues. Leave opaque
        // actors and their materials entirely on the regular lighting path.
        Tags { "Queue"="Transparent+50" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off
        // Resolve the front surface first, so the back of a cape, armour
        // and the skin below it don't all add opacity to a single pixel.
        Pass
        {
            Name "VEIL_DEPTH"
            ZWrite On ZTest LEqual ColorMask 0
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            float4 vert(float4 vertex : POSITION) : SV_POSITION { return UnityObjectToClipPos(vertex); }
            half4 frag() : SV_Target { return 0; }
            ENDCG
        }
        Pass
        {
            Name "VEIL_TINT"
            ZWrite Off ZTest Equal
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            struct Input { float4 vertex : POSITION; float3 normal : NORMAL; half4 color : COLOR; };
            struct Varyings { float4 pos : SV_POSITION; half4 tint : TEXCOORD0; };
            Varyings vert(Input v)
            {
                Varyings o;
                o.pos=UnityObjectToClipPos(v.vertex);
                half3 n=UnityObjectToWorldNormal(v.normal);
                half3 eye=normalize(UnityWorldSpaceViewDir(mul(unity_ObjectToWorld,v.vertex).xyz));
                half rim=1.0h-saturate(abs(dot(n,eye)));
                rim*=rim;
                half sky=saturate(n.y*.5h+.5h);
                // Some authored heroes have no vertex colour stream. Keep a
                // stable mineral-blue floor and use the mesh colour only as
                // a secondary hue. The grazing edge provides the silhouette.
                half3 baseTone=lerp(half3(.07h,.21h,.29h),half3(.24h,.52h,.54h),sky);
                half3 tint=lerp(baseTone,v.color.rgb,.43h);
                tint=lerp(tint,half3(.70h,1.0h,.91h),rim*.81h);
                #ifndef UNITY_COLORSPACE_GAMMA
                    tint=GammaToLinearSpace(tint);
                #endif
                o.tint=half4(tint,.31h+.26h*rim);
                return o;
            }
            half4 frag(Varyings i) : SV_Target { return i.tint; }
            ENDCG
        }
    }
}
