Shader "Rubezh/JadeGround"
{
    Properties
    {
        _MainTex ("Painted terrain / spring mask", 2D) = "white" {}
        _JadeDetail ("Cut stone, turf and current", 2D) = "gray" {}
    }
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" }
        Pass
        {
            Name "JADE_TERRAIN"
            Tags { "LightMode"="ForwardBase" }
            ZWrite On
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex GroundVertex
            #pragma fragment GroundFragment
            #pragma multi_compile_fwdbase nolightmap nodirlightmap nodynlightmap novertexlight
            #pragma multi_compile __ RUBEZH_TERRAIN_LOW
            #include "UnityCG.cginc"
            #include "AutoLight.cginc"

            sampler2D _MainTex;
            #ifndef RUBEZH_TERRAIN_LOW
                sampler2D _JadeDetail;
            #endif
            // Keep the team's visibility map global. Material defaults must
            // never override it or the strength disabled in the lobby.
            sampler2D _JadeVisibility;
            float4 _JadeSightUV;

            struct GroundInput
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR0;
            };
            struct GroundData
            {
                float4 pos : SV_POSITION;
                float4 terrainSight : TEXCOORD0;
                half3 rimTint : COLOR0;
                #ifndef RUBEZH_TERRAIN_LOW
                    half4 swell : TEXCOORD1;
                    float4 canopyDetail : TEXCOORD2;
                #endif
                SHADOW_COORDS(3)
            };

            GroundData GroundVertex(GroundInput v)
            {
                GroundData o;
                UNITY_INITIALIZE_OUTPUT(GroundData,o);
                o.pos = UnityObjectToClipPos(v.vertex);
                float2 p = mul(unity_ObjectToWorld,v.vertex).xz;
                o.terrainSight = float4(v.uv,p*_JadeSightUV.z+_JadeSightUV.xy);
                o.rimTint = v.color.rgb;
                #ifndef RUBEZH_TERRAIN_LOW
                    // One long reflected sky band and two crossing ripples.
                    // Phase is evaluated on terrain vertices in world space.
                    float4 phase = p.x*float4(.36,1.79,-.67,1.48)
                                 + p.y*float4(2.72,-.83,1.54,.51);
                    o.swell = sin(phase+_Time.y*float4(-1.29,.87,-.72,1.07));
                    float2 cloud = p.x*float2(.41,1.16)+p.y*float2(.26,-.77);
                    o.canopyDetail.xy = sin(cloud+_Time.y*float2(.09,-.145));
                    // Use the physical surface, not the folded exterior UVs.
                    // Tilt the grain off the lane axes. 512 texels per 4 m.
                    o.canopyDetail.zw = float2(.8*p.x+.6*p.y,.8*p.y-.6*p.x)*.25;
                #endif
                TRANSFER_SHADOW(o)
                return o;
            }

            half4 GroundFragment(GroundData i) : SV_Target
            {
                // Both inputs are mandatory in both quality variants. Vertex
                // colours are white on playable ground and tint only the rim.
                half4 paint = tex2D(_MainTex,i.terrainSight.xy);
                half sight = tex2D(_JadeVisibility,i.terrainSight.zw).r;
                half fog = saturate(_JadeSightUV.w)*(1.0h-sight);
                half3 veil = lerp(half3(1,1,1),half3(.64h,.70h,.79h),fog);
                half shade = SHADOW_ATTENUATION(i);
                half3 ground = paint.rgb*i.rimTint;
                half3 lit = ground*lerp(half3(.69h,.74h,.82h),half3(.99h,1.0h,.97h),shade);
                #ifndef RUBEZH_TERRAIN_LOW
                    half gap = saturate(i.canopyDetail.x*.68h+i.canopyDetail.y*.21h+.32h);
                    half sun = gap*gap*(1.0h-paint.a)*(1.0h-.9h*fog)*shade;
                    half leaves = saturate((paint.g-paint.r)*5.0h+.08h);
                    lit += ground*lerp(half3(.066h,.051h,.018h),half3(.17h,.14h,.054h),leaves)*sun;
                    // One filtered sample for the whole field. Keep the
                    // engraving out of the water and mute it in team fog.
                    half3 grain = tex2D(_JadeDetail,i.canopyDetail.zw).rgb - .5h;
                    half relief = lerp(grain.r,grain.g,leaves);
                    half rock = 1.0h-saturate(abs(paint.r-paint.b)*3.2h);
                    half strength = lerp(.19h,.31h,rock)*(1.0h-paint.a)*(1.0h-.72h*fog);
                    lit *= 1.0h + strength*relief;
                    // Break the reflection into drifting ribbons. The blue
                    // channel of the same relief sample refracts both waves.
                    half wave = i.swell.x+.37h*i.swell.y+.65h*grain.b;
                    half crest = saturate(1.0h-5.7h*abs(wave));
                    half glint = crest*saturate(.21h+i.swell.z+.51h*i.swell.w);
                    half rim = saturate(1.0h-5.6h*abs(paint.a-.62h-.14h*i.swell.w));
                    half foam = rim*saturate(.41h+.81h*i.swell.y-.52h*i.swell.z+grain.b);
                    half lace = saturate(1.0h-6.3h*abs(grain.b+.31h*i.swell.z));
                    foam += lace*saturate(.27h+.29h*wave)*(1.0h-paint.a*.76h);
                    half3 sky = half3(.122h,.155h,.142h)*glint+half3(.10h,.152h,.128h)*foam;
                    // Fog suppresses moving highlights over the distant pit.
                    lit += paint.a*(1.0h-.84h*fog)*(sky*shade+ground*(.078h*wave+.043h*i.swell.z));
                #endif
                return half4(lit*veil,1.0h);
            }
            ENDCG
        }
    }
    FallBack "Unlit/Texture"
}
