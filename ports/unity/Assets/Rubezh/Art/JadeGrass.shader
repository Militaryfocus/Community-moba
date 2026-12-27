Shader "Rubezh/JadeGrass"
{
    Properties
    {
        _CoverReveal("Local subject visibility", Range(0,1)) = 1
    }
    SubShader
    {
        Tags { "Queue"="AlphaTest" "RenderType"="TransparentCutout" }
        Pass
        {
            Cull Off
            ZWrite On
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            float _CoverReveal;
            struct Input { float4 vertex : POSITION; fixed4 color : COLOR; };
            struct Output { float4 pos : SV_POSITION; fixed3 rgb : COLOR0; };

            Output vert(Input v)
            {
                Output o;
                float2 at = v.vertex.xz;
                float t = _Time.y * 1.76 + dot(at, float2(.67, -.43));
                float blade = saturate(v.vertex.y * .43);
                // A slow wave crosses the whole grove. Its lighter tips also
                // flutter locally. The two weights keep sway below .043 m.
                float wave = sin(t);
                float ripple = sin(t * 1.42 + dot(at, float2(.88, 1.93)));
                float2 wind = float2(.029 * wave + .009 * ripple, .018 * ripple);
                v.vertex.xz += wind * blade * blade * v.color.a;
                o.pos = UnityObjectToClipPos(v.vertex);
                fixed3 rgb = v.color.rgb * (.84 + (.23 + .046 * ripple) * blade);
                #ifndef UNITY_COLORSPACE_GAMMA
                    rgb = GammaToLinearSpace(rgb);
                #endif
                o.rgb = rgb;
                return o;
            }
            fixed4 frag(Output i) : SV_Target
            {
                // Screen-space coverage keeps distant layers from becoming
                // opaque again when the local player is inside the thicket.
                if (_CoverReveal < .999)
                {
                    float dither = frac(52.9829189 * frac(dot(floor(i.pos.xy), float2(.06711056,.00583715))));
                    clip(_CoverReveal - dither);
                }
                return fixed4(i.rgb, 1);
            }
            ENDCG
        }
    }
}
