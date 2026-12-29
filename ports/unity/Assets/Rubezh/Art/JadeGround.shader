Shader "Rubezh/JadeGround"
{
    Properties
    {
        _JadePools ("Spring and grotto XZ", Vector) = (-14.5,14.5,14.5,-14.5)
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
                float4 _JadePools, _WildShock, _WildWake;
                float _ArenaQuality;
                half4 _JadeFront, _JadeGust;
            #endif
            // Keep the team's visibility map global. Material defaults must
            // never override it or the strength disabled in the lobby.
            sampler2D _JadeVisibility;
            float4 _JadeSightUV;
            // Global unit direction toward the sun, with intensity in w.
            float4 _RiftKey;
            half4 _RiftHour;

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
                half4 rimTint : COLOR0;
                #ifndef RUBEZH_TERRAIN_LOW
                    half4 swell : TEXCOORD1;
                    float4 canopyDetail : TEXCOORD2;
                    half4 key : TEXCOORD4;
                    half3 eye : TEXCOORD5;
                    half3 halfway : TEXCOORD6;
                    half2 lens : TEXCOORD7;
                #endif
                SHADOW_COORDS(3)
            };

            GroundData GroundVertex(GroundInput v)
            {
                GroundData o;
                UNITY_INITIALIZE_OUTPUT(GroundData,o);
                o.pos = UnityObjectToClipPos(v.vertex);
                float3 world = mul(unity_ObjectToWorld,v.vertex).xyz;
                float2 p = world.xz;
                o.terrainSight = float4(v.uv,p*_JadeSightUV.z+_JadeSightUV.xy);
                // Uninitialised previews use the key that projected the
                // baked shadows. A valid direction at intensity zero stays off.
                float4 key = dot(_RiftKey.xyz,_RiftKey.xyz) > .001
                    ? _RiftKey : float4(.329,.819,-.470,.86);
                key.w = saturate(key.w);
                o.rimTint = v.color;
                o.rimTint.rgb *= lerp(half3(.90h,.94h,1.0h),half3(1.02h,1.01h,.98h),key.w);
                #ifndef RUBEZH_TERRAIN_LOW
                    o.key = key;
                    float3 eye = normalize(_WorldSpaceCameraPos.xyz-world);
                    o.eye = eye;
                    o.halfway = normalize(eye+key.xyz);
                    // One long reflected sky band and two crossing ripples.
                    // Phase is evaluated on terrain vertices in world space.
                    float4 phase = p.x*float4(.36,1.79,-.67,1.48)
                                 + p.y*float4(2.72,-.83,1.54,.51);
                    o.swell = sin(phase+_Time.y*float4(-1.29,.87,-.72,1.07));
                    // Two circular pressure fronts act on the normal as
                    // well as the submerged paint. Distortion tapers out
                    // before the bank, leaving the team's visibility fixed.
                    float2 a = p-_JadePools.xy;
                    float2 b = p-_JadePools.zw;
                    float basin = min(dot(a,a),dot(b,b));
                    o.lens = half2(0,0);
                    if (basin<42.0)
                    {
                        float2 hit = p-_WildShock.xy;
                        float2 foot = p-_WildWake.xy;
                        float2 radius = sqrt(float2(dot(hit,hit),dot(foot,foot))+.035);
                        float2 delta = radius-float2(_WildShock.z,.25+1.18*_WildWake.z);
                        float2 local = max(float2(0,0),1.0-.225*delta*delta);
                        float2 wave = local*local*sin(4.55*delta)/(1.0+4.9*delta*delta);
                        float2 push = hit*(_WildShock.w*wave.x/radius.x) +
                            foot*(_WildWake.w*(1.0-_WildWake.z)*wave.y/radius.y);
                        o.swell.xy += push.yx*1.74;
                        float strength = saturate((6.25-basin)*.235) * saturate(.48*_ArenaQuality);
                        o.lens = (.00047*o.swell.wz+.00036*o.swell.xy+.00065*push)*strength;
                    }
                    float2 cloud = p.x*float2(.41,1.16)+p.y*float2(.26,-.77);
                    o.canopyDetail.xy = sin(cloud+_Time.y*float2(.09,-.145));
                    // Use the physical surface, not the folded exterior UVs.
                    // Tilt the grain off the lane axes. 512 texels per 4 m.
                    o.canopyDetail.zw = float2(.8*p.x+.6*p.y,.8*p.y-.6*p.x)*.25;
                #endif
                TRANSFER_SHADOW(o)
                return o;
            }

            float2 RefractBasin(GroundData i,half visibility)
            {
                float2 uv = i.terrainSight.xy;
                #ifndef RUBEZH_TERRAIN_LOW
                    uv += i.lens*visibility;
                #endif
                return uv;
            }

            half4 GroundFragment(GroundData i) : SV_Target
            {
                // Both inputs are mandatory in both quality variants. Vertex
                // alpha selects the finish independently of pond coverage.
                half sight = tex2D(_JadeVisibility,i.terrainSight.zw).r;
                half fog = saturate(_JadeSightUV.w)*(1.0h-sight);
                i.terrainSight.xy = RefractBasin(i,1.0h-fog);
                half4 paint = tex2D(_MainTex,i.terrainSight.xy);
                half3 veil = lerp(half3(1,1,1),half3(.64h,.70h,.79h),fog);
                half shade = SHADOW_ATTENUATION(i);
                half3 ground = paint.rgb*i.rimTint.rgb;
                half3 lit = ground*lerp(half3(.63h,.70h,.81h),half3(.99h,1.0h,.97h),shade);
                #ifndef RUBEZH_TERRAIN_LOW
                    // One linear, filtered read. Rotate the two slopes back
                    // into the same world frame as the sun and the camera.
                    half4 detail = tex2D(_JadeDetail,i.canopyDetail.zw);
                    half2 slope = detail.rg-.5h;
                    half2 relief = half2(.8h*slope.x-.6h*slope.y,.6h*slope.x+.8h*slope.y);
                    half stone = i.rimTint.a;
                    half rough = saturate(.50h+.56h*detail.a-.46h*stone);
                    half warp = detail.b-.5h;
                    half wet = paint.a;
                    half gap = saturate(i.canopyDetail.x*.68h+i.canopyDetail.y*.21h+.32h);
                    half direct = i.key.w*shade*(1.0h-fog);
                    half sunlight = direct*gap*gap*(1.0h-wet);
                    lit += ground*lerp(half3(.16h,.13h,.053h),half3(.064h,.048h,.016h),stone)*sunlight;

                    // Longer reflected swells cross a finer wind ripple.
                    // Mix slopes first so the shoreline needs only one normal.
                    half2 swell = half2(.23h*i.swell.y+.11h*i.swell.z,
                                         .43h*i.swell.x+.19h*i.swell.w);
                    half2 tilt = lerp(relief*(.56h+.68h*rough),swell+.43h*relief,wet);
                    half3 normal = normalize(half3(tilt.x,1.0h,tilt.y));
                    half ndl = saturate(dot(normal,i.key.xyz));
                    half ndh = saturate(dot(normal,i.halfway));
                    half h2 = ndh*ndh;
                    half h4 = h2*h2;
                    half h8 = h4*h4;
                    half h16 = h8*h8;
                    half h32 = h16*h16;
                    half h64 = h32*h32;
                    // Rain deepens porous stone and spreads the specular lobe.
                    // Reflect the sky under the existing sight and shadow masks.
                    half rain = _JadeFront.x*(1.0h-wet);
                    lit *= 1.0h - .14h*rain;
                    lit += half3(.15h,.24h,.32h)*rain*direct*(.42h*stone+h16);
                    lit += half3(.043h,.058h,.071h)*_JadeFront.y*gap;
                    lit *= 1.0h+half3(.09h,.012h,-.11h)*_JadeFront.z
                        +half3(-.15h,-.081h,.09h)*_JadeFront.w;
                    // The canopy band doubles as the moving cloud shadow.
                    lit *= 1.0h-(.14h*_JadeGust.w+.086h*_JadeGust.z)*(1.0h-gap);
                    lit += direct*(.11h*gap*gap*_JadeGust.z+.16h*_JadeGust.y);
                    half diffuse = (ndl-i.key.y)*direct;
                    half bevel = lerp(h32,h8,rough)*(1.0h-rough)*stone;
                    half dry = (1.0h-wet)*(1.0h-.76h*fog);
                    lit *= 1.0h+dry*(.93h*diffuse+.195h*(detail.a-.5h));
                    lit += ground*half3(.25h,.228h,.184h)*(direct*dry*bevel);

                    // All derivatives / texture reads are above the branch.
                    // Skip sky, breakers and underwater caustics on dry land.
                    if (wet>0.0h)
                    {
                        half depth = saturate((wet-.66h)*2.94h);
                        half fresnel = 1.0h-saturate(dot(normal,i.eye));
                        fresnel *= fresnel;
                        half wave = i.swell.x+.37h*i.swell.y+.69h*warp;
                        half crest = saturate(1.0h-5.7h*abs(wave));
                        half ribbon = crest*saturate(.21h+i.swell.z+.51h*i.swell.w);
                        half rim = saturate(1.0h-5.6h*abs(wet-.62h-.14h*i.swell.w));
                        half foam = rim*saturate(.41h+.81h*i.swell.y-.52h*i.swell.z+warp);
                        half lace = saturate(1.0h-6.3h*abs(warp+.31h*i.swell.z));
                        foam += lace*saturate(.27h+.29h*wave)*(1.0h-.82h*depth);
                        // A second crest unravels across the shallows.
                        // Intersections of the two slopes catch small
                        // caustics that slide over the sunken stone steps.
                        half breakLine = saturate(1.0h-10.0h*abs(wet-.75h-.046h*i.swell.y));
                        half vein = saturate(1.0h-5.3h*abs(.41h*i.swell.w+.33h*i.swell.x-warp));
                        half beam = vein*saturate(.34h+.51h*i.swell.z-.57h*i.swell.y);
                        foam += breakLine*(.21h+.69h*lace)*saturate(.51h+.47h*i.swell.x+warp);
                        half3 sky = lerp(half3(.32h,.68h,.76h),half3(.69h,.87h,.93h),fresnel);
                        half3 reflected = (sky-ground)*(.069h+.49h*fresnel)*(.54h+.46h*depth);
                        half3 spark = half3(1.0h,.91h,.68h)*(.14h*h32+.39h*h64*h64);
                        spark += half3(.44h,.71h,.87h)*_JadeFront.w*(h16*.46h+h64*.38h+ribbon*.54h);
                        half3 froth = half3(.169h,.232h,.204h)*(foam+.91h*ribbon);
                        froth += half3(.063h,.115h,.108h)*(beam*(.37h+.63h*depth));
                        lit += wet*(reflected*(1.0h-fog)*(1.0h-.61h*(1.0h-shade))+
                            direct*(spark+froth+ground*(.069h*wave+.038h*i.swell.z)));
                    }
                #endif
                // Apply the painted grade under the team veil. A lamp or
                // morning haze can never raise the opacity of team sight.
                half horizon = saturate((i.terrainSight.y-.41h)*1.8h);
                half haze = saturate(_RiftHour.g*24.0h)*saturate(_RiftHour.b*17.0h);
                lit *= 1.0h + _RiftHour.rgb;
                lit += half3(.018h,.026h,.030h)*haze*horizon;
                lit += half3(.023h,.009h,.004h)*i.rimTint.a*_RiftHour.w;
                return half4(lit*veil,1.0h);
            }
            ENDCG
        }
    }
    FallBack "Unlit/Texture"
}
