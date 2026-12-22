Shader "Rubezh/MapRiver"
{
    Properties { _MainTex("Original water color", 2D) = "white" {} }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        Cull Back
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow
        #pragma target 3.0
        #pragma instancing_options forcemaxcount:16
        struct Input { float3 worldPos; };
        sampler2D _MainTex;
        void surf(Input i, inout SurfaceOutputStandard o)
        {
            // Original Godot river runs along the long axis. Convert back to the
            // authored map coordinates, keeping the previous opaque geometry.
            float2 p = float2(i.worldPos.x, -i.worldPos.z);
            float elapsed = _Time.y;
            float warpPhase = fmod(elapsed * .24, 6.283185307);
            float driftPhase = frac(elapsed * .24 * .22);
            float wavePhase = fmod(elapsed * .24 * 5.2, 6.283185307);
            float2 warp = float2(sin(p.y * .8 - warpPhase) * .08,
                                cos(p.x * 2.4 + warpPhase) * .1);
            float2 uv = p * float2(.46, .24) + warp - float2(0, driftPhase);
            half3 water = tex2D(_MainTex, float2(uv.x, 1 - uv.y)).rgb;
            float wave = sin(p.y * 3.2 + sin(p.x * 2.2 + p.y * .52) * 1.8 - wavePhase);
            half highlight = smoothstep(.86, 1, wave) * (.5 + .5 * cos(p.x * 3.1 + p.y * .42));
            // No refraction, grab pass, screen copy, or displacement. Waves
            // affect lighting only; they cannot hide or move a hero.
            o.Albedo = half3(.028, .145, .18) + water * half3(.07, .14, .15) +
                highlight * half3(.052, .095, .10);
            o.Smoothness = 1 - lerp(.29, .49, highlight);
            o.Metallic = 0;
            o.Emission = 0;
            o.Alpha = 1;
        }
        ENDCG
    }
}
