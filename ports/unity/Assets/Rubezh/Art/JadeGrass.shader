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
            sampler2D _JadeVisibility;
            float4 _JadeSightUV;
            struct Input { float4 vertex : POSITION; fixed4 color : COLOR; };
            struct Output
            {
                float4 pos : SV_POSITION;
                fixed3 rgb : COLOR0;
                float2 sightUV : TEXCOORD0;
            };

            Output vert(Input v)
            {
                Output o;
                float2 at = mul(unity_ObjectToWorld, v.vertex).xz;
                // Keep the sight gradient fixed to the bank as the tips sway.
                o.sightUV = at * _JadeSightUV.z + _JadeSightUV.xy;
                float t = _Time.y * 1.76 + dot(at, float2(.67, -.43));
                float blade = saturate(v.vertex.y * .43);
                // A slow wave crosses the whole grove. Its lighter tips also
                // flutter locally. The two weights keep sway below .043 m.
                float wave = sin(t);
                float ripple = sin(t * 1.42 + dot(at, float2(.88, 1.93)));
                float2 wind = float2(.029 * wave + .009 * ripple, .018 * ripple);
                v.vertex.xz += wind * blade * blade * v.color.a;
                o.pos = UnityObjectToClipPos(v.vertex);
                // Only the upper blades catch the travelling band of light.
                float crest = blade * blade * (.5 + .31 * wave + .19 * ripple);
                fixed3 rgb = v.color.rgb * (.83 + .19 * blade + .09 * crest);
                rgb += fixed3(.042, .036, .015) * crest;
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
                // The same desaturated shade as the ground, independent of
                // the subject's cover fade and the simulation's sight test.
                half sight = tex2D(_JadeVisibility, i.sightUV).r;
                half fog = saturate(_JadeSightUV.w) * (1.0h - sight);
                half3 veil = lerp(half3(1,1,1), half3(.64h,.70h,.79h), fog);
                return fixed4(i.rgb * veil, 1);
            }
            ENDCG
        }
    }
}
