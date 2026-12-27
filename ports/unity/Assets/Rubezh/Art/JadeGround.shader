Shader "Rubezh/JadeGround"
{
    Properties { _MainTex ("Painted terrain / spring mask", 2D) = "white" {} }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma target 3.0
        #pragma surface surf Lambert noforwardadd vertex:vert
        #pragma multi_compile __ RUBEZH_TERRAIN_LOW
        #include "UnityCG.cginc"
        sampler2D _MainTex;
        // Global sight map. Keep it out of Properties so a saved material
        // never overrides the current team's vision or the zero strength.
        sampler2D _JadeVisibility;
        float4 _JadeSightUV;
        struct Input
        {
            float2 uv_MainTex;
            float2 sightUV;
            half4 color : COLOR;
            half4 swell;
        };
        void vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input,o);
            o.color = v.color;
            float2 p = mul(unity_ObjectToWorld,v.vertex).xz;
            o.sightUV = p * _JadeSightUV.z + _JadeSightUV.xy;
            #ifndef RUBEZH_TERRAIN_LOW
                // Adjacent patches share a world-space phase. Evaluate the
                // four smooth waves at vertices, never per screen pixel.
                float4 phase = p.x*float4(.48,1.27,-1.03,1.78)
                             + p.y*float4(2.42,-.8,1.16,.63);
                o.swell = sin(phase + _Time.y*float4(-1.61,.77,-.94,1.22));
            #endif
        }
        void surf(Input i, inout SurfaceOutput o)
        {
            fixed4 c = tex2D(_MainTex,i.uv_MainTex);
            half sight = tex2D(_JadeVisibility,i.sightUV).r;
            half fog = saturate(_JadeSightUV.w)*(1.0h-sight);
            half3 veil = lerp(half3(1,1,1),half3(.64h,.70h,.79h),fog);
            fixed3 ground = c.rgb*i.color.rgb*veil;
            o.Albedo = ground * .43h;
            o.Emission = ground * .49h;
            #ifndef RUBEZH_TERRAIN_LOW
                // The alpha ramps from dry to shallow to deep. The same
                // visibility veil covers both foam and moving reflections.
                half wave = i.swell.x + .46h*i.swell.y;
                half crest = saturate(1.0h - 5.2h*abs(wave));
                half glint = crest*saturate(i.swell.z + .54h*i.swell.w);
                half rim = saturate(1.0h - 4.7h*abs(c.a - .66h - .11h*i.swell.w));
                half foam = rim*saturate(.34h + .76h*i.swell.y - .58h*i.swell.z);
                half3 sky = half3(.068h,.142h,.153h)*glint + half3(.101h,.148h,.119h)*foam;
                o.Emission += c.a*(sky*veil + ground*(.05h*i.swell.x + .035h*i.swell.z));
            #endif
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
