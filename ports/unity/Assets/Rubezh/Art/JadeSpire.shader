Shader "Rubezh/JadeSpire"
{
    Properties
    {
        [PerRendererData] _JadeAction ("Wear, recoil, impact, collapse", Vector) = (0,0,0,0)
        [PerRendererData] _JadeWard ("Protection, local lock, shield loss", Vector) = (0,0,0,0)
        [PerRendererData] _JadeCrest ("Faction colour, tier", Vector) = (.075,.81,1,0)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Cull Off
        CGPROGRAM
        #pragma target 3.0
        #pragma surface surf Lambert vertex:vert noforwardadd addshadow
        #pragma instancing_options forcemaxcount:32
        #include "UnityCG.cginc"
        #include "RiftLight.cginc"
        UNITY_INSTANCING_BUFFER_START(JadeSpires)
            UNITY_DEFINE_INSTANCED_PROP(float4, _JadeAction)
            UNITY_DEFINE_INSTANCED_PROP(float4, _JadeCrest)
            UNITY_DEFINE_INSTANCED_PROP(float4, _JadeWard)
        UNITY_INSTANCING_BUFFER_END(JadeSpires)

        struct Input
        {
            half3 stone;
            half3 light;
        };

        // Vertex groups match JadeCarving.Part. UV.y is constant over a
        // mechanical piece, even on a split normal or the back of a blade.
        void vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input,o);
            UNITY_SETUP_INSTANCE_ID(v);
            float4 state = UNITY_ACCESS_INSTANCED_PROP(JadeSpires, _JadeAction);
            float4 crest = UNITY_ACCESS_INSTANCED_PROP(JadeSpires, _JadeCrest);
            float4 ward = UNITY_ACCESS_INSTANCED_PROP(JadeSpires, _JadeWard);
            float part = floor(v.texcoord.x + .5);
            float seed = v.texcoord.y;
            float t = _Time.y;
            float phase = t * 2.26 + unity_ObjectToWorld._m03 * .81 + unity_ObjectToWorld._m23;
            float wave = sin(phase);
            float kick = state.y * state.y;
            float3 p = v.vertex.xyz;
            bool gem = part == 3;
            bool orbit = part == 4 || part == 5;
            bool fault = part == 7;
            bool wing = part == 2 || part == 8 || part == 9;
            bool petal = part == 10;
            bool conduit = part == 11;
            bool core = crest.w > 2.5;
            if (orbit)
            {
                float hub = core ? -.08 : -.202;
                float angle = t * (part == 5 ? -.67 : .48);
                float s,c;
                sincos(angle,s,c);
                float2x2 spin = float2x2(c,-s,s,c);
                p.xz = mul(spin,float2(p.x,p.z-hub)) * (1.0 - .20 * kick);
                p.z += hub;
                p.y += .035 * wave - .13 * kick;
                v.normal.xz = mul(spin,v.normal.xz);
            }
            if (gem)
            {
                // The local lock seats the gem before firing. The old
                // recoil is an upper bound even at a full draw.
                float drawBack = max(kick, .48 * ward.y);
                p.y += .055 * wave - .19 * drawBack;
                p.xz *= 1.0 + .14 * drawBack;
            }
            if (core && conduit)
            {
                float anchor = saturate((p.y-1.42)*1.51);
                p.y += anchor * (.055 * wave - .19 * kick);
                p.xz *= 1.0 + anchor * .14 * kick;
            }
            if (wing)
            {
                // Both vanes recoil into the socket. Only the raised tips
                // move, so the roots never separate from their bearings.
                float pull = saturate((p.y - (core ? 1.2 : 2.38)) * 1.3);
                // Outer wings sweep low, T2 stays forked. T3 folds up
                // into a crown. Keep the hub and collision radius intact.
                if (!core)
                {
                    float crown = saturate(crest.w - 1.0);
                    float outer = saturate(1.0 - crest.w);
                    p.x *= 1.0 - (.29 * crown + .095 * ward.y) * pull;
                    p.y -= pull * (.48 * outer + .06 * crown);
                    if (part == 9) p.y += pull * .105;
                }
                p.x *= 1.0 - pull * (.22 * kick + .036 * state.x);
                p.y -= pull * (.17 * kick + .16 * state.x);
            }
            // A second bearing sits above the fixed column. Turn the
            // whole assembly and its normals together, keeping the same
            // swept radius. A hidden target never contributes this angle.
            if (!core && (wing || orbit || gem))
            {
                float s,c;
                sincos(ward.w,s,c);
                float2x2 yaw=float2x2(c,s,-s,c);
                p.xz=mul(yaw,p.xz);
                v.normal.xz=mul(yaw,v.normal.xz);
            }
            if (petal)
            {
                // Use the presentation's validated guard and shield-break
                // signals. The unguarded posture exposes the central stone.
                float open = 1.0-step(.25,ward.x);
                float tip = saturate((p.y-.89)*1.12);
                float spread = tip*(open*.31 + ward.z*.041);
                p.xz *= 1.0+spread;
                p.y -= spread*.96;
            }
            if (fault)
            {
                float opening = saturate((state.x - seed) * 13);
                p *= step(.001,opening);
            }
            if ((part == 8 && crest.w < .5) || (part == 9 && crest.w < 1.5))
                p = 0;

            float fall = 0;
            if (state.w > 0)
            {
                // Release the lens, then its frame and finally the masonry.
                // Keep each fragment inside the old foundation and let it
                // fall below the paving before retiring the draw.
                float delay = conduit ? .057 * seed : .34 * seed;
                fall = saturate((state.w-delay)/(.90-delay));
                float a = 38.13 * seed;
                p.xz = lerp(p.xz, .88 * float2(cos(a),sin(a)), fall * .67);
                // Detach high parts along a shallow arc. A rigid turn around
                // the vertical axis preserves radius during the fall.
                float turn = fall * (seed-.5) * 2.71;
                float sn,cs;
                sincos(turn,sn,cs);
                float2x2 tumble = float2x2(cs,-sn,sn,cs);
                p.xz = mul(tumble,p.xz);
                v.normal.xz = mul(tumble,v.normal.xz);
                p.y += (.28 - .23 * seed) * fall;
                p.y = lerp(p.y,-.32,fall * fall);
            }
            v.vertex.xyz = p;

            // Bake the reflection into the moving facets at vertex frequency.
            // One opaque material, no particle pass or screen texture.
            half3 dye = v.color.rgb;
            #ifndef UNITY_COLORSPACE_GAMMA
                dye = GammaToLinearSpace(dye);
            #endif
            half3 n = UnityObjectToWorldNormal(v.normal);
            half sky = saturate(.48h + .52h * n.y);
            float3 world = mul(unity_ObjectToWorld,v.vertex).xyz;
            half3 eye = normalize(UnityWorldSpaceViewDir(world));
            half3 ray = reflect(-eye,n);
            half3 axis = normalize(_RiftKey.xyz+eye);
            half glint = saturate(dot(n,axis));
            glint *= glint; glint *= glint; glint *= glint;
            half metal = saturate((v.color.r-v.color.b)*3.2h) * saturate((v.color.g-.24h)*5.0h);
            half glow = saturate(1.0h-v.color.a);
            half split = fault ? 1.0h : 0.0h;
            half upper = (gem || orbit || wing) ? 1.0h : 0.0h;
            half wear = state.x * (.24h + .28h * (1.0h-sky));
            // Soot gathers beneath the cornices as the structure wears.
            half soot = saturate((state.x-.55h)*2.22h) * (1.0h-sky);
            dye *= 1.0h - soot * half3(.28h,.44h,.51h);
            half3 amb = lerp(half3(.24h,.30h,.41h),half3(.62h,.62h,.55h),sky);
            half mirror = glint*glint;
            half strip = saturate(1.0h-abs(ray.y-.28h)*4.3h);
            half3 patina = lerp(half3(.24,.38,.42),half3(.96,.74,.36),sky);
            half3 shine = _RiftSunTint.rgb * _RiftKey.w * glint * (.084h + metal * .27h);
            shine += metal * (patina * mirror*mirror*.63h + _RiftSkyTint.rgb * strip*strip*.29h);
            shine *= (1.0h-.72h*wear)*(1.0h-glow);
            half3 lit = dye * lerp(amb,half3(1.36h,1.36h,1.36h),glow);
            // The six flutes carry the team colour below the lens.
            // Their glow stays restrained during lock and hit feedback.
            lit += crest.rgb * glow * (.13h + .042h * wave);
            if (conduit)
            {
                half flow = saturate(1.0h - abs(p.y-1.59h-.46h*wave)*3.81h);
                half hot = core ? flow*flow : ward.y * (1.0h-kick);
                lit += lerp(crest.rgb,half3(1,.93,.79),hot*.54h) * (.21h+.56h*hot+.63h*kick);
            }
            if (part == 1) lit += crest.rgb * (.049h + .07h * glow) * sky;
            // Facets at the top reflect the sky, with the strongest
            // highlight on the narrow, polished edges of each prism.
            if (gem)
            {
                half edge = saturate(1.0h-abs(dot(n,eye)));
                lit += lerp(crest.rgb,half3(.87h,.93h,1.0h),.55h)
                    * (.18h*edge*edge + .095h*sky*sky + .13h*mirror*mirror);
            }
            // A vertical pulse on the tower is only armed by this
            // player's local lock. It dies on impact or loss of sight.
            half draw = saturate(1.0h-abs(p.y-1.82h-.81h*wave)*2.65h);
            lit += half3(1.0h,.28h,.05h)*draw*ward.y*(1.0h-kick)*.58h;
            lit += (crest.rgb + .23h) * kick * upper * (.23h + .62h * glow);
            // A cold seal means a protected gate, amber means a consumable
            // shield. Only the local lock may heat the lens before a shot.
            half3 seal = lerp(half3(.24,.73,1),half3(1,.64,.12),step(.75h,ward.x));
            if (orbit || part == 6 || petal)
                lit += seal * step(.25h,ward.x) * (.44h + .09h * wave);
            if (gem)
                lit = lerp(lit,half3(1.36h,.115h,.022h) * (1.08h + .22h * wave),ward.y);
            lit += half3(.39h,.86h,1.0h) * ward.z * ward.z * upper;
            // A sheared edge darkens as the stone heats, well before
            // the exposed veins are bright enough to read as embers.
            half carbon=saturate(state.x*3.1h-1.6h)*upper;
            lit*=lerp(half3(1,1,1),half3(.81,.69,.65),carbon);
            lit += half3(1,.51,.22) * split * (.45h + .24h * wave);
            lit += half3(1,.62,.34) * state.z * state.z * .57h;
            lit += (crest.rgb + .43h) * saturate(1.0h-state.w*5.0h) * step(.0001h,state.w);
            o.stone = dye * (.44h - .33h * glow) * (1.0h - wear);
            o.light = (lit + shine) * (1.0h - wear) * (1.0h - .91h * fall);
        }

        void surf(Input i, inout SurfaceOutput o)
        {
            o.Albedo = i.stone;
            o.Emission = i.light;
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
