Shader "Rubezh/JadeGrass"
{
    Properties
    {
        [PerRendererData] _CoverSubject("Subject XZ, concealed, pressure", Vector) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" }
        Pass
        {
            Cull Off
            ZWrite On
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile __ RUBEZH_TERRAIN_LOW
            #include "UnityCG.cginc"

            float4 _CoverSubject;
            float4 _WildShock, _WildWake;
            half4 _JadeFront, _JadeGust;
            float4 _JadeEmber;
            half _JadeLeaves;
            sampler2D _JadeVisibility;
            float4 _JadeSightUV;
            float4 _RiftKey;
            struct Input
            {
                float4 vertex : POSITION;
                fixed4 color : COLOR;
                #ifndef RUBEZH_TERRAIN_LOW
                    float3 normal : NORMAL;
                #endif
            };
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
                float blade = saturate(v.vertex.y * .68);
                // Only bend lightly when hidden. If spotted, reopen the focus
                // ring so the player can read the direction of their next move.
                float2 delta = at - _CoverSubject.xy;
                delta.y += .33 * saturate(v.vertex.y);
                float press = _CoverSubject.w * (1.0 - smoothstep(1.0, 1.99, dot(delta,delta)));
                float bend = lerp(.994, .105, _CoverSubject.z);
                float flatten = bend * press;
                #ifndef RUBEZH_TERRAIN_LOW
                    // A passing impact can lower the tips, never increase the
                    // safe radius or open an enemy's hiding place.
                    float2 fromHit = at - _WildShock.xy;
                    float front = dot(fromHit,fromHit)-_WildShock.z*_WildShock.z;
                    float bow = _WildShock.w*saturate(1.0-.064*front*front)/(1.0+front*front);
                    // A stride eases back into place after the active
                    // pressure moves on. The view drops it upon concealment.
                    float2 fromStep = at - _WildWake.xy;
                    float trail = saturate(1.0-dot(fromStep,fromStep));
                    float lift = 1.0-_WildWake.z;
                    float brushed = trail*trail*lift*lift*_WildWake.w;
                    flatten = max(flatten,max(.27 * bow,.37 * brushed)*blade);
                #endif
                v.vertex.y -= max(0.0, v.vertex.y + .052) * flatten;
                // A slow wave crosses the whole grove. Its lighter tips also
                // flutter locally. The two weights keep sway below .043 m.
                float wave = sin(t);
                float ripple = sin(t * 1.42 + dot(at, float2(.88, 1.93)));
                float2 wind = float2(.029 * wave + .009 * ripple, .018 * ripple);
                wind *= (.44h+.56h*_JadeLeaves);
                wind = lerp(wind,float2(-.034,.008),_JadeGust.x);
                v.vertex.xz += wind * blade * blade * v.color.a;
                o.pos = UnityObjectToClipPos(v.vertex);
                // Only the upper blades catch the travelling band of light.
                float crest = blade * blade * saturate(.47 + .56 * wave + .23 * ripple);
                // Gold heads move with the canopy. Keep the exposed patch
                // quiet where a spotted actor has pushed the grass down.
                crest *= 1.0 - press * bend;
                float shade = lerp(.15, .036, _CoverSubject.z);
                fixed3 rgb = v.color.rgb * (.83 + .19 * blade + .09 * crest - shade * press);
                // The blade toes stay in shadow. As an actor passes,
                // reveal the boundary of the bent leaves, never a UI ring.
                float fold = blade*press*(1.0-press)*bend;
                rgb += fixed3(.099, .076, .022) * crest;
                rgb += fixed3(.12, .23, .20) * fold;
                rgb *= .84+.16*smoothstep(.04,.58,blade);
                rgb = lerp(rgb, fixed3(.73,.41,.13),.44*_JadeFront.z*blade);
                rgb += fixed3(.045,.083,.101)*crest*_JadeFront.x;
                #ifndef RUBEZH_TERRAIN_LOW
                    float2 ash = at-_JadeEmber.xy;
                    half scorch = saturate(1.0-dot(ash,ash)*.86)*_JadeEmber.z;
                    rgb = lerp(rgb,fixed3(.128,.067,.039),scorch);
                    rgb += fixed3(.36,.082,.021)*crest*scorch*scorch;
                    rgb += fixed3(.05,.18,.19)*crest*_JadeFront.w + .09h*_JadeGust.y;
                    // Two-sided ribbons. Face the fold towards the viewer
                    // before measuring the light transmitted by its reverse.
                    // An unbound key has no direction. Zero strength alone
                    // is valid and must not switch the key back on.
                    float4 key = dot(_RiftKey.xyz, _RiftKey.xyz) > .5
                        ? _RiftKey : float4(.329, .819, -.470, .82);
                    half3 n = UnityObjectToWorldNormal(v.normal);
                    float3 eye = UnityWorldSpaceViewDir(mul(unity_ObjectToWorld, v.vertex).xyz);
                    half incidence = dot(n, key.xyz) * (dot(n, eye) < 0 ? -1.0h : 1.0h);
                    half thin = blade * (1.0h - press * bend) * key.w;
                    half scatter = saturate(-incidence) * thin;
                    rgb *= 1.0h + (.19h * saturate(incidence) - .073h) * thin;
                    rgb += half3(.129h, .152h, .044h) * scatter;
                #endif
                #ifndef UNITY_COLORSPACE_GAMMA
                    rgb = GammaToLinearSpace(rgb);
                #endif
                o.rgb = rgb;
                return o;
            }
            fixed4 frag(Output i) : SV_Target
            {
                // Match the ground fog independently of local grass movement.
                half sight = tex2D(_JadeVisibility, i.sightUV).r;
                half fog = saturate(_JadeSightUV.w) * (1.0h - sight);
                half3 veil = lerp(half3(1,1,1), half3(.64h,.70h,.79h), fog);
                return fixed4(i.rgb * veil, 1);
            }
            ENDCG
        }
    }
}
