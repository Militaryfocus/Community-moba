Shader "Rubezh/JadePaint"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Cull Off
        CGPROGRAM
        #pragma target 3.0
        #pragma surface surf Lambert addshadow noforwardadd vertex:Wind
        #pragma multi_compile __ RUBEZH_TERRAIN_LOW
        #pragma instancing_options forcemaxcount:32
        #include "UnityCG.cginc"
        float4 _RiftKey;
        float4 _WildShock;
        half4 _RiftHour;
        half4 _JadeGust, _JadeFront;
        half _JadeLeaves;
        // The UV tag marks folded leaves and flexible twigs. Keep the
        // motion inside the baked silhouette, even over a narrow path.
        void Wind(inout appdata_full v)
        {
            // UV 96 is an inlaid lamp, 97 is stepped falling water. Both
            // are fixed landscape faces. Neither can stretch a silhouette.
            if (v.texcoord.x > 95.5 && v.texcoord.x < 96.5)
            {
                v.color.rgb += half3(.52h,.39h,.16h)*_RiftHour.w*v.texcoord.y;
                v.color.a *= 1.0h-.84h*_RiftHour.w;
            }
            #ifndef RUBEZH_TERRAIN_LOW
                if (v.texcoord.x > 96.5 && v.texcoord.x < 97.5)
                {
                    float crest = sin(v.texcoord.y*16.0 + _Time.y*6.2 + v.vertex.x*7.0);
                    v.color.rgb += half3(.10h,.18h,.20h)*saturate(crest);
                }
                if (v.texcoord.x > 127.0)
                {
                    float t = dot(v.vertex.xz,float2(.67,-.43)) + 1.76*_Time.y;
                    // A long push and short recovery travel with the
                    // grass. Keep the root fixed and displace only downward.
                    half breeze = .5h+.5h*sin(t);
                    float2 fromHit = mul(unity_ObjectToWorld,v.vertex).xz-_WildShock.xy;
                    float front = dot(fromHit,fromHit)-_WildShock.z*_WildShock.z;
                    half impulse = _WildShock.w*saturate(1.0-.064*front*front)/(1.0+front*front);
                    breeze=lerp(breeze,1.0h,_JadeGust.x);
                    half flex = v.texcoord.y*breeze*(.42h+.58h*_JadeLeaves);
                    v.color.rgb=lerp(v.color.rgb,half3(.81h,.42h,.082h),.56h*_JadeFront.z*flex);
                    v.color.rgb+=flex*(_JadeFront.w*half3(.075h,.19h,.23h)+.13h*_JadeGust.y);
                    v.vertex.y -= .044*flex*breeze + .112*v.texcoord.y*impulse;
                    // The diffuse pass still shades hard surfaces. Only
                    // thin leaves transmit light through the far side.
                    float4 key = dot(_RiftKey.xyz, _RiftKey.xyz) > .5
                        ? _RiftKey : float4(.329, .819, -.470, .82);
                    half3 n = UnityObjectToWorldNormal(v.normal);
                    float3 eye = UnityWorldSpaceViewDir(mul(unity_ObjectToWorld, v.vertex).xyz);
                    half incidence = dot(n, key.xyz) * (dot(n, eye) < 0 ? -1.0h : 1.0h);
                    half transmission = saturate(-incidence) * v.texcoord.y;
                    half edge = flex * (.41h + .59h * saturate(incidence));
                    v.color.rgb += key.w * (half3(.093h,.073h,.023h) * edge
                        + half3(.146h,.118h,.039h) * transmission);
                }
            #endif
        }
        struct Input { fixed4 color : COLOR; };
        void surf(Input i, inout SurfaceOutput o)
        {
            // Palette entries are authored in sRGB. Alpha is the amount of
            // diffuse light on the carving, never transparency.
            half3 rgb = i.color.rgb;
            #ifndef UNITY_COLORSPACE_GAMMA
                rgb = GammaToLinearSpace(rgb);
            #endif
            half diffuse = saturate(i.color.a);
            o.Albedo = rgb * diffuse * .42h;
            o.Emission = rgb * lerp(1.56h,.53h,diffuse) * (1.0h+.77h*_RiftHour.rgb);
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
