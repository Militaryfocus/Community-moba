Shader "Rubezh/Vanguard"
{
    Properties
    {
        _CostumeTex ("Masterwork", 2D) = "white" {}
        _CostumeInk ("Inlay", Color) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Cull Off
        CGPROGRAM
        #pragma target 3.0
        #pragma surface surf Rift noforwardadd addshadow exclude_path:deferred
        #pragma multi_compile __ RUBEZH_TERRAIN_LOW
        #pragma multi_compile_local __ RUBEZH_MASTERWORK
        #include "UnityCG.cginc"
        sampler2D _CostumeTex;
        half4 _CostumeInk;
        #include "Lighting.cginc"
        #include "RiftLight.cginc"
        half4 _RiftRimTint;
        half4 _ConvoyFinish;
        float _ArenaQuality;
        struct Input
        {
            fixed4 color : COLOR;
            #if defined(RUBEZH_MASTERWORK) && !defined(RUBEZH_TERRAIN_LOW)
                float2 uv_CostumeTex;
            #endif
            float3 worldNormal;
            float3 worldPos;
        };
        // Use the real forward light and shadow map for both lobes. Put
        // indirect light and self-lit insets in Emission, never the sun glint.
        half4 LightingRift(SurfaceOutput s,half3 lightDir,half3 viewDir,half atten)
        {
            half3 axis=lightDir+viewDir;
            axis*=rsqrt(max(.001h,dot(axis,axis)));
            half diffuse=saturate(dot(s.Normal,lightDir));
            half wide=saturate(dot(s.Normal,axis));
            wide*=wide; wide*=wide; wide*=wide;
            half fine=wide*wide;
            fine*=fine; fine*=fine;
            half3 alloy=lerp(half3(1,1,1),s.Albedo*1.95h,s.Specular*.64h);
            half sheen=wide*(.043h+.17h*s.Specular)+fine*.72h*s.Specular;
            half3 direct=s.Albedo*diffuse+alloy*(sheen*s.Gloss*saturate(diffuse*4.0h));
            return half4(direct*_LightColor0.rgb*atten,s.Alpha);
        }
        void surf(Input i, inout SurfaceOutput o)
        {
            half3 dye=i.color.rgb;
            #ifndef UNITY_COLORSPACE_GAMMA
                dye=GammaToLinearSpace(dye);
            #endif
            #if defined(RUBEZH_MASTERWORK) && !defined(RUBEZH_TERRAIN_LOW)
                half4 weave=tex2D(_CostumeTex,i.uv_CostumeTex);
                dye=dye*(weave.rgb*1.52h)+weave.a*_CostumeInk.rgb*.10h;
            #endif
            half3 n=normalize(i.worldNormal);
            half3 eye=normalize(UnityWorldSpaceViewDir(i.worldPos));
            half facing=dot(eye,n);
            half edge=1.0h-saturate(abs(facing));
            half sky=saturate(n.y*.5h+.5h);
            half glow=saturate((i.color.a-.76h)*5.0h);
            half metal=saturate((i.color.a-.16h)*2.1h)*(1.0h-glow);
            half3 ray=2.0h*facing*n-eye;
            half3 cold=_RiftSkyTint.rgb*half3(.84h,1.22h,1.45h);
            half3 warm=_RiftSunTint.rgb;
            half cloud=saturate(1.0h-abs(ray.y-.28h)*2.9h);
            half ledge=saturate(1.0h-abs(ray.y+.17h)*8.0h);
            half3 horizon=cold*.48h*cloud*cloud+warm*.24h*ledge;
            half shade=0;
            #ifndef RUBEZH_TERRAIN_LOW
                // One fetch in either venue. Sky panoramas are perspective
                // paintings, sampled as a bounded reflection card.
                half court=_RiftSunTint.w;
                float2 card=.5+float2(ray.x*.42+ray.z*.068,ray.y*.45);
                float2 uv=lerp(RiftProjection(i.worldPos),card,court);
                half4 field=tex2D(_RiftLightMap,uv);
                shade=dot(field,RiftLayers(i.worldPos.y))*(1.0h-court);
                horizon=lerp(horizon,field.rgb*(.54h+.35h*edge)+warm*.11h*ledge,court);
            #endif
            half3 fill=lerp(warm*half3(.19,.18,.21),_RiftSkyTint.rgb*.90h,sky);
            half3 fabric=fill+warm*(.045h+.061h*saturate(dot(n,_RiftKey.xyz)));
            half3 armour=fill*.62h+horizon;
            half3 indirect=lerp(fabric,armour,metal)*lerp(half3(1,1,1),half3(.61,.74,.88),shade);
            cold=lerp(cold,_RiftRimTint.rgb,_RiftRimTint.w*saturate(.5h-.72h*n.x));
            half3 rimColour=lerp(dye,cold,.14h+.26h*metal);
            half3 rim=rimColour*edge*edge*(.17h+.39h*metal)*sky;
            #ifndef RUBEZH_TERRAIN_LOW
                // Soft grazing lobe for woven cloth, thin warm reflected
                // line along upward-facing metal. View-space response stays
                // locked to the actual posed surface on animated meshes.
                half upgrade=saturate(_ArenaQuality-1.0h);
                half grazing=edge*edge;
                half velvet=grazing*(1.0h-metal)*(1.0h-glow);
                half bevel=saturate(dot(ray,normalize(half3(-.25h,.69h,.64h))));
                bevel*=bevel;
                bevel*=bevel;
                half3 nap=lerp(dye,cold,.24h)*velvet*.22h;
                half3 polish=warm*metal*.32h*bevel*bevel*bevel*(.24h+.76h*sky);
                // Let enamel catch a narrow cool stripe on the sky side,
                // and turn a warm bounce into the shadow on matte surfaces.
                // Both use the shared reflection and normal, no extra fetch.
                half stripe=saturate(1.0h-abs(ray.y-.62h)*10.0h);
                half3 glaze=cold*stripe*stripe*metal*.15h;
                half warmEdge=saturate(.6h-dot(n,_RiftKey.xyz))*(1.0h-metal)*(1.0h-glow);
                half3 bounce=dye*half3(.13h,.053h,.031h)*warmEdge*(.3h+.7h*grazing);
                rim+=(nap+polish+glaze+bounce)*(1.0h-.79h*shade)*upgrade;
            #endif
            half pulse=1.19h+.07h*sin(_Time.y*3.4h);
            o.Albedo=dye*(.58h-.16h*metal-.36h*glow)*(1.0h-.35h*shade);
            o.Specular=metal;
            o.Gloss=(1.0h-glow)*(1.0h-.86h*shade);
            o.Emission=dye*lerp(indirect,half3(pulse,pulse,pulse),glow)+rim;
            // Per-wave fabric, reinforcement, recoil and impact. Shared
            // hero materials keep the default zero vector on every tier.
            o.Emission+=dye*(1.0h-metal)*_ConvoyFinish.x*half3(.09h,.06h,.025h)
                +metal*_ConvoyFinish.y*half3(.23h,.145h,.031h)
                +glow*_ConvoyFinish.z*.32h+_ConvoyFinish.w*half3(.23h,.074h,.035h);
            o.Alpha=1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
